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
