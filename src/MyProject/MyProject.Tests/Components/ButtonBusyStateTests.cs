using Bunit;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 列與工具列按鈕的「處理中」（0.10.65 起，可用性報告 P1）：處理完之前再按不會再執行一次；
/// 超過 <see cref="ButtonBusyState.DelayMilliseconds"/> 才轉圈並停用；處理完恢復；很快的動作不轉圈。
/// </summary>
public sealed class ButtonBusyStateTests : ComponentTestBase
{
    [Fact]
    public async Task CrudActionButton_ShouldIgnoreRepeatClicks_AndSpinUntilTheActionFinishes()
    {
        var finish = new TaskCompletionSource();
        var clicked = 0;
        var cut = Render<CrudActionButton>(parameters => parameters
            .Add(p => p.Title, "刪除")
            .Add(p => p.Icon, "delete")
            .Add(p => p.OnClick, async () =>
            {
                clicked++;
                await finish.Task;
            }));

        cut.Find("button.crud-action-button").Click();
        cut.Find("button.crud-action-button").Click();
        Assert.Equal(1, clicked);

        cut.WaitForAssertion(() =>
        {
            var button = cut.Find("button.crud-action-button");
            Assert.True(button.ClassList.Contains("is-busy"));
            Assert.True(button.HasAttribute("disabled"));
            Assert.NotNull(button.QuerySelector(".action-busy-spinner"));
        }, TimeSpan.FromSeconds(5));

        await cut.InvokeAsync(finish.SetResult);

        cut.WaitForAssertion(() =>
        {
            var button = cut.Find("button.crud-action-button");
            Assert.False(button.ClassList.Contains("is-busy"));
            Assert.False(button.HasAttribute("disabled"));
            Assert.Null(button.QuerySelector(".action-busy-spinner"));
        }, TimeSpan.FromSeconds(5));

        cut.Find("button.crud-action-button").Click();
        Assert.Equal(2, clicked);
    }

    [Fact]
    public async Task ToolbarIconButton_ShouldIgnoreRepeatClicks_AndSpinUntilTheActionFinishes()
    {
        var finish = new TaskCompletionSource();
        var clicked = 0;
        var cut = Render<ToolbarIconButton>(parameters => parameters
            .Add(p => p.Title, "清空全部紀錄")
            .Add(p => p.Icon, "delete_forever")
            .Add(p => p.OnClick, async () =>
            {
                clicked++;
                await finish.Task;
            }));

        cut.Find("button.toolbar-icon-button").Click();
        cut.Find("button.toolbar-icon-button").Click();
        Assert.Equal(1, clicked);

        cut.WaitForAssertion(() =>
        {
            var button = cut.Find("button.toolbar-icon-button");
            Assert.True(button.ClassList.Contains("is-busy"));
            Assert.True(button.HasAttribute("disabled"));
        }, TimeSpan.FromSeconds(5));

        await cut.InvokeAsync(finish.SetResult);

        cut.WaitForAssertion(() => Assert.False(cut.Find("button.toolbar-icon-button").HasAttribute("disabled")), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task QuickAction_ShouldNotShowTheSpinner()
    {
        var cut = Render<CrudActionButton>(parameters => parameters
            .Add(p => p.Title, "修改")
            .Add(p => p.Icon, "edit")
            .Add(p => p.OnClick, () => { }));

        cut.Find("button.crud-action-button").Click();
        await Task.Delay(ButtonBusyState.DelayMilliseconds + 200);

        var button = cut.Find("button.crud-action-button");
        Assert.False(button.ClassList.Contains("is-busy"));
        Assert.False(button.HasAttribute("disabled"));
    }

    [Fact]
    public async Task FailingAction_ShouldStillReleaseTheButton()
    {
        var state = new ButtonBusyState();

        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RunAsync(() => throw new InvalidOperationException(), () => Task.CompletedTask));

        Assert.False(state.IsRunning);
        Assert.False(state.ShowBusy);
    }
}
