using MyProject.Web.Components.Commons;
using MyProject.Web.Diagnostics;

namespace MyProject.Tests.Client;

/// <summary>技術值的白話說法（0.10.73 起，可用性報告 S3）：排程時間、日誌等級、執行環境、運作時間、AI 呼叫類型。</summary>
public sealed class PlainTermsTests
{
    [Theory]
    [InlineData("0 3 * * *", "每天 03:00")]
    [InlineData("30 3 * * *", "每天 03:30")]
    [InlineData(" 0  8 * * * ", "每天 08:00")]
    [InlineData("0 7 * * 1", "每週一 07:00")]
    [InlineData("0 7 * * 0", "每週日 07:00")]
    [InlineData("0 7 * * 7", "每週日 07:00")]
    [InlineData("0 7 * * 1,3,5", "每週一、三、五 07:00")]
    [InlineData("0 9 * * 1-5", "每週一到週五 09:00")]
    [InlineData("0 7 1 * *", "每月 1 日 07:00")]
    [InlineData("15 * * * *", "每小時第 15 分")]
    [InlineData("*/5 * * * *", "每 5 分鐘")]
    [InlineData("0 */6 * * *", "每 6 小時（第 0 分）")]
    public void CronText_ShouldDescribeCommonSchedules(string cron, string expected)
    {
        Assert.Equal(expected, CronText.Describe(cron));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("0 3 * *")]
    [InlineData("0 3 * * * *")]
    [InlineData("0 3 * 1 *")]
    [InlineData("0 3 1 * 1")]
    [InlineData("0 8,20 * * *")]
    [InlineData("0 25 * * *")]
    [InlineData("60 3 * * *")]
    [InlineData("0 3 * * 8")]
    [InlineData("0 3 * * 5-1")]
    [InlineData("0 3 L * *")]
    public void CronText_ShouldNotGuessUnknownSchedules(string? cron)
    {
        Assert.Equal(CronText.Custom, CronText.Describe(cron));
    }

    [Theory]
    [InlineData(LogLevelRank.Trace, "追蹤（TRACE）")]
    [InlineData(LogLevelRank.Debug, "偵錯（DEBUG）")]
    [InlineData(LogLevelRank.Info, "資訊（INFO）")]
    [InlineData(LogLevelRank.Warn, "警告（WARN）")]
    [InlineData(LogLevelRank.Error, "錯誤（ERROR）")]
    [InlineData(LogLevelRank.Fatal, "嚴重錯誤（FATAL）")]
    public void LogLevel_ShouldBeChineseFirstWithTheOriginalInParentheses(LogLevelRank rank, string expected)
    {
        Assert.Equal(expected, LogLevelRankHelper.ToDisplayText(rank));
        Assert.Equal(expected, LogLevelRankHelper.ToDisplayText(LogLevelRankHelper.ToLevelText(rank)));
        Assert.Equal(expected[..expected.IndexOf('（')], LogLevelRankHelper.ToTagText(LogLevelRankHelper.ToLevelText(rank)));
    }

    [Theory]
    [InlineData(null, "－")]
    [InlineData("", "－")]
    [InlineData("NOTICE", "NOTICE")]
    public void LogLevelTag_ShouldKeepUnknownLevelsAsTheyAre(string? level, string expected)
    {
        Assert.Equal(expected, LogLevelRankHelper.ToTagText(level));
        Assert.Equal(level ?? string.Empty, LogLevelRankHelper.ToDisplayText(level));
    }

    [Theory]
    [InlineData("Production", "正式環境（Production）")]
    [InlineData("Staging", "測試環境（Staging）")]
    [InlineData("Development", "開發環境（Development）")]
    [InlineData("Testing", "Testing")]
    [InlineData(null, "")]
    public void Environment_ShouldBeChineseFirst(string? name, string expected)
    {
        Assert.Equal(expected, PlainTerms.Environment(name));
    }

    [Theory]
    [InlineData(0, 0, 0, 30, "不到 1 分鐘")]
    [InlineData(0, 0, 5, 0, "5 分")]
    [InlineData(0, 4, 0, 0, "4 小時 0 分")]
    [InlineData(3, 4, 5, 6, "3 天 4 小時 5 分")]
    [InlineData(12, 0, 7, 0, "12 天 0 小時 7 分")]
    public void Duration_ShouldReadLikeASentence(int days, int hours, int minutes, int seconds, string expected)
    {
        Assert.Equal(expected, PlainTerms.Duration(new TimeSpan(days, hours, minutes, seconds)));
    }

    [Fact]
    public void Duration_ShouldTreatNegativeAsLessThanAMinute()
    {
        Assert.Equal("不到 1 分鐘", PlainTerms.Duration(TimeSpan.FromMinutes(-3)));
    }

    [Theory]
    [InlineData(MyProject.Web.Configuration.EmailProvider.Smtp, "正式寄信（Smtp）")]
    [InlineData(MyProject.Web.Configuration.EmailProvider.Pickup, "存成檔案、不寄出（Pickup，開發用）")]
    [InlineData(MyProject.Web.Configuration.EmailProvider.None, "未啟用（None）")]
    public void EmailProvider_ShouldBeChineseFirst(MyProject.Web.Configuration.EmailProvider provider, string expected)
    {
        Assert.Equal(expected, MyProject.Web.Controllers.SystemHealthController.ToEmailProviderText(provider));
    }

    [Theory]
    [InlineData("Chat", "對話（Chat）")]
    [InlineData("Embedding", "Embedding")]
    public void AiCallKind_ShouldBeChineseFirst(string kind, string expected)
    {
        Assert.Equal(expected, PlainTerms.AiCallKind(kind));
    }
}
