namespace MyProject.Tests.Client;

/// <summary>
/// 沒有權限開一頁時的畫面（0.10.66 起，可用性報告 P3）：判定沒有權限的檢視（程式設了「你沒有權限存取此頁面」），
/// 畫面一律用共用的 <c>AccessDeniedNotice</c>（說明需要的權限、請聯絡系統管理員、［回首頁］），不再各自畫一行紅字。
/// CRUD 產生器樣板照做。
/// </summary>
public sealed class AccessDeniedConventionTests
{
    /// <summary>不需要卡片的檢視與原因。</summary>
    private static readonly Dictionary<string, string> Exempt = new(StringComparer.Ordinal)
    {
        ["HomeWelcomeView.razor"] = "首頁不受權限限制（PermissionRules.OpenToEveryone），這個判定不會成立；卡片的［回首頁］也會指回自己。",
    };

    [Fact]
    public void DeniedViews_ShouldUseTheSharedNotice()
    {
        var checkedCount = 0;
        var missing = new List<string>();
        foreach (var code in Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor.cs", SearchOption.AllDirectories))
        {
            if (!File.ReadAllText(code).Contains("你沒有權限存取此頁面", StringComparison.Ordinal))
            {
                continue;
            }

            var markup = code[..^".cs".Length];
            if (Exempt.ContainsKey(Path.GetFileName(markup)))
            {
                continue;
            }

            checkedCount++;
            var razor = File.ReadAllText(markup);
            if (!razor.Contains("<AccessDeniedNotice", StringComparison.Ordinal)
                || razor.Contains("@RoleMessage", StringComparison.OrdinalIgnoreCase))
            {
                missing.Add(Path.GetFileName(markup));
            }
        }

        Assert.True(checkedCount >= 20, $"只找到 {checkedCount} 個會判定沒有權限的檢視，比對規則可能失效");
        Assert.True(missing.Count == 0,
            "這些檢視沒有權限時要顯示 <AccessDeniedNotice />（權限頁帶 Permission），不要自己畫 @RoleMessage：" + string.Join("、", missing));
    }

    [Fact]
    public void CrudTemplate_ShouldUseTheSharedNotice()
    {
        var template = File.ReadAllText(Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__", "__Name__ViewView.razor.tmpl"));

        Assert.Contains("<AccessDeniedNotice />", template, StringComparison.Ordinal);
        Assert.Contains("<AccessDeniedNotice Permission=\"@MagicObjectHelper.__PermConst__\" />", template, StringComparison.Ordinal);
        Assert.DoesNotContain("@RoleMessage", template, StringComparison.Ordinal);
    }
}
