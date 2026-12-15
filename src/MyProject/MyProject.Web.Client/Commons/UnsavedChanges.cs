using AntDesign;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 換頁攔截（0.10.68 起，可用性報告 P2，使用者 2026/12/14 決定「站內換頁＋關分頁都攔」）：編輯視窗有未儲存的變更時，
/// <list type="bullet">
/// <item>站內換頁（返回鍵、側邊選單、連結）：跳現有的「尚有未儲存的變更」確認窗（<see cref="FormEditConfirm.AskDiscardChangesAsync"/>）；
/// 「繼續編輯」就不換頁，「放棄變更」先關窗（各頁的 discard）再換頁。</item>
/// <item>關分頁、重新整理、打別的網址：瀏覽器原生的「確定要離開嗎？」（<c>js/unsaved-changes.js</c> 的 <c>beforeunload</c>
/// 當下同步問 <see cref="HasUnsavedChanges"/>；提示文字由瀏覽器決定，無法自訂）。</item>
/// </list>
/// 頁面不直接用這個服務，而是放 <see cref="UnsavedChangesGuard"/>（開窗、有變更的判斷由頁面提供）。
/// ⚠️ 被系統強制換頁（登入過期、被強制登出、必須先改密碼）前呼叫 <see cref="AllowLeave"/>：不能讓使用者選「繼續編輯」而留在已失效的頁面
/// （<c>ClientSession.ForceNavigateTo</c>、<c>ApiClient</c> 的強制導向已處理；<c>UnsavedChangesConventionTests</c> 守門）。
/// </summary>
public sealed class UnsavedChanges : IDisposable
{
    private readonly NavigationManager navigation;
    private readonly ModalService modalService;
    private readonly IJSRuntime js;
    private readonly ILogger<UnsavedChanges> logger;
    private readonly List<Registration> registrations = [];
    private IDisposable? locationHandler;
    private DotNetObjectReference<UnsavedChanges>? self;
    private bool leaving;

    public UnsavedChanges(NavigationManager navigation, ModalService modalService, IJSRuntime js, ILogger<UnsavedChanges> logger)
    {
        this.navigation = navigation;
        this.modalService = modalService;
        this.js = js;
        this.logger = logger;
        navigation.LocationChanged += OnLocationChanged;
    }

    /// <summary>
    /// 登記一個編輯視窗。<paramref name="isDirty"/>：現在是否開著而且有未儲存的變更；<paramref name="discardAsync"/>：使用者選「放棄變更」時關窗。
    /// 回傳值 Dispose 就解除登記（頁面離開時）。
    /// </summary>
    public IDisposable Track(Func<bool> isDirty, Func<Task> discardAsync)
    {
        var registration = new Registration(this, isDirty, discardAsync);
        registrations.Add(registration);
        locationHandler ??= navigation.RegisterLocationChangingHandler(OnLocationChangingAsync);
        if (self is null)
        {
            self = DotNetObjectReference.Create(this);
            _ = WatchBrowserAsync(self);
        }

        return registration;
    }

    /// <summary>現在有沒有未儲存的變更（瀏覽器的 <c>beforeunload</c> 同步呼叫；被強制換頁時一律 false）。</summary>
    [JSInvokable]
    public bool HasUnsavedChanges() => !leaving && registrations.Any(IsDirty);

    /// <summary>接下來的換頁不攔（系統強制換頁前呼叫）。換頁完成後恢復。</summary>
    public void AllowLeave() => leaving = true;

    public void Dispose()
    {
        navigation.LocationChanged -= OnLocationChanged;
        locationHandler?.Dispose();
        self?.Dispose();
    }

    private async ValueTask OnLocationChangingAsync(LocationChangingContext context)
    {
        if (leaving || registrations.Count == 0)
        {
            return;
        }

        // 打完字還沒離開欄位就換頁（返回鍵、滑鼠側鍵）：先讓目前欄位打到一半的內容寫回模型，再判斷有沒有變更。
        await CommitPendingInputAsync();
        var dirty = registrations.Where(IsDirty).ToList();
        if (dirty.Count == 0)
        {
            return;
        }

        if (!await FormEditConfirm.AskDiscardChangesAsync(modalService))
        {
            logger.LogDebug("Navigation cancelled to keep unsaved changes.");
            context.PreventNavigation();
            return;
        }

        logger.LogDebug("Unsaved changes discarded before navigation.");
        foreach (var registration in dirty)
        {
            await registration.DiscardAsync();
        }
    }

    private async Task CommitPendingInputAsync()
    {
        try
        {
            await js.InvokeVoidAsync("appUnsavedChanges.commitInput");
            await Task.Yield(); // 讓補送的 change 事件先處理完
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            logger.LogDebug(ex, "Failed to commit pending input before checking unsaved changes.");
        }
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => leaving = false;

    private bool IsDirty(Registration registration)
    {
        try
        {
            return registration.IsDirty();
        }
        catch (Exception ex)
        {
            // 判斷本身出錯：寧可多問一次，也不要靜默丟掉輸入（同 FormDirtyTracker 的原則）。
            logger.LogWarning(ex, "Failed to check unsaved changes; treating them as unsaved.");
            return true;
        }
    }

    private async Task WatchBrowserAsync(DotNetObjectReference<UnsavedChanges> reference)
    {
        try
        {
            await js.InvokeVoidAsync("appUnsavedChanges.watch", reference);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            // unsaved-changes.js 沒載入（或測試環境）：關分頁不提示，站內換頁照樣攔。
            logger.LogWarning(ex, "Failed to watch page unload for unsaved changes.");
        }
    }

    private sealed class Registration(UnsavedChanges owner, Func<bool> isDirty, Func<Task> discardAsync) : IDisposable
    {
        public Func<bool> IsDirty { get; } = isDirty;

        public Func<Task> DiscardAsync { get; } = discardAsync;

        public void Dispose() => owner.registrations.Remove(this);
    }
}
