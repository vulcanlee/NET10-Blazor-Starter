using System.Net.NetworkInformation;

namespace MyProject.Web.Health;

/// <summary>一張網卡某次取樣的累計收送位元組。</summary>
public sealed record NetworkCounter(string Id, string Name, long SpeedBitsPerSecond, long ReceivedBytes, long SentBytes);

/// <summary>一張網卡在取樣期間的平均速率。</summary>
public sealed record NetworkInterfaceRate(string Name, long SpeedBitsPerSecond, double ReceiveBytesPerSecond, double SendBytesPerSecond);

/// <summary>主機資源的取樣結果。</summary>
/// <param name="CpuSupported">這個平台讀得到 CPU（讀不到時畫面顯示「無法取得」、不扣分）。</param>
/// <param name="CpuCurrentPercent">最近兩次取樣之間的使用率。</param>
/// <param name="CpuAveragePercent">取樣期間（最多 5 分鐘）的平均使用率。</param>
/// <param name="Window">取樣涵蓋的時間（CPU 與網路共用）。</param>
public sealed record HostResourceSnapshot(
    bool CpuSupported,
    double? CpuCurrentPercent,
    double? CpuAveragePercent,
    TimeSpan Window,
    IReadOnlyList<NetworkInterfaceRate> Networks);

/// <summary>
/// 主機資源的背景取樣（系統健康監控的「CPU」與網路流量）：網站啟動後每 5 秒讀一次整機 CPU 累計時間與各網卡的收送位元組，
/// 保留最近 5 分鐘；健康頁看平均值，不會因為打開頁面那一瞬間剛好在忙就亮燈。
/// 取樣不寫資料庫，網站重啟就重新開始。讀取失敗只記一次 Warning，不讓背景服務中止。
/// </summary>
public sealed class HostResourceSampler : BackgroundService
{
    private readonly TimeProvider timeProvider;
    private readonly ILogger<HostResourceSampler> logger;
    private readonly Lock gate = new();
    private readonly List<Sample> samples = [];
    private bool cpuWarningLogged;
    private bool networkWarningLogged;

    public HostResourceSampler(TimeProvider timeProvider, ILogger<HostResourceSampler> logger)
    {
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    private sealed record Sample(DateTimeOffset At, CpuTimes? Cpu, IReadOnlyList<NetworkCounter> Networks);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(HostResourceRules.SampleInterval, timeProvider);
        do
        {
            Record(timeProvider.GetUtcNow(), ReadCpu(), ReadNetworks());
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>加入一筆取樣並丟掉超過 5 分鐘的（測試直接呼叫）。</summary>
    internal void Record(DateTimeOffset at, CpuTimes? cpu, IReadOnlyList<NetworkCounter> networks)
    {
        lock (gate)
        {
            samples.Add(new Sample(at, cpu, networks));
            var cutoff = at - HostResourceRules.CpuWindow;
            samples.RemoveAll(x => x.At < cutoff);
        }
    }

    public HostResourceSnapshot GetSnapshot()
    {
        Sample[] copy;
        lock (gate)
        {
            copy = [.. samples];
        }

        if (copy.Length == 0)
        {
            return new HostResourceSnapshot(IsCpuPlatformSupported(), null, null, TimeSpan.Zero, []);
        }

        var first = copy[0];
        var last = copy[^1];
        // 平台支援但每一次都讀不到（例如權限）也算讀不到。
        var cpuSupported = IsCpuPlatformSupported() && copy.Any(x => x.Cpu is not null);
        var current = copy.Length >= 2 ? CpuPercent(copy[^2].Cpu, last.Cpu) : null;
        var average = copy.Length >= 2 ? CpuPercent(first.Cpu, last.Cpu) : null;
        var window = last.At - first.At;

        var networks = new List<NetworkInterfaceRate>();
        var seconds = window.TotalSeconds;
        foreach (var end in last.Networks)
        {
            var start = first.Networks.FirstOrDefault(x => x.Id == end.Id);
            var receive = start is null || seconds <= 0 ? 0 : Math.Max(0, end.ReceivedBytes - start.ReceivedBytes) / seconds;
            var send = start is null || seconds <= 0 ? 0 : Math.Max(0, end.SentBytes - start.SentBytes) / seconds;
            networks.Add(new NetworkInterfaceRate(end.Name, end.SpeedBitsPerSecond, receive, send));
        }

        return new HostResourceSnapshot(cpuSupported, current, average, window, networks);
    }

    private static bool IsCpuPlatformSupported() => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>兩次累計時間之間的使用率（0～100）；任一次讀不到或時間沒有前進回 null。</summary>
    internal static double? CpuPercent(CpuTimes? start, CpuTimes? end)
    {
        if (start is not { } a || end is not { } b || b.Total <= a.Total)
        {
            return null;
        }

        var total = (double)(b.Total - a.Total);
        var idle = b.Idle >= a.Idle ? (double)(b.Idle - a.Idle) : 0;
        return Math.Clamp((1 - idle / total) * 100, 0, 100);
    }

    private CpuTimes? ReadCpu()
    {
        try
        {
            return HostResourceReader.ReadCpuTimes();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (!cpuWarningLogged)
            {
                cpuWarningLogged = true;
                logger.LogWarning(ex, "Host resource sampling failed. Resource={Resource}", "Cpu");
            }

            return null;
        }
    }

    private List<NetworkCounter> ReadNetworks()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(x => x.OperationalStatus == OperationalStatus.Up
                    && x.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
                .Select(x =>
                {
                    var stats = x.GetIPStatistics();
                    return new NetworkCounter(x.Id, x.Name, x.Speed, stats.BytesReceived, stats.BytesSent);
                })
                .ToList();
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or IOException or UnauthorizedAccessException)
        {
            if (!networkWarningLogged)
            {
                networkWarningLogged = true;
                logger.LogWarning(ex, "Host resource sampling failed. Resource={Resource}", "Network");
            }

            return [];
        }
    }
}
