namespace MyProject.Web.Components.Commons;

/// <summary>
/// 畫面上日期時間的唯一格式來源（0.10.69 起，可用性報告 S1）：全站一律橫線 ISO、24 小時制。
/// 一般時間（建立／更新／刪除、下次執行、公告期間、通知）到分；紀錄類的發生時間（稽核、例外、寄信、AI 呼叫、
/// Token 用量、排程執行、備份、健康監控、異動歷程）到秒；日誌到毫秒；只有日期的欄位不顯示時間。
/// 以前混用「2026/12/14 下午 03:05:09」「2026-12-14 15:05」「2026/12/14 15:05」三種。
/// 新程式不要再寫死格式字串，DisplayConsistencyConventionTests 守門；用語與格式表見《介面視覺設計規範》。
/// </summary>
public static class DisplayFormats
{
    /// <summary>一般時間：2026-12-15 14:30。</summary>
    public const string DateTime = "yyyy-MM-dd HH:mm";

    /// <summary>紀錄類的發生時間：2026-12-15 14:30:05。</summary>
    public const string DateTimeSeconds = "yyyy-MM-dd HH:mm:ss";

    /// <summary>日誌：2026-12-15 14:30:05.123。</summary>
    public const string DateTimeMillis = "yyyy-MM-dd HH:mm:ss.fff";

    /// <summary>只有日期：2026-12-15。</summary>
    public const string Date = "yyyy-MM-dd";

    /// <summary>同一天內的時間：14:30:05。</summary>
    public const string Time = "HH:mm:ss";

    /// <summary>同一天內的時間到分：14:30。</summary>
    public const string HourMinute = "HH:mm";

    /// <summary>圖表軸與小卡的短日期：12-15。</summary>
    public const string MonthDay = "MM-dd";

    /// <summary>小卡上的短日期時間：12-15 14:30。</summary>
    public const string MonthDayTime = "MM-dd HH:mm";
}
