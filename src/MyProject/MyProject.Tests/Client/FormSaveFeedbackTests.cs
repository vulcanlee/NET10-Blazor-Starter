using MyProject.Web.Client.Commons;

namespace MyProject.Tests.Client;

/// <summary>
/// 對話窗存檔的回饋（0.10.62 起，使用者 2026/12/12 決定）：儲存中轉圈、成功直接關窗（結果看右下角提示卡）、
/// 清單上剛存的那一列淡綠色約 3 秒（<see cref="FormSaveFeedback"/>）。
/// </summary>
public sealed class FormSaveFeedbackTests
{
    [Fact]
    public async Task WhileSavingAsync_ShouldSpinOnlyDuringTheRequest_AndRedrawFirst()
    {
        var feedback = new FormSaveFeedback();
        var savingWhenRedrawn = false;
        var savingDuringRequest = false;

        var result = await feedback.WhileSavingAsync(
            () => savingWhenRedrawn = feedback.IsSaving,
            () => { savingDuringRequest = feedback.IsSaving; return Task.FromResult(42); });

        Assert.Equal(42, result);
        Assert.True(savingWhenRedrawn);
        Assert.True(savingDuringRequest);
        Assert.False(feedback.IsSaving);
    }

    [Fact]
    public async Task WhileSavingAsync_ShouldStopSpinning_WhenTheRequestThrows()
    {
        var feedback = new FormSaveFeedback();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            feedback.WhileSavingAsync<int>(() => { }, () => throw new InvalidOperationException("boom")));

        Assert.False(feedback.IsSaving);
    }

    [Fact]
    public void HighlightAsync_ShouldMarkOnlyThatRow_AndTheLatestSaveWins()
    {
        var feedback = new FormSaveFeedback();

        _ = feedback.HighlightAsync(7, () => Task.CompletedTask);
        Assert.Equal(FormSaveFeedback.HighlightRowClass, feedback.RowClass(7));
        Assert.Equal(string.Empty, feedback.RowClass(8));

        _ = feedback.HighlightAsync(8, () => Task.CompletedTask);
        Assert.Equal(string.Empty, feedback.RowClass(7));
        Assert.Equal(FormSaveFeedback.HighlightRowClass, feedback.RowClass(8));
    }

    [Fact]
    public void RowHighlightStyle_ShouldLiveInTheme_AndUseThePaletteVariable()
    {
        var theme = File.ReadAllText(Path.Combine(SourceTree.ClientWebRoot, "theme.css"));

        Assert.Contains($"tr.ant-table-row.{FormSaveFeedback.HighlightRowClass} > td", theme);
        Assert.Contains("--app-ok-flash:", theme);
        Assert.Contains("var(--app-ok-flash)", theme);
    }
}
