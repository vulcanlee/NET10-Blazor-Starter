using AntDesign;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 查詢頁的日期區間（0.10.67 起，可用性報告 P4）：結束不可早於開始。
/// 選擇器先擋（開始的選擇器停用結束日之後的日期、結束的停用開始日之前的日期，以日為單位）；
/// 同一天但時間顛倒的情況選擇器擋不到，按「查詢」時再用 <see cref="BlockIfReversed"/> 擋下並提醒——
/// 以前會照樣送出，只得到空結果，使用者不知道是條件錯了。IrreversibleConfirmConventionTests 守門（七個查詢頁都要用）。
/// </summary>
public static class DateRangeRules
{
    public const string ReversedMessage = "結束時間早於開始時間，請調整查詢條件。";

    /// <summary>給「開始」選擇器的 <c>DisabledDate</c>：結束日之後的日期不能選。</summary>
    public static Func<DateTime, bool> NotAfter(DateTime? end)
        => date => end is { } last && date.Date > last.Date;

    /// <summary>給「結束」選擇器的 <c>DisabledDate</c>：開始日之前的日期不能選。</summary>
    public static Func<DateTime, bool> NotBefore(DateTime? start)
        => date => start is { } first && date.Date < first.Date;

    /// <summary>兩端都有值且結束早於開始。</summary>
    public static bool IsReversed(DateTime? start, DateTime? end)
        => start is { } first && end is { } last && last < first;

    /// <summary>區間顛倒時顯示提醒並回傳 true（呼叫端不送出查詢）。</summary>
    public static bool BlockIfReversed(NotificationService notificationService, DateTime? start, DateTime? end)
    {
        if (!IsReversed(start, end))
        {
            return false;
        }

        ViewNotification.Caution(notificationService, ReversedMessage);
        return true;
    }
}
