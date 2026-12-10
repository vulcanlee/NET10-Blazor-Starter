using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using MyProject.Share.Helpers;

namespace MyProject.Web.Health;

/// <summary>事件記錄的讀取結果（還沒分類）。</summary>
/// <param name="Unavailable">讀不到的原因；讀得到時是 null。</param>
public sealed record OsEventReadResult(string? Unavailable, IReadOnlyList<OsEvent> Events);

/// <summary>
/// 讀取 Windows 事件記錄（0.10.56 起，系統健康監控的「作業系統事件」）：只查 <see cref="OsEventRules.Sources"/> 列出的來源與編號、7 天內，
/// 「系統」與「應用程式」兩個記錄各最多 <see cref="MaxEventsPerLog"/> 筆。結果快取 60 秒，避免連續開頁一直查事件記錄。
/// 非 Windows 回「這個作業系統不支援」；沒有權限（IIS 應用程式集區身分讀不到）回原因，並只記一次 Warning。
/// </summary>
public sealed class OsEventReader
{
    internal const int MaxEventsPerLog = 200;
    private const int MessageMaxLength = 200;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    private readonly TimeProvider timeProvider;
    private readonly ILogger<OsEventReader> logger;
    private readonly Lock gate = new();
    private (DateTimeOffset At, OsEventReadResult Result)? cache;
    private bool warningLogged;

    public OsEventReader(TimeProvider timeProvider, ILogger<OsEventReader> logger)
    {
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public OsEventReadResult Read()
    {
        var now = timeProvider.GetUtcNow();
        lock (gate)
        {
            if (cache is { } cached && now - cached.At < CacheDuration)
            {
                return cached.Result;
            }
        }

        var result = OperatingSystem.IsWindows()
            ? ReadWindows()
            : new OsEventReadResult("這個作業系統沒有 Windows 事件記錄。", []);

        lock (gate)
        {
            cache = (now, result);
        }

        return result;
    }

    [SupportedOSPlatform("windows")]
    private OsEventReadResult ReadWindows()
    {
        try
        {
            var events = new List<OsEvent>();
            foreach (var log in OsEventRules.Sources.Select(x => x.Log).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                events.AddRange(ReadLog(log));
            }

            return new OsEventReadResult(null, events);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or EventLogException)
        {
            if (!warningLogged)
            {
                warningLogged = true;
                logger.LogWarning(ex, "Health check failed. Check={Check}", "OsEvents");
            }

            return new OsEventReadResult(
                ex is UnauthorizedAccessException or EventLogNotFoundException
                    ? "網站的執行帳號沒有權限讀取事件記錄（IIS 請把應用程式集區身分加入 Event Log Readers 群組）。"
                    : "讀取事件記錄失敗，詳見日誌檔。",
                []);
        }
    }

    [SupportedOSPlatform("windows")]
    private static List<OsEvent> ReadLog(string log)
    {
        var query = new EventLogQuery(log, PathType.LogName, BuildQuery(log)) { ReverseDirection = true };
        using var reader = new EventLogReader(query);
        var events = new List<OsEvent>();
        while (events.Count < MaxEventsPerLog && reader.ReadEvent() is { } record)
        {
            using (record)
            {
                events.Add(new OsEvent(
                    record.TimeCreated is { } created ? new DateTimeOffset(created.ToUniversalTime(), TimeSpan.Zero) : DateTimeOffset.MinValue,
                    log,
                    record.ProviderName ?? string.Empty,
                    record.Id,
                    record.Level ?? 0,
                    record.ProcessId,
                    record.Properties.Select(x => Convert.ToString(x.Value, CultureInfo.InvariantCulture) ?? string.Empty).ToList(),
                    FormatMessage(record)));
            }
        }

        return events;
    }

    [SupportedOSPlatform("windows")]
    private static string FormatMessage(EventRecord record)
    {
        try
        {
            var text = record.FormatDescription() ?? string.Empty;
            return TextTruncate.WithEllipsis(string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)), MessageMaxLength) ?? string.Empty;
        }
        catch (EventLogException)
        {
            // 來源的訊息檔不在這台主機（例如移除了 IIS）時讀不到說明，表格只顯示來源與編號。
            return string.Empty;
        }
    }

    /// <summary>組出一個記錄的 XPath：7 天內，且符合清單裡任一個來源與編號。</summary>
    internal static string BuildQuery(string log)
    {
        var milliseconds = (long)OsEventRules.Window.TotalMilliseconds;
        var conditions = OsEventRules.Sources
            .Where(x => string.Equals(x.Log, log, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Ids.Length == 0
                ? $"Provider[@Name='{x.Provider}']"
                : $"(Provider[@Name='{x.Provider}'] and ({string.Join(" or ", x.Ids.Select(id => $"EventID={id}"))}))");
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $"*[System[TimeCreated[timediff(@SystemTime) <= {milliseconds}] and (");
        builder.Append(string.Join(" or ", conditions));
        builder.Append(")]]");
        return builder.ToString();
    }
}
