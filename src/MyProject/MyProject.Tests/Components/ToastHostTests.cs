using System.Text.RegularExpressions;
using AntDesign;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 右下角會自動消失的提示卡（0.10.62 起，使用者 2026/12/12 決定）：AntDesign 通知的倒數從呼叫當下就開始，
/// 瀏覽器忙著重畫時卡片「很久才跳出、一下就消失」；改成整段生命週期是一個 CSS 動畫，畫出來才開始計時、滑鼠停在卡上暫停，
/// 動畫跑完（animationend）或按 ✕ 才移除。ViewNotification 的 Success（綠）、Info（藍）、Warning（橘）都顯示在這裡；
/// 錯誤與需要處理的警告仍是 AntDesign 通知（不自動關閉、可複製）。
/// </summary>
public sealed class ToastHostTests : ComponentTestBase
{
    public ToastHostTests()
    {
        // 錯誤通知（AntDesign）帶「複製」按鈕，需要它的服務。
        ToastCopyButtonTests.AddCopyServices(Services);
    }

    [Fact]
    public void Success_ShouldShowTheCustomCard_InsteadOfTheAntDesignNotification()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();
        var host = Render<ToastHost>();

        ViewNotification.Success(notificationService, "新增成功");

        host.WaitForAssertion(() => Assert.Equal("新增成功", host.Find(".app-toast-text").TextContent.Trim()));
        Assert.Equal("系統訊息", host.Find(".app-toast-title").TextContent.Trim());
        Assert.Contains("app-toast-success", host.Find(".app-toast").ClassName);
        Assert.Contains($"animation-duration: {ToastHost.DurationSeconds}s", host.Find(".app-toast").GetAttribute("style"));
        Assert.Empty(container.FindAll(".ant-notification-notice"));
    }

    [Fact]
    public void InfoAndWarning_ShouldUseTheCard_WithTheirOwnColour_ButErrorsStayAntDesign()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var container = Render<AntContainer>();
        var host = Render<ToastHost>();

        ViewNotification.Info(notificationService, "沒有任何變更，未進行儲存。");
        ViewNotification.Warning(notificationService, "目前沒有可複製的日誌。");
        ViewNotification.Error(notificationService, "名稱重複");

        host.WaitForAssertion(() => Assert.Equal(2, host.FindAll(".app-toast").Count));
        Assert.Contains("app-toast-info", host.FindAll(".app-toast")[0].ClassName);
        Assert.Contains("app-toast-warning", host.FindAll(".app-toast")[1].ClassName);
        container.WaitForAssertion(() => Assert.Single(container.FindAll(".ant-notification-notice")));
        Assert.NotEmpty(container.FindAll(".ant-notification-notice-icon-error"));
    }

    [Fact]
    public void Card_ShouldBeRemoved_WhenItsAnimationEnds_OrTheCloseButtonIsClicked()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var host = Render<ToastHost>();
        ViewNotification.Success(notificationService, "新增成功");
        ViewNotification.Success(notificationService, "修改成功");
        host.WaitForAssertion(() => Assert.Equal(2, host.FindAll(".app-toast").Count));

        host.Find(".app-toast").TriggerEvent("onanimationend", EventArgs.Empty);
        host.WaitForAssertion(() => Assert.Equal("修改成功", host.Find(".app-toast-text").TextContent.Trim()));

        host.Find(".app-toast-close").Click();
        host.WaitForAssertion(() => Assert.Empty(host.FindAll(".app-toast")));
    }

    [Fact]
    public void Cards_ShouldBeCapped_DroppingTheOldest()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var host = Render<ToastHost>();

        for (var i = 1; i <= ToastHost.MaxToasts + 2; i++)
        {
            ViewNotification.Success(notificationService, $"第 {i} 則");
        }

        host.WaitForAssertion(() => Assert.Equal(ToastHost.MaxToasts, host.FindAll(".app-toast").Count));
        Assert.Equal("第 3 則", host.Find(".app-toast-text").TextContent.Trim());
    }

    [Fact]
    public async Task WithoutTheHost_SuccessShouldFallBackToTheGreenAntDesignNotification()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        Render<ToastHost>();
        await DisposeComponentsAsync();
        var container = Render<AntContainer>();

        ViewNotification.Success(notificationService, "新增成功");

        container.WaitForAssertion(() => Assert.NotEmpty(container.FindAll(".ant-notification-notice-icon-success")));
    }

    /// <summary>刪除後的「復原」（0.10.70 起，可用性報告 S6，使用者 2026/12/15 決定）：綠色卡多一個按鈕、停留 15 秒，按下執行一次後移除卡片。</summary>
    [Fact]
    public void Deleted_ShouldShowAnUndoButton_StayLonger_AndRunTheActionOnce()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var host = Render<ToastHost>();
        var release = new TaskCompletionSource();
        var runs = 0;

        ViewNotification.Deleted(notificationService, "已刪除「研發」", async () =>
        {
            runs++;
            await release.Task;
        });

        host.WaitForAssertion(() => Assert.Equal("復原", host.Find(".app-toast-action").TextContent.Trim()));
        Assert.Contains("app-toast-success", host.Find(".app-toast").ClassName);
        Assert.Contains($"animation-duration: {ToastHost.UndoDurationSeconds}s", host.Find(".app-toast").GetAttribute("style"));

        host.Find(".app-toast-action").Click();
        host.WaitForAssertion(() => Assert.Equal("復原中…", host.Find(".app-toast-action").TextContent.Trim()));
        Assert.True(host.Find(".app-toast-action").HasAttribute("disabled"));
        host.Find(".app-toast-action").Click();

        host.InvokeAsync(release.SetResult);
        host.WaitForAssertion(() => Assert.Empty(host.FindAll(".app-toast")));
        Assert.Equal(1, runs);
    }

    [Fact]
    public void Navigation_ShouldDropCardsWithAnAction_ButKeepPlainOnes()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        var host = Render<ToastHost>();
        ViewNotification.Deleted(notificationService, "已刪除「研發」", () => Task.CompletedTask);
        ViewNotification.Success(notificationService, "修改成功");
        host.WaitForAssertion(() => Assert.Equal(2, host.FindAll(".app-toast").Count));

        Services.GetRequiredService<NavigationManager>().NavigateTo("/Team");

        host.WaitForAssertion(() => Assert.Equal("修改成功", host.Find(".app-toast-text").TextContent.Trim()));
        Assert.Empty(host.FindAll(".app-toast-action"));
    }

    /// <summary>清單條件寫進網址（0.10.71 起，ListQueryNavigator）只改查詢字串：刪除後換頁碼、排序，「復原」卡要還在。</summary>
    [Fact]
    public void QueryStringOnlyChange_ShouldKeepTheUndoCard()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/categories");
        var notificationService = Services.GetRequiredService<NotificationService>();
        var host = Render<ToastHost>();
        ViewNotification.Deleted(notificationService, "已刪除「研發」", () => Task.CompletedTask);
        host.WaitForAssertion(() => Assert.Single(host.FindAll(".app-toast-action")));

        navigation.NavigateTo("/categories?page=2&sort=Name&dir=asc", replace: true);
        Assert.Single(host.FindAll(".app-toast-action"));

        navigation.NavigateTo("/teams");
        host.WaitForAssertion(() => Assert.Empty(host.FindAll(".app-toast-action")));
    }

    [Fact]
    public async Task WithoutTheHost_DeletedShouldFallBackToAPlainSuccessNotification()
    {
        var notificationService = Services.GetRequiredService<NotificationService>();
        Render<ToastHost>();
        await DisposeComponentsAsync();
        var container = Render<AntContainer>();

        ViewNotification.Deleted(notificationService, "已刪除「研發」", () => Task.CompletedTask);

        container.WaitForAssertion(() => Assert.NotEmpty(container.FindAll(".ant-notification-notice-icon-success")));
        Assert.DoesNotContain("復原", container.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Styles_ShouldPauseOnHover_KeepTheCountdownInCss_AndUseThePalette()
    {
        var css = File.ReadAllText(SourceTree.UiFile("Commons/ToastHost.razor.css"));

        Assert.Matches(@"\.app-toast:hover\s*\{\s*animation-play-state:\s*paused;", css);
        Assert.Contains("animation-fill-mode: both;", css);
        Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b", css);
        foreach (var kind in new[] { "success", "info", "warning" })
        {
            Assert.Contains($".app-toast-{kind} {{", css);
        }
    }

    [Fact]
    public void Host_ShouldBeMountedOnceInTheRootComponent_AndTheEventDeclarationKeepsItsName()
    {
        var routes = File.ReadAllText(SourceTree.UiFile("ClientRoutes.razor"));
        var handlers = File.ReadAllText(SourceTree.UiFile("Commons/EventHandlers.cs"));

        Assert.Single(Regex.Matches(routes, @"<ToastHost\s*/>"));
        // Razor 編譯器只從名為 EventHandlers 的類別讀 [EventHandler]；改名後 @onanimationend 會被原樣輸出，卡片永遠不會移除。
        Assert.Contains("public static class EventHandlers", handlers);
        Assert.Contains("\"onanimationend\"", handlers);
    }
}
