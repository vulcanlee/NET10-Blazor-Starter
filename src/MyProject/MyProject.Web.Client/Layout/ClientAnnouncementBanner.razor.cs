using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MyProject.Dtos.Shell;
using MyProject.Web.Client.Api;

namespace MyProject.Web.Client.Layout;

/// <summary>
/// WASM 外框的公告橫幅（0.10.1 起，WASM 遷移 M2）。標記與 Server 版 <c>AnnouncementBanner</c> 相同；
/// 要顯示哪些公告（時間、對象、沒被關閉）由伺服器以同一套規則挑好，每 60 秒與切回分頁時重新取得。
/// </summary>
public partial class ClientAnnouncementBanner : IAsyncDisposable
{
    internal static readonly TimeSpan RecheckInterval = TimeSpan.FromSeconds(60);

    /// <summary>每頁先顯示幾則（0.10.75 起，可用性報告 S4）：公告沒有數量上限，全部攤開會把頁面內容推到很下面。</summary>
    internal const int MaxShown = 2;

    private List<ActiveAnnouncementDto> visible = [];
    private bool expanded;
    private readonly HashSet<int> dismissedHere = [];
    private PeriodicRefresh? periodicRefresh;
    private bool isDisposed;

    [Inject]
    public ApiClient Api { get; set; } = default!;

    [Inject]
    public IJSRuntime JSRuntime { get; set; } = default!;

    [Inject]
    public ILogger<ClientAnnouncementBanner> Logger { get; set; } = default!;

    [Inject]
    public ClientAnnouncementSignal AnnouncementSignal { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        // 公告管理頁存檔或刪除後立即重讀（0.10.6 起）：同一個分頁不必等下一次輪詢。
        AnnouncementSignal.RefreshRequested += OnRefreshRequestedAsync;
        await RefreshAsync();
        var started = await PeriodicRefresh.StartAsync(JSRuntime, RecheckInterval, () => InvokeAsync(async () =>
        {
            await RefreshAsync();
            StateHasChanged();
        }), Logger);

        // 啟動途中元件已被移除（例如很快整頁換走）：立刻停掉，不留下沒人管的計時器。
        if (isDisposed)
        {
            await started.DisposeAsync();
            return;
        }

        periodicRefresh = started;
    }

    private Task OnRefreshRequestedAsync() => InvokeAsync(async () =>
    {
        await RefreshAsync();
        StateHasChanged();
    });

    private async Task RefreshAsync()
    {
        var result = await Api.GetAsync<List<ActiveAnnouncementDto>>("api/v1/announcements/active");
        if (result.Success && result.Data is { } items)
        {
            visible = items.Where(x => !dismissedHere.Contains(x.Id)).ToList();
        }
    }

    /// <summary>要畫出來的公告：沒展開時只取前 <see cref="MaxShown"/> 則（伺服器已依開始時間新到舊排好）。</summary>
    internal static IEnumerable<T> Shown<T>(IReadOnlyList<T> items, bool expanded)
        => expanded ? items : items.Take(MaxShown);

    private void ToggleExpanded() => expanded = !expanded;

    private async Task DismissAsync(ActiveAnnouncementDto item)
    {
        dismissedHere.Add(item.Id);
        visible.Remove(item);
        var result = await Api.PostAsync<object>($"api/v1/announcements/{item.Id}/dismiss");
        if (!result.Success)
        {
            // 沒存進去只是下次載入還會再看到一次。
            Logger.LogWarning("Failed to save announcement dismissal. AnnouncementId={AnnouncementId}", item.Id);
        }
    }

    public async ValueTask DisposeAsync()
    {
        isDisposed = true;
        AnnouncementSignal.RefreshRequested -= OnRefreshRequestedAsync;
        if (periodicRefresh is not null)
        {
            await periodicRefresh.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}
