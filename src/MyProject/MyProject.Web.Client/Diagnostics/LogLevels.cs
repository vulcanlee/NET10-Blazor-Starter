namespace MyProject.Web.Diagnostics;

// 0.10.5 起（WASM 遷移 M6）從 MyProject.Web/Diagnostics/LogModels.cs 搬來，命名空間不變：
// 日誌檢視、日誌等級設定兩個 WASM 頁面與伺服器（日誌查詢、執行期等級、系統健康監控）共用同一份。

/// <summary>
/// 日誌等級序位。數值越大越嚴重，用於「最低等級」篩選比較。
/// </summary>
public enum LogLevelRank
{
    /// <summary>不限，不套用等級篩選。</summary>
    Any = -1,
    Trace = 0,
    Debug = 1,
    Info = 2,
    Warn = 3,
    Error = 4,
    Fatal = 5,
    /// <summary>無法解析的等級。一律保留，不因等級篩選而隱藏資料。</summary>
    Unknown = 99,
}

/// <summary>
/// 日誌等級的字串與序位轉換。
///
/// Trace..Fatal 的序位 0-5 與 NLog LogLevel.Ordinal 完全一致，因此
/// NLog.LogLevel.FromOrdinal((int)rank) 是精確的橋接，不需字串剖析。
/// 但 Any(-1) 與 Unknown(99) 不在該範圍內，轉換前必須擋掉。
/// </summary>
public static class LogLevelRankHelper
{
    /// <summary>
    /// 由日誌檔中的等級字串解析序位。
    /// </summary>
    /// <param name="fallback">
    /// 無法解析時的回傳值。解析日誌檔時用 Unknown（保留該筆、不因等級篩選而隱藏）；
    /// 解析使用者的篩選輸入時用 Any（空字串代表「不限」）。
    /// </param>
    public static LogLevelRank FromLevelText(string level, LogLevelRank fallback) => level switch
    {
        "TRACE" => LogLevelRank.Trace,
        "DEBUG" => LogLevelRank.Debug,
        "INFO" => LogLevelRank.Info,
        "WARN" => LogLevelRank.Warn,
        "ERROR" => LogLevelRank.Error,
        "FATAL" => LogLevelRank.Fatal,
        _ => fallback,
    };

    /// <summary>是否為可對應到 NLog LogLevel 的實際等級（排除 Any 與 Unknown）。</summary>
    public static bool IsRealLevel(LogLevelRank rank)
        => rank >= LogLevelRank.Trace && rank <= LogLevelRank.Fatal;

    /// <summary>NLog 寫進日誌檔的大寫字串，例如 INFO。</summary>
    public static string ToLevelText(LogLevelRank rank) => rank switch
    {
        LogLevelRank.Trace => "TRACE",
        LogLevelRank.Debug => "DEBUG",
        LogLevelRank.Info => "INFO",
        LogLevelRank.Warn => "WARN",
        LogLevelRank.Error => "ERROR",
        LogLevelRank.Fatal => "FATAL",
        _ => string.Empty,
    };

    /// <summary>
    /// 等級的中文（0.10.73 起，可用性報告 S3）：追蹤、偵錯、資訊、警告、錯誤、嚴重錯誤。清單裡的等級標籤用這個。
    /// </summary>
    public static string ToChineseText(LogLevelRank rank) => rank switch
    {
        LogLevelRank.Trace => "追蹤",
        LogLevelRank.Debug => "偵錯",
        LogLevelRank.Info => "資訊",
        LogLevelRank.Warn => "警告",
        LogLevelRank.Error => "錯誤",
        LogLevelRank.Fatal => "嚴重錯誤",
        _ => string.Empty,
    };

    /// <summary>
    /// 畫面上的等級說法（0.10.73 起）：中文為主、原文為輔，例如「錯誤（ERROR）」。送 API 與比對一律用 <see cref="ToLevelText"/>。
    /// </summary>
    public static string ToDisplayText(LogLevelRank rank)
        => IsRealLevel(rank) ? $"{ToChineseText(rank)}（{ToLevelText(rank)}）" : string.Empty;

    /// <summary>字串版的 <see cref="ToDisplayText(LogLevelRank)"/>：認不得的照原樣。</summary>
    public static string ToDisplayText(string? level)
    {
        var rank = FromLevelText(level ?? string.Empty, LogLevelRank.Unknown);
        return IsRealLevel(rank) ? ToDisplayText(rank) : level ?? string.Empty;
    }

    /// <summary>日誌檔裡的等級字串在清單標籤上的說法：認得的寫中文，認不得的照原樣，空的寫「－」。</summary>
    public static string ToTagText(string? level)
    {
        if (string.IsNullOrEmpty(level))
        {
            return "－";
        }

        var rank = FromLevelText(level, LogLevelRank.Unknown);
        return IsRealLevel(rank) ? ToChineseText(rank) : level;
    }

    /// <summary>等級 Tag 的 AntDesign 顏色。日誌檢視與系統健康監控共用，兩頁顏色一致。</summary>
    public static string ToTagColor(LogLevelRank rank) => rank switch
    {
        LogLevelRank.Fatal => "red",
        LogLevelRank.Error => "red",
        LogLevelRank.Warn => "orange",
        LogLevelRank.Info => "blue",
        LogLevelRank.Debug => "cyan",
        _ => "default",
    };
}

/// <summary>
/// 日誌檢視的快速區間（最近 5 分／15 分／1 小時／今天）與「查前後 1 分鐘」的起訖計算。
/// 0.10.5 起快速區間由伺服器以伺服器的「現在」計算（<c>LogsController</c>），「查前後 1 分鐘」在 WASM 頁面算。
/// </summary>
public static class LogTimeRanges
{
    /// <summary>最近一段時間：now − span ～ now。</summary>
    public static (DateTime Start, DateTime End) Last(TimeSpan span, DateTime now) => (now - span, now);

    /// <summary>今天：今天 00:00:00 ～ now。</summary>
    public static (DateTime Start, DateTime End) Today(DateTime now) => (now.Date, now);

    /// <summary>某筆日誌的前後 1 分鐘。</summary>
    public static (DateTime Start, DateTime End) Around(DateTime timestamp)
        => (timestamp.AddMinutes(-1), timestamp.AddMinutes(1));
}
