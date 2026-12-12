namespace MyProject.Web.Client.Commons;

/// <summary>
/// 前景請求計數（0.10.60 起，使用者 2026/12/11 決定）：頂端細進度條（<see cref="ClientTopProgress"/>）依它顯示。
///
/// 唯一的掛點是 <c>ApiClient.TrackAsync</c>（所有 API 呼叫都經過）。<b>背景請求不算</b>：
/// 定期更新、忙碌時自動更新、推播連線、欄位檢查等不是使用者剛按下去的，要用 <see cref="Background"/> 包住，
/// 否則進度條會一直閃（<c>LoadingExperienceConventionTests</c> 守門）。串流（AI 回應、推播）一律不算，它們有自己的畫面。
/// </summary>
public sealed class ClientActivity
{
    private static readonly AsyncLocal<bool> InBackground = new();
    private int running;

    /// <summary>從「沒有請求」變成「有請求」或反過來時觸發（可能不在 UI 執行緒上，訂閱端要用 InvokeAsync）。</summary>
    public event Action? Changed;

    /// <summary>目前有沒有前景請求在跑。</summary>
    public bool IsBusy => Volatile.Read(ref running) > 0;

    /// <summary>目前在背景範圍裡（<see cref="Background"/>）：不是使用者剛按下去的（0.10.63 起，連不上時不閃連線狀態列）。</summary>
    public static bool IsInBackground => InBackground.Value;

    /// <summary>
    /// 在這個範圍裡（含它呼叫的非同步流程）送出的請求都算背景請求。範圍結束要 Dispose（<c>using</c>）；
    /// 在同步方法裡啟動的長期迴圈（例如 <c>loop = RunAsync()</c>），迴圈會帶著啟動當下的背景標記一直跑。
    /// </summary>
    public static IDisposable Background()
    {
        var previous = InBackground.Value;
        InBackground.Value = true;
        return new Scope(() => InBackground.Value = previous);
    }

    /// <summary>開始一個請求；背景範圍內回 <c>null</c>（不計數）。回傳值 Dispose 時結束。</summary>
    public IDisposable? Begin()
    {
        if (InBackground.Value)
        {
            return null;
        }

        if (Interlocked.Increment(ref running) == 1)
        {
            Changed?.Invoke();
        }

        return new Scope(End);
    }

    private void End()
    {
        if (Interlocked.Decrement(ref running) == 0)
        {
            Changed?.Invoke();
        }
    }

    private sealed class Scope(Action onDispose) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                onDispose();
            }
        }
    }
}
