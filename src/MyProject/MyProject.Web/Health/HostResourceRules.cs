using MyProject.Models.Systems;
using MyProject.Share.Helpers;
using MyProject.Web.SystemReports;

namespace MyProject.Web.Health;

/// <summary>一顆磁碟在健康頁的結果。</summary>
/// <param name="Root">磁碟根目錄；讀不到時是設定的路徑。</param>
/// <param name="Purposes">放在這顆磁碟上的東西（程式、資料庫、各資料目錄）；不評分的磁碟是空的。</param>
/// <param name="TotalBytes">讀不到時為 null。</param>
/// <param name="IsScored">程式與資料目錄所在的磁碟才列入評分；其他本機硬碟只列出。</param>
public sealed record HostDriveUsage(
    string Root,
    IReadOnlyList<string> Purposes,
    long? TotalBytes,
    long? FreeBytes,
    bool IsScored,
    SystemHealthStatus Status)
{
    public double? FreePercent => TotalBytes is > 0 && FreeBytes is { } free ? free * 100.0 / TotalBytes.Value : null;
}

/// <summary>
/// 主機資源（CPU、記憶體、磁碟空間）的判定規則。純函式，門檻集中在這裡。
/// 磁碟門檻沿用系統巡檢的參數（<see cref="SystemReportSettings"/>），兩邊判定一致、改一處兩邊都生效。
/// </summary>
public static class HostResourceRules
{
    public static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(5);

    /// <summary>CPU 平均的取樣範圍。</summary>
    public static readonly TimeSpan CpuWindow = TimeSpan.FromMinutes(5);

    /// <summary>取樣不滿這麼久顯示「取樣中」、視為正常（網站剛啟動或應用程式集區剛回收）。</summary>
    public static readonly TimeSpan CpuMinimumWindow = TimeSpan.FromMinutes(1);

    public const double CpuDegradedPercent = 85;
    public const double CpuUnhealthyPercent = 95;
    public const double MemoryDegradedFreePercent = 15;
    public const double MemoryUnhealthyFreePercent = 5;

    private const long Gb = 1024L * 1024 * 1024;

    /// <summary>CPU 平均夠久才判定（讀不到或取樣不足都算正常）。</summary>
    public static bool HasEnoughCpuSamples(HostResourceSnapshot snapshot)
        => snapshot.CpuSupported && snapshot.CpuAveragePercent is not null && snapshot.Window >= CpuMinimumWindow;

    public static SystemHealthStatus EvaluateCpu(HostResourceSnapshot snapshot)
    {
        if (!HasEnoughCpuSamples(snapshot))
        {
            return SystemHealthStatus.Healthy;
        }

        var average = snapshot.CpuAveragePercent!.Value;
        return average >= CpuUnhealthyPercent ? SystemHealthStatus.Unhealthy
            : average >= CpuDegradedPercent ? SystemHealthStatus.Degraded
            : SystemHealthStatus.Healthy;
    }

    /// <summary>整機可用實體記憶體比例；讀不到算正常。</summary>
    public static SystemHealthStatus EvaluateMemory(MemoryInfo? memory)
    {
        if (memory is not { TotalBytes: > 0 } m)
        {
            return SystemHealthStatus.Healthy;
        }

        var freePercent = m.AvailableBytes * 100.0 / m.TotalBytes;
        return freePercent < MemoryUnhealthyFreePercent ? SystemHealthStatus.Unhealthy
            : freePercent < MemoryDegradedFreePercent ? SystemHealthStatus.Degraded
            : SystemHealthStatus.Healthy;
    }

    /// <summary>與巡檢 CAP-VOLUME 相同的門檻：紅線＝異常、橙線＝警示；評分的磁碟讀不到＝異常。</summary>
    public static SystemHealthStatus EvaluateDisk(VolumeInfo? volume, SystemReportSettings settings)
    {
        if (volume is null)
        {
            return SystemHealthStatus.Unhealthy;
        }

        var percent = volume.TotalBytes <= 0 ? 0 : volume.FreeBytes * 100.0 / volume.TotalBytes;
        if (percent < settings.CapacityRedFreePercent || (settings.CapacityRedFreeGb > 0 && volume.FreeBytes < settings.CapacityRedFreeGb * Gb))
        {
            return SystemHealthStatus.Unhealthy;
        }

        return percent < settings.EffectiveOrangeFreePercent ? SystemHealthStatus.Degraded : SystemHealthStatus.Healthy;
    }

    /// <summary>
    /// 組出磁碟清單：先列評分的（依路徑所在磁碟合併、記用途；讀不到的各自一列），再列其他本機硬碟（不評分、不判定）。
    /// 空白路徑略過（沒設定是「檔案系統」那一項的問題，不是磁碟空間）。
    /// </summary>
    public static List<HostDriveUsage> CollectDrives(
        IEnumerable<KeyValuePair<string, string?>> scoredPaths,
        Func<string?, VolumeInfo?> resolve,
        IEnumerable<VolumeInfo> otherLocalDrives,
        SystemReportSettings settings)
    {
        var comparer = PathComparison.Current == StringComparison.Ordinal ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var order = new List<string>();
        var volumes = new Dictionary<string, (VolumeInfo? Info, List<string> Purposes)>(comparer);

        foreach (var (purpose, path) in scoredPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var info = resolve(path);
            var key = info?.Root ?? path;
            if (!volumes.TryGetValue(key, out var entry))
            {
                entry = (info, []);
                volumes[key] = entry;
                order.Add(key);
            }

            if (!entry.Purposes.Contains(purpose))
            {
                entry.Purposes.Add(purpose);
            }
        }

        var result = order.Select(key =>
        {
            var (info, purposes) = volumes[key];
            return new HostDriveUsage(key, purposes, info?.TotalBytes, info?.FreeBytes, IsScored: true, EvaluateDisk(info, settings));
        }).ToList();

        foreach (var drive in otherLocalDrives)
        {
            if (!volumes.ContainsKey(drive.Root))
            {
                volumes[drive.Root] = (drive, []);
                result.Add(new HostDriveUsage(drive.Root, [], drive.TotalBytes, drive.FreeBytes, IsScored: false, SystemHealthStatus.Healthy));
            }
        }

        return result;
    }

    /// <summary>評分磁碟中最差的狀態；沒有任何評分磁碟算正常。</summary>
    public static SystemHealthStatus Worst(IEnumerable<HostDriveUsage> drives)
        => drives.Where(x => x.IsScored).Select(x => x.Status).DefaultIfEmpty(SystemHealthStatus.Healthy).Max();
}
