using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace MyProject.Tests;

/// <summary>
/// 0.10.78 起：自動轉 https 與 HSTS 由 <c>Security:RedirectToHttps</c> 控制（預設 false）。
/// 關閉時 http 與 https 各自都能開 —— 同一個站台有 http＋https 繫結而憑證是自簽、過期或名稱不符時，
/// 用 http 開的使用者不會被轉到打不開的 https。用網域名稱測（瀏覽器與 HSTS 中介軟體都不對 localhost 套用 HSTS）。
/// </summary>
[Collection(nameof(IntegrationHostCollection))]
public sealed class HttpsRedirectionDisabledTests : IClassFixture<ApiTestApplicationFactory>
{
    private readonly ApiTestApplicationFactory factory;

    public HttpsRedirectionDisabledTests(ApiTestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/projects")]
    [InlineData("/api/v1/no-such-endpoint")]
    public async Task HttpRequests_ShouldNotBeRedirectedToHttps(string route)
    {
        using var client = HttpsRedirectionTestClients.Create(factory, "http://erp.example.com");

        var response = await client.GetAsync(route);

        Assert.NotEqual(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.PermanentRedirect, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task HttpsResponses_ShouldNotSendHsts()
    {
        using var client = HttpsRedirectionTestClients.Create(factory, "https://erp.example.com");

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }
}

/// <summary>開啟 <c>Security:RedirectToHttps</c> 時：http 轉 https、https 回應帶 HSTS（等同 0.10.77 以前非開發環境的行為）。</summary>
[Collection(nameof(IntegrationHostCollection))]
public sealed class HttpsRedirectionEnabledTests : IClassFixture<ApiTestApplicationFactoryWithHttpsRedirect>
{
    private readonly ApiTestApplicationFactoryWithHttpsRedirect factory;

    public HttpsRedirectionEnabledTests(ApiTestApplicationFactoryWithHttpsRedirect factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task HttpRequests_ShouldBeRedirectedToHttps()
    {
        using var client = HttpsRedirectionTestClients.Create(factory, "http://erp.example.com");

        var response = await client.GetAsync("/projects");

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal("https://erp.example.com/projects", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task HttpsResponses_ShouldSendHsts()
    {
        using var client = HttpsRedirectionTestClients.Create(factory, "https://erp.example.com");

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("max-age=", string.Join(",", response.Headers.GetValues("Strict-Transport-Security")), StringComparison.Ordinal);
    }
}

/// <summary>
/// 與 <see cref="ApiTestApplicationFactory"/> 相同，但開啟 <c>Security:RedirectToHttps</c>；
/// 測試主機沒有 https 繫結，另以 <c>https_port</c> 指定轉址的連接埠（IIS 有 https 繫結時由模組提供）。
/// </summary>
public sealed class ApiTestApplicationFactoryWithHttpsRedirect : ApiTestApplicationFactory
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:RedirectToHttps"] = "true",
                ["https_port"] = "443",
            });
        });
    }
}

internal static class HttpsRedirectionTestClients
{
    public static HttpClient Create(ApiTestApplicationFactory factory, string baseAddress)
        => factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(baseAddress), AllowAutoRedirect = false });
}
