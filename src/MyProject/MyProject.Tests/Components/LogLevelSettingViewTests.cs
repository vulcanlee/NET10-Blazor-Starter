using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MyProject.Business.Services.Other;
using MyProject.Dtos.Commons;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Views.Analytics;

namespace MyProject.Tests.Components;

/// <summary>
/// 「日誌等級設定」頁讀取失敗（0.10.77 起）：管理員讀不到設定時要看到真正的原因，
/// 不可顯示「你沒有權限存取此頁面」（之前把讀取失敗的原因放進權限訊息，畫面就變成沒有權限）。
/// </summary>
public sealed class LogLevelSettingViewTests : ComponentTestBase
{
    private readonly FailingHandler handler = new();
    private readonly CurrentUserService currentUser = new();

    public LogLevelSettingViewTests()
    {
        Services.AddLogging();
        Services.AddSingleton(currentUser);
        TestPagePermissions.AddTo(Services);
        Services.AddSingleton(sp =>
        {
            var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
            var navigation = sp.GetRequiredService<NavigationManager>();
            var session = new ClientSession(http, new TokenStore(sp.GetRequiredService<IJSRuntime>()), navigation, NullLogger<ClientSession>.Instance);
            return new LogLevelApi(new ApiClient(http, session, navigation, NullLogger<ApiClient>.Instance));
        });
    }

    [Fact]
    public void Admin_LoadFailure_ShowsReason_NotAccessDenied()
    {
        currentUser.CurrentUser.Id = 1;
        currentUser.CurrentUser.Account = "support";
        currentUser.CurrentUser.IsAuthenticated = true;
        currentUser.CurrentUser.IsAdmin = true;

        var cut = Render<LogLevelSettingView>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("讀取日誌設定失敗", cut.Markup, StringComparison.Ordinal);
            Assert.Contains(FailingHandler.Reason, cut.Markup, StringComparison.Ordinal);
            Assert.DoesNotContain("你沒有權限存取此頁面", cut.Markup, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void NonAdmin_SeesAccessDenied_WithoutRequest()
    {
        currentUser.CurrentUser.IsAuthenticated = true;

        var cut = Render<LogLevelSettingView>();

        Assert.Contains("你沒有權限存取此頁面", cut.Markup, StringComparison.Ordinal);
        Assert.Equal(0, handler.Count);
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        public const string Reason = "找不到日誌設定的狀態。";

        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            var body = JsonSerializer.Serialize(ApiResult<object>.NotFoundResult(Reason));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}
