using AntDesign;
using Microsoft.Extensions.Logging;
using MyProject.Web.Components.Commons;

namespace MyProject.Web.Client.Commons;

/// <summary>
/// 伺服器連不連得上（0.10.63 起，使用者 2026/12/12 決定）：瀏覽器有網路、伺服器卻沒回應（停機、IIS 停止、網路中間斷了）時，
/// 畫面上方的連線狀態列（<c>ClientOfflineBar</c>）常駐說明，直到恢復。整個 WASM 執行期間只有一個（scoped）。
/// <list type="bullet">
/// <item>由 <c>ApiClient</c> 回報：送不出去或逾時、或閘道回 502／503／504 的非 JSON 錯誤頁 → <see cref="ReportUnreachable"/>；收到伺服器的回應 → <see cref="ReportReachable"/>。
/// 推播長連線在伺服器停掉時會立刻斷，所以不必等使用者按按鈕，幾秒內就知道。</item>
/// <item>連不上的期間，<c>ApiClient</c> 不再送出一般請求、立刻回失敗（不用等逾時）；
/// 每隔 <see cref="RetryDelays"/> 自動探測一次（<see cref="UseProbe"/> 由 <c>ApiClient</c> 提供），也可以 <see cref="RetryNow"/>。</item>
/// <item>開編輯窗之前呼叫 <see cref="BlockIfUnreachable"/>：連不上就不開窗、直接說明。</item>
/// </list>
/// ⚠️ 瀏覽器確定離線（<see cref="ClientConnectivity"/>）是另一種狀態，狀態列優先顯示離線的說明。
/// </summary>
public sealed class ServerReachability : IDisposable
{
    /// <summary>連不上時，開窗等操作直接擋下的說明。</summary>
    public const string BlockedMessage = "目前無法連線到伺服器，這個操作無法執行，請看畫面上方的說明。";

    /// <summary>自動探測的間隔（之後一直用最後一個）。</summary>
    internal static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30)];

    private readonly ILogger<ServerReachability>? logger;
    private readonly TimeProvider time;
    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private Func<Task>? probe;
    private CancellationTokenSource? retryLoop;
    private CancellationTokenSource? waiting;

    public ServerReachability(ILogger<ServerReachability>? logger = null, TimeProvider? time = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
        this.delay = delay ?? ((wait, cancellationToken) => Task.Delay(wait, this.time, cancellationToken));
    }

    /// <summary>伺服器目前連不上。</summary>
    public bool IsUnreachable { get; private set; }

    /// <summary>從什麼時候開始連不上。</summary>
    public DateTimeOffset? Since { get; private set; }

    /// <summary>最後一次連不上的原因（例外型別與訊息，或閘道的狀態碼），給管理員看。</summary>
    public string? LastError { get; private set; }

    /// <summary>下一次自動探測的時間；正在探測時為 null。</summary>
    public DateTimeOffset? NextRetryAt { get; private set; }

    /// <summary>狀態變了（連不上、恢復、下一次探測的時間）。</summary>
    public event Func<Task>? Changed;

    /// <summary>使用者在連不上的期間又按了需要伺服器的按鈕：狀態列閃一下提醒。</summary>
    public event Action? Flashed;

    /// <summary>由 <c>ApiClient</c> 提供探測方法（一個不需登入的輕量請求，結果照一般請求回報）。</summary>
    public void UseProbe(Func<Task> probeAsync) => probe = probeAsync;

    public DateTimeOffset Now => time.GetLocalNow();

    /// <summary>送不出去、逾時，或閘道回錯誤頁。</summary>
    public void ReportUnreachable(string error)
    {
        LastError = error;
        if (IsUnreachable)
        {
            return;
        }

        IsUnreachable = true;
        Since = Now;
        logger?.LogWarning("Server became unreachable. Error={Error}", error);
        var loop = new CancellationTokenSource();
        retryLoop = loop;
        _ = RetryLoopAsync(loop.Token);
    }

    /// <summary>收到伺服器的回應（不論成功失敗）。</summary>
    public void ReportReachable()
    {
        if (!IsUnreachable)
        {
            return;
        }

        logger?.LogInformation("Server is reachable again. UnreachableSeconds={UnreachableSeconds}", (int)(Now - Since!.Value).TotalSeconds);
        IsUnreachable = false;
        Since = null;
        NextRetryAt = null;
        retryLoop?.Cancel();
        retryLoop = null;
        _ = RaiseChangedAsync();
    }

    /// <summary>不等倒數，馬上探測一次（狀態列的「立即重試」）。</summary>
    public void RetryNow() => waiting?.Cancel();

    /// <summary>讓狀態列閃一下。</summary>
    public void Flash() => Flashed?.Invoke();

    /// <summary>連不上時跳說明、閃一下狀態列並回 true（呼叫端就不開窗）；連得上回 false。</summary>
    public bool BlockIfUnreachable(NotificationService notificationService)
    {
        if (!IsUnreachable)
        {
            return false;
        }

        ViewNotification.Error(notificationService, BlockedMessage);
        Flash();
        return true;
    }

    private async Task RetryLoopAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; !cancellationToken.IsCancellationRequested; attempt++)
        {
            var wait = RetryDelays[Math.Min(attempt, RetryDelays.Length - 1)];
            NextRetryAt = Now + wait;
            await RaiseChangedAsync();

            using var waitCancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            waiting = waitCancel;
            try
            {
                await delay(wait, waitCancel.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // 「立即重試」：不等了，往下探測。
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                waiting = null;
            }

            NextRetryAt = null;
            await RaiseChangedAsync();
            if (probe is not null)
            {
                // 背景輪詢：不推動頂端進度條（ClientActivity）。
                using (ClientActivity.Background())
                {
                    await probe();
                }
            }
        }
    }

    private async Task RaiseChangedAsync()
    {
        if (Changed is { } handlers)
        {
            foreach (var handler in handlers.GetInvocationList().Cast<Func<Task>>())
            {
                await handler();
            }
        }
    }

    public void Dispose()
    {
        retryLoop?.Cancel();
        retryLoop = null;
    }
}
