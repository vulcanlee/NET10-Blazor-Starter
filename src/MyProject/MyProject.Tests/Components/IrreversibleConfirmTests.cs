using AntDesign;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// <see cref="ConfirmDialog.AskIrreversibleAsync"/>（0.10.67 起，可用性報告 P4）：做了就無法復原的動作，
/// 要在確認窗打出指定的字（永久刪除打名稱、清空與清理打「確認」）才能按「確定」。
/// </summary>
public sealed class IrreversibleConfirmTests : ComponentTestBase
{
    private const string OkSelector = ".ant-modal-confirm .ant-btn-dangerous";

    [Fact]
    public async Task OkButton_ShouldStayDisabled_UntilTheExactTextIsTyped()
    {
        var container = Render<AntContainer>();
        var pending = Ask("E2E 行銷");

        var input = container.WaitForElement(".typed-confirm-input");
        Assert.Equal("E2E 行銷", input.GetAttribute("data-required"));
        Assert.Contains("請輸入「", container.Markup, StringComparison.Ordinal);
        Assert.True(container.Find(OkSelector).HasAttribute("disabled"));

        input.Input("E2E 行");
        container.WaitForAssertion(() => Assert.True(container.Find(OkSelector).HasAttribute("disabled")));

        // 頭尾空白不算。
        container.Find(".typed-confirm-input").Input("  E2E 行銷 ");
        container.WaitForAssertion(() => Assert.False(container.Find(OkSelector).HasAttribute("disabled")));

        container.Find(OkSelector).Click();
        Assert.True(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task TypingThenDeleting_ShouldDisableTheButtonAgain()
    {
        var container = Render<AntContainer>();
        var pending = Ask(ConfirmDialog.ConfirmWord);

        container.WaitForElement(".typed-confirm-input").Input(ConfirmDialog.ConfirmWord);
        container.WaitForAssertion(() => Assert.False(container.Find(OkSelector).HasAttribute("disabled")));

        container.Find(".typed-confirm-input").Input("確");
        container.WaitForAssertion(() => Assert.True(container.Find(OkSelector).HasAttribute("disabled")));

        container.Find(".ant-modal-confirm .ant-btn:not(.ant-btn-dangerous)").Click();
        Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Cancel_ShouldReturnFalse()
    {
        var container = Render<AntContainer>();
        var pending = Ask("E2E 行銷");

        container.WaitForElement(".ant-modal-confirm .ant-btn:not(.ant-btn-dangerous)").Click();

        Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData("確認", "確認", true)]
    [InlineData(" 確認 ", "確認", true)]
    [InlineData("確", "確認", false)]
    [InlineData("e2e 行銷", "E2E 行銷", false)] // 大小寫要相同
    [InlineData("", "確認", false)]
    [InlineData("", "", false)] // 沒有指定要打的字時永遠不成立
    public void Matches_ShouldCompareTrimmedTextExactly(string typed, string required, bool expected)
        => Assert.Equal(expected, ConfirmDialog.Matches(typed, required));

    private Task<bool> Ask(string requiredText)
        => ConfirmDialog.AskIrreversibleAsync(
            Services.GetRequiredService<ModalService>(),
            "永久刪除",
            "永久刪除後無法復原。",
            "永久刪除",
            requiredText);
}
