namespace MyProject.Web.Client.Commons;

/// <summary>
/// 對話窗存檔的回饋（0.10.62 起，使用者 2026/12/12 決定）：
/// <list type="number">
/// <item>送出時「儲存」轉圈（<see cref="IsSaving"/>，Modal 的 <c>ConfirmLoading</c>），不能再按第二次；</item>
/// <item>成功後直接關窗，結果由右下角的綠色提示卡（<see cref="ViewNotification.Success"/>，<c>ToastHost</c>）告知；</item>
/// <item>清單在背景重讀，清單上剛存的那一列淡綠色、約 3 秒褪掉（<see cref="RowClass"/>，樣式在 theme.css 的 <c>.row-just-saved</c>）。</item>
/// </list>
/// 曾試過成功後在窗內顯示「新增成功」停 1～2 秒再關窗；提示卡改成自己畫（畫出來才開始倒數）後，
/// 使用者實測直接關窗也看得到，所以拿掉窗內停留。
///
/// 頁面的寫法：送出包在 <see cref="WhileSavingAsync"/> 裡；成功時 <c>_ = ReloadAsync();</c>、
/// <c>_ = HighlightAsync(id, …)</c> 再 <c>return true</c> 關窗。
/// </summary>
public sealed class FormSaveFeedback
{
    /// <summary>清單列標示多久後拿掉；比 CSS 動畫（3 秒）多一點，動畫跑完才拿掉 class。</summary>
    public const int HighlightMilliseconds = 3500;

    /// <summary>清單列標示用的 CSS class（theme.css）。</summary>
    public const string HighlightRowClass = "row-just-saved";

    private int highlightVersion;

    /// <summary>正在送出存檔。</summary>
    public bool IsSaving { get; private set; }

    /// <summary>清單上要標示的那一筆。</summary>
    public int? HighlightId { get; private set; }

    /// <summary>
    /// 送出存檔：期間「儲存」轉圈、不能再按。事件處理的中途狀態要自己重畫才看得到，所以先呼叫 <paramref name="rerender"/>（傳 <c>StateHasChanged</c>）。
    /// </summary>
    public async Task<T> WhileSavingAsync<T>(Action rerender, Func<Task<T>> save)
    {
        IsSaving = true;
        rerender();
        try
        {
            return await save();
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>
    /// 標示清單上剛存的那一列（關窗前呼叫，不要 await），<see cref="HighlightMilliseconds"/> 後拿掉。
    /// 期間又存了另一筆時，以後來的為準。
    /// </summary>
    public async Task HighlightAsync(int id, Func<Task> rerender)
    {
        var version = ++highlightVersion;
        HighlightId = id;
        await Task.Delay(HighlightMilliseconds);
        if (version == highlightVersion)
        {
            HighlightId = null;
            await rerender();
        }
    }

    /// <summary>給 Table 的 <c>RowClassName</c>。</summary>
    public string RowClass(int id) => HighlightId == id ? HighlightRowClass : string.Empty;
}
