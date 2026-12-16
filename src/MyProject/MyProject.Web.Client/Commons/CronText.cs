using System.Globalization;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 排程時間的白話說法（0.10.73 起，可用性報告 S3）：把 5 欄 cron（分 時 日 月 星期）說成「每天 03:00」「每週一 07:00」。
/// 畫面顯示白話、原文放在提示框（中文為主、原文為輔）；認不得的寫法回「自訂排程」，不猜。
/// </summary>
public static class CronText
{
    /// <summary>認不得的寫法。</summary>
    public const string Custom = "自訂排程";

    private static readonly string[] WeekdayNames = ["日", "一", "二", "三", "四", "五", "六", "日"];

    public static string Describe(string? cron)
    {
        var fields = (cron ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5)
        {
            return Custom;
        }

        var (minute, hour, day, month, weekday) = (fields[0], fields[1], fields[2], fields[3], fields[4]);
        if (month != "*")
        {
            return Custom;
        }

        // 每 n 分鐘：*/n * * * *
        if (minute.StartsWith("*/", StringComparison.Ordinal) && hour == "*" && day == "*" && weekday == "*")
        {
            return TryNumber(minute[2..], 1, 59, out var every) ? $"每 {every} 分鐘" : Custom;
        }

        if (TryNumber(minute, 0, 59, out var m) == false)
        {
            return Custom;
        }

        // 每小時第 m 分：m * * * *
        if (hour == "*" && day == "*" && weekday == "*")
        {
            return $"每小時第 {m} 分";
        }

        // 每 n 小時：m */n * * *
        if (hour.StartsWith("*/", StringComparison.Ordinal) && day == "*" && weekday == "*")
        {
            return TryNumber(hour[2..], 1, 23, out var everyHours) ? $"每 {everyHours} 小時（第 {m} 分）" : Custom;
        }

        if (TryNumber(hour, 0, 23, out var h) == false)
        {
            return Custom;
        }

        var time = $"{h:00}:{m:00}";
        if (day == "*" && weekday == "*")
        {
            return $"每天 {time}";
        }

        if (day == "*")
        {
            var days = DescribeWeekdays(weekday);
            return days is null ? Custom : $"每週{days} {time}";
        }

        if (weekday == "*" && TryNumber(day, 1, 31, out var d))
        {
            return $"每月 {d} 日 {time}";
        }

        return Custom;
    }

    /// <summary>星期欄：單日、清單（1,3,5）或區間（1-5）。0 與 7 都是星期日。</summary>
    private static string? DescribeWeekdays(string weekday)
    {
        var range = weekday.Split('-');
        if (range.Length == 2)
        {
            return TryNumber(range[0], 0, 7, out var from) && TryNumber(range[1], 0, 7, out var to) && from < to
                ? $"{WeekdayNames[from]}到週{WeekdayNames[to]}"
                : null;
        }

        var names = new List<string>();
        foreach (var part in weekday.Split(','))
        {
            if (TryNumber(part, 0, 7, out var value) == false)
            {
                return null;
            }

            names.Add(WeekdayNames[value]);
        }

        return string.Join("、", names);
    }

    private static bool TryNumber(string text, int min, int max, out int value)
        => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
}
