namespace MyProject.Web.Health;

public enum SystemHealthStatus
{
    Healthy,
    Degraded,
    Unhealthy
}

public enum SystemHealthLight
{
    Green,
    Yellow,
    Red
}

public sealed class SystemHealthReport
{
    public DateTimeOffset CheckedAt { get; init; }
    public int Score { get; init; }
    public SystemHealthStatus Status { get; init; }
    public SystemHealthLight Light { get; init; }
    public IReadOnlyList<SystemHealthItem> Items { get; init; } = [];

    /// <summary>主機資源明細（磁碟清單、網卡流量）；只有健康頁的完整報告有。</summary>
    public HostResourceDetails? HostResources { get; init; }
}

/// <summary>主機資源明細：CPU 取樣、記憶體、磁碟（評分與不評分）。</summary>
public sealed class HostResourceDetails
{
    public required HostResourceSnapshot Snapshot { get; init; }
    public MemoryInfo? Memory { get; init; }
    public long ProcessWorkingSetBytes { get; init; }
    public IReadOnlyList<HostDriveUsage> Drives { get; init; } = [];

    /// <summary>作業系統事件（0.10.56 起）：分類過的最近 7 天事件，或讀不到的原因。</summary>
    public OsEventSummary? OsEvents { get; init; }

    /// <summary>HTTPS 憑證檢查結果（0.10.56 起）。</summary>
    public IReadOnlyList<CertificateCheck> Certificates { get; init; } = [];

    /// <summary>主機與網站程序的基本資訊（0.10.56 起，只顯示）。</summary>
    public HostSystemInfo? System { get; init; }

    /// <summary>最近 24 小時的網站啟動統計；讀不到網站執行紀錄時是 null。</summary>
    public RestartSummary? Restarts { get; init; }
}

public sealed class SystemHealthItem
{
    public required string Name { get; init; }
    public required string Category { get; init; }
    public int Weight { get; init; }
    public SystemHealthStatus Status { get; init; }
    public SystemHealthLight Light { get; init; }
    public required string Evidence { get; init; }
    public string? FailureMessage { get; init; }
}

public sealed class HealthLogTail
{
    public required string FilePath { get; init; }
    public IReadOnlyList<string> Lines { get; init; } = [];
    public SystemHealthStatus Status { get; init; }
    public required string Message { get; init; }
}
