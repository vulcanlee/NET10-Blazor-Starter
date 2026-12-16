using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 關鍵時刻的退路（0.10.70 起，可用性報告 S6，使用者 2026/12/15 決定），新頁面或複製舊頁面時容易漏掉：
/// <list type="bullet">
/// <item>軟刪除（有「顯示已刪除」可還原）的清單頁：刪除成功一律 <c>ViewNotification.Deleted</c>（提示卡上有「復原」），批次刪除也帶 <c>DeleteUndo</c>。</item>
/// <item>「刪除選取」一律顯示進度並可停止：<c>&lt;BatchDeleteButton Progress=…&gt;</c> 與 <c>BatchDelete.RunAsync(…, batchDelete)</c> 用同一個進度物件。</item>
/// <item>兩步驟驗證：備用碼可複製與下載、設定中可取消、必須設定的人頁面上就有「先登出」。</item>
/// </list>
/// 經 <see cref="SourceTree"/> 讀 WASM 原始碼與 CRUD 產生器樣板。
/// </summary>
public sealed class RecoveryConventionTests
{
    /// <summary>有 OnRestoreAsync 但不是「軟刪除後還原」的頁面：日誌等級的「還原為系統預設等級」。</summary>
    private static readonly string[] RestoreWithoutSoftDelete = ["LogLevelSettingView.razor.cs"];

    private static IEnumerable<string> ViewCodeFiles()
        => SourceTree.UiFiles("*.razor.cs")
            .Concat(Directory.EnumerateFiles(Path.Combine(SourceTree.Scripts, "crud-templates"), "*.razor.cs.tmpl", SearchOption.AllDirectories));

    private static IEnumerable<string> ViewMarkupFiles()
        => SourceTree.UiFiles("*.razor")
            .Concat(Directory.EnumerateFiles(Path.Combine(SourceTree.Scripts, "crud-templates"), "*.razor.tmpl", SearchOption.AllDirectories));

    [Fact]
    public void SoftDeletePages_ShouldOfferUndo_AfterSingleAndBatchDelete()
    {
        var pages = ViewCodeFiles()
            .Where(path => !RestoreWithoutSoftDelete.Contains(Path.GetFileName(path)))
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .Where(x => x.Text.Contains("OnRestoreAsync", StringComparison.Ordinal))
            .ToList();

        // 分類、團隊、專案、使用者、角色與 CRUD 樣板。
        Assert.True(pages.Count >= 6, $"只找到 {pages.Count} 個軟刪除頁面，掃描範圍可能錯了。");
        var violations = pages
            .SelectMany(page => new[]
            {
                page.Text.Contains("\"刪除成功\"", StringComparison.Ordinal)
                    ? $"{page.Name}：刪除成功請用 ViewNotification.Deleted（提示卡上有「復原」），不要只顯示「刪除成功」。" : null,
                !page.Text.Contains("ViewNotification.Deleted(", StringComparison.Ordinal)
                    ? $"{page.Name}：單筆刪除成功沒有用 ViewNotification.Deleted。" : null,
                !Regex.IsMatch(page.Text, @"BatchDelete\.Notify\([^;]*DeleteUndo\.For\(", RegexOptions.Singleline)
                    ? $"{page.Name}：批次刪除的結果沒有帶 DeleteUndo.For（只還原這次刪掉的那幾筆）。" : null,
            })
            .OfType<string>()
            .ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void BatchDelete_ShouldShowProgress_AndBeStoppable()
    {
        var markup = ViewMarkupFiles()
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .Where(x => x.Text.Contains("<BatchDeleteButton", StringComparison.Ordinal))
            .ToList();
        var code = ViewCodeFiles()
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .Where(x => x.Text.Contains("BatchDelete.RunAsync(", StringComparison.Ordinal))
            .ToList();

        Assert.True(markup.Count >= 11 && code.Count >= 11, $"只找到 {markup.Count} 個「刪除選取」按鈕、{code.Count} 個批次刪除流程，掃描範圍可能錯了。");
        var violations = markup
            .Where(x => !Regex.IsMatch(x.Text, @"<BatchDeleteButton[^>]*\bProgress=""@batchDelete""", RegexOptions.Singleline))
            .Select(x => $"{x.Name}：<BatchDeleteButton> 要傳 Progress=\"@batchDelete\"（顯示「刪除中 n／N」與「停止」）。")
            .Concat(code
                .Where(x => !Regex.IsMatch(x.Text, @"BatchDelete\.RunAsync\([^;]*,\s*batchDelete\);", RegexOptions.Singleline)
                            || !x.Text.Contains("batchDelete.Finish();", StringComparison.Ordinal))
                .Select(x => $"{x.Name}：BatchDelete.RunAsync 要傳同一個進度物件 batchDelete，並在 finally 呼叫 batchDelete.Finish()。"))
            .ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void TwoFactorSetup_ShouldLetPeopleSaveTheCodes_CancelSetup_AndSignOutWhenRequired()
    {
        var markup = File.ReadAllText(SourceTree.UiFile("Views/Profiles/TwoFactorSetupView.razor"));

        Assert.Contains("OnClick=\"CopyBackupCodesAsync\">複製全部</Button>", markup, StringComparison.Ordinal);
        Assert.Contains("OnClick=\"DownloadBackupCodesAsync\">下載文字檔</Button>", markup, StringComparison.Ordinal);
        Assert.Contains("OnClick=\"CancelEnrollment\">取消設定</Button>", markup, StringComparison.Ordinal);
        Assert.Contains("OnClick=\"SignOutForNowAsync\">先登出</Button>", markup, StringComparison.Ordinal);
    }
}
