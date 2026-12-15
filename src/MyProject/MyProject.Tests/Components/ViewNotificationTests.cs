using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AntDesign;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MyProject.Web.Components.Commons;
using MyProject.Web.Diagnostics;

namespace MyProject.Tests.Components;

/// <summary>
/// 右下角通知（0.9.129 起）：錯誤與真正的警告附「複製」按鈕、不自動關閉，並在顯示當下寫一筆日誌；
/// 成功（<see cref="ViewNotification.Success"/>，0.10.62 起綠色）、提醒（Warning）與 Info 自動關閉、不寫日誌。
///
/// 放進 <see cref="IntegrationHostCollection"/>：<see cref="ViewNotification"/> 的 logger 是行程層級的靜態欄位，
/// 啟動真實 host 的測試會把它換掉，平行執行時這裡收到的日誌就不準。
/// </summary>
[Collection(nameof(IntegrationHostCollection))]
public sealed class ViewNotificationTests : ComponentTestBase
{
    private static readonly DateTime OccurredAt = new(2026, 10, 19, 14, 3, 22);

    public ViewNotificationTests()
    {
        ToastCopyButtonTests.AddCopyServices(Services);
        // 正式環境由 Program.cs 設定（0.10.2 起 ViewNotification 放在 Client 專案，追蹤碼來源由主機提供）。
        ViewNotification.UseTraceCodeProvider(CurrentTraceCode);
    }

    [Fact]
    public void CopyText_ShouldListTitleTextTraceCodeTimeAndPage()
    {
        var text = ToastCopyText.Build("系統訊息", "名稱重複", "ABCD1234", OccurredAt, "https://host/Categories");

        Assert.Equal(
            string.Join(Environment.NewLine,
                "系統訊息",
                "名稱重複",
                "錯誤追蹤碼：ABCD1234",
                "時間：2026-10-19 14:03:22",
                "頁面：https://host/Categories"),
            text);
    }

    [Fact]
    public void CopyText_WithoutTraceCode_ShouldOmitThatLine()
    {
        var text = ToastCopyText.Build("系統訊息", "名稱重複", null, OccurredAt, "https://host/");

        Assert.DoesNotContain("錯誤追蹤碼", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CopyableConfig_ShouldNotAutoClose_AndRenderACopyButton()
    {
        var config = ViewNotification.BuildCopyableConfig("系統訊息", "名稱重複", NotificationType.Error, "ABCD1234", OccurredAt, showTraceCode: false);

        Assert.Equal(0, config.Duration);
        Assert.NotNull(config.Btn);
        Assert.Equal("複製", Render(config.Btn).Find("button.toast-copy-button").TextContent.Trim());
    }

    [Fact]
    public void CopyableConfig_ShowingTraceCode_ShouldAppendItToTheScreenTextOnly()
    {
        var config = ViewNotification.BuildCopyableConfig("系統訊息", "匯出失敗", NotificationType.Error, "ABCD1234", OccurredAt, showTraceCode: true);

        Assert.Equal("匯出失敗（錯誤追蹤碼：ABCD1234）", config.Description.AsT0);

        // 複製按鈕拿到的是原始內文，追蹤碼另起一行，不會出現兩次。
        var button = Render(config.Btn).FindComponent<ToastCopyButton>();
        Assert.Equal("匯出失敗", button.Instance.Description);
        Assert.Equal("ABCD1234", button.Instance.TraceCode);
    }

    [Fact]
    public void CopyText_WithDetail_ShouldAppendItAsTheLastBlock()
    {
        var text = ToastCopyText.Build("系統訊息", "匯出失敗", "ABCD1234", OccurredAt, "https://host/", "System.InvalidOperationException: boom");

        Assert.EndsWith(
            string.Join(Environment.NewLine,
                "頁面：https://host/",
                "",
                "----- 錯誤詳細資料開始 -----",
                "System.InvalidOperationException: boom",
                "----- 錯誤詳細資料結束 -----"),
            text);
    }

    [Fact]
    public void UnexpectedError_ShouldHandTheWholeExceptionToTheButton_ButNotToTheScreenOrTheLog()
    {
        var factory = new CapturingLoggerFactory();
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();
        Exception exception;
        try
        {
            throw new InvalidOperationException("boom", new TimeoutException("inner"));
        }
        catch (InvalidOperationException ex)
        {
            exception = ex;
        }

        ViewNotification.UseLoggerFactory(factory);
        try
        {
            ViewNotification.UnexpectedError(notificationService, "匯出失敗", exception);
        }
        finally
        {
            ViewNotification.UseLoggerFactory(NullLoggerFactory.Instance);
        }

        var button = container.WaitForComponent<ToastCopyButton>();
        Assert.Equal(exception.ToString(), button.Instance.Detail);
        Assert.Contains("System.TimeoutException: inner", button.Instance.Detail, StringComparison.Ordinal);
        Assert.Equal("匯出失敗", button.Instance.Description);
        Assert.DoesNotContain("InvalidOperationException", container.Find(".ant-notification-notice-description").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", Assert.Single(factory.Messages), StringComparison.Ordinal);
    }

    /// <summary>
    /// 0.10.36 起 UnexpectedError 的例外也回報到伺服器：通知上附的是這次回報的追蹤碼，
    /// 不是「最近一次失敗的 API」的碼（前端程式自己的錯誤，那個碼在伺服器查不到）。
    /// </summary>
    [Fact]
    public void UnexpectedError_ShouldReportTheException_AndShowItsOwnTraceCode()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();
        var reported = new List<Exception>();
        var exception = new InvalidOperationException("boom");
        ViewNotification.UseTraceCodeProvider(() => ("APIFAIL1", false));
        ViewNotification.UseErrorCapture(ex =>
        {
            reported.Add(ex);
            return "CAUGHT23";
        });
        try
        {
            ViewNotification.UnexpectedError(notificationService, "匯出失敗", exception);
            ViewNotification.Error(notificationService, "名稱重複");
        }
        finally
        {
            ViewNotification.UseErrorCapture(_ => null);
            ViewNotification.UseTraceCodeProvider(CurrentTraceCode);
        }

        Assert.Same(exception, Assert.Single(reported));   // 業務拒絕（Error）不回報
        var buttons = container.FindComponents<ToastCopyButton>();
        Assert.Contains(buttons, x => x.Instance.Description == "匯出失敗" && x.Instance.TraceCode == "CAUGHT23");
    }

    /// <summary>
    /// 可用性報告 P3（0.10.66 起）：剛才失敗的 API 是伺服器錯誤（5xx）時，錯誤通知直接把追蹤碼顯示在畫面上；
    /// 名稱重複這類業務拒絕（4xx）只放在「複製」內容；說明文字裡已經有同一個碼（伺服器自己附的）就不重複。
    /// </summary>
    [Theory]
    [InlineData(true, "讀取失敗", "讀取失敗（錯誤追蹤碼：SRV50001）")]
    [InlineData(false, "名稱重複", "名稱重複")]
    [InlineData(true, "匯出失敗（錯誤追蹤碼：SRV50001）", "匯出失敗（錯誤追蹤碼：SRV50001）")]
    public void Error_ShouldShowTheTraceCodeOnlyForServerErrors(bool serverError, string description, string expected)
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();
        ViewNotification.UseTraceCodeProvider(() => ("SRV50001", serverError));
        try
        {
            ViewNotification.Error(notificationService, description);
        }
        finally
        {
            ViewNotification.UseTraceCodeProvider(CurrentTraceCode);
        }

        container.WaitForAssertion(() =>
            Assert.Equal(expected, container.Find(".ant-notification-notice-description").TextContent.Trim()));
        Assert.Equal("SRV50001", container.FindComponent<ToastCopyButton>().Instance.TraceCode);
    }

    /// <summary>可用性報告 P3（0.10.66 起）：表單驗證失敗不論錯幾個欄位只跳一則（以前每個錯誤各一張、不會自動關）。</summary>
    [Fact]
    public void ValidationErrors_ShouldShowOneNotificationWhateverTheCount()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();

        ViewNotification.ValidationErrors(notificationService, []);
        Assert.Empty(container.FindAll(".ant-notification-notice"));

        ViewNotification.ValidationErrors(notificationService, ["請輸入名稱"]);
        container.WaitForAssertion(() => Assert.Single(container.FindAll(".ant-notification-notice")));
        Assert.Equal("請輸入名稱", container.Find(".ant-notification-notice-description").TextContent.Trim());

        ViewNotification.ValidationErrors(notificationService, ["請輸入名稱", "請選擇分類", "請輸入開始日期"]);
        container.WaitForAssertion(() => Assert.Equal(2, container.FindAll(".ant-notification-notice").Count));
        Assert.Contains(container.FindAll(".ant-notification-notice-description"),
            x => x.TextContent.Trim() == "有 3 個欄位需要修正，請看欄位下方的紅字。");
    }

    [Fact]
    public void PlainConfig_ShouldKeepTheDefaultDuration_AndHaveNoButton()
    {
        var config = ViewNotification.BuildConfig("系統訊息", "目前沒有可複製的日誌。", NotificationType.Warning);

        Assert.Null(config.Duration);
        Assert.Null(config.Btn);
    }

    /// <summary>
    /// 成功通知停留 8 秒（0.10.62 使用者實測）：存檔時視線在畫面中央的對話窗，
    /// 預設的 4.5 秒常常等到注意到右下角時已經快消失了。
    /// </summary>
    [Fact]
    public void SuccessConfig_ShouldBeGreen_StayLongerThanTheDefault_AndHaveNoButton()
    {
        var config = ViewNotification.BuildSuccessConfig("新增成功");

        Assert.Equal(NotificationType.Success, config.NotificationType);
        Assert.Equal(8, config.Duration);
        Assert.Equal(NotificationPlacement.BottomRight, config.Placement);
        Assert.Null(config.Btn);
    }

    /// <summary>
    /// 0.10.62 起成功訊息是綠色打勾（以前沿用橘色警告圖示，使用者會學到「橘色＝沒事」而忽略真正的警告）。
    /// </summary>
    [Fact]
    public void Success_ShouldShowTheGreenSuccessIcon_AndCloseByItself()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();

        ViewNotification.Success(notificationService, "新增成功");

        container.WaitForAssertion(() =>
            Assert.Equal("新增成功", container.Find(".ant-notification-notice-description").TextContent.Trim()));
        Assert.NotEmpty(container.FindAll(".ant-notification-notice-icon-success"));
        Assert.Empty(container.FindAll(".ant-notification-notice-icon-warning"));
        Assert.Empty(container.FindComponents<ToastCopyButton>());
    }

    [Fact]
    public void ShowingNotifications_ShouldLogErrorsAndCautions_ButNotSuccessOrInfo()
    {
        var factory = new CapturingLoggerFactory();
        var notificationService = Services.GetRequiredService<NotificationService>();
        ViewNotification.UseLoggerFactory(factory);
        try
        {
            ViewNotification.Success(notificationService, "新增成功");
            ViewNotification.Warning(notificationService, "目前沒有可複製的日誌。");
            ViewNotification.Info(notificationService, "正在送出");
            ViewNotification.Error(notificationService, "名稱重複");
            ViewNotification.UnexpectedError(notificationService, "匯出失敗", new InvalidOperationException("boom"));
            ViewNotification.ValidationError(notificationService, "請填寫名稱");
            ViewNotification.Caution(notificationService, "備份已經在執行中");
        }
        finally
        {
            ViewNotification.UseLoggerFactory(NullLoggerFactory.Instance);
        }

        Assert.Equal(
            [
                (LogLevel.Warning, "名稱重複"),
                (LogLevel.Error, "匯出失敗"),
                (LogLevel.Warning, "請填寫名稱"),
                (LogLevel.Warning, "備份已經在執行中"),
            ],
            factory.Entries.Select(entry => (entry.Level, entry.Text)).ToArray());
    }

    /// <summary>
    /// 繞過 <see cref="ViewNotification"/> 自己開通知，就沒有複製按鈕也不會寫日誌
    /// （0.9.129 之前變更密碼頁就是這樣）。
    /// </summary>
    [Fact]
    public void Notifications_ShouldOnlyBeOpenedThroughViewNotification()
    {
        var directOpen = new Regex(@"new\s+NotificationConfig\b|[Nn]otificationService\.Open\(", RegexOptions.Compiled);
        // 0.10.9 起畫面只在 Client（SourceTree.UiFiles）；之前只掃 MyProject.Web，M2 起搬到 Client 的畫面都沒被檢查。
        var files = SourceTree.UiFiles("*.cs").Concat(SourceTree.UiFiles("*.razor")).ToList();
        Assert.True(files.Count > 100, $"掃描到的畫面檔案太少（{files.Count}），掃描範圍可能錯了。");

        var violations = files
            .Where(path => Path.GetFileName(path) != "ViewNotification.cs")
            .Where(path => directOpen.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SourceTree.SourceRoot, path))
            .ToList();

        Assert.True(violations.Count == 0,
            "右下角通知一律透過 ViewNotification 開啟（才有複製按鈕與日誌）："
                + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    /// <summary>測試裡的追蹤碼來源：目前這次互動的碼，不當成伺服器錯誤（正式環境是 <c>ApiClient.TakeLastFailure</c>）。</summary>
    private static (string Code, bool ServerError)? CurrentTraceCode()
        => TraceCode.Current is { } code ? (code, false) : null;

    /// <summary>記下每一筆日誌的等級與通知內文（結構化參數 NotificationText）。</summary>
    private sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = new();

        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.FirstOrDefault(pair => pair.Key == "NotificationText").Value as string
                : null;
            Entries.Enqueue((logLevel, text ?? formatter(state, exception)));
            Messages.Enqueue(formatter(state, exception));
        }
    }
}
