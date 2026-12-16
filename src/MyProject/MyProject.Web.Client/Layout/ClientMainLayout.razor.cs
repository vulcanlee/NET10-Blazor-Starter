using AntDesign;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MyProject.Dtos.Shell;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Commons;
using MyProject.Web.Components.Commons;
using MyProject.Web.Components.Layout;

namespace MyProject.Web.Client.Layout;

/// <summary>
/// WASM 頁面的版面（0.10.1 起，WASM 遷移 M2；0.10.9 起是唯一的一份）。資料來源：
/// <list type="bullet">
/// <item>登入檢查：<see cref="ClientSession.InitializeAsync"/>（Token 與 <c>/me</c>）；被要求改密碼或設定兩步驟驗證時整頁導走。</item>
/// <item>選單、系統資訊、說明主題：<c>/api/v1/shell/menu</c>、<c>/api/v1/shell/info</c>（<see cref="ClientShellData"/>，兩個同時讀）。</item>
/// <item>登入成功後（0.10.35 起）：登入頁已經確認過身分、讀好上面兩項（<see cref="ClientShellData.TakePrepared"/>），直接用，
/// 而且整個初始化不經過任何非同步等待，第一次渲染就是完整的外框，不會閃一下「正在確認登入狀態…」。</item>
/// <item>開頁稽核：每次換頁呼叫 <c>/api/v1/shell/page-view</c>。</item>
/// </list>
/// </summary>
public partial class ClientMainLayout : LayoutComponentBase, IDisposable
{
    private const string DefaultPageTitle = "系統首頁";

    private const string NotFoundPageTitle = "找不到頁面";
    private const string DefaultUserDisplayName = "使用者";

    [Inject]
    private NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    private ClientSession Session { get; set; } = default!;

    [Inject]
    private ApiClient Api { get; set; } = default!;

    [Inject]
    private ModalService ModalService { get; set; } = default!;

    [Inject]
    private IJSRuntime JSRuntime { get; set; } = default!;

    [Inject]
    private ClientErrorReporter ErrorReporter { get; set; } = default!;

    [Inject]
    private ILogger<ClientMainLayout> Logger { get; set; } = default!;

    [Inject]
    private ClientPushConnection PushConnection { get; set; } = default!;

    [Inject]
    private ClientConnectivity Connectivity { get; set; } = default!;

    [Inject]
    private ClientShellData ShellData { get; set; } = default!;

    private IReadOnlyList<ClientMenuItem> MenuItems { get; set; } = [];

    private IReadOnlyList<HelpTopicDto> HelpTopics { get; set; } = [];

    private string SystemName { get; set; } = string.Empty;

    private string CurrentPageTitle { get; set; } = DefaultPageTitle;

    private string CurrentUserDisplayName { get; set; } = DefaultUserDisplayName;

    private string CurrentUserInitials { get; set; } = "?";

    private bool CurrentUserIsAdmin { get; set; }

    private ShellInfoDto? shellInfo;
    private bool isAuthenticated;
    private bool isSidebarCollapsed;
    private bool isUserMenuOpen;
    private bool aboutVisible;
    private string currentPath = string.Empty;
    private DotNetObjectReference<ClientErrorReporter>? errorReporterReference;

    [Inject]
    private ClientDiagnosticsLoggerProvider DiagnosticsLogs { get; set; } = default!;

    /// <summary>送出前端診斷記錄的日誌；回 true＝伺服器還開著、false＝已關閉、null＝沒送出。</summary>
    private async Task<bool?> SendDiagnosticLogsAsync(ClientLogBatchDto batch)
    {
        var result = await Api.PostAsync<ClientLogBatchResultDto>(ApiClient.DiagnosticLogsUrl, batch);
        return result.Success ? result.Data?.Active : null;
    }

    /// <summary>頁面內容的錯誤邊界（0.10.36 起）：換頁時復原。</summary>
    private ClientErrorBoundary? bodyBoundary;
    private readonly CancellationTokenSource reachabilityWait = new();
    private IReadOnlyList<KeyValuePair<string, string>> aboutItems = [];

    protected override async Task OnInitializedAsync()
    {
        // 登入頁先讀好的（只在剛登入時有）；Session.Info 有值才代表那次確認身分成功。
        var shell = Session.Info is null ? null : ShellData.TakePrepared();
        if (shell is null && !await Session.InitializeAsync())
        {
            // 連不上伺服器（0.10.11 起）：畫面顯示訊息，瀏覽器恢復連線時自動重新載入；
            // 另外每 15 秒試一次伺服器，有回應（不是 5xx）就重新載入（瀏覽器一直有網路、只是伺服器暫時連不上或停機時，收不到恢復連線的事件）。
            if (Session.IsUnreachable)
            {
                Connectivity.Changed += ReloadWhenBackOnline;
                _ = ReloadWhenReachableAsync();
            }

            return;
        }

        shell ??= await ShellData.LoadAsync();
        shellInfo = shell.Info;
        SystemName = shellInfo?.SystemName ?? string.Empty;
        HelpTopics = shellInfo?.HelpTopics ?? [];
        MenuItems = shell.Menu?.Items.Select(ClientMenuItem.From).ToList() ?? [];

        UpdateCurrentUserStatus();
        currentPath = CurrentPath();
        UpdateCurrentPageTitle();
        NavigationManager.LocationChanged += OnLocationChanged;
        Session.Changed += OnSessionChanged;
        isSidebarCollapsed = await ReadInitialSidebarCollapsedAsync();
        isAuthenticated = true;
        _ = RecordPageViewAsync(currentPath, "entry");

        // 通知推播（0.10.7 起）：鈴鐺、公告、首頁「我的通知」即時更新；伺服器關閉推播時只靠各自的 60 秒輪詢。
        if (shellInfo?.NotificationPushEnabled == true)
        {
            PushConnection.Start();
        }
    }

    private void ReloadPage() => NavigationManager.Refresh(forceReload: true);

    private async Task ReloadWhenReachableAsync()
    {
        try
        {
            await Session.WaitUntilReachableAsync(TimeSpan.FromSeconds(15), reachabilityWait.Token);
            ReloadPage();
        }
        catch (OperationCanceledException)
        {
            // 離開這個畫面了。
        }
    }

    private Task ReloadWhenBackOnline()
    {
        if (Connectivity.IsOnline)
        {
            ReloadPage();
        }

        return Task.CompletedTask;
    }

    /// <summary>頂欄的頁名：先找選單，不在選單裡的頁面（例如個人資料）用說明主題的標題（與 Server 版相同）。</summary>
    internal static string ResolvePageTitle(IEnumerable<ClientMenuItem> menuItems, IReadOnlyList<HelpTopicDto> helpTopics, string normalizedPath)
        => TryFindMenuTitle(menuItems, normalizedPath, out var pageTitle)
            ? pageTitle
            : ClientPageHelpDialog.MatchTopic(helpTopics, normalizedPath)?.Title
                ?? (IsNotFound(normalizedPath) ? NotFoundPageTitle : DefaultPageTitle);

    /// <summary>不是任何頁面的網址與 /not-found（0.10.13 起）：頁首顯示「找不到頁面」，不再顯示「系統首頁」。</summary>
    private static bool IsNotFound(string normalizedPath)
        => !ClientRouteTable.IsClientRoute(normalizedPath)
            || string.Equals(ClientRouteTable.Normalize(normalizedPath), "not-found", StringComparison.OrdinalIgnoreCase);

    private static bool TryFindMenuTitle(IEnumerable<ClientMenuItem> items, string currentPath, out string pageTitle)
    {
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item.Url) && ClientNavMenu.IsMatchingUrl(item.Url, currentPath))
            {
                pageTitle = item.Name;
                return true;
            }

            if (item.HasChildren && TryFindMenuTitle(item.SubMenu, currentPath, out pageTitle))
            {
                return true;
            }
        }

        pageTitle = string.Empty;
        return false;
    }

    private string CurrentPath()
    {
        var relativePath = NavigationManager.ToBaseRelativePath(NavigationManager.Uri);
        var path = relativePath.Split('?', '#')[0].Trim('/');
        return string.IsNullOrEmpty(path) ? "/" : $"/{path}";
    }

    private void UpdateCurrentPageTitle() => CurrentPageTitle = ResolvePageTitle(MenuItems, HelpTopics, currentPath);

    private void UpdateCurrentUserStatus()
    {
        var info = Session.Info;
        CurrentUserDisplayName = !string.IsNullOrWhiteSpace(info?.Name)
            ? info.Name
            : !string.IsNullOrWhiteSpace(info?.Account)
                ? info.Account
                : DefaultUserDisplayName;
        CurrentUserInitials = UserInitials.From(info?.Name, info?.Account);
        CurrentUserIsAdmin = info?.IsAdmin == true;
    }

    private void OnSessionChanged()
    {
        UpdateCurrentUserStatus();
        InvokeAsync(StateHasChanged);
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        var previous = currentPath;
        currentPath = CurrentPath();
        isUserMenuOpen = false;
        UpdateCurrentPageTitle();
        InvokeAsync(() =>
        {
            // 上一頁出錯時，換到別頁要顯示新頁面，而不是停在錯誤畫面。
            bodyBoundary?.Recover();
            StateHasChanged();
        });
        // 導向不是頁面的網址時不記（接著會整頁載入交給主機，伺服器也只收 WASM 頁面的路徑）。
        if (!string.Equals(previous, currentPath, StringComparison.OrdinalIgnoreCase) && ClientRouteTable.IsClientRoute(currentPath))
        {
            _ = RecordPageViewAsync(currentPath, previous);
        }
    }

    /// <summary>開頁稽核：射後不理，失敗不影響換頁（與 Server 版相同的原則）。</summary>
    private async Task RecordPageViewAsync(string path, string from)
    {
        var result = await Api.PostAsync<object>("api/v1/shell/page-view", new PageViewRequestDto { Path = path, From = from });
        if (!result.Success)
        {
            Logger.LogDebug("Page view audit was not recorded. Path={Path}", path);
        }
    }

    /// <summary>
    /// 側邊選單上次的展開／收合。瀏覽器裡（WebAssembly）以同步呼叫讀：用到登入頁先讀好的資料時，初始化才不會在這裡停下、先渲染一次載入卡片（0.10.35 起）。
    /// </summary>
    private async Task<bool> ReadInitialSidebarCollapsedAsync()
    {
        try
        {
            return JSRuntime is IJSInProcessRuntime inProcess
                ? inProcess.Invoke<bool>("appNavState.isInitiallyCollapsed")
                : await JSRuntime.InvokeAsync<bool>("appNavState.isInitiallyCollapsed");
        }
        catch (JSException ex)
        {
            Logger.LogDebug(ex, "Failed to read the sidebar state; using the default.");
            return false;
        }
    }

    private async Task OnLogoutClickAsync()
    {
        isUserMenuOpen = false;
        await LogoutConfirm.RequestAsync(ModalService, Session.LogoutAsync);
    }

    private void OnProfileClick()
    {
        isUserMenuOpen = false;
        NavigationManager.NavigateTo("/Profile");
    }

    private void OnChangePasswordClick()
    {
        isUserMenuOpen = false;
        NavigationManager.NavigateTo("/ChangePassword");
    }

    private void OnAboutClick()
    {
        var startedAt = shellInfo?.StartedAtLocal ?? DateTime.Now;
        var uptime = DateTime.Now - startedAt;
        aboutItems =
        [
            new("系統名稱", shellInfo?.SystemName ?? string.Empty),
            new("系統描述", shellInfo?.SystemDescription ?? string.Empty),
            new("系統版本", shellInfo?.SystemVersion ?? string.Empty),
            // 0.10.73 起執行環境只給管理員看（可用性報告 S3），運作時間寫成「3 天 4 小時 5 分」。
            .. CurrentUserIsAdmin ? [new KeyValuePair<string, string>("執行環境", PlainTerms.Environment(shellInfo?.EnvironmentName))] : Array.Empty<KeyValuePair<string, string>>(),
            new("啟動時間", startedAt.ToString(DisplayFormats.DateTimeSeconds)),
            new("已運作時間", PlainTerms.Duration(uptime)),
        ];
        isUserMenuOpen = false;
        aboutVisible = true;
    }

    private void OnAboutCancel() => aboutVisible = false;

    private async Task ToggleSidebar()
    {
        isSidebarCollapsed = !isSidebarCollapsed;
        try
        {
            await JSRuntime.InvokeVoidAsync("appNavState.save", isSidebarCollapsed);
        }
        catch (JSException ex)
        {
            Logger.LogDebug(ex, "Failed to save the sidebar state.");
        }
    }

    private void ToggleUserMenu() => isUserMenuOpen = !isUserMenuOpen;

    /// <summary>
    /// 登入後才註冊瀏覽器錯誤回報的送件者（匿名者無從灌資料）：之前暫存在瀏覽器的回報（含登入前發生的）這時才送出。
    /// 帶上目前使用者的 Id，之後發生的錯誤會標記「登入後」（0.10.36 起）。
    /// </summary>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!isAuthenticated || errorReporterReference is not null)
        {
            return;
        }

        errorReporterReference = DotNetObjectReference.Create(ErrorReporter);
        try
        {
            await JSRuntime.InvokeVoidAsync("appClientErrors.register", errorReporterReference, Session.Info?.Id);

            // 前端診斷記錄的送件者（0.10.37 起）：只在登入後設定；伺服器回 Active=false 就停止。
            DiagnosticsLogs.UseSender(SendDiagnosticLogsAsync, () => "/" + NavigationManager.ToBaseRelativePath(NavigationManager.Uri).Split('?', '#')[0]);
        }
        catch (JSException ex)
        {
            Logger.LogWarning(ex, "Failed to register the browser error reporter.");
        }
    }

    public void Dispose()
    {
        NavigationManager.LocationChanged -= OnLocationChanged;
        Session.Changed -= OnSessionChanged;
        Connectivity.Changed -= ReloadWhenBackOnline;
        reachabilityWait.Cancel();
        reachabilityWait.Dispose();
        errorReporterReference?.Dispose();
        _ = PushConnection.StopAsync();
        GC.SuppressFinalize(this);
    }
}
