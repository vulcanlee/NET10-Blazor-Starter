using MyProject.Web.Client.Layout;

namespace MyProject.Tests.Client;

/// <summary>公告橫幅每頁先顯示的則數（0.10.75 起，可用性報告 S4）：其餘收成「還有 N 則公告」。</summary>
public sealed class AnnouncementBannerTests
{
    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, false, 1)]
    [InlineData(2, false, 2)]
    [InlineData(5, false, 2)]
    [InlineData(5, true, 5)]
    public void Shown_ShouldCapAtMaxShown_UntilExpanded(int count, bool expanded, int expected)
    {
        var items = Enumerable.Range(1, count).ToList();

        var shown = ClientAnnouncementBanner.Shown(items, expanded).ToList();

        Assert.Equal(expected, shown.Count);
        Assert.Equal(items.Take(expected), shown);
    }

    [Fact]
    public void MaxShown_ShouldBeTwo()
        => Assert.Equal(2, ClientAnnouncementBanner.MaxShown);
}
