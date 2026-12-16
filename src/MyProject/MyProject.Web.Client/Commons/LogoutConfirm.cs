using AntDesign;
using Microsoft.AspNetCore.Components;
using MyProject.Share.Helpers;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 「使用者主動按下登出」的二次確認。
///
/// 使用者主動登出的入口（右上角使用者選單；兩步驟驗證設定頁的「先登出」）文案與確認後的導向
/// 收斂在這裡，呼叫端只負責觸發 —— 否則各入口的行為必定漂移。0.10.75 起側邊選單沒有登出項。
///
/// ⚠️ **只給使用者主動點擊的入口用。**
/// <c>ClientSession</c> 有程式化的強制登出（Token 失效、找不到使用者、
/// 沒有主要角色…），那些是系統行為不是使用者意圖 —— 對一個 session 已經失效的人跳出
/// 「確定要登出嗎？」只會讓他卡在一個毫無意義的問題上。那些路徑一律不得走這裡。
/// </summary>
public static class LogoutConfirm
{
    /// <summary>
    /// 詢問使用者是否真的要登出；選「登出」才導向登出頁。
    /// 登出不會毀掉任何資料，因此走非破壞性的 <see cref="ConfirmDialog.AskAsync"/>（粉梅調）——
    /// 把每個提醒都染紅，紅色就不再代表任何事。
    /// </summary>
    /// <returns>true 表示使用者確認登出（已導向登出頁）；false 表示取消。</returns>
    public static async Task<bool> RequestAsync(ModalService modalService, NavigationManager navigationManager)
    {
        var confirmed = await ConfirmDialog.AskAsync(
            modalService,
            "確認登出",
            "確定要登出嗎？",
            "登出");

        if (confirmed == false)
        {
            return false;
        }

        // 登出頁是 SSR（要拿 HttpContext 才能 SignOutAsync），必須整頁載入。
        navigationManager.NavigateTo(MagicObjectHelper.SignoutUrl, forceLoad: true);

        return true;
    }

    /// <summary>
    /// WASM 頁面的登出入口（0.10.1 起）：問過之後交給 <paramref name="signOut"/>（先撤銷 Token、清掉瀏覽器存的 Token，再導去登出頁）。
    /// 文案與 Server 頁面相同。
    /// </summary>
    public static async Task<bool> RequestAsync(ModalService modalService, Func<Task> signOut)
    {
        var confirmed = await ConfirmDialog.AskAsync(
            modalService,
            "確認登出",
            "確定要登出嗎？",
            "登出");
        if (confirmed == false)
        {
            return false;
        }

        await signOut();
        return true;
    }

}
