using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 成功訊息是綠色、一次操作只跳一個提示（0.10.62 起，使用者 2026/12/12 決定）：
/// 以前「新增成功／修改成功／刪除成功」沿用橘色警告樣式（<c>ViewNotification.Warning</c>），
/// 而且五個 CRUD 頁新增成功時另外用 <c>MessageService.SuccessAsync</c> 在畫面頂端再跳一次。
/// 現在成功一律 <c>ViewNotification.Success</c>（右下角、綠色打勾、自動關閉）；涵蓋 CRUD 產生器樣板。
/// </summary>
public sealed class SuccessNotificationConventionTests
{
    private static readonly Regex WarningWithSuccessText =
        new(@"ViewNotification\.Warning\([^;]*""[^""]*成功[^""]*""", RegexOptions.Compiled);

    private static string CrudTemplate =>
        Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__", "__Name__ViewView.razor.cs.tmpl");

    private static IReadOnlyList<string> FilesToScan()
    {
        var files = SourceTree.UiFiles("*.cs").Append(CrudTemplate).ToList();
        Assert.True(files.Count > 100, $"掃描到的畫面檔案太少（{files.Count}），掃描範圍可能錯了。");
        return files;
    }

    [Fact]
    public void SuccessText_ShouldNotUseTheWarningStyle()
    {
        var violations = FilesToScan()
            .SelectMany(path => File.ReadAllLines(path)
                .Select((line, index) => (Line: line, Where: $"{Path.GetFileName(path)}:{index + 1}")))
            .Where(x => !x.Line.TrimStart().StartsWith("//", StringComparison.Ordinal) && WarningWithSuccessText.IsMatch(x.Line))
            .Select(x => x.Where)
            .ToList();

        Assert.True(violations.Count == 0,
            "成功訊息要用 ViewNotification.Success（綠色），不要用 Warning（橘色）："
                + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void SaveSuccess_ShouldNotAlsoShowATopMessage()
    {
        var violations = FilesToScan()
            .Where(path => File.ReadAllText(path).Contains("SuccessAsync(\"新增成功\")", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        Assert.True(violations.Count == 0,
            "「新增成功」只顯示右下角一則，不要再用 MessageService.SuccessAsync 在頂端重複一次：" + string.Join("、", violations));
    }

    [Fact]
    public void CrudTemplate_ShouldUseTheSuccessStyle()
    {
        var template = File.ReadAllText(CrudTemplate);

        Assert.Contains("ViewNotification.Success(NotificationService, isNewRecordMode ? \"新增成功\" : \"修改成功\");", template, StringComparison.Ordinal);
        // 0.10.62 起編輯視窗存檔的回饋（FormSaveFeedback）：儲存轉圈、成功直接關窗、清單列淡綠。
        Assert.Contains("_ = saveFeedback.HighlightAsync(savedId, () => InvokeAsync(StateHasChanged));", template, StringComparison.Ordinal);
        Assert.Contains("saveFeedback.WhileSavingAsync(StateHasChanged, () => Api.CreateReturningAsync(dto))", template, StringComparison.Ordinal);
        Assert.Contains("RowClassName=\"SavedRowClass\"", File.ReadAllText(CrudTemplate.Replace(".razor.cs.tmpl", ".razor.tmpl", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("ViewNotification.Success(NotificationService, \"已更新最新資料\");", template, StringComparison.Ordinal);
        Assert.DoesNotContain("ViewNotification.Warning(", template, StringComparison.Ordinal);
    }
}
