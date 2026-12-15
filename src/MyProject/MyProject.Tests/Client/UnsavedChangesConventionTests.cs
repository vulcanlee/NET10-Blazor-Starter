using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 輸入不會無聲消失（0.10.68 起，可用性報告 P2，使用者 2026/12/14 決定）：
/// <list type="bullet">
/// <item>有「取消時問要不要放棄變更」的編輯視窗（<c>FormModalFlow.ConfirmCloseAsync</c>），換頁時也要問：每個視窗一個 <c>&lt;UnsavedChangesGuard</c>。</item>
/// <item>存檔遇到版本衝突（別人剛改過）時窗不關、可以載入最新資料並保留自己的修改：經 <c>StaleEditFlow</c>。</item>
/// <item>系統強制換頁（登入過期、被強制登出、必須先改密碼）前先 <c>AllowLeave()</c>，不能讓使用者選「繼續編輯」而留在已失效的頁面。</item>
/// </list>
/// CRUD 產生器樣板照做。
/// </summary>
public sealed class UnsavedChangesConventionTests
{
    [Fact]
    public void EveryEditFormThatAsksBeforeClosing_ShouldAlsoGuardNavigation_AndHandleStaleVersions()
    {
        var views = Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor.cs", SearchOption.AllDirectories)
            .Select(path => (Path: path, Code: File.ReadAllText(path)))
            .Where(x => x.Code.Contains("FormModalFlow.ConfirmCloseAsync(", StringComparison.Ordinal))
            .ToList();
        Assert.True(views.Count >= 8, $"只找到 {views.Count} 個有編輯視窗的檢視");

        var problems = new List<string>();
        foreach (var (path, code) in views)
        {
            var name = Path.GetFileName(path).Replace(".razor.cs", string.Empty, StringComparison.Ordinal);
            var markup = File.ReadAllText(path[..^".cs".Length]);
            var forms = Regex.Matches(code, @"FormModalFlow\.ConfirmCloseAsync\(").Count;
            var guards = Regex.Matches(markup, @"<UnsavedChangesGuard\s").Count;
            if (guards < forms)
            {
                problems.Add($"{name}：{forms} 個編輯視窗只有 {guards} 個 UnsavedChangesGuard");
            }

            if (!code.Contains("StaleEditFlow.", StringComparison.Ordinal))
            {
                problems.Add($"{name}：存檔遇到版本衝突沒有經 StaleEditFlow（窗不關、載入最新資料並保留修改）");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Guards_ShouldCheckTheModalIsOpenFirst()
    {
        // FormDirtyTracker.IsDirty 在沒有快照（關窗後）時回 true：不先看視窗是否開著，關窗後每次換頁都會被問。
        var guards = Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"<UnsavedChangesGuard\s+IsDirty=""@\(\(\) => (?<expr>[^""]+)\)""")
                .Select(m => (Page: Path.GetFileName(path), Expr: m.Groups["expr"].Value)))
            .ToList();
        Assert.NotEmpty(guards);

        var wrong = guards.Where(x => !Regex.IsMatch(x.Expr, @"^\w*[mM]odalVisible && ")).Select(x => $"{x.Page}：{x.Expr}").ToList();
        Assert.True(wrong.Count == 0, "IsDirty 要先判斷視窗開著（modalVisible && …）：" + string.Join("、", wrong));
    }

    [Fact]
    public void CrudGeneratorTemplate_ShouldGuardNavigation_AndHandleStaleVersions()
    {
        var folder = Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__");
        var code = File.ReadAllText(Path.Combine(folder, "__Name__ViewView.razor.cs.tmpl"));
        var markup = File.ReadAllText(Path.Combine(folder, "__Name__ViewView.razor.tmpl"));

        Assert.Contains("<UnsavedChangesGuard IsDirty=\"@(() => modalVisible && ", markup, StringComparison.Ordinal);
        Assert.Contains("StaleEditFlow.IsStale(result)", code, StringComparison.Ordinal);
        Assert.Contains("dirtyTracker.Rebase", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ForcedNavigations_ShouldAllowLeavingFirst()
    {
        var session = File.ReadAllText(Path.Combine(SourceTree.Client, "Auth", "ClientSession.cs"));
        Assert.Matches(@"private void ForceNavigateTo\(string url\)\s*\{\s*AllowLeave\(\);\s*navigation\.NavigateTo\(url, forceLoad: true\);", session);
        Assert.Contains("ForceNavigateTo(LoginPath);", session, StringComparison.Ordinal);
        Assert.Contains("ForceNavigateTo(ChangePasswordPath);", session, StringComparison.Ordinal);
        Assert.Contains("ForceNavigateTo(TwoFactorSetupPath);", session, StringComparison.Ordinal);

        var apiClient = File.ReadAllText(Path.Combine(SourceTree.Client, "Api", "ApiClient.cs"));
        Assert.Matches(@"session\.AllowLeave\(\);[^\n]*\n\s*navigation\.NavigateTo\(target, forceLoad: true\);", apiClient);
    }

    [Fact]
    public void BrowserUnloadPrompt_ShouldBeLoaded()
    {
        var index = File.ReadAllText(Path.Combine(SourceTree.Client, "wwwroot", "index.html"));
        Assert.Contains("<script src=\"js/unsaved-changes.js\"></script>", index, StringComparison.Ordinal);

        var script = File.ReadAllText(Path.Combine(SourceTree.Client, "wwwroot", "js", "unsaved-changes.js"));
        Assert.Contains("beforeunload", script, StringComparison.Ordinal);
        Assert.Contains("HasUnsavedChanges", script, StringComparison.Ordinal);

        // 打完字還沒離開欄位就換頁：AntDesign 的輸入框在 change 時才寫回模型，判斷前要先補送 change，否則看起來沒有變更。
        Assert.Matches(@"commitInput\(\);\s*dirty = owner\.invokeMethod\('HasUnsavedChanges'\)", script);
        var service = File.ReadAllText(Path.Combine(SourceTree.Client, "Commons", "UnsavedChanges.cs"));
        Assert.Matches(@"await CommitPendingInputAsync\(\);\s*var dirty = registrations", service);
    }
}
