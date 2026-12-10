using System.Globalization;
using MyProject.Share.Helpers;

namespace MyProject.Web.Health;

/// <summary>從 Windows 事件記錄讀到的一筆事件（只取判定與顯示要用的欄位）。</summary>
/// <param name="ProcessId">寫入事件的程序（.NET Runtime 1026 就是當掉的程序本身）。</param>
/// <param name="Data">事件資料欄位（EventRecord.Properties 轉成字串）。</param>
/// <param name="Level">1 重大、2 錯誤、3 警告、4 資訊。</param>
public sealed record OsEvent(
    DateTimeOffset Time,
    string Log,
    string Provider,
    int EventId,
    int Level,
    int? ProcessId,
    IReadOnlyList<string> Data,
    string Message);

/// <summary>作業系統事件的分類。</summary>
public enum OsEventKind
{
    SiteCrash,
    SiteStartFailure,
    DiskError,
    UnexpectedShutdown,
    AppPoolFailure,
    TimeSync,
    DiskRetry,
}

/// <summary>判定是不是本網站的事件要用的資料。</summary>
/// <param name="Runs">這台主機最近 7 天的網站執行紀錄（比對程序 ID 與時間）。</param>
/// <param name="AppPoolName">IIS 應用程式集區名稱（環境變數 <c>APP_POOL_ID</c>）；不是 IIS 時是 null。</param>
/// <param name="ContentRoot">網站目錄（IIS AspNetCore Module 的訊息會寫出它）。</param>
public sealed record OsEventContext(IReadOnlyList<HostRun> Runs, string? AppPoolName, string ContentRoot);

public sealed record OsEventMatch(OsEvent Event, OsEventKind Kind);

/// <summary>作業系統事件的讀取結果。</summary>
/// <param name="Unavailable">讀不到的原因（非 Windows、沒有權限…）；讀得到時是 null。</param>
public sealed record OsEventSummary(SystemHealthStatus Status, string? Unavailable, IReadOnlyList<OsEventMatch> Events);

/// <summary>
/// 系統健康監控「作業系統事件」的判定（0.10.56 起，純函式）：只看挑過的來源與事件編號，不把事件記錄裡所有錯誤都算進來。
/// <list type="bullet">
/// <item>嚴重（本網站程序當掉、網站啟動失敗、硬碟／檔案系統錯誤）：24 小時內 → 異常；24 小時～7 天 → 警示。</item>
/// <item>注意（不正常關機、本網站集區的工作程序異常、時間同步失敗、硬碟 I/O 重試）：7 天內 → 警示。</item>
/// </list>
/// </summary>
public static class OsEventRules
{
    public static readonly TimeSpan SevereWindow = TimeSpan.FromHours(24);
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>健康頁最多列幾筆。</summary>
    public const int DisplayLimit = 30;

    /// <summary>要查的事件：記錄、來源、事件編號與分類。讀取端依這張表組 XPath。</summary>
    public static IReadOnlyList<(string Log, string Provider, int[] Ids, OsEventKind Kind)> Sources { get; } =
    [
        ("Application", ".NET Runtime", [1026], OsEventKind.SiteCrash),
        ("Application", "Application Error", [1000], OsEventKind.SiteCrash),
        ("Application", "IIS AspNetCore Module V2", [], OsEventKind.SiteStartFailure),
        ("Application", "IIS Express AspNetCore Module V2", [], OsEventKind.SiteStartFailure),
        ("System", "disk", [7, 51], OsEventKind.DiskError),
        ("System", "Ntfs", [55], OsEventKind.DiskError),
        ("System", "Microsoft-Windows-Ntfs", [55], OsEventKind.DiskError),
        ("System", "Microsoft-Windows-Kernel-Power", [41], OsEventKind.UnexpectedShutdown),
        ("System", "EventLog", [6008], OsEventKind.UnexpectedShutdown),
        ("System", "Microsoft-Windows-WAS", [5002, 5009, 5010, 5011], OsEventKind.AppPoolFailure),
        ("System", "Microsoft-Windows-Time-Service", [36, 129, 134], OsEventKind.TimeSync),
        ("System", "disk", [153], OsEventKind.DiskRetry),
    ];

    public static bool IsSevere(OsEventKind kind) => kind is OsEventKind.SiteCrash or OsEventKind.SiteStartFailure or OsEventKind.DiskError;

    public static string Label(OsEventKind kind) => kind switch
    {
        OsEventKind.SiteCrash => "本網站程序當掉",
        OsEventKind.SiteStartFailure => "網站啟動失敗",
        OsEventKind.DiskError => "硬碟或檔案系統錯誤",
        OsEventKind.UnexpectedShutdown => "主機不正常關機",
        OsEventKind.AppPoolFailure => "應用程式集區的工作程序異常",
        OsEventKind.TimeSync => "時間同步失敗",
        OsEventKind.DiskRetry => "硬碟 I/O 重試",
        _ => kind.ToString(),
    };

    /// <summary>分類一筆事件；不在清單內，或要限本網站但不是本網站的，回 null。</summary>
    public static OsEventKind? Classify(OsEvent item, OsEventContext context)
    {
        var source = Sources.FirstOrDefault(x =>
            string.Equals(x.Log, item.Log, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Provider, item.Provider, StringComparison.OrdinalIgnoreCase)
            && (x.Ids.Length == 0 || x.Ids.Contains(item.EventId)));
        if (source.Provider is null)
        {
            return null;
        }

        return source.Kind switch
        {
            OsEventKind.SiteCrash when IsSiteCrash(item, context) => source.Kind,
            OsEventKind.SiteStartFailure when item.Level is 1 or 2 && IsSiteModuleEvent(item, context) => source.Kind,
            OsEventKind.AppPoolFailure when IsSiteAppPool(item, context) => source.Kind,
            OsEventKind.SiteCrash or OsEventKind.SiteStartFailure or OsEventKind.AppPoolFailure => null,
            _ => source.Kind,
        };
    }

    /// <summary>分類並只留下 7 天內的，最新的在前。</summary>
    public static IReadOnlyList<OsEventMatch> Match(IEnumerable<OsEvent> events, OsEventContext context, DateTimeOffset now)
        => events
            .Where(x => x.Time >= now - Window)
            .Select(x => (Event: x, Kind: Classify(x, context)))
            .Where(x => x.Kind is not null)
            .Select(x => new OsEventMatch(x.Event, x.Kind!.Value))
            .OrderByDescending(x => x.Event.Time)
            .ToList();

    public static SystemHealthStatus Evaluate(IReadOnlyList<OsEventMatch> matches, DateTimeOffset now)
    {
        if (matches.Any(x => IsSevere(x.Kind) && x.Event.Time >= now - SevereWindow))
        {
            return SystemHealthStatus.Unhealthy;
        }

        return matches.Any(x => x.Event.Time >= now - Window) ? SystemHealthStatus.Degraded : SystemHealthStatus.Healthy;
    }

    private static bool IsSiteCrash(OsEvent item, OsEventContext context)
    {
        // .NET Runtime 1026 由當掉的程序自己寫入；Application Error 1000 由 WER 寫入，故障程序 ID 在資料欄位第 9 個（十進位或 0x 十六進位）。
        var processId = string.Equals(item.Provider, "Application Error", StringComparison.OrdinalIgnoreCase)
            ? ParseProcessId(item.Data.ElementAtOrDefault(8))
            : item.ProcessId;
        return IsSiteProcess(processId, item.Time, context);
    }

    private static bool IsSiteModuleEvent(OsEvent item, OsEventContext context)
    {
        // IIS 同處理序裝載時由網站所在的 w3wp 寫入；啟動失敗時訊息會寫出網站目錄。
        var root = context.ContentRoot.TrimEnd('\\', '/');
        return IsSiteProcess(item.ProcessId, item.Time, context)
            || (root.Length > 0 && item.Message.Contains(root, PathComparison.Current));
    }

    private static bool IsSiteAppPool(OsEvent item, OsEventContext context)
    {
        // WAS 事件的第一個資料欄位是集區名稱，工作程序事件另有程序 ID。
        if (context.AppPoolName is { Length: > 0 } pool
            && string.Equals(item.Data.ElementAtOrDefault(0), pool, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return item.Data.Skip(1).Any(x => IsSiteProcess(ParseProcessId(x), item.Time, context));
    }

    /// <summary>程序 ID 是本網站某次執行的程序，而且事件發生在那次執行期間（到下一次啟動為止；前後放寬 1 分鐘）。</summary>
    internal static bool IsSiteProcess(int? processId, DateTimeOffset time, OsEventContext context)
    {
        if (processId is not { } pid)
        {
            return false;
        }

        var at = time.UtcDateTime;
        var slack = TimeSpan.FromMinutes(1);
        var runs = context.Runs;
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (run.ProcessId != pid)
            {
                continue;
            }

            var end = run.StoppedAtUtc ?? (i + 1 < runs.Count ? runs[i + 1].StartedAtUtc : DateTime.MaxValue - slack);
            if (at >= run.StartedAtUtc - slack && at <= end + slack)
            {
                return true;
            }
        }

        return false;
    }

    internal static int? ParseProcessId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : null;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }
}
