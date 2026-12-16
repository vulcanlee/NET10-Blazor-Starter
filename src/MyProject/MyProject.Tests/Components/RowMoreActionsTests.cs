using Bunit;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 清單每一列的「更多」選單（0.10.75 起，可用性報告 S4）。
/// 第一版把 title、aria-* 給了 AntDesign 的 Button，渲染時丟「沒有 title 這個屬性」，使用者管理整頁進錯誤畫面（實機才發現）：這裡至少要真的畫一次。
/// </summary>
public sealed class RowMoreActionsTests : ComponentTestBase
{
    [Fact]
    public void WithActions_ShouldRenderTheMoreTrigger()
    {
        var cut = Render<RowMoreActions>(parameters => parameters
            .Add(p => p.Actions, new RowMoreAction[]
            {
                new("解鎖", "lock_open", () => Task.CompletedTask, Show: false),
                new("刪除", "delete", () => Task.CompletedTask, Danger: true),
            }));

        var trigger = cut.Find("button.row-more-trigger");
        Assert.Equal("更多", trigger.GetAttribute("title"));
        Assert.Equal("更多", trigger.GetAttribute("aria-label"));
        Assert.Contains("crud-action-button", trigger.ClassList);
    }

    [Fact]
    public void WithoutAnyActionToShow_ShouldRenderNothing()
    {
        var cut = Render<RowMoreActions>(parameters => parameters
            .Add(p => p.Actions, new RowMoreAction[] { new("解鎖", "lock_open", () => Task.CompletedTask, Show: false) }));

        Assert.Empty(cut.FindAll("button"));
    }
}
