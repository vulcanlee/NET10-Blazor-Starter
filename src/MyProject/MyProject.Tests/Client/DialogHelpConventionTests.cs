using System.Text.Json;
using System.Text.RegularExpressions;
using MyProject.Web.Shell;

namespace MyProject.Tests.Client;

/// <summary>
/// 填表填到一半也打得開說明（0.10.72 起，可用性報告 S5，使用者 2026/12/16 決定）：
/// <list type="bullet">
/// <item>每個要填資料的編輯窗（有 <c>&lt;UnsavedChangesGuard</c> 的視窗）標題列都有說明鈕：
/// <c>&lt;Modal TitleTemplate="@DialogHelpButton.Title(標題, "小節")"</c>。</item>
/// <item>「小節」必須是那一頁操作說明第三段裡真的存在的 <c>### 小節</c>，否則按下去只會看到開頭摘要。</item>
/// </list>
/// CRUD 產生器樣板照做（小節對樣板的說明 <c>Datas/Help/__RouteKey__.md.tmpl</c>）。
/// </summary>
public sealed class DialogHelpConventionTests
{
    private static readonly Regex GuardPattern = new(@"<UnsavedChangesGuard\s", RegexOptions.Compiled);

    private static readonly Regex HelpTitlePattern = new(
        @"^<Modal\s+TitleTemplate=""@DialogHelpButton\.Title\((?<title>.+?),\s*""(?<section>[^""]+)""\)""",
        RegexOptions.Compiled);

    private static readonly Regex AnySectionPattern = new(
        @"DialogHelpButton\.Title\(.+?,\s*""(?<section>[^""]+)""\)|<DialogHelpButton\s+Section=""(?<section>[^""]+)""",
        RegexOptions.Compiled);

    [Fact]
    public void EveryEditDialog_ShouldHaveTheHelpButtonInItsTitle()
    {
        var problems = new List<string>();
        var total = 0;
        foreach (var path in EditDialogFiles())
        {
            var markup = WithoutComments(File.ReadAllText(path));
            var order = 0;
            foreach (Match guard in GuardPattern.Matches(markup))
            {
                total++;
                order++;
                var modal = markup.IndexOf("<Modal", guard.Index, StringComparison.Ordinal);
                if (modal < 0 || !HelpTitlePattern.IsMatch(markup[modal..]))
                {
                    problems.Add($"{Path.GetFileName(path)}：第 {order} 個 UnsavedChangesGuard 後面那個 Modal 沒有寫 TitleTemplate=\"@DialogHelpButton.Title(標題, \"小節\")\"");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        // 防空跑：分類、團隊、專案、使用者（新增／修改、複製）、角色、公告、AI 提示詞、系統參數，加上 CRUD 樣板。
        Assert.True(total >= 10, $"只找到 {total} 個編輯窗，掃描範圍可能錯了");
    }

    [Fact]
    public void EveryHelpButton_ShouldPointToASubsectionThatExistsInSectionThree()
    {
        var problems = new List<string>();
        var checkedCount = 0;
        foreach (var path in EditDialogFiles().Concat(SourceTree.UiFiles("*.razor")).Distinct())
        {
            var markup = WithoutComments(File.ReadAllText(path));
            var sections = AnySectionPattern.Matches(markup).Select(x => x.Groups["section"].Value).ToList();
            if (sections.Count == 0)
            {
                continue;
            }

            var helpFile = HelpFileOf(path);
            if (helpFile is null)
            {
                problems.Add($"{Path.GetFileName(path)}：找不到這個畫面的操作說明（沒有頁面用它，或路由沒登記在 HelpTopics.json）");
                continue;
            }

            var available = SectionThreeSubsections(File.ReadAllText(helpFile));
            foreach (var section in sections)
            {
                checkedCount++;
                if (!available.Contains(section))
                {
                    problems.Add($"{Path.GetFileName(path)}：說明鈕的小節「{section}」不在 {Path.GetFileName(helpFile)} 第三段（現有：{string.Join('、', available)}）");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.True(checkedCount >= 10, $"只檢查到 {checkedCount} 個說明鈕，掃描範圍可能錯了");
    }

    /// <summary>故意寫錯也抓得到：沒有說明鈕的編輯窗、指向不存在的小節。</summary>
    [Fact]
    public void Detectors_ShouldCatchTheMistakes()
    {
        Assert.DoesNotMatch(HelpTitlePattern, "<Modal Title=\"@modalTitle\"\r\n           Class=\"form-modal\"");
        Assert.Matches(HelpTitlePattern, "<Modal TitleTemplate=\"@DialogHelpButton.Title(modalTitle, \"新增／修改分類視窗\")\"");

        var help = File.ReadAllText(SourceTree.WebFile(Path.Combine("Datas", "Help", "categories.md")));
        Assert.Contains("新增／修改分類視窗", SectionThreeSubsections(help));
        Assert.DoesNotContain("新增／修改團隊視窗", SectionThreeSubsections(help));
        Assert.DoesNotContain("一分鐘看懂這一頁", SectionThreeSubsections(help));
    }

    private static IEnumerable<string> EditDialogFiles()
        => SourceTree.UiFiles("*.razor")
            .Append(SourceTree.Resolve(Path.Combine("scripts", "crud-templates", "Web.Client", "Views", "__Plural__", "__Name__ViewView.razor.tmpl")))
            .Where(path => GuardPattern.IsMatch(WithoutComments(File.ReadAllText(path))));

    private static HashSet<string> SectionThreeSubsections(string markdown)
    {
        var section = PageHelpMarkdownParser.Parse(markdown).Sections
            .FirstOrDefault(x => x.Heading == PageHelpMarkdownParser.RequiredHeadings[2]);
        return section is null
            ? []
            : PageHelpMarkdownParser.SplitSubsections(section.Markdown).Subsections.Select(x => x.Heading).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// 畫面 → 操作說明檔：CRUD 樣板對樣板的說明；有 <c>@page</c> 的畫面看自己的路由，
    /// 其餘（Views 底下的檢視）找用到它的頁面（<c>Pages/*.razor</c>）的路由，再經 HelpTopics.json 找檔案。
    /// </summary>
    private static string? HelpFileOf(string path)
    {
        if (path.EndsWith(".tmpl", StringComparison.Ordinal))
        {
            return SourceTree.Resolve(Path.Combine("scripts", "crud-templates", "Web", "Datas", "Help", "__RouteKey__.md.tmpl"));
        }

        var component = Path.GetFileNameWithoutExtension(path);
        var route = PageRoute(File.ReadAllText(path))
                    ?? SourceTree.UiFiles("*.razor")
                        .Select(File.ReadAllText)
                        .Where(markup => Regex.IsMatch(markup, $@"<{Regex.Escape(component)}[\s/>]"))
                        .Select(PageRoute)
                        .FirstOrDefault(x => x is not null);
        var topic = route is null ? null : PageHelpService.MatchTopic(Topics.Value, route);
        return topic is null ? null : SourceTree.WebFile(Path.Combine("Datas", "Help", topic.File));
    }

    private static string? PageRoute(string markup)
    {
        var match = Regex.Match(markup, @"(?m)^@page\s+""([^""]+)""");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static readonly Lazy<List<PageHelpTopicModel>> Topics = new(() =>
        JsonSerializer.Deserialize<List<PageHelpTopicModel>>(
            File.ReadAllText(SourceTree.WebFile(Path.Combine("Datas", "HelpTopics.json"))),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? []);

    /// <summary>去掉 Razor 註解：元件自己的說明裡也寫了用法範例。</summary>
    private static string WithoutComments(string markup) => Regex.Replace(markup, @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);
}
