using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Client;

/// <summary><see cref="DateRangeRules"/>（0.10.67 起，可用性報告 P4）：查詢頁的日期區間，結束不可早於開始。</summary>
public sealed class DateRangeRulesTests
{
    private static readonly DateTime Start = new(2026, 12, 10, 9, 0, 0);
    private static readonly DateTime End = new(2026, 12, 13, 18, 0, 0);

    [Fact]
    public void Pickers_ShouldDisableDaysOutsideTheOtherEnd_ByDay()
    {
        var startPicker = DateRangeRules.NotAfter(End);
        Assert.False(startPicker(new DateTime(2026, 12, 13, 23, 0, 0))); // 同一天可以選（時間由查詢時再檢查）
        Assert.True(startPicker(new DateTime(2026, 12, 14)));

        var endPicker = DateRangeRules.NotBefore(Start);
        Assert.False(endPicker(new DateTime(2026, 12, 10, 0, 0, 0)));
        Assert.True(endPicker(new DateTime(2026, 12, 9, 23, 59, 0)));
    }

    [Fact]
    public void Pickers_ShouldAllowEverything_WhenTheOtherEndIsEmpty()
    {
        Assert.False(DateRangeRules.NotAfter(null)(DateTime.MaxValue.Date));
        Assert.False(DateRangeRules.NotBefore(null)(DateTime.MinValue));
    }

    [Theory]
    [InlineData("2026-12-10 09:00", "2026-12-13 18:00", false)]
    [InlineData("2026-12-13 18:00", "2026-12-13 18:00", false)]
    [InlineData("2026-12-13 18:00", "2026-12-13 09:00", true)] // 同一天但時間顛倒：選擇器擋不到，查詢時擋
    [InlineData("2026-12-13", "2026-12-10", true)]
    [InlineData(null, "2026-12-10", false)]
    [InlineData("2026-12-13", null, false)]
    public void IsReversed_ShouldOnlyHoldWhenBothEndsAreSetAndBackwards(string? start, string? end, bool expected)
        => Assert.Equal(expected, DateRangeRules.IsReversed(Parse(start), Parse(end)));

    private static DateTime? Parse(string? text)
        => text is null ? null : DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
