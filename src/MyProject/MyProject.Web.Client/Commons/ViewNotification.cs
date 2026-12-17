using AntDesign;
using Microsoft.Extensions.Logging.Abstractions;
using MyProject.Web.Diagnostics;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 檢視層的通知樣板。
///
/// 五個 CRUD 檢視原本各自重複 9～11 個結構完全相同的 <see cref="NotificationConfig"/> 區塊
/// （共 48 個），只有 Description 與 NotificationType 不同。
/// 收斂到這裡之後，新模組不需要再靠複製貼上取得一致的通知外觀，
/// 也不會出現「某個檢視忘了設 Placement」這種只在該頁看得出來的漂移。
///
/// 錯誤與警告（<see cref="Error"/>、<see cref="UnexpectedError"/>、<see cref="ValidationError"/>、<see cref="Caution"/>）
/// 0.9.129 起：附「複製」按鈕、不自動關閉（使用者按 X 關閉），並在顯示當下寫一筆日誌（帶追蹤碼）。
/// 這筆是前端日誌：平常只在瀏覽器主控台；管理員在 /log-level-setting 對這位使用者開了前端診斷記錄時，才寫到伺服器、/logs 查得到。
/// 伺服器回失敗時，伺服器那一邊的日誌用同一個追蹤碼查得到。
/// 呼叫端原本自己寫的 log 照留：那筆有例外與上下文，這筆記錄的是「使用者實際看到什麼」。
///
/// 0.10.2 起放在 MyProject.Web.Client（WASM 遷移 M3）；命名空間維持不變。
/// WASM 在啟動時呼叫 <see cref="UseLoggerFactory"/> 與 <see cref="UseTraceCodeProvider"/>：
/// 追蹤碼是最近一次失敗的 API 回應帶回的 TraceId（伺服器日誌查得到同一個碼）。
/// </summary>
public static class ViewNotification
{
    internal const string SystemTitle = "系統訊息";
    private const string ValidationTitle = "驗證失敗";

    // static 類別拿不到 DI，由 Program.cs 啟動時設定；沒設定（元件測試）就不寫。
    private static ILogger logger = NullLogger.Instance;
    private static Func<(string Code, bool ServerError)?> traceCodeProvider = () => null;
    private static Func<Exception, string?> errorCapture = _ => null;

    public static void UseLoggerFactory(ILoggerFactory loggerFactory)
        => logger = loggerFactory.CreateLogger(typeof(ViewNotification).FullName!);

    /// <summary>
    /// 追蹤碼的來源（見類別說明）；沒設定時不附追蹤碼。
    /// ServerError（0.10.66 起）：那次失敗是伺服器錯誤（5xx），<see cref="Error"/> 會把碼直接顯示在畫面上。
    /// </summary>
    public static void UseTraceCodeProvider(Func<(string Code, bool ServerError)?> provider) => traceCodeProvider = provider;

    /// <summary>
    /// <see cref="UnexpectedError"/> 的例外回報（0.10.36 起，<c>ClientErrorCapture.Capture("caught", …)</c>）：
    /// 回報到伺服器的系統例外紀錄，回傳那筆回報的追蹤碼 —— 通知上顯示的就是這個例外自己的碼，管理員查得到。沒設定（元件測試）就不回報。
    /// </summary>
    public static void UseErrorCapture(Func<Exception, string?> capture) => errorCapture = capture;

    /// <summary>
    /// 操作成功（新增成功、修改成功、刪除成功、已啟用、已開始備份…）：右下角綠色打勾的提示卡、不寫日誌。
    /// 顯示在自製的 <see cref="ToastHost"/>（0.10.62 起）：停留從卡片真的畫出來才開始算、滑鼠停在卡上暫停，
    /// 瀏覽器忙著重畫時晚出現也不會少顯示（AntDesign 通知的倒數從呼叫當下就開始，使用者實測會「很久才跳出、一下就消失」）。
    /// 畫面上沒有提示卡時（只渲染 AntContainer 的元件測試）改用 AntDesign 的綠色通知，停留 <see cref="SuccessDurationSeconds"/> 秒。
    /// 一次操作只顯示這一則（不要再另外呼叫 <c>MessageService.SuccessAsync</c> 疊一個頂端訊息）。
    /// 標點：CRUD 清單的短狀態訊息不加句號（新增成功、修改成功、刪除成功、已更新最新資料、
    /// 已永久刪除、已啟用／已停用、批次「已刪除 N 筆」，CRUD 產生器範本也是這樣寫）；其他敘述句一律以句號結尾。
    /// </summary>
    public static void Success(NotificationService notificationService, string description)
    {
        if (!ToastHost.TryShow(notificationService, ToastKind.Success, description))
        {
            Open(notificationService, BuildSuccessConfig(description));
        }
    }

    /// <summary>刪除後提示卡上的動作按鈕文字。</summary>
    public const string UndoLabel = "復原";

    /// <summary>
    /// 軟刪除成功（0.10.70 起，可用性報告 S6，使用者 2026/12/15 決定）：與 <see cref="Success"/> 同一張綠色提示卡，多一個「復原」按鈕，
    /// 停留 <see cref="ToastHost.UndoDurationSeconds"/> 秒、換頁時收起。<paramref name="undo"/> 一般是 <see cref="DeleteUndo.For{TKey}"/>
    /// （逐筆呼叫該頁的還原 API、顯示結果、重讀清單）。只用在刪了還能還原的頁面（分類、團隊、專案、使用者、角色與 CRUD 產生的模組）；
    /// 永久刪除不要用（<c>RecoveryConventionTests</c> 守門）。畫面上沒有提示卡時退回一般的成功通知（沒有「復原」）。
    /// </summary>
    public static void Deleted(NotificationService notificationService, string description, Func<Task> undo)
    {
        if (!ToastHost.TryShow(notificationService, ToastKind.Success, description, UndoLabel, undo))
        {
            Open(notificationService, BuildSuccessConfig(description));
        }
    }

    /// <summary>沒有提示卡時，AntDesign 成功通知的停留秒數（AntDesign 預設 4.5 秒）。</summary>
    internal const double SuccessDurationSeconds = 8;

    internal static NotificationConfig BuildSuccessConfig(string description)
    {
        var config = BuildConfig(SystemTitle, description, NotificationType.Success);
        config.Duration = SuccessDurationSeconds;
        return config;
    }

    /// <summary>
    /// 短暫的提醒（橘色、自動關閉、不寫日誌），例如「目前沒有可複製的日誌。」。
    /// 與 <see cref="Success"/> 一樣顯示在 <see cref="ToastHost"/>（0.10.62 起，畫出來才開始倒數、滑鼠停在卡上暫停）；沒有提示卡時改用 AntDesign 通知。
    /// 成功請用 <see cref="Success"/>；失敗、衝突、結果不完整這類需要使用者處理的警告請用 <see cref="Caution"/>。
    /// </summary>
    public static void Warning(NotificationService notificationService, string description)
    {
        if (!ToastHost.TryShow(notificationService, ToastKind.Warning, description))
        {
            Open(notificationService, BuildConfig(SystemTitle, description, NotificationType.Warning));
        }
    }

    /// <summary>
    /// 真正的警告（例如「部分資料未處理」「備份已經在執行中」）：與 <see cref="Warning"/> 同樣是橘色圖示，
    /// 但附「複製」按鈕、不自動關閉，並寫一筆 Warning 日誌。
    /// </summary>
    public static void Caution(NotificationService notificationService, string description)
        => OpenCopyable(notificationService, SystemTitle, description, NotificationType.Warning, LogLevel.Warning);

    /// <summary>
    /// 業務規則拒絕（名稱重複、沒有權限…）；日誌記 Warning，Error 等級留給真正的系統故障。
    /// <paramref name="detail"/>：沒有例外物件、但有技術細節可給管理員的失敗（例如 AI 的 HTTP 狀態與上游代碼），
    /// 只在按「複製」時附上，不上畫面、不進日誌。catch 到例外請改用 <see cref="UnexpectedError"/>。
    /// 「發生未預期的錯誤」只給 <see cref="UnexpectedError"/> 用（0.10.66 起，<c>ErrorMessageConventionTests</c> 守門）：
    /// API 回失敗時直接顯示伺服器回的白話原因（<c>result.UserMessage()</c>），不要把它藏到 detail。
    /// 剛才失敗的 API 是伺服器錯誤（5xx）時，畫面上直接附追蹤碼（0.10.66 起，可用性報告 P3）；名稱重複這類業務拒絕不附。
    /// </summary>
    public static void Error(NotificationService notificationService, string description, string? detail = null)
    {
        var failure = traceCodeProvider();
        var showTraceCode = failure is { ServerError: true } && !description.Contains(failure.Value.Code, StringComparison.Ordinal);
        OpenCopyable(notificationService, SystemTitle, description, NotificationType.Error, LogLevel.Warning, showTraceCode: showTraceCode, detail: detail,
            traceCode: failure?.Code);
    }

    /// <summary>
    /// 未預期例外（catch 到並已 <c>LogError</c>）的錯誤通知：自動附上錯誤追蹤碼（LOG-10），
    /// 讓使用者複製或抄下來回報。「名稱重複」這類一般驗證訊息請用 <see cref="Error"/>，不附追蹤碼。
    ///
    /// 0.10.36 起這個例外也回報到伺服器的系統例外紀錄（<see cref="UseErrorCapture"/>，來源「瀏覽器」），
    /// 追蹤碼是這次回報的碼；之前附的是「最近一次失敗的 API」的碼，前端程式自己的錯誤在伺服器查不到。
    ///
    /// <paramref name="exception"/> 必填（0.9.130 起）：管理員（或 <c>ExceptionDetailPolicy</c> 允許時）按「複製」會附上
    /// 完整的 <c>exception.ToString()</c>（類型、訊息、內層例外、堆疊）。畫面與這筆通知日誌都不含它 ——
    /// 例外本身已由呼叫端的 <c>LogError(ex, …)</c> 記錄。
    /// </summary>
    public static void UnexpectedError(NotificationService notificationService, string description, Exception exception)
        => OpenCopyable(notificationService, SystemTitle, description, NotificationType.Error, LogLevel.Error, showTraceCode: true, detail: exception.ToString(),
            traceCode: errorCapture(exception));

    /// <summary>
    /// 進行中或純資訊性的訊息（例如「正在送出，請稍候」）。
    ///
    /// 藍色資訊圖示：「正在處理中」配上橘色警告圖示會讓人以為出了問題，配上綠色又像已經完成。
    /// 與 <see cref="Success"/> 一樣顯示在 <see cref="ToastHost"/>（0.10.62 起；例如「沒有任何變更，未進行儲存。」正好在關窗時跳出）；沒有提示卡時改用 AntDesign 通知。
    /// </summary>
    public static void Info(NotificationService notificationService, string description)
    {
        if (!ToastHost.TryShow(notificationService, ToastKind.Info, description))
        {
            Open(notificationService, BuildConfig(SystemTitle, description, NotificationType.Info));
        }
    }

    /// <summary>
    /// 表單驗證失敗。標題與一般系統訊息區隔，讓使用者知道是自己的輸入有問題。
    /// </summary>
    public static void ValidationError(NotificationService notificationService, string description)
        => OpenCopyable(notificationService, ValidationTitle, description, NotificationType.Error, LogLevel.Warning);

    /// <summary>
    /// 表單送出時的欄位驗證失敗（0.10.66 起，可用性報告 P3）：不論錯幾個欄位只跳一則 ——
    /// 一個欄位錯就顯示那一句，兩個以上顯示「有 N 個欄位需要修正」，各欄位的原因已經寫在欄位下方。
    /// 不要在迴圈裡逐筆呼叫 <see cref="ValidationError"/>（五個欄位錯會疊五張不會自動關的通知，<c>ErrorMessageConventionTests</c> 守門）。
    /// </summary>
    public static void ValidationErrors(NotificationService notificationService, IReadOnlyCollection<string> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        ValidationError(notificationService, errors.Count == 1 ? errors.First() : ValidationSummary(errors.Count));
    }

    internal static string ValidationSummary(int count) => $"有 {count} 個欄位需要修正，請看欄位下方的紅字。";

    private static void OpenCopyable(
        NotificationService notificationService,
        string title,
        string description,
        NotificationType notificationType,
        LogLevel logLevel,
        bool showTraceCode = false,
        string? detail = null,
        string? traceCode = null)
    {
        // 在呼叫當下寫：這時 ScopeContext 裡是這次互動的追蹤碼，日誌的 TraceId 欄位才對得上。
        logger.Log(logLevel, "Notification shown to user. Title={Title}, Kind={NotificationKind}, Text={NotificationText}",
            title, notificationType, description);

        traceCode ??= traceCodeProvider()?.Code;
        Open(notificationService, BuildCopyableConfig(title, description, notificationType, traceCode, DateTime.Now, showTraceCode, detail));
    }

    internal static NotificationConfig BuildConfig(string title, string description, NotificationType notificationType)
        => new()
        {
            Message = title,
            Description = description,
            NotificationType = notificationType,
            Placement = NotificationPlacement.BottomRight
        };

    /// <summary>有「複製」按鈕的版本：Duration = 0（不自動關閉），否則使用者還沒按到複製通知就消失了。</summary>
    internal static NotificationConfig BuildCopyableConfig(
        string title,
        string description,
        NotificationType notificationType,
        string? traceCode,
        DateTime occurredAt,
        bool showTraceCode,
        string? detail = null)
    {
        var shown = showTraceCode ? description + TraceCodeText.Suffix(traceCode) : description;
        var config = BuildConfig(title, shown, notificationType);
        config.Duration = 0;

        // 每則通知一個 key：AntDesign 重繪通知清單時，「已複製」的狀態不會跑到別則通知的按鈕上。
        var key = Guid.NewGuid();
        config.Btn = builder =>
        {
            builder.OpenComponent<ToastCopyButton>(0);
            builder.SetKey(key);
            builder.AddComponentParameter(1, nameof(ToastCopyButton.Title), title);
            builder.AddComponentParameter(2, nameof(ToastCopyButton.Description), description);
            builder.AddComponentParameter(3, nameof(ToastCopyButton.TraceCode), traceCode);
            builder.AddComponentParameter(4, nameof(ToastCopyButton.OccurredAt), occurredAt);
            builder.AddComponentParameter(5, nameof(ToastCopyButton.Detail), detail);
            builder.CloseComponent();
        };

        return config;
    }

    private static void Open(NotificationService notificationService, NotificationConfig config)
        => _ = notificationService.Open(config);
}
