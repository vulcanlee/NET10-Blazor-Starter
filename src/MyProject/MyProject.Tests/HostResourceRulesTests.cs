using Microsoft.Extensions.Logging.Abstractions;
using MyProject.Models.Systems;
using MyProject.Web.Health;
using MyProject.Web.SystemReports;

namespace MyProject.Tests;

/// <summary>
/// 系統健康監控的主機資源（CPU、記憶體、磁碟空間）：門檻、取樣不足的處理、磁碟合併與 /proc 解析。
/// </summary>
public sealed class HostResourceRulesTests
{
    private const long Gb = 1024L * 1024 * 1024;

    private static HostResourceSnapshot Cpu(double? average, TimeSpan window, bool supported = true)
        => new(supported, average, average, window, []);

    [Theory]
    [InlineData(84.9, SystemHealthStatus.Healthy)]
    [InlineData(85, SystemHealthStatus.Degraded)]
    [InlineData(94.9, SystemHealthStatus.Degraded)]
    [InlineData(95, SystemHealthStatus.Unhealthy)]
    public void Cpu_UsesTheAverageThresholds(double average, SystemHealthStatus expected)
    {
        Assert.Equal(expected, HostResourceRules.EvaluateCpu(Cpu(average, TimeSpan.FromMinutes(5))));
    }

    [Fact]
    public void Cpu_IsHealthyWhileSampling_OrWhenUnsupported()
    {
        Assert.Equal(SystemHealthStatus.Healthy, HostResourceRules.EvaluateCpu(Cpu(100, TimeSpan.FromSeconds(55))));
        Assert.Equal(SystemHealthStatus.Healthy, HostResourceRules.EvaluateCpu(Cpu(null, TimeSpan.Zero)));
        Assert.Equal(SystemHealthStatus.Healthy, HostResourceRules.EvaluateCpu(Cpu(100, TimeSpan.FromMinutes(5), supported: false)));
        Assert.Equal(SystemHealthStatus.Unhealthy, HostResourceRules.EvaluateCpu(Cpu(100, TimeSpan.FromMinutes(1))));
    }

    [Theory]
    [InlineData(15, SystemHealthStatus.Healthy)]
    [InlineData(14.9, SystemHealthStatus.Degraded)]
    [InlineData(5, SystemHealthStatus.Degraded)]
    [InlineData(4.9, SystemHealthStatus.Unhealthy)]
    public void Memory_UsesTheFreePercentThresholds(double freePercent, SystemHealthStatus expected)
    {
        var total = 1000L * 1024 * 1024;
        var memory = new MemoryInfo(total, (long)(total * freePercent / 100));
        Assert.Equal(expected, HostResourceRules.EvaluateMemory(memory));
    }

    [Fact]
    public void Memory_UnreadableIsHealthy()
    {
        Assert.Equal(SystemHealthStatus.Healthy, HostResourceRules.EvaluateMemory(null));
    }

    [Fact]
    public void Disk_UsesTheSystemReportCapacitySettings()
    {
        var settings = new SystemReportSettings { CapacityRedFreePercent = 5, CapacityRedFreeGb = 2, CapacityOrangeFreePercent = 15 };

        Assert.Equal(SystemHealthStatus.Healthy, HostResourceRules.EvaluateDisk(new VolumeInfo("C:\\", 100 * Gb, 20 * Gb), settings));
        Assert.Equal(SystemHealthStatus.Degraded, HostResourceRules.EvaluateDisk(new VolumeInfo("C:\\", 100 * Gb, 10 * Gb), settings));
        Assert.Equal(SystemHealthStatus.Unhealthy, HostResourceRules.EvaluateDisk(new VolumeInfo("C:\\", 100 * Gb, 4 * Gb), settings));
        // 百分比還夠，但低於 2 GB 一樣是紅線。
        Assert.Equal(SystemHealthStatus.Unhealthy, HostResourceRules.EvaluateDisk(new VolumeInfo("C:\\", 10 * Gb, 1 * Gb), settings));
        // 0＝不檢查 GB。
        settings.CapacityRedFreeGb = 0;
        Assert.Equal(SystemHealthStatus.Degraded, HostResourceRules.EvaluateDisk(new VolumeInfo("C:\\", 10 * Gb, 1 * Gb), settings));
        // 評分的磁碟讀不到＝異常。
        Assert.Equal(SystemHealthStatus.Unhealthy, HostResourceRules.EvaluateDisk(null, settings));
    }

    [Fact]
    public void CollectDrives_MergesPurposesPerVolume_ThenListsOtherLocalDrivesUnscored()
    {
        var volumes = new Dictionary<string, VolumeInfo?>
        {
            ["C:\\Site"] = new VolumeInfo("C:\\", 100 * Gb, 50 * Gb),
            ["D:\\Data\\DB"] = new VolumeInfo("D:\\", 100 * Gb, 3 * Gb),
            ["D:\\Data\\Backup"] = new VolumeInfo("D:\\", 100 * Gb, 3 * Gb),
            ["\\\\nas\\share"] = null,
        };
        var paths = new List<KeyValuePair<string, string?>>
        {
            new("程式", "C:\\Site"),
            new("資料庫", "D:\\Data\\DB"),
            new("系統備份", "D:\\Data\\Backup"),
            new("稽核金鑰", "\\\\nas\\share"),
            new("未設定", " "),
        };
        var others = new[] { new VolumeInfo("C:\\", 100 * Gb, 50 * Gb), new VolumeInfo("E:\\", 100 * Gb, 1 * Gb) };

        var drives = HostResourceRules.CollectDrives(paths, p => volumes[p!], others, new SystemReportSettings());

        Assert.Equal(["C:\\", "D:\\", "\\\\nas\\share", "E:\\"], drives.Select(x => x.Root));
        Assert.Equal(["資料庫", "系統備份"], drives[1].Purposes);
        Assert.Equal(SystemHealthStatus.Unhealthy, drives[1].Status);
        Assert.Null(drives[2].TotalBytes);
        Assert.Equal(SystemHealthStatus.Unhealthy, drives[2].Status);
        // 其他本機硬碟就算快滿也不評分。
        Assert.False(drives[3].IsScored);
        Assert.Equal(SystemHealthStatus.Healthy, drives[3].Status);
        Assert.Equal(SystemHealthStatus.Unhealthy, HostResourceRules.Worst(drives));
        Assert.Equal(SystemHealthStatus.Healthy, HostResourceRules.Worst([drives[0], drives[3]]));
    }

    [Fact]
    public void ParseProcStat_SumsTheFirstEightColumns_AndCountsIowaitAsIdle()
    {
        var times = HostResourceReader.ParseProcStat("cpu  100 0 50 800 50 0 0 0 0 0\ncpu0 1 2 3 4\n");

        Assert.Equal(new CpuTimes(850, 1000), times);
        Assert.Null(HostResourceReader.ParseProcStat("intr 1 2 3"));
    }

    [Fact]
    public void ParseMemInfo_ReadsTotalAndAvailable()
    {
        var memory = HostResourceReader.ParseMemInfo("MemTotal:       16000 kB\nMemFree:        1000 kB\nMemAvailable:    4000 kB\n");

        Assert.Equal(new MemoryInfo(16000L * 1024, 4000L * 1024), memory);
        Assert.Null(HostResourceReader.ParseMemInfo("MemTotal: 16000 kB\n"));
    }

    [Fact]
    public void Sampler_AveragesOverTheWindow_AndDropsSamplesOlderThanFiveMinutes()
    {
        var sampler = new HostResourceSampler(TimeProvider.System, NullLogger<HostResourceSampler>.Instance);
        var start = new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
        NetworkCounter[] Nic(long received, long sent) => [new("id", "乙太網路", 1_000_000_000, received, sent)];

        sampler.Record(start.AddMinutes(-10), new CpuTimes(0, 0), Nic(0, 0));
        sampler.Record(start, new CpuTimes(1000, 2000), Nic(1000, 0));
        sampler.Record(start.AddMinutes(2), new CpuTimes(1500, 3000), Nic(121_000, 60_000));

        var snapshot = sampler.GetSnapshot();

        // 10 分鐘前那筆已丟掉：平均只算後兩筆，idle 500／total 1000＝50%。
        Assert.Equal(TimeSpan.FromMinutes(2), snapshot.Window);
        Assert.Equal(50, snapshot.CpuAveragePercent!.Value, 3);
        Assert.Equal(1000, snapshot.Networks.Single().ReceiveBytesPerSecond, 3);
        Assert.Equal(500, snapshot.Networks.Single().SendBytesPerSecond, 3);
    }

    /// <summary>實際呼叫系統 API／讀 /proc（確認 P/Invoke 宣告正確）：支援的平台一定讀得到合理的數字。</summary>
    [Fact]
    public void Reader_ReadsThisMachine_OnSupportedPlatforms()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            return;
        }

        var cpu = HostResourceReader.ReadCpuTimes();
        var memory = HostResourceReader.ReadMemory();

        Assert.NotNull(cpu);
        Assert.True(cpu.Value.Total > 0 && cpu.Value.Idle <= cpu.Value.Total);
        Assert.NotNull(memory);
        Assert.InRange(memory.Value.AvailableBytes, 1, memory.Value.TotalBytes);
    }

    [Fact]
    public void CpuPercent_IsNullWhenAReadingIsMissingOrTimeDidNotMove()
    {
        Assert.Null(HostResourceSampler.CpuPercent(null, new CpuTimes(1, 2)));
        Assert.Null(HostResourceSampler.CpuPercent(new CpuTimes(1, 2), new CpuTimes(1, 2)));
        Assert.Equal(75, HostResourceSampler.CpuPercent(new CpuTimes(0, 0), new CpuTimes(25, 100))!.Value, 3);
    }
}
