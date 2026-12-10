using System.Globalization;
using System.Runtime.InteropServices;

namespace MyProject.Web.Health;

/// <summary>整機 CPU 的累計時間（單位依平台而定，只拿來算兩次取樣的差值）。</summary>
public readonly record struct CpuTimes(ulong Idle, ulong Total);

/// <summary>整機實體記憶體（位元組）。</summary>
/// <param name="SwapTotalBytes">Windows 是認可記憶體上限（實體＋分頁檔），Linux 是 Swap 大小（0.10.56 起，只顯示）。</param>
/// <param name="SwapFreeBytes">Windows 是還能認可的記憶體，Linux 是 Swap 剩餘。</param>
public readonly record struct MemoryInfo(long TotalBytes, long AvailableBytes, long? SwapTotalBytes = null, long? SwapFreeBytes = null);

/// <summary>
/// 讀這台電腦的 CPU 與記憶體（系統健康監控的「CPU」「記憶體」兩項）：
/// Windows 用系統 API（<c>GetSystemTimes</c>、<c>GlobalMemoryStatusEx</c>），Linux 讀 <c>/proc/stat</c>、<c>/proc/meminfo</c>；
/// 其他平台或讀不到回 null（畫面顯示「無法取得」、不扣分）。失敗由呼叫端（<see cref="HostResourceSampler"/>、<see cref="SystemHealthService"/>）記錄。
/// </summary>
public static class HostResourceReader
{
    public static CpuTimes? ReadCpuTimes()
    {
        if (OperatingSystem.IsWindows())
        {
            // kernel 時間已包含 idle 時間。
            return GetSystemTimes(out var idle, out var kernel, out var user)
                ? new CpuTimes(idle, kernel + user)
                : null;
        }

        return OperatingSystem.IsLinux() ? ParseProcStat(File.ReadAllText("/proc/stat")) : null;
    }

    public static MemoryInfo? ReadMemory()
    {
        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            return GlobalMemoryStatusEx(ref status) && status.TotalPhys > 0
                ? new MemoryInfo((long)status.TotalPhys, (long)status.AvailPhys, (long)status.TotalPageFile, (long)status.AvailPageFile)
                : null;
        }

        return OperatingSystem.IsLinux() ? ParseMemInfo(File.ReadAllText("/proc/meminfo")) : null;
    }

    /// <summary>
    /// <c>/proc/stat</c> 的第一行：<c>cpu user nice system idle iowait irq softirq steal …</c>。
    /// idle＝idle＋iowait；total＝前 8 欄加總（guest 已含在 user 裡，不重複加）。
    /// </summary>
    internal static CpuTimes? ParseProcStat(string content)
    {
        var firstLine = content.Split('\n', 2)[0];
        var parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5 || parts[0] != "cpu")
        {
            return null;
        }

        var values = new List<ulong>();
        foreach (var part in parts.Skip(1).Take(8))
        {
            if (!ulong.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                return null;
            }

            values.Add(value);
        }

        var idle = values[3] + (values.Count > 4 ? values[4] : 0);
        ulong total = 0;
        foreach (var value in values)
        {
            total += value;
        }

        return new CpuTimes(idle, total);
    }

    /// <summary><c>/proc/meminfo</c> 的 <c>MemTotal</c>、<c>MemAvailable</c>、<c>SwapTotal</c>、<c>SwapFree</c>（單位 kB）。</summary>
    internal static MemoryInfo? ParseMemInfo(string content)
    {
        long? total = null;
        long? available = null;
        long? swapTotal = null;
        long? swapFree = null;
        foreach (var line in content.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var kb))
            {
                continue;
            }

            switch (parts[0])
            {
                case "MemTotal:":
                    total = kb * 1024;
                    break;
                case "MemAvailable:":
                    available = kb * 1024;
                    break;
                case "SwapTotal:":
                    swapTotal = kb * 1024;
                    break;
                case "SwapFree:":
                    swapFree = kb * 1024;
                    break;
            }
        }

        return total is > 0 && available is { } availableBytes ? new MemoryInfo(total.Value, availableBytes, swapTotal, swapFree) : null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong lpIdleTime, out ulong lpKernelTime, out ulong lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }
}
