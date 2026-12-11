using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MyProject.Web.Client.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 載入體驗的共用元件（0.10.60 起，使用者 2026/12/11 決定）：延遲顯示、骨架屏、頂端細進度條、背景請求排除、對話窗的讀取狀態。
/// </summary>
public sealed class LoadingExperienceTests : ComponentTestBase
{
    private readonly ClientActivity activity = new();

    public LoadingExperienceTests()
    {
        Services.AddSingleton(activity);
    }

    // ---------- ClientActivity ----------

    [Fact]
    public void Activity_ShouldCountForegroundRequests_AndNotifyOnlyWhenBusyStateChanges()
    {
        var changes = 0;
        activity.Changed += () => changes++;

        var first = activity.Begin();
        var second = activity.Begin();
        Assert.True(activity.IsBusy);
        first!.Dispose();
        first.Dispose();
        Assert.True(activity.IsBusy);
        second!.Dispose();

        Assert.False(activity.IsBusy);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Activity_InsideABackgroundScope_ShouldNotCount_IncludingAsyncContinuations()
    {
        IDisposable? inside;
        using (ClientActivity.Background())
        {
            await Task.Yield();
            inside = activity.Begin();
        }

        Assert.Null(inside);
        Assert.False(activity.IsBusy);

        // 範圍結束後恢復成前景。
        using var after = activity.Begin();
        Assert.True(activity.IsBusy);
    }

    [Fact]
    public async Task Activity_LoopStartedInsideABackgroundScope_ShouldStayInBackground()
    {
        var gate = new TaskCompletionSource();
        IDisposable? fromLoop = null;
        Task loop;
        using (ClientActivity.Background())
        {
            loop = RunLoopAsync();
        }

        gate.SetResult();
        await loop;
        Assert.Null(fromLoop);

        async Task RunLoopAsync()
        {
            await gate.Task;
            fromLoop = activity.Begin();
        }
    }

    // ---------- DelayedContent ----------

    [Fact]
    public void DelayedContent_WithoutDelay_ShouldShowImmediately()
    {
        var cut = Render<DelayedContent>(p => p
            .Add(x => x.Delay, TimeSpan.Zero)
            .AddChildContent("<span class=\"inner\">骨架</span>"));

        Assert.NotNull(cut.Find(".inner"));
    }

    [Fact]
    public void DelayedContent_ShouldStayHiddenUntilTheDelayPasses()
    {
        var cut = Render<DelayedContent>(p => p
            .Add(x => x.Delay, TimeSpan.FromMilliseconds(150))
            .AddChildContent("<span class=\"inner\">骨架</span>"));

        Assert.Empty(cut.FindAll(".inner"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".inner")), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void DelayedContent_DefaultDelay_ShouldBe200Milliseconds()
        => Assert.Equal(TimeSpan.FromMilliseconds(200), DelayedContent.DefaultDelay);

    // ---------- 骨架 ----------

    [Fact]
    public void TableFirstLoad_ShouldOnlyGiveASkeletonBeforeTheFirstLoad()
    {
        Assert.NotNull(LoadingPlaceholders.TableFirstLoad(hasLoaded: false));
        Assert.Null(LoadingPlaceholders.TableFirstLoad(hasLoaded: true));
    }

    [Fact]
    public void TableSkeleton_ShouldRenderTheRequestedRowsAndColumns()
    {
        var cut = Render<TableSkeleton>(p => p.Add(x => x.Rows, 3).Add(x => x.Columns, 4));

        Assert.Equal(3, cut.FindAll(".app-skeleton-row").Count);
        Assert.Equal(12, cut.FindAll(".app-skeleton-bar").Count);
    }

    [Fact]
    public void ShellSkeleton_ShouldContainOnlyPlaceholders_NotTheRealShell()
    {
        var cut = Render<ShellSkeleton>(p => p.Add(x => x.Message, "正在確認登入狀態…"));

        // 還沒確認登入：不可以有真正版面的 class，也不可以有選單文字或使用者資料（PageAuthorizationTests 的閘門）。
        Assert.DoesNotContain("class=\"sidebar\"", cut.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("top-row", cut.Markup, StringComparison.Ordinal);
        Assert.Equal("正在確認登入狀態…", cut.Find(".visually-hidden").TextContent);
        Assert.Equal(string.Empty, cut.Find(".app-shell-skeleton-rail").TextContent.Trim());
    }

    // ---------- 對話窗 ----------

    [Fact]
    public void FormLoading_ShouldHideTheFormWhileLoading_AndShowItAfterwards()
    {
        var cut = Render<FormLoading>(p => p
            .Add(x => x.Loading, true)
            .AddChildContent("<form class=\"real-form\"></form>"));

        Assert.Empty(cut.FindAll(".real-form"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".app-skeleton-form")), TimeSpan.FromSeconds(5));

        cut.Render(p => p.Add(x => x.Loading, false));
        Assert.NotNull(cut.Find(".real-form"));
        Assert.Empty(cut.FindAll(".app-skeleton-form"));
    }

    [Fact]
    public void FormLoadGate_ShouldDropResultsOfALoadThatWasCancelledOrReplaced()
    {
        var gate = new FormLoadGate();

        var first = gate.Begin();
        Assert.True(gate.IsLoading);
        gate.Cancel();
        Assert.False(gate.IsCurrent(first));
        Assert.False(gate.IsLoading);

        var second = gate.Begin();
        var third = gate.Begin();
        gate.Complete(second);
        Assert.True(gate.IsLoading);
        Assert.True(gate.IsCurrent(third));
        gate.Complete(third);
        Assert.False(gate.IsLoading);
    }

    // ---------- 頂端進度條 ----------

    [Fact]
    public void TopProgress_ShouldAppearOnlyWhenAForegroundRequestOutlastsTheDelay()
    {
        var cut = Render<ClientTopProgress>(p => p.Add(x => x.Delay, TimeSpan.FromMilliseconds(100)));
        Assert.Empty(cut.FindAll(".app-top-progress"));

        var request = activity.Begin();
        Assert.Empty(cut.FindAll(".app-top-progress"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".app-top-progress")), TimeSpan.FromSeconds(5));

        request!.Dispose();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".app-top-progress")), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TopProgress_ShouldNotAppear_WhenTheRequestFinishesBeforeTheDelay()
    {
        var cut = Render<ClientTopProgress>(p => p.Add(x => x.Delay, TimeSpan.FromMilliseconds(300)));

        using (activity.Begin())
        {
            await Task.Delay(20);
        }

        await Task.Delay(500);
        Assert.Empty(cut.FindAll(".app-top-progress"));
    }
}
