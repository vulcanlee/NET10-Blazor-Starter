using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace MyProject.Web.Health;

/// <summary>主機與網站程序的基本資訊（0.10.56 起，健康頁「作業系統與網站程序」，只顯示、不評分）。</summary>
/// <param name="BuiltWithRuntime">建置時 SDK 內含的 .NET 執行環境版本；讀不到是 null。</param>
/// <param name="AppPoolName">IIS 應用程式集區；不是 IIS 時是 null。</param>
/// <param name="HostUptime">主機已開機多久。</param>
/// <param name="RebootPending">是否有更新等待重新開機；讀不到是 null。</param>
/// <param name="GcHeapBytes">網站程序的受控記憶體（GC 堆積）。</param>
public sealed record HostSystemInfo(
    string OsDescription,
    string OsArchitecture,
    string MachineName,
    string RuntimeVersion,
    string AspNetCoreVersion,
    string? BuiltWithRuntime,
    string ProcessAccount,
    string? AppPoolName,
    TimeSpan HostUptime,
    DateTimeOffset ProcessStartedAt,
    int ThreadCount,
    int HandleCount,
    long GcHeapBytes,
    bool? RebootPending);

/// <summary>
/// 讀主機與網站程序的基本資訊。讀不到的欄位給 null，不丟例外（只顯示，不值得讓整頁失敗）。
/// 「建置時的執行環境版本」來自 <c>MyProject.Web.csproj</c> 的 <c>AssemblyMetadata("BuiltWithNetCoreApp")</c>。
/// </summary>
public static class HostSystemInfoReader
{
    public const string BuiltWithMetadataKey = "BuiltWithNetCoreApp";

    public static HostSystemInfo Read()
    {
        using var process = Process.GetCurrentProcess();
        return new HostSystemInfo(
            RuntimeInformation.OSDescription,
            RuntimeInformation.OSArchitecture.ToString(),
            Environment.MachineName,
            Environment.Version.ToString(),
            InformationalVersion(typeof(WebApplication).Assembly) ?? "－",
            BuiltWithRuntime(),
            string.IsNullOrEmpty(Environment.UserDomainName) ? Environment.UserName : $@"{Environment.UserDomainName}\{Environment.UserName}",
            Environment.GetEnvironmentVariable("APP_POOL_ID"),
            TimeSpan.FromMilliseconds(Environment.TickCount64),
            new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero),
            process.Threads.Count,
            process.HandleCount,
            GC.GetTotalMemory(forceFullCollection: false),
            IsRebootPending());
    }

    /// <summary>建置時 SDK 內含的 .NET 執行環境版本（例如 <c>11.0.1</c>）。</summary>
    public static string? BuiltWithRuntime()
        => typeof(HostSystemInfoReader).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(x => x.Key == BuiltWithMetadataKey)?.Value is { Length: > 0 } value ? value : null;

    private static string? InformationalVersion(Assembly assembly)
        => assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];

    private static bool? IsRebootPending()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return WindowsRebootPending();
            }

            return OperatingSystem.IsLinux() ? File.Exists("/var/run/reboot-required") : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool WindowsRebootPending()
    {
        // Windows 更新與元件服務各自記錄「要重新開機」；兩者任一存在就是有更新等著重開機。
        using var servicing = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        using var update = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        return servicing is not null || update is not null;
    }
}
