namespace MyProject.Web.Components.Commons;

/// <summary>
/// 列與工具列按鈕的「處理中」（0.10.65 起，可用性報告 P1，使用者 2026/12/13 決定全站一起套用）：
/// <see cref="CrudActionButton"/>、<see cref="ToolbarIconButton"/> 共用，頁面不必再各自加 isBusy。
/// <list type="bullet">
/// <item>按下後到處理完之前，同一顆按鈕再按直接忽略（不會送出兩次，也不會疊兩個確認窗）。</item>
/// <item>處理超過 <see cref="DelayMilliseconds"/> 才顯示轉圈並停用（<see cref="ShowBusy"/>）：很快的動作不會閃一下。</item>
/// </list>
/// 「處理完」是 OnClick 的處理器結束：包含它等待的確認窗與 API 呼叫，所以處理器要一路 await 到動作真正完成。
/// </summary>
public sealed class ButtonBusyState
{
    /// <summary>超過這個時間才顯示轉圈。</summary>
    public const int DelayMilliseconds = 300;

    private int version;

    /// <summary>處理中（點擊會被忽略）。</summary>
    public bool IsRunning { get; private set; }

    /// <summary>處理超過 <see cref="DelayMilliseconds"/>：按鈕要顯示轉圈並停用。</summary>
    public bool ShowBusy { get; private set; }

    /// <summary>
    /// 執行一次點擊；處理中再呼叫直接返回。<paramref name="rerender"/> 在要顯示轉圈時呼叫（傳 <c>() => InvokeAsync(StateHasChanged)</c>）；
    /// 處理完後由事件本身觸發重畫，不必另外呼叫。處理器的例外照樣往外丟。
    /// </summary>
    public async Task RunAsync(Func<Task> action, Func<Task> rerender)
    {
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;
        var current = ++version;
        _ = ShowBusyLaterAsync(current, rerender);
        try
        {
            await action();
        }
        finally
        {
            IsRunning = false;
            ShowBusy = false;
        }
    }

    private async Task ShowBusyLaterAsync(int current, Func<Task> rerender)
    {
        await Task.Delay(DelayMilliseconds);
        if (IsRunning && current == version)
        {
            ShowBusy = true;
            await rerender();
        }
    }
}
