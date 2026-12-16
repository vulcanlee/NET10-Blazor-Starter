using System.Text.RegularExpressions;
using MyProject.Share.Helpers;

namespace MyProject.Tests;

/// <summary>
/// 驗證所有 UI 上的登出入口都會先問過使用者。
///
/// 登出曾有三個入口（使用者選單、側邊欄展開、側邊欄收合），0.9.29 之前全都是直接連到
/// <c>/auths/logout</c> —— 按下去就登出，沒有任何確認。只改其中一個的話，
/// 從另外兩個登出仍然會無聲登出，而那種缺失只有實際點到才會發現。
/// 0.10.75 起（可用性報告 S4）側邊選單拿掉登出項，只留右上角使用者選單；側邊選單的節點直接連到網址、不會先確認，
/// 所以選單檔不可再放登出網址。
///
/// 因此規則是：**razor 裡不得出現寫死的登出網址連結**，
/// 一律走 <c>MyProject.Web.Client/Commons/LogoutConfirm.cs</c>。
///
/// ⚠️ 這條規則只管 UI 入口。<c>ClientSession</c> 的程式化強制登出
/// （Token 失效、找不到使用者、沒有主要角色…）**刻意不確認** —— 那是系統行為不是使用者意圖，
/// 對 session 已經失效的人跳出「確定要登出嗎？」只會讓他卡住。
/// </summary>
public sealed class LogoutConfirmationConventionTests
{
    /// <summary>登出網址的唯一真相來源是 <c>MagicObjectHelper.SignoutUrl</c>。</summary>
    private static readonly Regex HardCodedLogoutLink = new(
        @"(href|RouterLink)\s*=\s*""[^""]*auths/logout",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    [Fact]
    public void RazorComponents_ShouldNotLinkDirectlyToLogout()
    {
        var razorFiles = SourceTree.UiFiles("*.razor");

        // 掃描路徑若失效，測試會空跑綠燈，等於沒有守門。
        Assert.NotEmpty(razorFiles);

        var violations = new List<string>();

        foreach (var file in razorFiles)
        {
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                if (HardCodedLogoutLink.IsMatch(lines[index]))
                {
                    violations.Add($"{Path.GetFileName(file)}:{index + 1} {lines[index].Trim()}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "UI 上的登出入口不得直接連到登出網址 —— 那樣按下去就登出，沒有二次確認。"
                + "請改用 LogoutConfirm.RequestAsync（MyProject.Web.Client/Commons/LogoutConfirm.cs），"
                + "並以 LogoutConfirm.IsLogoutUrl 判斷選單項是不是登出。"
                + Environment.NewLine
                + string.Join(Environment.NewLine, violations));
    }

    /// <summary>
    /// 使用者選單的登出必須走共用的確認樣板，不可各自寫一份。
    /// </summary>
    [Fact]
    public void UserMenuLogout_ShouldUseTheSharedTemplate()
    {
        var users = SourceTree.UiFiles("*.cs")
            .Where(file => File.ReadAllText(file).Contains("LogoutConfirm.RequestAsync", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        Assert.True(
            users.Contains("ClientMainLayout.razor.cs"),
            "右上角使用者選單的登出必須走 LogoutConfirm.RequestAsync。目前呼叫的檔案："
                + (users.Count == 0 ? "（無）" : string.Join("、", users)));
    }

    /// <summary>側邊選單不放登出（0.10.75 起）：選單節點直接連到網址，放回去就變成按了不問就登出。</summary>
    [Fact]
    public void SidebarMenu_ShouldNotContainLogout()
    {
        var menu = File.ReadAllText(Path.Combine(SourceTree.Web, "Datas", "Menu.json"));

        Assert.DoesNotContain(MagicObjectHelper.SignoutUrl, menu, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"url\"", menu, StringComparison.Ordinal);
    }
}
