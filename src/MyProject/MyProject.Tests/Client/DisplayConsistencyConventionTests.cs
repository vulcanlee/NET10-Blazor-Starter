using System.Reflection;
using System.Text.RegularExpressions;
using MyProject.Share.Helpers;
using MyProject.Web.Components.Commons;
using MyProject.Web.Localization;

namespace MyProject.Tests.Client;

/// <summary>
/// 同一件事全站同一種寫法（0.10.69 起，可用性報告 S1，使用者 2026/12/15 決定）：
/// <list type="bullet">
/// <item>日期時間一律經 <see cref="DisplayFormats"/>（橫線 ISO、24 小時制），不在畫面裡寫死格式字串。</item>
/// <item>清單每頁筆數一律 <see cref="MagicObjectHelper.PageSize"/>（10 筆）。</item>
/// <item>按鈕用語：修改（不叫編輯）、查看（不叫檢視／詳細）；只有關鍵字框的清單叫「搜尋」、有日期區間等多個條件的查詢頁叫「查詢」；欄名「追蹤碼」不寫 TraceId。</item>
/// <item>圖示一個意思一個：<c>history</c> 只代表「異動歷程」；「移除」用 <c>close</c>。</item>
/// <item>按鈕順序「取消｜儲存」，主要動作在右；空狀態「目前沒有＿」。</item>
/// </list>
/// 用語與格式表見《介面視覺設計規範》；CRUD 產生器樣板照做。
/// </summary>
public sealed class DisplayConsistencyConventionTests
{
    private static readonly Regex FormatLiteral = new(@"(?:ToString\(\s*""|Format="")(?<fmt>[^""]*(?:yyyy|MM[-/]|HH:|hh:|tt)[^""]*)""", RegexOptions.Compiled);

    private static readonly Regex InterpolatedFormat = new(@"\{[^{}""]+?:(?<fmt>[^{}""]*(?:yyyy|MM[-/]|HH:|hh:)[^{}""]*)\}", RegexOptions.Compiled);

    [Fact]
    public void DateFormats_ShouldComeFromDisplayFormats()
    {
        var allowed = typeof(DisplayFormats).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("yyyy-MM-dd HH:mm", allowed);

        var files = UiSources().ToList();
        Assert.True(files.Count > 100, $"只找到 {files.Count} 個畫面檔");

        var problems = new List<string>();
        foreach (var (name, text) in files)
        {
            problems.AddRange(FormatLiteral.Matches(text)
                .Select(m => $"{name}：寫死的格式「{m.Groups["fmt"].Value}」，請改用 DisplayFormats 的常數"));
            problems.AddRange(InterpolatedFormat.Matches(text)
                .Where(m => !allowed.Contains(m.Groups["fmt"].Value))
                .Select(m => $"{name}：字串內插的格式「{m.Groups["fmt"].Value}」不是 DisplayFormats 的格式"));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Lists_ShouldUseTheSharedPageSize()
    {
        Assert.Equal(10, MagicObjectHelper.PageSize);

        var problems = UiSources()
            .SelectMany(x => Regex.Matches(x.Text, @"PageSize=""\d+""|const int PageSize\s*=\s*\d+")
                .Select(m => $"{x.Name}：{m.Value}（請用 MagicObjectHelper.PageSize）"))
            .ToList();
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Buttons_AndColumns_ShouldUseTheStandardWords()
    {
        var problems = UiSources()
            .SelectMany(x => Regex.Matches(x.Text, @"(?:CrudActionButton|ToolbarIconButton)\s+Title=""(?<w>編輯|檢視|詳細)""")
                .Select(m => $"{x.Name}：按鈕叫「{m.Groups["w"].Value}」（請用「修改」或「查看」）")
                .Concat(Regex.Matches(x.Text, @"Title=""TraceId""").Select(_ => $"{x.Name}：欄名 TraceId（請用「追蹤碼」）")))
            .ToList();
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void SearchAndQuery_ShouldFollowWhatThePageFilters()
    {
        var pages = SourceTree.UiFiles("*.razor")
            .Where(path => path.Contains($"{Path.DirectorySeparatorChar}Views{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path) + (File.Exists(path + ".cs") ? File.ReadAllText(path + ".cs") : string.Empty)))
            .ToList();

        var queryPages = pages.Where(x => x.Text.Contains("DateRangeRules.", StringComparison.Ordinal)).ToList();
        var crudPages = pages.Where(x => x.Text.Contains("Task OnAddAsync", StringComparison.Ordinal)).ToList();
        Assert.True(queryPages.Count >= 7, $"只找到 {queryPages.Count} 個有日期區間的查詢頁");
        Assert.True(crudPages.Count >= 5, $"只找到 {crudPages.Count} 個 CRUD 清單");

        var problems = queryPages.Where(x => x.Text.Contains("Title=\"搜尋\"", StringComparison.Ordinal))
            .Select(x => $"{x.Name}：有多個篩選條件的查詢頁，按鈕要叫「查詢」")
            .Concat(crudPages.Where(x => x.Text.Contains("Title=\"查詢\"", StringComparison.Ordinal))
                .Select(x => $"{x.Name}：只有關鍵字框的清單，按鈕要叫「搜尋」"))
            .ToList();
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Icons_ShouldMeanOneThing()
    {
        var problems = new List<string>();
        foreach (var (name, text) in UiSources())
        {
            if (name != "AuditHistoryButton.razor" && text.Contains("Icon=\"history\"", StringComparison.Ordinal))
            {
                problems.Add($"{name}：history 圖示只代表「異動歷程」");
            }

            problems.AddRange(Regex.Matches(text, @"Title=""移除""\s+Icon=""(?<icon>[^""]+)""")
                .Where(m => m.Groups["icon"].Value != "close")
                .Select(m => $"{name}：「移除」的圖示是 {m.Groups["icon"].Value}（請用 close）"));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void FormButtons_ShouldPutCancelBeforeTheMainAction()
    {
        // 頁面上自己排的按鈕列：「取消」在前、主要動作（送出）在右。
        // 對話窗的預設頁尾在原始碼也是先「取消」，但 OverlayStyles.razor 以 row-reverse 讓畫面上顯示成「儲存　取消」
        //（ModalFooterOrderTests 守門），所以畫面上兩者的左右順序不同。
        var problems = UiSources()
            .Where(x => x.Name.EndsWith(".razor", StringComparison.Ordinal) || x.Name.EndsWith(".razor.tmpl", StringComparison.Ordinal))
            .SelectMany(x => Regex.Matches(x.Text, @"HtmlType=""submit""").Cast<Match>()
                .Where(m => Regex.IsMatch(x.Text.Substring(m.Index, Math.Min(500, x.Text.Length - m.Index)), @">\s*取消\s*<"))
                .Select(_ => $"{x.Name}：送出按鈕排在「取消」前面"))
            .ToList();
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EmptyTables_ShouldSayThereIsNothingYet()
        => Assert.Equal("目前沒有資料", AntDesignLocaleFactory.Create("zh-TW").Empty.Description);

    /// <summary>WASM 前端的 .razor／.cs（不含格式的唯一來源 DisplayFormats.cs）與 CRUD 產生器的前端樣板。</summary>
    private static IEnumerable<(string Name, string Text)> UiSources()
    {
        var client = SourceTree.UiFiles("*.razor").Concat(SourceTree.UiFiles("*.cs"))
            .Where(path => Path.GetFileName(path) != "DisplayFormats.cs");
        var templates = Directory.GetFiles(Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client"), "*.tmpl", SearchOption.AllDirectories);
        return client.Concat(templates).Select(path => (Path.GetFileName(path), File.ReadAllText(path)));
    }
}
