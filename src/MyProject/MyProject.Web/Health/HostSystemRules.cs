using System.Net.Security;

namespace MyProject.Web.Health;

/// <summary>一個網址的 HTTPS 憑證檢查結果。</summary>
/// <param name="NotAfter">憑證到期時間；連不上時是 null。</param>
/// <param name="Failure">連不上或讀不到的原因；讀得到時是 null。</param>
public sealed record CertificateCheck(string Url, DateTimeOffset? NotAfter, SslPolicyErrors Errors, string? Failure);

/// <summary>最近 24 小時的網站啟動統計。</summary>
/// <param name="Starts">啟動次數（含目前這一次）。</param>
/// <param name="AbnormalExits">沒有正常關閉就結束的次數（當掉、被強制結束）。</param>
public sealed record RestartSummary(int Starts, int AbnormalExits, SystemHealthStatus Status);

/// <summary>
/// 系統健康監控的 HTTPS 憑證、執行環境版本與網站重啟（0.10.56 起，純函式）。
/// </summary>
public static class HostSystemRules
{
    public const int CertificateDegradedDays = 30;
    public const int CertificateUnhealthyDays = 7;
    public const int RestartDegradedStarts = 4;
    public static readonly TimeSpan RestartWindow = TimeSpan.FromHours(24);

    /// <summary>剩 7 天以內（含已過期）或憑證無效 → 異常；剩 30 天以內 → 警示；連不上不扣分。</summary>
    public static SystemHealthStatus EvaluateCertificate(CertificateCheck check, DateTimeOffset now)
    {
        if (check.Failure is not null || check.NotAfter is not { } notAfter)
        {
            return SystemHealthStatus.Healthy;
        }

        var days = (notAfter - now).TotalDays;
        if (check.Errors != SslPolicyErrors.None || days <= CertificateUnhealthyDays)
        {
            return SystemHealthStatus.Unhealthy;
        }

        return days <= CertificateDegradedDays ? SystemHealthStatus.Degraded : SystemHealthStatus.Healthy;
    }

    /// <summary>主機的 .NET 執行環境比建置時用的版本舊 → 警示（只比主、次、修訂三碼）；不知道建置版本時不判定。</summary>
    public static SystemHealthStatus EvaluateRuntime(Version runtime, Version? builtWith)
        => builtWith is not null && Normalize(runtime) < Normalize(builtWith) ? SystemHealthStatus.Degraded : SystemHealthStatus.Healthy;

    /// <summary>
    /// 最近 24 小時：有一次沒有正常關閉就結束（下一次啟動落在 24 小時內），或啟動 4 次以上 → 警示。
    /// <paramref name="runs"/> 依啟動時間排序；目前的程序還在執行，不算非正常結束。
    /// </summary>
    public static RestartSummary EvaluateRestarts(IReadOnlyList<HostRun> runs, DateTime nowUtc)
    {
        var since = nowUtc - RestartWindow;
        var starts = runs.Count(x => x.StartedAtUtc >= since);
        var abnormal = 0;
        for (var i = 0; i < runs.Count - 1; i++)
        {
            // 非正常結束的時間不知道，以下一次啟動的時間當作結束時間。
            if (!runs[i].IsCurrent && runs[i].StoppedAtUtc is null && runs[i + 1].StartedAtUtc >= since)
            {
                abnormal++;
            }
        }

        var status = abnormal > 0 || starts >= RestartDegradedStarts ? SystemHealthStatus.Degraded : SystemHealthStatus.Healthy;
        return new RestartSummary(starts, abnormal, status);
    }

    /// <summary>版本字串轉成主、次、修訂三碼（例如 <c>11.0.1</c>、<c>11.0.1-servicing.123</c>）；看不懂回 null。</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var core = text.Split('-', '+')[0];
        return Version.TryParse(core, out var version) ? Normalize(version) : null;
    }

    private static Version Normalize(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
}
