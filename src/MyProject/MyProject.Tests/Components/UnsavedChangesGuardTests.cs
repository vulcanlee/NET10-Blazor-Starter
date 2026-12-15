using AntDesign;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 換頁攔截（0.10.68 起，可用性報告 P2，使用者 2026/12/14 決定「站內換頁＋關分頁都攔」）：
/// 編輯視窗有未儲存的變更時，站內換頁先跳「尚有未儲存的變更」（<see cref="UnsavedChangesGuard"/>、<see cref="UnsavedChanges"/>）；
/// 關分頁時的瀏覽器提示問的是 <see cref="UnsavedChanges.HasUnsavedChanges"/>。
/// </summary>
public sealed class UnsavedChangesGuardTests : ComponentTestBase
{
    private const string Target = "http://localhost/other-page";

    public UnsavedChangesGuardTests()
    {
        Services.AddLogging();
        Services.AddScoped<UnsavedChanges>();
    }

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private UnsavedChanges Guard => Services.GetRequiredService<UnsavedChanges>();

    private (IRenderedComponent<AntContainer> Container, IRenderedComponent<UnsavedChangesGuard> Guard) RenderGuard(Func<bool> isDirty, Action onDiscard)
        => (Render<AntContainer>(), Render<UnsavedChangesGuard>(p => p.Add(x => x.IsDirty, isDirty).Add(x => x.OnDiscard, onDiscard)));

    [Fact]
    public void WhenNothingChanged_ShouldNavigateWithoutAsking()
    {
        var (container, _) = RenderGuard(() => false, () => { });

        Navigation.NavigateTo(Target);

        container.WaitForAssertion(() => Assert.Equal(Target, Navigation.Uri)); // 先補送欄位的 change（JS）才判斷，換頁是非同步完成的
        Assert.DoesNotContain("尚有未儲存的變更", container.Markup, StringComparison.Ordinal);
        Assert.False(Guard.HasUnsavedChanges());
    }

    [Fact]
    public void WhenDirty_KeepEditing_ShouldStayOnThePage()
    {
        var discarded = 0;
        var (container, _) = RenderGuard(() => true, () => discarded++);
        var before = Navigation.Uri;

        Navigation.NavigateTo(Target);

        var keepEditing = container.WaitForElement(".ant-modal-confirm .ant-btn:not(.ant-btn-dangerous)");
        Assert.Contains("尚有未儲存的變更", container.Markup, StringComparison.Ordinal);
        keepEditing.Click();

        container.WaitForAssertion(() => Assert.DoesNotContain("尚有未儲存的變更", container.Markup, StringComparison.Ordinal));
        Assert.Equal(before, Navigation.Uri);
        Assert.Equal(0, discarded);
    }

    [Fact]
    public void WhenDirty_Discard_ShouldCloseTheFormAndThenNavigate()
    {
        var discarded = 0;
        var (container, _) = RenderGuard(() => true, () => discarded++);

        Navigation.NavigateTo(Target);

        container.WaitForElement(".ant-modal-confirm .ant-btn-dangerous").Click();

        container.WaitForAssertion(() => Assert.Equal(Target, Navigation.Uri));
        Assert.Equal(1, discarded);
    }

    [Fact]
    public void BrowserUnloadPrompt_ShouldFollowTheDirtyState()
    {
        var dirty = false;
        RenderGuard(() => dirty, () => { });

        Assert.False(Guard.HasUnsavedChanges());
        dirty = true;
        Assert.True(Guard.HasUnsavedChanges());
    }

    [Fact]
    public void AllowLeave_ShouldLetAForcedNavigationThrough_ThenGuardAgain()
    {
        var (container, _) = RenderGuard(() => true, () => { });

        Guard.AllowLeave(); // 被強制登出、登入過期：不能讓使用者留在已失效的頁面
        Assert.False(Guard.HasUnsavedChanges());
        Navigation.NavigateTo(Target);

        Assert.Equal(Target, Navigation.Uri);
        Assert.DoesNotContain("尚有未儲存的變更", container.Markup, StringComparison.Ordinal);
        Assert.True(Guard.HasUnsavedChanges(), "換頁完成後要恢復攔截");
    }

    [Fact]
    public void AfterThePageIsGone_ShouldNotGuardAnymore()
    {
        var (container, guard) = RenderGuard(() => true, () => { });

        guard.Instance.Dispose();
        Navigation.NavigateTo(Target);

        Assert.Equal(Target, Navigation.Uri);
        Assert.DoesNotContain("尚有未儲存的變更", container.Markup, StringComparison.Ordinal);
        Assert.False(Guard.HasUnsavedChanges());
    }

    [Fact]
    public void WhenTheDirtyCheckFails_ShouldTreatItAsUnsaved()
    {
        RenderGuard(() => throw new InvalidOperationException("boom"), () => { });

        Assert.True(Guard.HasUnsavedChanges(), "判斷出錯時寧可多問一次，也不要靜默丟掉輸入");
    }
}
