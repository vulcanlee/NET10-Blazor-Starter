using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MyProject.Dtos.Auths;
using MyProject.Dtos.Commons;
using MyProject.Web.Components.Auths;
using MyProject.Web.Components.Commons;

namespace MyProject.Web.Client.Auth;

/// <summary>
/// WASM 前端的登入工作階段（0.10.1 起，WASM 遷移 M2；0.10.8 起純 Token 登入，M9）。
///
/// 流程：
/// <list type="number">
/// <item>啟動時讀瀏覽器存的 Token（勾「記住我」在 localStorage，否則 sessionStorage）；沒有就向已開的分頁要
/// （BroadcastChannel，對方在刷新鎖內以 <c>session/fork</c> 開一串新的交過來），<see cref="OtherTabsTimeout"/> 內沒人回應就帶 returnUrl 回登入頁。</item>
/// <item>以 <c>/api/v1/Auth/me</c> 取得身分；必須先改密碼或設定兩步驟驗證時，整頁導到那兩個頁面（已經在那一頁就不再導，否則無限重新載入）。
/// 帳號沒有主要角色（伺服器回 403 <see cref="ApiErrorCodes.NoPrimaryRole"/>）時登出，與 Server 版相同。</item>
/// <item>存取 Token 快到期或 API 回 401 時刷新：多個分頁以 Web Locks 排隊，拿到鎖先重讀 storage（別的分頁可能已經換好）；刷新失敗才回登入頁。</item>
/// <item>監聽其他分頁：localStorage 的 Token 被清掉（別的分頁登出）就回登入頁、換成別人就整頁重新載入；收到「已登出」廣播就重新確認自己的登入。</item>
/// <item>登出一律整頁載入回登入頁（清掉記憶體裡這位使用者的一切）；登入成功後先在登入頁確認身分、讀好外框資料，再在程式內換頁（<see cref="EnterAfterSignInAsync"/>，0.10.35 起）。</item>
/// </list>
/// 伺服器回 429（請求過於頻繁，0.10.5 起）是暫時的：不清 Token、不回登入頁，改由外框顯示 <see cref="ThrottledMessage"/> 請使用者稍後重新整理。
/// 連不上伺服器（網路斷了、逾時，或伺服器回 502／503／504，0.10.11 起）也是暫時的：設 <see cref="IsUnreachable"/>，同樣不清 Token、不回登入頁。
/// </summary>
public class ClientSession : IDisposable
{
    /// <summary>被限流時給使用者看的訊息（與伺服器 429 回應的訊息相同）。</summary>
    public const string ThrottledMessage = "請求過於頻繁，請稍後再試。";

    /// <summary>必須先變更密碼時的頁面。</summary>
    public const string ChangePasswordPath = "/ChangePassword";

    /// <summary>必須先設定兩步驟驗證時的頁面。</summary>
    public const string TwoFactorSetupPath = "/TwoFactorSetup";

    /// <summary>登入頁。</summary>
    public const string LoginPath = "/Auths/Login";

    /// <summary>
    /// 登出時寫進這個分頁 sessionStorage 的一次性記號（0.10.35 起）：接著整頁載入時，<c>wwwroot/js/loading-hint.js</c> 讀到就刪掉，
    /// 載入卡片改說「已登出，正在回到登入頁…」。鍵名與腳本一致（<c>LoadingAndStatusPageTests</c> 守門）。
    /// </summary>
    public const string SignedOutMarkerKey = "app.signedOut";

    /// <summary>新分頁向已開的分頁要 Token 時最多等多久（沒人回應就回登入頁）。</summary>
    public static readonly TimeSpan OtherTabsTimeout = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan RefreshAhead = TimeSpan.FromSeconds(30);

    private readonly HttpClient http;
    private readonly TokenStore store;
    private readonly NavigationManager navigation;
    private readonly ILogger<ClientSession> logger;
    private readonly UnsavedChanges? unsavedChanges;
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private DotNetObjectReference<ClientSession>? selfReference;
    private IAsyncDisposable? listener;
    private StoredTokens? tokens;
    private bool hasNoPrimaryRole;
    private bool isLeaving;
    private bool reloadAfterSignIn;

    public ClientSession(HttpClient http, TokenStore store, NavigationManager navigation, ILogger<ClientSession> logger, UnsavedChanges? unsavedChanges = null)
    {
        this.http = http;
        this.store = store;
        this.navigation = navigation;
        this.logger = logger;
        this.unsavedChanges = unsavedChanges;
    }

    /// <summary>
    /// 最近一次刷新 Token、讀取身分時被伺服器限流（429）。這時 <see cref="InitializeAsync"/> 回 false 但不導頁，
    /// <see cref="RefreshAsync"/> 回 false 時呼叫端也不要叫使用者重新登入。
    /// </summary>
    public bool IsThrottled { get; private set; }

    /// <summary>
    /// 最近一次讀取身分或刷新 Token 時連不上伺服器（0.10.11 起，WASM 遷移 M12：離線時 Service Worker 照樣開得起外框）。
    /// 這時 <see cref="InitializeAsync"/> 回 false，但不清 Token、不導去登入頁 —— 連不上不代表登入失效，恢復連線後重新整理就回到原本的頁面。
    /// 伺服器回 502／503／504（<see cref="IsGatewayError"/>）也算：IIS 停機或部署中（應用程式集區停止、app_offline.htm）回 503，反向代理後面的主機停了回 502／504。
    /// </summary>
    public bool IsUnreachable { get; private set; }

    /// <summary>外框在 <see cref="IsUnreachable"/> 時顯示的訊息。</summary>
    public const string UnreachableMessage = "目前無法連線到伺服器，恢復連線後會自動重新載入。";

    /// <summary>
    /// 連不上伺服器時，每隔 <paramref name="interval"/> 試一次匿名的 <c>api/v1/shell/culture</c>；伺服器有回應、而且不是 5xx 就結束
    /// （5xx 是停機或部署中，這時重新載入只會再看到同一個訊息），
    /// 呼叫端再整頁重新載入（0.10.11 實機發現：只靠瀏覽器「離線→上線」的事件不夠 —— 瀏覽器一直有網路、只是伺服器暫時連不上，
    /// 或恢復連線發生在畫面還在啟動時，都收不到那個事件）。取消時丟 <see cref="OperationCanceledException"/>。
    /// </summary>
    public async Task WaitUntilReachableAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try
            {
                using var response = await http.GetAsync("api/v1/shell/culture", cancellationToken);
                if ((int)response.StatusCode < 500)
                {
                    return;
                }

                logger.LogDebug("The server is still unavailable (HTTP {Status}); trying again later.", (int)response.StatusCode);
            }
            catch (HttpRequestException ex)
            {
                // 還連不上，下一輪再試。
                logger.LogDebug(ex, "The server still cannot be reached; trying again later.");
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                // 單次請求逾時，下一輪再試。
                logger.LogDebug(ex, "Checking whether the server is back timed out; trying again later.");
            }
        }
    }

    /// <summary>伺服器停機或部署中的回應（502／503／504）：視同連不上，不是 Token 失效。500 等其他狀態碼不算。</summary>
    internal static bool IsGatewayError(HttpStatusCode status)
        => status is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    /// <summary>目前的身分（<c>/me</c>）；初始化成功前為 null。</summary>
    public SessionInfoDto? Info { get; private set; }

    /// <summary>身分資料變了（例如在個人資料頁改了姓名），外框要重畫右上角。</summary>
    public event Action? Changed;

    /// <summary>取得 Token 與身分；需要登入、改密碼或設定兩步驟驗證時會整頁導走並回 false。</summary>
    public virtual async Task<bool> InitializeAsync()
    {
        IsThrottled = false;
        IsUnreachable = false;
        tokens = await store.ReadAsync();
        if (tokens is null && await RequestFromOtherTabsAsync() is { } handed)
        {
            logger.LogDebug("Received tokens from another tab.");
            await SaveAsync(handed);
        }

        if (tokens is null)
        {
            await SignInAgainAsync();
            return false;
        }

        var me = await LoadMeAsync();
        if (me is null && !IsThrottled && !IsUnreachable && !hasNoPrimaryRole && await RefreshAsync())
        {
            me = await LoadMeAsync();
        }

        if (me is null && IsUnreachable)
        {
            // 連不上伺服器（離線、伺服器停機）：保留 Token、留在原頁，由外框顯示訊息並在恢復連線後重新載入。
            logger.LogWarning("The server could not be reached while loading the session; keeping the tokens.");
            return false;
        }

        if (me is null && hasNoPrimaryRole)
        {
            // 沒有主要角色的帳號不能使用網頁（與 Server 版的行為相同）：登出。
            logger.LogWarning("The account has no primary role; signing out.");
            await LogoutAsync();
            return false;
        }

        if (me is null)
        {
            return await SignInAgainUnlessThrottledAsync();
        }

        Info = me;
        await StartListeningAsync();

        // 已經在設定頁就留下來（0.10.8 起那兩頁也在 WASM，再導一次會無限重新載入）；兩頁互不導向（必須改密碼時 RequiresTwoFactorSetup 一律為 false）。
        if (me.MustChangePassword && !IsCurrentPage(ChangePasswordPath))
        {
            ForceNavigateTo(ChangePasswordPath);
            return false;
        }

        if (me.RequiresTwoFactorSetup && !IsCurrentPage(TwoFactorSetupPath))
        {
            ForceNavigateTo(TwoFactorSetupPath);
            return false;
        }

        return true;
    }

    /// <summary>目前網址是不是這一頁（不分大小寫，忽略 query 與錨點）。</summary>
    public bool IsCurrentPage(string path)
        => string.Equals(
            ClientRouteTable.Normalize(navigation.ToBaseRelativePath(navigation.Uri)),
            ClientRouteTable.Normalize(path),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 登入成功（登入頁、兩步驟驗證頁、Google 兌換），或改密碼、啟用／停用兩步驟驗證、管理員改到自己之後 API 回的新 Token：存起來。
    /// 存放位置照「記住我」（localStorage 或 sessionStorage）。
    /// </summary>
    public async Task ApplyTokensAsync(TokenResponseDto value)
        => await SaveAsync(ToStored(value));

    /// <summary>
    /// 登入成功（登入頁、兩步驟驗證頁、Google 兌換）：存起來並通知其他分頁有人登入了（0.10.8 獨立審查）——
    /// 顯示另一個人的分頁改用這次的登入，同一個瀏覽器只有一個身分，新分頁就不會拿到另一個人的 Token。
    /// </summary>
    public async Task SignedInAsync(TokenResponseDto value)
    {
        // 這個程式已經載入過某位使用者：登入後要整頁載入（見 EnterAfterSignInAsync）。要在存新 Token 之前判斷。
        reloadAfterSignIn = Info is not null;
        await ApplyTokensAsync(value);
        await TryAsync(() => store.BroadcastSignedInAsync(value.User.Id));
    }

    /// <summary>
    /// 登入成功（登入頁、兩步驟驗證頁、Google 兌換，先呼叫過 <see cref="SignedInAsync"/>）之後前往 <paramref name="returnUrl"/>（經 <see cref="ReturnUrlGuard"/>）。0.10.35 起：
    /// <list type="bullet">
    /// <item>不整頁重新載入：登入頁一定是剛整頁載入的（登出、Token 失效、未登入導過來都整頁載入），記憶體裡沒有任何使用者的資料。以前整頁載入會再看到一次啟動卡片。</item>
    /// <item>換頁前先在登入頁（按鈕顯示「登入中…」）以 <see cref="InitializeAsync"/> 確認身分，並由 <paramref name="prepareShell"/> 讀好外框要的系統資訊與選單；
    /// 外框（<c>ClientMainLayout</c>）直接用，不必再顯示「正在確認登入狀態…」。</item>
    /// <item>確認身分時被要求先改密碼或設定兩步驟驗證（或帳號不能用網頁）：<see cref="InitializeAsync"/> 已經導走，這裡不再導。
    /// 連不上伺服器或被限流：照樣導到 returnUrl，由外框照常處理（顯示訊息、恢復後重新載入）。</item>
    /// </list>
    /// ⚠️ 這個程式在登入前已經載入過某位使用者（例如從登入後的畫面以程式內連結到了登入頁）時照舊整頁載入、不預先讀取，
    /// 確保前一位的資料不留在記憶體 —— 與登出（<see cref="LogoutAsync"/>）一律整頁載入是同一個原則。
    /// </summary>
    public async Task EnterAfterSignInAsync(string? returnUrl, Func<Task> prepareShell)
    {
        var target = ReturnUrlGuard.Sanitize(returnUrl);
        if (reloadAfterSignIn)
        {
            navigation.NavigateTo(target, forceLoad: true);
            return;
        }

        if (await InitializeAsync())
        {
            await prepareShell();
        }
        else if (!IsUnreachable && !IsThrottled)
        {
            return;
        }

        navigation.NavigateTo(target);
    }

    /// <summary>別的分頁有人登入了：顯示的是另一個人就丟掉這個分頁的 Token、重新載入（改用那次的登入）。</summary>
    [JSInvokable]
    public async Task OnSignedInBroadcastAsync(int userId)
    {
        if (isLeaving || tokens is null || tokens.UserId == userId)
        {
            return;
        }

        logger.LogInformation("Another user signed in in this browser; switching this tab to that login.");
        tokens = null;
        await TryAsync(store.ClearSessionAsync);
        navigation.Refresh(forceReload: true);
    }

    /// <summary>可用的存取 Token；快到期時先刷新。</summary>
    public virtual async Task<string?> GetAccessTokenAsync()
    {
        if (tokens is not null && tokens.AccessTokenExpiresAt <= DateTime.UtcNow + RefreshAhead)
        {
            await RefreshAsync();
        }

        return tokens?.AccessToken;
    }

    /// <summary>刷新（同一個分頁內與跨分頁都排隊）。成功回 true；被限流時回 false 並設 <see cref="IsThrottled"/>。</summary>
    public virtual async Task<bool> RefreshAsync()
    {
        IsThrottled = false;
        IsUnreachable = false;
        await refreshGate.WaitAsync();
        try
        {
            selfReference ??= DotNetObjectReference.Create(this);
            return await store.RunLockedAsync(selfReference, nameof(RefreshUnderLockAsync));
        }
        finally
        {
            refreshGate.Release();
        }
    }

    /// <summary>在跨分頁的鎖內執行（由 <c>client-auth.js</c> 呼叫）。</summary>
    [JSInvokable]
    public async Task<bool> RefreshUnderLockAsync()
    {
        var stored = await store.ReadAsync();
        if (stored is not null && stored.RefreshToken != tokens?.RefreshToken && stored.AccessTokenExpiresAt > DateTime.UtcNow + RefreshAhead)
        {
            // 別的分頁剛換好了（記住我的 Token 是共用的），直接沿用。
            await SaveAsync(stored, write: false);
            return true;
        }

        if (tokens is null)
        {
            return false;
        }

        try
        {
            var response = await http.PostAsJsonAsync("api/v1/Auth/refresh", new RefreshTokenRequestDto { RefreshToken = tokens.RefreshToken });
            if (response.IsSuccessStatusCode && await ReadTokensAsync(response) is { } refreshed)
            {
                await SaveAsync(refreshed);
                return true;
            }

            WasThrottled(response);
            if (IsGatewayError(response.StatusCode))
            {
                IsUnreachable = true;
                logger.LogWarning("Refreshing the token failed because the server is unavailable (HTTP {Status}); keeping the tokens.", (int)response.StatusCode);
                return false;
            }

            logger.LogInformation("Refreshing the token failed with HTTP {Status}.", (int)response.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // 連不上伺服器：這裡是經 JS（Web Locks）回呼進來的，例外不能往外丟（會變成 JSException、整頁出錯）。
            // 回 false 讓呼叫端照「暫時無法連線」處理。
            IsUnreachable = true;
            logger.LogWarning(ex, "Refreshing the token failed because the server could not be reached.");
            return false;
        }
    }

    /// <summary>
    /// 新開的分頁要 Token（由 <c>client-auth.js</c> 在刷新鎖內呼叫）：以自己的刷新 Token 呼叫 <c>session/fork</c> 開一串新的交出去（JSON），
    /// 自己這一串不受影響。只有沒勾「記住我」的分頁需要回應（記住我的 Token 在 localStorage，新分頁自己讀得到）。
    /// </summary>
    [JSInvokable]
    public async Task<string?> ForkForAnotherTabAsync()
    {
        if (tokens is not { IsPersistent: false } current || isLeaving)
        {
            return null;
        }

        try
        {
            var response = await http.PostAsJsonAsync("api/v1/Auth/session/fork", new RefreshTokenRequestDto { RefreshToken = current.RefreshToken });
            if (response.IsSuccessStatusCode && await ReadTokensAsync(response) is { } forked)
            {
                logger.LogDebug("Handed a new token family to another tab.");
                return TokenStore.Serialize(forked);
            }

            logger.LogInformation("Forking the session for another tab failed with HTTP {Status}.", (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Forking the session for another tab failed because the server could not be reached.");
        }

        return null;
    }

    /// <summary>
    /// localStorage 的 Token 被別的分頁改了（由 <c>client-auth.js</c> 的 storage 事件呼叫）：
    /// 換成別人 → 整頁重新載入（畫面上的資料都是原本那個人的）；被清掉而自己用的就是那一份 → 已在別的分頁登出，回登入頁；
    /// 同一個人刷新了 → 沿用新的。
    /// </summary>
    [JSInvokable]
    public async Task OnStorageChangedAsync(string? newValue)
    {
        if (isLeaving)
        {
            return;
        }

        var changed = TokenStore.Parse(newValue);
        if (changed is null)
        {
            if (tokens is { IsPersistent: true })
            {
                logger.LogInformation("The remembered login was signed out in another tab.");
                tokens = null;
                Leave(LoginUrl());
            }

            return;
        }

        if (Info is not null && changed.UserId != Info.Id)
        {
            logger.LogInformation("Another user signed in in another tab; reloading the page.");
            isLeaving = true;
            navigation.Refresh(forceReload: true);
            return;
        }

        if (tokens is { IsPersistent: true } && changed.IsPersistent)
        {
            await SaveAsync(changed, write: false);
        }
    }

    /// <summary>別的分頁登出了（BroadcastChannel）：這次登入的每一串都已撤銷的話，刷新會失敗、回登入頁；別人的登出則不受影響。</summary>
    [JSInvokable]
    public async Task OnLogoutBroadcastAsync()
    {
        if (isLeaving || tokens is null)
        {
            return;
        }

        if (!await RefreshAsync() && !IsThrottled && !IsUnreachable)
        {
            await SignInAgainAsync();
        }
    }

    /// <summary>
    /// 登出（0.10.8 起）：呼叫 <c>/api/v1/Auth/logout</c> 撤銷這次登入的每一串（每個分頁各一串，以登入識別串起來），
    /// 清掉瀏覽器存的 Token、通知其他分頁，再回登入頁。連不上伺服器時照樣清掉（伺服器的 Token 到期自然失效）。
    /// ⚠️ 回登入頁一律整頁載入：這位使用者的身分、選單、權限、推播連線與各頁的資料都還在記憶體裡，整頁載入才保證清乾淨
    /// （共用電腦時下一位看不到）；登入成功後因此可以不必再整頁載入（<see cref="EnterAfterSignInAsync"/>）。
    /// 0.10.35 起先寫下 <see cref="SignedOutMarkerKey"/>，整頁載入期間的卡片說「已登出，正在回到登入頁…」，不像是程式重新初始化。
    /// </summary>
    public virtual async Task LogoutAsync()
    {
        isLeaving = true;
        tokens ??= await store.ReadAsync();
        if (tokens is { } current)
        {
            try
            {
                await http.PostAsJsonAsync("api/v1/Auth/logout", new RefreshTokenRequestDto { RefreshToken = current.RefreshToken });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning(ex, "Logging out on the server failed because the server could not be reached.");
            }
        }

        tokens = null;
        await store.ClearAsync();
        await TryAsync(store.BroadcastLogoutAsync);
        await TryAsync(() => store.SetItemAsync(SignedOutMarkerKey, "1", persistent: false));
        ForceNavigateTo(LoginPath);
    }

    /// <summary>Token 不能用了（或根本沒有）：清掉、帶 returnUrl 回登入頁。</summary>
    public virtual async Task SignInAgainAsync()
    {
        tokens = null;
        await store.ClearAsync();
        Leave(LoginUrl());
    }

    /// <summary>自己在個人資料頁改了姓名：更新右上角。</summary>
    public void UpdateName(string name)
    {
        if (Info is not null)
        {
            Info.Name = name;
            Changed?.Invoke();
        }
    }

    public void Dispose()
    {
        if (listener is not null)
        {
            _ = listener.DisposeAsync().AsTask();
        }

        selfReference?.Dispose();
        refreshGate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>登入頁的網址，帶上目前的頁面（站內、不是登入相關頁面時）讓登入後回來。</summary>
    internal string LoginUrl()
    {
        var current = "/" + navigation.ToBaseRelativePath(navigation.Uri);
        var path = current.Split('?', '#')[0];
        if (path == "/" || path.StartsWith("/Auths", StringComparison.OrdinalIgnoreCase))
        {
            return LoginPath;
        }

        return $"{LoginPath}?returnUrl={Uri.EscapeDataString(ReturnUrlGuard.Sanitize(current))}";
    }

    private void Leave(string url)
    {
        isLeaving = true;
        ForceNavigateTo(url);
    }

    /// <summary>
    /// 系統強制整頁換頁（登入過期、被強制登出、必須先改密碼或設定兩步驟驗證）：先放行換頁攔截（<see cref="UnsavedChanges.AllowLeave"/>，0.10.68 起），
    /// 不能讓使用者在「尚有未儲存的變更」選「繼續編輯」而留在已失效的頁面。
    /// </summary>
    private void ForceNavigateTo(string url)
    {
        AllowLeave();
        navigation.NavigateTo(url, forceLoad: true);
    }

    /// <summary>接下來的換頁不攔（<see cref="UnsavedChanges.AllowLeave"/>）：ApiClient 被要求先改密碼、設定兩步驟驗證而整頁換頁前呼叫。</summary>
    public void AllowLeave() => unsavedChanges?.AllowLeave();

    private async Task<StoredTokens?> RequestFromOtherTabsAsync()
    {
        try
        {
            return await store.RequestFromOtherTabsAsync(OtherTabsTimeout);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            logger.LogDebug(ex, "Asking other tabs for tokens is not available.");
            return null;
        }
    }

    private async Task StartListeningAsync()
    {
        if (listener is not null)
        {
            return;
        }

        try
        {
            selfReference ??= DotNetObjectReference.Create(this);
            listener = await store.ListenAsync(selfReference);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            logger.LogDebug(ex, "Listening to other tabs is not available.");
        }
    }

    private async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            logger.LogDebug(ex, "A browser call failed; continuing.");
        }
    }

    private async Task<SessionInfoDto?> LoadMeAsync()
    {
        if (tokens is null)
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/Auth/me");
        request.Headers.Authorization = new("Bearer", tokens.AccessToken);
        try
        {
            var response = await http.SendAsync(request);
            WasThrottled(response);
            if (IsGatewayError(response.StatusCode))
            {
                IsUnreachable = true;
                logger.LogWarning("Loading the session failed because the server is unavailable (HTTP {Status}).", (int)response.StatusCode);
                return null;
            }

            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                var denied = await response.Content.ReadFromJsonAsync<ApiResult<SessionInfoDto>>();
                hasNoPrimaryRole = denied?.ErrorCode == ApiErrorCodes.NoPrimaryRole;
                return null;
            }

            return response.IsSuccessStatusCode
                ? (await response.Content.ReadFromJsonAsync<ApiResult<SessionInfoDto>>())?.Data
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            IsUnreachable = true;
            logger.LogWarning(ex, "Loading the session failed because the server could not be reached.");
            return null;
        }
    }

    private static async Task<StoredTokens?> ReadTokensAsync(HttpResponseMessage response)
    {
        var data = (await response.Content.ReadFromJsonAsync<ApiResult<TokenResponseDto>>())?.Data;
        return data is null ? null : ToStored(data);
    }

    private static StoredTokens ToStored(TokenResponseDto data)
        => new(data.AccessToken, data.AccessTokenExpiresAt, data.RefreshToken, data.RefreshTokenExpiresAt, data.IsPersistent, data.User.Id);

    private async Task SaveAsync(StoredTokens value, bool write = true)
    {
        tokens = value;
        if (write)
        {
            await store.WriteAsync(value);
        }

        // 這個頁面一開始是 A，換回來的卻是 B（同一個瀏覽器另一個分頁換人登入了）：畫面上的資料都是 A 的，整頁重新載入成 B。
        if (Info is not null && value.UserId != Info.Id)
        {
            logger.LogInformation("The signed-in user changed in another tab; reloading the page.");
            isLeaving = true;
            navigation.Refresh(forceReload: true);
        }
    }

    /// <summary>被限流時只記下來（外框顯示訊息）；其他失敗才是 Token 真的不能用，回登入頁。</summary>
    private async Task<bool> SignInAgainUnlessThrottledAsync()
    {
        if (IsThrottled)
        {
            logger.LogWarning("The server is throttling this user; showing a retry message instead of signing in again.");
            return false;
        }

        await SignInAgainAsync();
        return false;
    }

    private bool WasThrottled(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            IsThrottled = true;
        }

        return IsThrottled;
    }
}
