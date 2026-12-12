using Microsoft.AspNetCore.Components;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 讓 Razor 認得瀏覽器原生的 <c>animationend</c> 事件（Blazor 預設沒有宣告；沒宣告時 <c>@onanimationend</c> 會被當成一般屬性原樣輸出）。
/// 用在提示卡 <see cref="ToastHost"/>：CSS 動畫跑完才移除卡片（0.10.62 起）。
/// ⚠️ 類別名稱必須是 <c>EventHandlers</c>：Razor 編譯器只從這個名稱的類別讀 <c>[EventHandler]</c>（實測改名後 <c>@onanimationend</c> 又被原樣輸出）。
/// </summary>
[EventHandler("onanimationend", typeof(EventArgs), enableStopPropagation: true, enablePreventDefault: true)]
public static class EventHandlers
{
}
