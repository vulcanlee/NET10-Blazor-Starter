namespace MyProject.Web.Client.Commons;

/// <summary>
/// 從編輯窗打開操作說明（0.10.72 起，可用性報告 S5）：<see cref="DialogHelpButton"/> 呼叫 <see cref="OpenAsync"/>，
/// 版面上唯一的 <see cref="ClientPageHelpDialog"/> 訂閱 <see cref="Requested"/>，載入目前這一頁的說明並直接顯示那個小節。
/// 填表填到一半就能看說明，不必先關窗（頂欄的說明鈕被編輯窗的遮罩擋住）。
/// </summary>
public sealed class PageHelpLauncher
{
    /// <summary>參數是說明第三段裡的 <c>### </c> 小節標題。</summary>
    public event Func<string, Task>? Requested;

    public Task OpenAsync(string subsection) => Requested?.Invoke(subsection) ?? Task.CompletedTask;
}
