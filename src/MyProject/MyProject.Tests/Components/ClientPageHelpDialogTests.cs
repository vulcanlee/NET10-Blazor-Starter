using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MyProject.Dtos.Commons;
using MyProject.Dtos.Shell;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 操作說明窗（0.10.72 起，可用性報告 S5）：打開先看「一分鐘看懂」、搜尋全部說明、點別頁的結果在窗內看那一段並可「前往這一頁」、
/// 編輯窗的說明鈕（<see cref="PageHelpLauncher"/>）直接開到那個小節。HTTP 換成記憶體裡的假說明。
/// </summary>
public sealed class ClientPageHelpDialogTests : ComponentTestBase
{
    private static readonly List<HelpTopicDto> Topics =
    [
        new() { Route = "/categories", Title = "分類管理" },
        new() { Route = "/myusers", Title = "使用者管理" },
    ];

    private readonly FakeHelpHandler handler = new();

    public ClientPageHelpDialogTests()
    {
        Services.AddLogging();
        Services.AddScoped<PageHelpLauncher>();
        Services.AddSingleton(sp =>
        {
            var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
            var navigation = sp.GetRequiredService<NavigationManager>();
            var session = new ClientSession(http, new TokenStore(sp.GetRequiredService<IJSRuntime>()), navigation, NullLogger<ClientSession>.Instance);
            return new ApiClient(http, session, navigation, NullLogger<ApiClient>.Instance);
        });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/categories");
    }

    [Fact]
    public void Open_ShowsTheOneMinuteSummaryFirst_AndTheWholeDocumentOnRequest()
    {
        var cut = RenderDialog();

        cut.Find(".page-help-button").Click();

        cut.WaitForAssertion(() => Assert.Contains("分類的一分鐘摘要", cut.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("分類視窗的整段", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("一分鐘看懂", cut.Find(".page-help-nav-item-active").TextContent.Trim());

        cut.FindAll(".page-help-nav-item").Single(x => x.TextContent.Trim() == "全部").Click();

        Assert.Contains("分類的一分鐘摘要", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("分類視窗的整段", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void SearchHitOnAnotherPage_ShowsThatSubsection_AndOffersToGoThere()
    {
        var cut = RenderDialog();
        cut.Find(".page-help-button").Click();
        cut.WaitForAssertion(() => cut.Find(".page-help-search-input"));

        cut.Find(".page-help-search-input").Input("鎖定");
        cut.Find(".page-help-search-input").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Contains("找到 1 筆符合「鎖定」的說明", cut.Markup, StringComparison.Ordinal));
        Assert.Equal("使用者管理 › 三、畫面上有哪些按鈕、各自做什麼 › 新增／修改使用者視窗", cut.Find(".page-help-search-hit-path").TextContent);
        Assert.Equal("鎖定", cut.Find(".page-help-search-hit-snippet mark").TextContent);
        Assert.Contains("q=%E9%8E%96%E5%AE%9A", handler.Requests.Last(), StringComparison.Ordinal);

        cut.Find(".page-help-search-hit").Click();

        cut.WaitForAssertion(() => Assert.Contains("你正在看〈使用者管理〉的說明", cut.Markup, StringComparison.Ordinal));
        Assert.Contains("連續輸錯會鎖定帳號", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("使用者的一分鐘摘要", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("使用者管理・操作說明", cut.Markup, StringComparison.Ordinal);

        cut.Find(".page-help-other-page-go").Click();

        Assert.EndsWith("/myusers", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void BackToCurrentPage_ReturnsToThisPagesSummary()
    {
        var cut = RenderDialog();
        cut.Find(".page-help-button").Click();
        cut.WaitForAssertion(() => cut.Find(".page-help-search-input"));
        cut.Find(".page-help-search-input").Input("鎖定");
        cut.Find(".page-help-search-input").KeyDown("Enter");
        cut.WaitForAssertion(() => cut.Find(".page-help-search-hit"));
        cut.Find(".page-help-search-hit").Click();
        cut.WaitForAssertion(() => cut.Find(".page-help-other-page-back"));
        cut.Find(".page-help-other-page-back").Click();

        cut.WaitForAssertion(() => Assert.Contains("分類的一分鐘摘要", cut.Markup, StringComparison.Ordinal));
        Assert.Empty(cut.FindAll(".page-help-other-page"));
    }

    [Fact]
    public void SearchWithNoHits_SaysSoInPlainWords()
    {
        var cut = RenderDialog();
        cut.Find(".page-help-button").Click();
        cut.WaitForAssertion(() => cut.Find(".page-help-search-input"));

        cut.Find(".page-help-search-input").Input("火星");
        cut.Find(".page-help-search-input").KeyDown("Enter");

        cut.WaitForAssertion(() => Assert.Contains("目前沒有符合「火星」的說明。", cut.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Launcher_OpensTheDialogAtTheSubsection_AndCanExpandToTheWholeSection()
    {
        var cut = RenderDialog();

        await cut.InvokeAsync(() => Services.GetRequiredService<PageHelpLauncher>().OpenAsync("新增／修改分類視窗"));

        cut.WaitForAssertion(() => Assert.Contains("名稱必填，最多 50 字", cut.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("分類的一分鐘摘要", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("分類視窗的整段", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("三、畫面上有哪些按鈕、各自做什麼", cut.Find(".page-help-nav-item-active").TextContent.Trim());

        cut.Find(".page-help-focus-expand").Click();

        Assert.Contains("分類視窗的整段", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void QueryOnlyAddressChange_DoesNotCloseTheDialog()
    {
        var cut = RenderDialog();
        cut.Find(".page-help-button").Click();
        cut.WaitForAssertion(() => Assert.Contains("分類的一分鐘摘要", cut.Markup, StringComparison.Ordinal));

        // 清單讀取時把條件寫回網址（ListQueryNavigator）只改 query，不是換頁。
        Services.GetRequiredService<NavigationManager>().NavigateTo("/categories?q=abc", replace: true);

        cut.WaitForAssertion(() => Assert.Contains("分類的一分鐘摘要", cut.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Highlight_SplitsTheSnippetIntoPlainAndMatchedText_IgnoringCase()
    {
        Assert.Equal(
            [("按 ", false), ("PDF", true), (" 下載，", false), ("pdf", true), (" 會", false), ("鎖定", true)],
            ClientPageHelpDialog.Highlight("按 PDF 下載，pdf 會鎖定", ["pdf", "鎖定"]));
        Assert.Equal([("沒有命中", false)], ClientPageHelpDialog.Highlight("沒有命中", ["火星"]));
        Assert.Equal(["鎖定", "帳號"], ClientPageHelpDialog.Terms(" 鎖定　帳號 鎖定 "));
    }

    private IRenderedComponent<ClientPageHelpDialog> RenderDialog()
        => Render<ClientPageHelpDialog>(parameters => parameters.Add(x => x.Topics, Topics));

    private sealed class FakeHelpHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri.PathAndQuery);
            var query = Uri.UnescapeDataString(uri.Query.TrimStart('?'));
            if (uri.AbsolutePath == "/api/v1/shell/help/search")
            {
                List<HelpSearchHitDto> hits = query == "q=鎖定"
                    ?
                    [
                        new()
                        {
                            Route = "/myusers",
                            Title = "使用者管理",
                            Section = "三、畫面上有哪些按鈕、各自做什麼",
                            Subsection = "新增／修改使用者視窗",
                            Snippet = "密碼連續輸錯會鎖定帳號。",
                        },
                    ]
                    : [];
                return Json(ApiResult<List<HelpSearchHitDto>>.SuccessResult(hits));
            }

            return Json(ApiResult<HelpDocumentDto>.SuccessResult(query == "route=/myusers" ? Users() : Categories()));
        }

        private static HelpDocumentDto Categories() => new()
        {
            Title = "分類管理",
            PreambleHtml = "<p>分類的一分鐘摘要</p>",
            Sections =
            [
                new()
                {
                    Heading = "三、畫面上有哪些按鈕、各自做什麼",
                    Html = "<p>分類視窗的整段</p>",
                    Subsections = [new() { Heading = "新增／修改分類視窗", Html = "<p>名稱必填，最多 50 字</p>" }],
                },
            ],
        };

        private static HelpDocumentDto Users() => new()
        {
            Title = "使用者管理",
            PreambleHtml = "<p>使用者的一分鐘摘要</p>",
            Sections =
            [
                new()
                {
                    Heading = "三、畫面上有哪些按鈕、各自做什麼",
                    Html = "<p>使用者的整段</p>",
                    Subsections = [new() { Heading = "新增／修改使用者視窗", Html = "<p>密碼連續輸錯會鎖定帳號</p>" }],
                },
            ],
        };

        private static Task<HttpResponseMessage> Json<T>(ApiResult<T> body)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: JsonSerializerOptions.Web) });
    }
}
