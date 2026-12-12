using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MyProject.Dtos.Commons;
using MyProject.Dtos.Shell;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Commons;
using MyProject.Web.Client.Layout;

namespace MyProject.Tests.Components;

/// <summary>
/// PWA 的兩條提示列（0.10.11 起，WASM 遷移 M12；掛在根元件 ClientRoutes，登入頁等匿名頁也看得到）：
/// <list type="bullet">
/// <item>連線狀態列（0.10.63 起在畫面上方）：瀏覽器離線，或伺服器連不上（<see cref="ServerReachability"/>）時出現；恢復時消失，並讓推播立即重連、鈴鐺與公告立即重讀（不等退避計時）。</item>
/// <item>新版本提示列：js/pwa.js 通知有新版的 Service Worker 在等待時出現；使用者按下才套用（不強制重新載入，可能正在編輯）。</item>
/// </list>
/// 瀏覽器的 online／offline 事件與 Service Worker 由實機驗證涵蓋。
/// </summary>
public sealed class PwaStatusBarTests : ComponentTestBase
{
    private const string OfflineText = "目前離線：畫面可以瀏覽，但需要連線的功能暫時無法使用；恢復連線後會自動重新連線。";

    private readonly ClientConnectivity connectivity;
    private readonly ServerReachability reachability = new(delay: (_, cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken));
    private readonly TaskCompletionSource waitingToRetry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource reconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int connections;
    private int notificationRefreshes;
    private int announcementRefreshes;

    public PwaStatusBarTests()
    {
        connectivity = new ClientConnectivity(JSInterop.JSRuntime);
        var notificationSignal = new ClientNotificationSignal();
        var announcementSignal = new ClientAnnouncementSignal();
        notificationSignal.RefreshRequested += () =>
        {
            notificationRefreshes++;
            return Task.CompletedTask;
        };
        announcementSignal.RefreshRequested += () =>
        {
            announcementRefreshes++;
            return Task.CompletedTask;
        };

        // 推播：第一次連不上，之後一直連著；重試前真的等（等到被取消）。
        var push = new ClientPushConnection(
            notificationSignal, announcementSignal, NullLogger<ClientPushConnection>.Instance,
            async (_, cancellationToken) =>
            {
                if (Interlocked.Increment(ref connections) == 1)
                {
                    return ApiResult<object>.FailureResult("目前離線，請恢復連線後再試。", 0);
                }

                reconnected.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(_ => { }, TaskScheduler.Default);
                return ApiResult<object>.FailureResult("已取消。", 0);
            },
            () => Task.FromResult(true),
            async (_, cancellationToken) =>
            {
                waitingToRetry.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            },
            TimeProvider.System);

        Services.AddSingleton(connectivity);
        Services.AddSingleton(reachability);
        Services.AddSingleton(ApiAddress.Resolve(null, "https://localhost/"));
        Services.AddSingleton(notificationSignal);
        Services.AddSingleton(announcementSignal);
        Services.AddSingleton(push);
    }

    [Fact]
    public void OfflineBar_WhenTheBrowserIsOnline_ShouldNotShow()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(true);

        var bar = Render<ClientOfflineBar>();

        JSInterop.VerifyInvoke("appPwa.watchConnectivity");
        Assert.Empty(bar.FindAll(".app-offline-bar"));
        Assert.True(connectivity.IsOnline);
    }

    [Fact]
    public async Task OfflineBar_ShouldShowWhileOffline_AndOnReconnectHideAndRefreshTheShellRightAway()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(false);
        var push = Services.GetRequiredService<ClientPushConnection>();
        push.Start();
        await waitingToRetry.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var bar = Render<ClientOfflineBar>();

        bar.WaitForAssertion(() => Assert.Equal(OfflineText, bar.Find(".app-offline-bar").TextContent.Trim()));
        Assert.Equal("status", bar.Find(".app-offline-bar").GetAttribute("role"));
        Assert.False(connectivity.IsOnline);

        await bar.InvokeAsync(() => connectivity.OnConnectivityChanged(true));

        bar.WaitForAssertion(() => Assert.Empty(bar.FindAll(".app-offline-bar")));
        Assert.Equal(1, notificationRefreshes);
        Assert.Equal(1, announcementRefreshes);
        // 推播不等退避計時（第一次失敗後要等 2 秒），立即重連。
        await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(2, connections);
        await push.StopAsync();
    }

    [Fact]
    public async Task OfflineBar_ShouldFollowLaterChanges()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(true);
        var bar = Render<ClientOfflineBar>();

        await bar.InvokeAsync(() => connectivity.OnConnectivityChanged(false));

        bar.WaitForAssertion(() => Assert.Equal(OfflineText, bar.Find(".app-offline-bar").TextContent.Trim()));
        Assert.Equal(0, notificationRefreshes);
    }

    [Fact]
    public async Task UpdateBar_ShouldAppearWhenANewVersionIsWaiting_AndApplyItOnlyWhenClicked()
    {
        JSInterop.SetupVoid("appPwa.watchUpdates", _ => true);
        var apply = JSInterop.SetupVoid("appPwa.applyUpdate");

        var bar = Render<ClientUpdateBar>();
        JSInterop.VerifyInvoke("appPwa.watchUpdates");
        Assert.Empty(bar.FindAll(".app-update-bar"));

        await bar.InvokeAsync(() => bar.Instance.OnUpdateAvailable());

        // 0.10.20 起：說明文字與按鈕分開，講清楚要先存檔、按哪個按鈕。
        Assert.Equal("系統已更新到新版本。請先儲存編輯中的資料，再按「立即更新」。", bar.Find(".app-update-text").TextContent.Trim());
        Assert.Equal("稍後", bar.Find("button.app-update-later").TextContent.Trim());
        var button = bar.Find("button.app-update-apply");
        Assert.Equal("立即更新", button.TextContent.Trim());
        apply.VerifyNotInvoke("appPwa.applyUpdate");

        button.Click();

        apply.VerifyInvoke("appPwa.applyUpdate");
    }

    [Fact]
    public async Task UpdateBar_Later_ShouldHideItWithoutApplying()
    {
        JSInterop.SetupVoid("appPwa.watchUpdates", _ => true);
        var apply = JSInterop.SetupVoid("appPwa.applyUpdate");
        var bar = Render<ClientUpdateBar>();
        await bar.InvokeAsync(() => bar.Instance.OnUpdateAvailable());

        bar.Find("button.app-update-later").Click();

        Assert.Empty(bar.FindAll(".app-update-bar"));
        apply.VerifyNotInvoke("appPwa.applyUpdate");
    }

    /// <summary>
    /// 伺服器連不上（0.10.63 起，畫面上方）：說明現在不能查詢或異動資料、該怎麼排除，倒數自動重試；
    /// 恢復時消失，並讓推播立即重連、鈴鐺與公告立即重讀。
    /// </summary>
    [Fact]
    public async Task ServerBar_ShouldExplainWhileUnreachable_AndOnRecoveryHideAndRefreshTheShell()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(true);
        var bar = Render<ClientOfflineBar>();
        Assert.Empty(bar.FindAll(".app-server-bar"));

        await bar.InvokeAsync(() => reachability.ReportUnreachable("HttpRequestException: offline"));

        bar.WaitForAssertion(() => Assert.Equal("無法連線到伺服器：目前無法查詢或異動資料。", bar.Find(".app-server-bar-title").TextContent.Trim()));
        Assert.Equal("alert", bar.Find(".app-server-bar").GetAttribute("role"));
        Assert.Equal("請確認網路或 VPN 是否正常；若其他網站都正常，可能是系統伺服器暫停服務，請聯絡系統管理員。", bar.Find(".app-server-bar-help").TextContent.Trim());
        Assert.Equal("5 秒後自動重試", bar.Find(".app-server-bar-retry").TextContent.Trim());
        Assert.Empty(bar.FindAll(".app-offline-bar"));

        await bar.InvokeAsync(reachability.ReportReachable);

        bar.WaitForAssertion(() => Assert.Empty(bar.FindAll(".app-server-bar")));
        Assert.Equal(1, notificationRefreshes);
        Assert.Equal(1, announcementRefreshes);
    }

    /// <summary>瀏覽器確定離線時，只顯示離線的說明（伺服器當然也連不上）。</summary>
    [Fact]
    public async Task ServerBar_WhenTheBrowserIsOffline_ShouldShowTheOfflineTextInstead()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(false);
        var bar = Render<ClientOfflineBar>();

        await bar.InvokeAsync(() => reachability.ReportUnreachable("HttpRequestException: offline"));

        bar.WaitForAssertion(() => Assert.Equal(OfflineText, bar.Find(".app-offline-bar").TextContent.Trim()));
        Assert.Empty(bar.FindAll(".app-server-bar"));
    }

    /// <summary>「立即重試」不等倒數；「複製詳細資訊」給管理員看（伺服器網址、頁面、斷線時間、最後錯誤），不含版本號與查詢字串。</summary>
    [Fact]
    public async Task ServerBar_RetryNowShouldProbeRightAway_AndCopyShouldGiveTheDetails()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(true);
        var copy = JSInterop.Setup<bool>("appClipboard.copyText", _ => true);
        copy.SetResult(true);
        var probes = 0;
        reachability.UseProbe(() =>
        {
            Interlocked.Increment(ref probes);
            return Task.CompletedTask;
        });
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo("/categories?search=abc");
        var bar = Render<ClientOfflineBar>();
        await bar.InvokeAsync(() => reachability.ReportUnreachable("HttpRequestException: Failed to fetch"));
        bar.WaitForAssertion(() => Assert.NotEmpty(bar.FindAll(".app-server-bar")));

        bar.Find("button.app-server-bar-retry-now").Click();
        bar.WaitForAssertion(() => Assert.True(Volatile.Read(ref probes) >= 1));

        bar.Find("button.app-server-bar-copy").Click();
        var text = copy.Invocations.Single().Arguments[0] as string;
        Assert.Contains("伺服器網址：https://localhost/", text);
        Assert.Contains("目前頁面：/categories", text);
        Assert.Contains("最後錯誤：HttpRequestException: Failed to fetch", text);
        Assert.Contains("斷線開始：", text);
        Assert.DoesNotContain("search=abc", text);
        Assert.DoesNotContain("版本", text);
    }

    /// <summary>網路恢復時還標記著伺服器連不上（一般請求都不送出）：立即探測，不等倒數；探測成功才重連與重讀。</summary>
    [Fact]
    public async Task ServerBar_WhenTheBrowserComesBackOnline_ShouldProbeTheServerRightAway()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(false);
        var probes = 0;
        reachability.UseProbe(() =>
        {
            Interlocked.Increment(ref probes);
            reachability.ReportReachable();
            return Task.CompletedTask;
        });
        var bar = Render<ClientOfflineBar>();
        await bar.InvokeAsync(() => reachability.ReportUnreachable("HttpRequestException: offline"));

        await bar.InvokeAsync(() => connectivity.OnConnectivityChanged(true));

        bar.WaitForAssertion(() => Assert.False(reachability.IsUnreachable));
        Assert.Equal(1, Volatile.Read(ref probes));
        bar.WaitForAssertion(() => Assert.Empty(bar.FindAll(".app-server-bar")));
        Assert.Equal(1, notificationRefreshes);
        Assert.Equal(1, announcementRefreshes);
    }

    /// <summary>連不上的期間又按了需要伺服器的按鈕：狀態列重建一次，閃一下的動畫重跑。</summary>
    [Fact]
    public async Task ServerBar_ShouldFlashAgain_WhenTheUserTriesSomething()
    {
        JSInterop.Setup<bool>("appPwa.watchConnectivity", _ => true).SetResult(true);
        var bar = Render<ClientOfflineBar>();
        await bar.InvokeAsync(() => reachability.ReportUnreachable("HttpRequestException: offline"));
        bar.WaitForAssertion(() => Assert.NotEmpty(bar.FindAll(".app-server-bar")));
        var before = bar.Find(".app-server-bar");

        reachability.Flash();

        bar.WaitForAssertion(() => Assert.NotSame(before, bar.Find(".app-server-bar")));
    }

    /// <summary>前端診斷記錄的提示列（0.10.37 起）：管理員開啟時出現、顯示到期時間；關閉時消失。</summary>
    [Fact]
    public void DiagnosticsBar_ShouldShowWhileDiagnosticsIsOn()
    {
        var state = new ClientDiagnosticsState();
        Services.AddSingleton(state);
        var bar = Render<ClientDiagnosticsBar>();
        Assert.Empty(bar.FindAll(".app-diagnostics-bar"));

        state.Update("Debug;15:30;3600");
        bar.WaitForAssertion(() => Assert.Equal(
            "系統管理員已開啟診斷記錄（至 15:30）：這段時間的操作會詳細記錄，方便排查問題。",
            bar.Find(".app-diagnostics-bar").TextContent.Trim()));

        state.Update(null);
        bar.WaitForAssertion(() => Assert.Empty(bar.FindAll(".app-diagnostics-bar")));
    }
}
