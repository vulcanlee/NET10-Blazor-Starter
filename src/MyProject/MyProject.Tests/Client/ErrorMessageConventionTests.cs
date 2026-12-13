using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 錯誤訊息說出真正的原因（0.10.66 起，可用性報告 P3）：
/// <list type="bullet">
/// <item>「發生未預期的錯誤」只給真正的例外（<c>ViewNotification.UnexpectedError</c>，帶例外與自己的追蹤碼）；
/// API 回失敗時用 <c>ViewNotification.Error</c> 直接顯示伺服器回的白話原因，不要把原因藏進只有管理員複製得到的 detail。</item>
/// <item>表單驗證失敗不論錯幾個欄位只跳一則（<c>ViewNotification.ValidationErrors</c>），不在迴圈裡逐筆跳通知。</item>
/// </list>
/// 掃描範圍：前端畫面與 CRUD 產生器樣板。
/// </summary>
public sealed class ErrorMessageConventionTests
{
    private static IEnumerable<string> SourcesToScan()
        => SourceTree.UiFiles("*.cs")
            .Concat(Directory.GetFiles(Path.Combine(SourceTree.Scripts, "crud-templates"), "*.cs.tmpl", SearchOption.AllDirectories));

    [Fact]
    public void PlainErrors_ShouldNotSayUnexpected()
    {
        var plainError = new Regex(@"ViewNotification\.Error\([^;]*?未預期", RegexOptions.Singleline);
        var violations = SourcesToScan()
            .Where(path => plainError.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SourceTree.RepoRoot, path))
            .ToList();

        Assert.True(violations.Count == 0,
            "ViewNotification.Error 的訊息不要寫「未預期的錯誤」：API 回失敗時直接顯示 result.UserMessage()，"
                + "真正的例外才用 ViewNotification.UnexpectedError：" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    /// <summary>
    /// 畫面上的訊息不放例外類型（「PDF 匯出失敗：InvalidOperationException。」）：使用者看不懂，
    /// 也不需要 —— <c>UnexpectedError</c> 已附追蹤碼，完整例外在「複製」內容與系統例外紀錄。
    /// </summary>
    [Fact]
    public void Notifications_ShouldNotShowExceptionTypeNames()
    {
        var typeInMessage = new Regex(@"ViewNotification\.\w+\([^;]*?GetType\(\)\.Name", RegexOptions.Singleline);
        var violations = SourcesToScan()
            .Where(path => typeInMessage.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SourceTree.RepoRoot, path))
            .ToList();

        Assert.True(violations.Count == 0,
            "通知訊息不要放例外類型（ex.GetType().Name）；寫白話的「…失敗，請稍後再試或聯絡系統管理員。」，細節由追蹤碼查："
                + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ValidationErrors_ShouldNotBeShownOneByOneInALoop()
    {
        var perErrorInLoop = new Regex(@"foreach\s*\(var\s+\w+\s+in\s+[^\r\n]*GetValidationMessages\(\)\)\s*\{[^}]*ViewNotification\.ValidationError\(",
            RegexOptions.Singleline);
        var perErrorOfList = new Regex(@"foreach\s*\(var\s+error\s+in\s+allErrors\)\s*\{[^}]*ViewNotification\.ValidationError\(", RegexOptions.Singleline);

        var scanned = SourcesToScan().ToList();
        var violations = scanned
            .Where(path =>
            {
                var source = File.ReadAllText(path);
                return perErrorInLoop.IsMatch(source) || perErrorOfList.IsMatch(source);
            })
            .Select(path => Path.GetRelativePath(SourceTree.RepoRoot, path))
            .ToList();

        Assert.True(scanned.Count(path => File.ReadAllText(path).Contains("ViewNotification.ValidationErrors(", StringComparison.Ordinal)) >= 6,
            "使用 ValidationErrors 的檔案太少，掃描範圍可能錯了。");
        Assert.True(violations.Count == 0,
            "表單驗證失敗請在迴圈外呼叫一次 ViewNotification.ValidationErrors（不論錯幾個欄位只跳一則）："
                + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }
}
