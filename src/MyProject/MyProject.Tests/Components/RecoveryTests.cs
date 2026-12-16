using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntDesign;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MyProject.Business.Factories;
using MyProject.Dtos.Auths;
using MyProject.Dtos.Commons;
using MyProject.Models.Systems;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Views.Profiles;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 關鍵時刻的退路（0.10.70 起，可用性報告 S6，使用者 2026/12/15 決定）：
/// 刪除後的「復原」（<see cref="DeleteUndo"/>）、批次刪除的進度與「停止」（<see cref="BatchDeleteButton"/>）、
/// 兩步驟驗證的備用碼複製與下載、取消設定與必須設定時的「先登出」（<see cref="TwoFactorSetupView"/>）。
/// 實機另以臨時腳本驗證（見 docs/changelog/2026-12-15-關鍵時刻的退路.md）。
/// </summary>
public sealed class RecoveryTests : ComponentTestBase
{
    private readonly FakeHandler handler = new();

    public RecoveryTests()
    {
        ToastCopyButtonTests.AddCopyServices(Services);
        Services.AddSingleton(sp =>
        {
            var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
            return new ClientSession(http, new TokenStore(sp.GetRequiredService<IJSRuntime>()), sp.GetRequiredService<NavigationManager>(), NullLogger<ClientSession>.Instance);
        });
        Services.AddSingleton(sp =>
        {
            var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
            return new ApiClient(http, sp.GetRequiredService<ClientSession>(), sp.GetRequiredService<NavigationManager>(), NullLogger<ApiClient>.Instance);
        });
    }

    [Fact]
    public async Task Undo_ShouldRestoreEachDeletedRecord_ThenSayHowMany_AndReload()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var host = Render<ToastHost>();
        var restored = new List<int>();
        var reloads = 0;

        var undo = DeleteUndo.For([3, 5], id =>
        {
            restored.Add(id);
            return Task.FromResult(VerifyRecordResultFactory.Build(true));
        }, () => { reloads++; return Task.CompletedTask; }, notificationService, NullLogger.Instance);
        await host.InvokeAsync(undo);

        Assert.Equal([3, 5], restored);
        Assert.Equal(1, reloads);
        host.WaitForAssertion(() => Assert.Equal("已復原 2 筆", host.Find(".app-toast-text").TextContent.Trim()));
    }

    [Fact]
    public async Task Undo_WhenARecordCannotBeRestored_ShouldShowTheReason_AndStillReload()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();
        var reloads = 0;

        var undo = DeleteUndo.For([3, 5], id => Task.FromResult(id == 5
            ? VerifyRecordResultFactory.Build(false, "名稱已被其他分類使用")
            : VerifyRecordResultFactory.Build(true)), () => { reloads++; return Task.CompletedTask; }, notificationService, NullLogger.Instance);
        await container.InvokeAsync(undo);

        Assert.Equal(1, reloads);
        container.WaitForAssertion(() => Assert.Contains("已復原 1 筆，1 筆無法復原：", container.Markup, StringComparison.Ordinal));
        Assert.Contains("・名稱已被其他分類使用", container.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void BatchDeleteButton_ShouldShowTheCount_ThenProgressAndStop_WhileRunning()
    {
        var progress = new BatchDeleteProgress();
        var clicks = 0;
        var cut = Render<BatchDeleteButton>(p => p
            .Add(x => x.Count, 12)
            .Add(x => x.Progress, progress)
            .Add(x => x.OnClick, () => clicks++));

        Assert.Equal("刪除選取（12）", Text(cut.Find("button")));
        cut.Find("button").Click();
        Assert.Equal(1, clicks);

        cut.InvokeAsync(() => StartAndAdvance(progress, total: 12, done: 3));
        cut.WaitForAssertion(() => Assert.Equal("刪除中3／12", Text(cut.Find(".batch-delete-progress"))));
        Assert.Equal("停止", Text(cut.Find(".batch-delete-stop")));

        cut.Find(".batch-delete-stop").Click();
        cut.WaitForAssertion(() => Assert.Equal("停止中…", Text(cut.Find(".batch-delete-stop"))));
        Assert.True(progress.IsStopRequested);
        Assert.True(cut.Find(".batch-delete-stop").HasAttribute("disabled"));

        cut.InvokeAsync(progress.Finish);
        cut.WaitForAssertion(() => Assert.Equal("刪除選取（12）", Text(cut.Find("button"))));
    }

    [Fact]
    public void Required_NotYetSetUp_ShouldOfferSignOutOnThePage_AndEnrollmentCanBeCancelled()
    {
        handler.Status = new TwoFactorSetupStatusDto { Account = "alice", HasLocalPassword = true, IsRequired = true };
        // AntDesign 的 Alert 畫完後用 JS 量自己的大小（測試沒有瀏覽器，Loose 模式回 null 會讓它丟例外）。
        JSInterop.Setup<AntDesign.JsInterop.HtmlElement>("AntDesign.interop.domInfoHelper.getInfo", _ => true).SetResult(new AntDesign.JsInterop.HtmlElement());
        Render<AntContainer>();
        var cut = Render<TwoFactorSetupView>();

        cut.WaitForAssertion(() => Assert.NotNull(Button(cut, "先登出")));
        Button(cut, "開始設定")!.Click();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("img.tfa-qr")));

        Button(cut, "取消設定")!.Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("img.tfa-qr")));
        Assert.NotNull(Button(cut, "開始設定"));
        Assert.Equal(1, handler.Requests.Count(path => path.EndsWith("/start", StringComparison.Ordinal)));
    }

    [Fact]
    public void NotRequired_ShouldNotShowSignOutOnThePage()
    {
        handler.Status = new TwoFactorSetupStatusDto { Account = "alice", HasLocalPassword = true };
        var cut = Render<TwoFactorSetupView>();

        cut.WaitForAssertion(() => Assert.NotNull(Button(cut, "開始設定")));
        Assert.Null(Button(cut, "先登出"));
    }

    [Fact]
    public void BackupCodes_CanBeCopied_AndDownloaded()
    {
        handler.Status = new TwoFactorSetupStatusDto { Account = "alice", HasLocalPassword = true, IsEnabled = true, RemainingBackupCodes = 2 };
        var copy = JSInterop.Setup<bool>("appClipboard.copyText", _ => true);
        copy.SetResult(true);
        var cut = Render<TwoFactorSetupView>();
        cut.WaitForAssertion(() => Assert.NotNull(Button(cut, "重新產生")));

        Button(cut, "重新產生")!.Click();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".tfa-codes li").Count));
        Assert.Contains("請複製或下載保存", cut.Markup, StringComparison.Ordinal);

        Button(cut, "複製全部")!.Click();
        cut.WaitForAssertion(() => Assert.Single(JSInterop.Invocations["appClipboard.copyText"]));
        Assert.Equal("1111-2222\n3333-4444", JSInterop.Invocations["appClipboard.copyText"][0].Arguments[0]);

        Button(cut, "下載文字檔")!.Click();
        cut.WaitForAssertion(() => Assert.Single(JSInterop.Invocations["appFileDownload.downloadFromStream"]));
        var fileName = (string)JSInterop.Invocations["appFileDownload.downloadFromStream"][0].Arguments[0]!;
        Assert.Matches(@"^備用碼-alice-\d{4}-\d{2}-\d{2}\.txt$", fileName);
    }

    [Fact]
    public void BackupCodesFile_ShouldNameTheSiteAndAccount_ThenListEveryCode()
    {
        var now = new DateTime(2026, 12, 15, 14, 30, 0);

        var text = TwoFactorSetupView.BuildBackupCodesFile("alice", ["1111-2222", "3333-4444"], now, "https://erp.example/");

        Assert.Equal("備用碼-alice-2026-12-15.txt", TwoFactorSetupView.BackupCodesFileName("alice", now));
        Assert.StartsWith("兩步驟驗證備用碼\r\n網站：https://erp.example/\r\n帳號：alice\r\n產生時間：2026-12-15 14:30\r\n", text, StringComparison.Ordinal);
        Assert.EndsWith("\r\n1111-2222\r\n3333-4444\r\n", text, StringComparison.Ordinal);
    }

    private static void StartAndAdvance(BatchDeleteProgress progress, int total, int done)
    {
        // Start／Advance 由 BatchDelete.RunAsync 呼叫；這裡模擬刪到第 done 筆。
        progress.Start(total);
        for (var i = 0; i < done; i++)
        {
            progress.Advance();
        }
    }

    /// <summary>AntDesign 會在兩個中文字的按鈕中間加空白（畫面上是「停 止」），比對前拿掉所有空白。</summary>
    private static string Text(AngleSharp.Dom.IElement element) => Regex.Replace(element.TextContent, @"\s+", string.Empty);

    private static AngleSharp.Dom.IElement? Button(IRenderedComponent<TwoFactorSetupView> cut, string label)
        => cut.FindAll("button").FirstOrDefault(button => Text(button) == label);

    /// <summary>假的兩步驟驗證設定 API。</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        public TwoFactorSetupStatusDto Status { get; set; } = new();

        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimEnd('/');
            Requests.Add(path);
            const string Base = "/api/v1/Auth/two-factor/setup";
            return Task.FromResult(path switch
            {
                Base => Json(ApiResult<TwoFactorSetupStatusDto>.SuccessResult(Status)),
                Base + "/start" => Json(ApiResult<TwoFactorSetupStartDto>.SuccessResult(new TwoFactorSetupStartDto
                {
                    SetupTicket = "ticket",
                    QrDataUri = "data:image/png;base64,AA==",
                    Secret = "ABCDEFGHIJKLMNOP",
                })),
                Base + "/backup-codes" => Json(ApiResult<TwoFactorBackupCodesDto>.SuccessResult(new TwoFactorBackupCodesDto { BackupCodes = ["1111-2222", "3333-4444"] })),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            });
        }

        private static HttpResponseMessage Json<T>(ApiResult<T> body)
            => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }
}
