using System.Text.Json;
using MyProject.Web.Shell;

namespace MyProject.Tests;

/// <summary>
/// 操作說明的全文搜尋（0.10.72 起，可用性報告 S5）：<see cref="PageHelpSearch"/> 的比對、片段、排序與筆數上限，
/// 以及依權限挑頁面的 <see cref="PageHelpService.IsVisibleRoute"/>。端點本身（400、依登入者過濾）在 ShellApiIntegrationTests。
/// </summary>
public sealed class PageHelpSearchTests
{
    private static readonly PageHelpSearch.Page Categories = Page("/categories", "分類管理", """
        # 分類管理

        ### 一分鐘看懂這一頁

        - **解決什麼問題**：替專案分門別類。

        ## 三、畫面上有哪些按鈕、各自做什麼

        先看工具列。

        ### 新增／修改分類視窗

        | 欄位 | 意思 |
        | --- | --- |
        | **分類名稱** | 必填，最多 50 字，`不可重複`。 |

        ### 你可能看到的訊息

        - 「名稱已經有人用了」：換一個名稱。詳見 [使用者管理](/myusers)。
        """);

    private static readonly PageHelpSearch.Page Users = Page("/myusers", "使用者管理", """
        # 使用者管理

        ## 三、畫面上有哪些按鈕、各自做什麼

        ### 新增／修改使用者視窗

        密碼連續輸錯會鎖定帳號，管理員可以解除鎖定。

        ## 七、常見問題

        帳號被鎖定時，請管理員到這一頁解除。
        """);

    [Fact]
    public void Search_FindsTheSubsection_AndReportsPageSectionAndSubsection()
    {
        var hit = Assert.Single(PageHelpSearch.Search([Categories, Users], "最多 50 字"));

        Assert.Equal("/categories", hit.Route);
        Assert.Equal("分類管理", hit.Title);
        Assert.Equal("三、畫面上有哪些按鈕、各自做什麼", hit.Section);
        Assert.Equal("新增／修改分類視窗", hit.Subsection);
    }

    [Fact]
    public void Search_RequiresEveryTerm_IgnoringCaseAndFullWidthSpaces()
    {
        Assert.Single(PageHelpSearch.Search([Categories, Users], "鎖定　解除 管理員"), x => x.Subsection == "新增／修改使用者視窗");
        Assert.Empty(PageHelpSearch.Search([Categories, Users], "鎖定 分類名稱"));

        var english = Page("/x", "X", "## 一、功能摘要\n\nUse the PDF button.");
        Assert.Single(PageHelpSearch.Search([english], "pdf"));
    }

    [Fact]
    public void Search_MatchesThePlainText_NotTheMarkdownSymbols()
    {
        Assert.Single(PageHelpSearch.Search([Categories], "分類名稱 必填"));
        Assert.Single(PageHelpSearch.Search([Categories], "不可重複"));
        Assert.Single(PageHelpSearch.Search([Categories], "詳見 使用者管理"));
        Assert.Empty(PageHelpSearch.Search([Categories], "/myusers"));
        Assert.Empty(PageHelpSearch.Search([Categories], "---"));
        Assert.Empty(PageHelpSearch.Search([Categories], "**"));
    }

    [Fact]
    public void Search_IncludesThePreambleAndSectionIntros_AsTheirOwnHits()
    {
        var summary = Assert.Single(PageHelpSearch.Search([Categories], "分門別類"));
        Assert.Equal(string.Empty, summary.Section);
        Assert.Null(summary.Subsection);

        var intro = Assert.Single(PageHelpSearch.Search([Categories], "先看工具列"));
        Assert.Equal("三、畫面上有哪些按鈕、各自做什麼", intro.Section);
        Assert.Null(intro.Subsection);
    }

    [Fact]
    public void Search_DoesNotMatchEveryPartOfAPage_JustBecauseThePageTitleHasTheWord()
        => Assert.DoesNotContain(PageHelpSearch.Search([Categories], "管理"), x => x.Subsection == "新增／修改分類視窗");

    [Fact]
    public void Search_PutsPagesWhoseTitleMatchesFirst_ThenKeepsEachPageTogetherInDocumentOrder()
    {
        var hits = PageHelpSearch.Search([Categories, Users], "使用者");

        Assert.Equal("/myusers", hits[0].Route);
        var routes = hits.Select(x => x.Route).ToList();
        var runs = routes.Where((route, i) => i == 0 || routes[i - 1] != route).ToList();
        Assert.Equal(runs.Distinct().Count(), runs.Count);
    }

    [Fact]
    public void Search_ReturnsAtMostTheLimit()
    {
        var body = string.Join("\n\n", Enumerable.Range(1, 40).Select(i => $"### 小節{i}\n\n相同的詞"));
        var page = Page("/many", "很多小節", $"## 三、畫面上有哪些按鈕、各自做什麼\n\n{body}");

        Assert.Equal(PageHelpSearch.MaxResults, PageHelpSearch.Search([page], "相同的詞").Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("　")]
    public void Search_WithABlankQuery_ReturnsNothing(string? query)
        => Assert.Empty(PageHelpSearch.Search([Categories, Users], query));

    [Fact]
    public void Snippet_CentersOnTheFirstHit_AndMarksWhatWasCut()
    {
        var body = new string('甲', 100) + "目標" + new string('乙', 100);

        var snippet = PageHelpSearch.Snippet(body, ["目標"]);

        Assert.StartsWith("…", snippet);
        Assert.EndsWith("…", snippet);
        Assert.Contains("目標", snippet);
        Assert.Equal(PageHelpSearch.SnippetRadius * 2 + 2 + 2, snippet.Length);
        Assert.Equal("短短的目標", PageHelpSearch.Snippet("短短的目標", ["目標"]));
    }

    [Fact]
    public void IsVisibleRoute_HidesUnauthorizedMenuPages_KeepsNonMenuPages()
    {
        var all = new HashSet<string>(["myusers", "categories"], StringComparer.OrdinalIgnoreCase);
        var authorized = new HashSet<string>(["categories"], StringComparer.OrdinalIgnoreCase);

        Assert.True(PageHelpService.IsVisibleRoute("/categories", all, authorized));
        Assert.False(PageHelpService.IsVisibleRoute("/MyUsers", all, authorized));
        Assert.True(PageHelpService.IsVisibleRoute("/ChangePassword", all, authorized));
    }

    /// <summary>用真的 Datas/Help 內容：常見的詞找得到、每筆都有片段、章節名稱都是七段之一。</summary>
    [Theory]
    [InlineData("鎖定", "/myusers")]
    [InlineData("複本", "/categories")]
    [InlineData("備用碼", "/TwoFactorSetup")]
    public void Search_OverTheRealHelpContent_FindsCommonWords(string query, string expectedRoute)
    {
        var hits = PageHelpSearch.Search(LoadRealPages(), query);

        Assert.Contains(hits, x => x.Route == expectedRoute);
        Assert.All(hits, x => Assert.Contains(query, x.Snippet, StringComparison.OrdinalIgnoreCase));
        Assert.All(hits, x => Assert.True(x.Section.Length == 0 || PageHelpMarkdownParser.RequiredHeadings.Contains(x.Section), x.Section));
    }

    private static List<PageHelpSearch.Page> LoadRealPages()
    {
        var topics = JsonSerializer.Deserialize<List<PageHelpTopicModel>>(
                         File.ReadAllText(SourceTree.WebFile(Path.Combine("Datas", "HelpTopics.json"))),
                         new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                     ?? [];
        return topics
            .Select(x => new PageHelpSearch.Page(
                x.Route,
                x.Title,
                PageHelpMarkdownParser.Parse(File.ReadAllText(SourceTree.WebFile(Path.Combine("Datas", "Help", x.File))))))
            .ToList();
    }

    private static PageHelpSearch.Page Page(string route, string title, string markdown)
        => new(route, title, PageHelpMarkdownParser.Parse(markdown));
}
