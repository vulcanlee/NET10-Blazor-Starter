using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 一般 CRUD 清單每一筆都要有「複製」（0.10.64 起，使用者 2026/12/13 決定）：
/// 有「新增」（<c>Task OnAddAsync</c>）的檢視都要有 <c>Task OnCopyAsync</c> 與操作欄的「複製」按鈕，CRUD 產生器樣板也要有。
/// 真的不適合複製的頁面列入 <see cref="PagesWithoutCopy"/>，並寫明原因。
/// </summary>
public sealed class CopyRecordConventionTests
{
    /// <summary>刻意沒有「複製」的檢視（檔名，不含副檔名）與原因。目前沒有。</summary>
    private static readonly Dictionary<string, string> PagesWithoutCopy = new(StringComparer.Ordinal);

    [Fact]
    public void EveryViewWithAdd_ShouldAlsoOfferCopyOnEachRow()
    {
        var views = Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor.cs", SearchOption.AllDirectories)
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"\bTask OnAddAsync\("))
            .ToList();
        Assert.True(views.Count >= 6, $"只找到 {views.Count} 個有新增的檢視");

        var missing = new List<string>();
        foreach (var code in views)
        {
            var name = Path.GetFileName(code).Replace(".razor.cs", string.Empty, StringComparison.Ordinal);
            if (PagesWithoutCopy.ContainsKey(name))
            {
                continue;
            }

            var markup = File.ReadAllText(code[..^".cs".Length]);
            if (!Regex.IsMatch(File.ReadAllText(code), @"\bTask OnCopyAsync\(") || !HasCopyButton(markup))
            {
                missing.Add(name);
            }
        }

        Assert.True(missing.Count == 0,
            "這些檢視有「新增」卻沒有每一筆的「複製」（OnCopyAsync＋CrudActionButton Title=\"複製\"）：" + string.Join("、", missing)
            + "。真的不適合複製時列入 PagesWithoutCopy 並寫明原因。");
    }

    [Fact]
    public void CrudGeneratorTemplate_ShouldOfferCopyOnEachRow()
    {
        var folder = Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__");
        var code = File.ReadAllText(Path.Combine(folder, "__Name__ViewView.razor.cs.tmpl"));
        var markup = File.ReadAllText(Path.Combine(folder, "__Name__ViewView.razor.tmpl"));

        Assert.Matches(@"\bTask OnCopyAsync\(", code);
        Assert.Contains("RecordCopies.CopyName(", code, StringComparison.Ordinal);
        Assert.True(HasCopyButton(markup), "樣板的操作欄要有「複製」按鈕");
    }

    private static bool HasCopyButton(string markup)
        => Regex.IsMatch(markup, @"<CrudActionButton\s+Title=""複製""(?:(?!/>).)*?OnCopyAsync\(", RegexOptions.Singleline);
}
