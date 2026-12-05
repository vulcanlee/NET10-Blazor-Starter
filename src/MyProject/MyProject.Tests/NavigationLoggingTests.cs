using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyProject.AccessDatas;
using MyProject.AccessDatas.Models;
using MyProject.Business.Helpers;
using MyProject.Dtos.Auths;
using MyProject.Dtos.Commons;
using MyProject.Dtos.Shell;
using MyProject.Share.Helpers;
using MyProject.Web.Controllers;

namespace MyProject.Tests;

/// <summary>
/// 日誌檔裡「使用者開了哪些頁面、呼叫了哪些 API」的軌跡（0.10.49 起）：
/// <list type="bullet">
/// <item>換頁：<c>ShellController.PageView</c> 寫一行 Information <c>User navigated.</c>，不受「記錄瀏覽」開關影響
/// （0.10.8 以前由 Blazor Server 的 <c>ApplicationCircuitHandler</c> 記，0.10.9 移除 Server 模式時一起消失）。</item>
/// <item>每個 HTTP 請求完成的那一行帶帳號與 UserId，用帳號就能篩出某一個人的時間線。</item>
/// </list>
/// 主機刻意把 <c>AuditLogSettings:RecordBrowsing</c> 設成 false，證明日誌行與稽核開關無關。
/// </summary>
[Collection(nameof(IntegrationHostCollection))]
public sealed class NavigationLoggingTests : IClassFixture<ApiTestApplicationFactoryWithLogCapture>
{
    private readonly ApiTestApplicationFactoryWithLogCapture factory;

    public NavigationLoggingTests(ApiTestApplicationFactoryWithLogCapture factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task PageView_ShouldLogUserNavigated_EvenWhenBrowsingAuditIsOff()
    {
        var user = await AddUserAsync();
        using var client = await SignedInClientAsync(user);

        var response = await client.PostAsJsonAsync("/api/v1/shell/page-view", new PageViewRequestDto { Path = "/Profile?tab=1", From = "/App" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var line = Assert.Single(factory.Logs.Entries, x => x.Message.StartsWith("User navigated.", StringComparison.Ordinal) && x.Message.Contains($"Account={user.Account}", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal($"User navigated. Path=/Profile, PreviousPath=/App, Account={user.Account}, UserId={user.Id}", line.Message);

        // 稽核開關是關的：日誌有、稽核沒有。
        await using var context = await CreateContextAsync();
        Assert.False(await context.AuditLog.AnyAsync(x => x.Action == AuditActions.Page.View && x.ActorUserId == user.Id));
    }

    [Fact]
    public async Task PageView_WithoutAPreviousPage_ShouldLogEntry()
    {
        var user = await AddUserAsync();
        using var client = await SignedInClientAsync(user);

        await client.PostAsJsonAsync("/api/v1/shell/page-view", new PageViewRequestDto { Path = "/Profile", From = "" });

        Assert.Contains(factory.Logs.Entries, x => x.Message == $"User navigated. Path=/Profile, PreviousPath=entry, Account={user.Account}, UserId={user.Id}");
    }

    [Theory]
    [InlineData("/Auths/Google/Login")]
    [InlineData("/no-such-page")]
    public async Task PageView_ShouldNotLog_PathsThatAreNotWasmPages(string path)
    {
        var user = await AddUserAsync();
        using var client = await SignedInClientAsync(user);

        await client.PostAsJsonAsync("/api/v1/shell/page-view", new PageViewRequestDto { Path = path, From = "/App" });

        Assert.DoesNotContain(factory.Logs.Entries, x => x.Message.StartsWith("User navigated.", StringComparison.Ordinal) && x.Message.Contains($"Account={user.Account}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PageView_ShouldStopLogging_AfterThePerMinuteLimit()
    {
        // 與開頁稽核共用每人每分鐘的上限：有人故意狂送時，日誌檔也不會被灌爆。
        var user = await AddUserAsync();
        using var client = await SignedInClientAsync(user);

        for (var i = 0; i < ShellController.PageViewsPerMinute + 5; i++)
        {
            await client.PostAsJsonAsync("/api/v1/shell/page-view", new PageViewRequestDto { Path = "/Profile", From = "/App" });
        }

        Assert.Equal(ShellController.PageViewsPerMinute, factory.Logs.Entries.Count(x => x.Message.StartsWith("User navigated.", StringComparison.Ordinal) && x.Message.Contains($"Account={user.Account}", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task HttpRequestLine_ShouldCarryTheAccountAndUserId_OfTheSignedInCaller()
    {
        var user = await AddUserAsync();
        using var client = await SignedInClientAsync(user);

        var response = await client.GetAsync("/api/v1/profile");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var expected = $"HTTP GET /api/v1/profile responded 200 in ";
        var line = await WaitForAsync(x => x.Message.StartsWith(expected, StringComparison.Ordinal) && x.Message.EndsWith($" ms, Account={user.Account}, UserId={user.Id}", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, line.Level);
    }

    [Fact]
    public async Task HttpRequestLine_ForAnAnonymousCaller_ShouldLeaveTheAccountEmpty()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/shell/culture");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await WaitForAsync(x => x.Message.StartsWith("HTTP GET /api/v1/shell/culture responded 200 in ", StringComparison.Ordinal)
                                && x.Message.EndsWith(" ms, Account=, UserId=", StringComparison.Ordinal));
    }

    /// <summary>HTTP 請求那一行在回應送出之後才寫，用戶端可能先拿到回應；稍等一下再判斷。</summary>
    private async Task<CapturedLog> WaitForAsync(Func<CapturedLog, bool> predicate)
    {
        for (var i = 0; i < 50; i++)
        {
            if (factory.Logs.Entries.FirstOrDefault(predicate) is { } found)
            {
                return found;
            }

            await Task.Delay(100);
        }

        Assert.Fail("等不到預期的日誌行。最近的 HTTP 行：" + string.Join(" | ", factory.Logs.Entries.Where(x => x.Message.StartsWith("HTTP ", StringComparison.Ordinal)).TakeLast(5).Select(x => x.Message)));
        return default!;
    }

    private async Task<HttpClient> SignedInClientAsync(MyUser user)
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/Auth/login", new LoginRequestDto { Account = user.Account, Password = "Passw0rd-1" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = (await login.Content.ReadFromJsonAsync<ApiResult<TokenResponseDto>>())!.Data!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    private async Task<MyUser> AddUserAsync()
    {
        await using var context = await CreateContextAsync();
        var role = await context.RoleView.FirstAsync(x => x.Name == MagicObjectHelper.預設角色);
        var account = $"nav-{Guid.NewGuid():N}";
        var user = new MyUser
        {
            Account = account,
            Name = "Nav " + account[^6..],
            Password = SecurePasswordHasher.HashPassword("Passw0rd-1"),
            Status = true,
            IsAdmin = false,
            RoleViewId = role.Id,
            PasswordChangedAtUtc = DateTime.UtcNow,
        };
        context.MyUser.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    private Task<BackendDBContext> CreateContextAsync()
        => factory.Services.GetRequiredService<IDbContextFactory<BackendDBContext>>().CreateDbContextAsync();
}

public sealed record CapturedLog(LogLevel Level, string Category, string Message);

/// <summary>把主機所有的日誌另外收一份在記憶體裡（NLog 照常寫檔）。</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> entries = new();

    public IReadOnlyCollection<CapturedLog> Entries => entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                owner.entries.Enqueue(new CapturedLog(logLevel, category, formatter(state, exception)));
            }
        }
    }
}

/// <summary>收集日誌、並關閉瀏覽類稽核的測試主機。</summary>
public sealed class ApiTestApplicationFactoryWithLogCapture : ApiTestApplicationFactory
{
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AuditLogSettings:RecordBrowsing"] = "false",
            });
        });
        builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(Logs));
    }
}
