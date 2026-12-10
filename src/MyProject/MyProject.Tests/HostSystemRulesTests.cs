using System.Net.Security;
using MyProject.Web.Health;

namespace MyProject.Tests;

/// <summary>系統健康監控的 HTTPS 憑證、執行環境版本與網站重啟（0.10.56 起）。</summary>
public sealed class HostSystemRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 4, 0, 0, TimeSpan.Zero);

    private static CertificateCheck Certificate(double daysLeft, SslPolicyErrors errors = SslPolicyErrors.None)
        => new("https://erp.example.com", Now.AddDays(daysLeft), errors, null);

    [Theory]
    [InlineData(31, SystemHealthStatus.Healthy)]
    [InlineData(30, SystemHealthStatus.Degraded)]
    [InlineData(7.5, SystemHealthStatus.Degraded)]
    [InlineData(7, SystemHealthStatus.Unhealthy)]
    [InlineData(-1, SystemHealthStatus.Unhealthy)]
    public void Certificate_UsesTheDaysLeft(double daysLeft, SystemHealthStatus expected)
    {
        Assert.Equal(expected, HostSystemRules.EvaluateCertificate(Certificate(daysLeft), Now));
    }

    [Fact]
    public void Certificate_InvalidIsUnhealthy_UnreachableIsNotScored()
    {
        Assert.Equal(SystemHealthStatus.Unhealthy,
            HostSystemRules.EvaluateCertificate(Certificate(300, SslPolicyErrors.RemoteCertificateNameMismatch), Now));
        Assert.Equal(SystemHealthStatus.Healthy,
            HostSystemRules.EvaluateCertificate(new CertificateCheck("https://erp.example.com", null, SslPolicyErrors.None, "連不上。"), Now));
    }

    [Theory]
    [InlineData("11.0.0", "11.0.1", SystemHealthStatus.Degraded)]
    [InlineData("11.0.1", "11.0.1", SystemHealthStatus.Healthy)]
    [InlineData("11.0.2", "11.0.1", SystemHealthStatus.Healthy)]
    [InlineData("11.1.0", "11.0.9", SystemHealthStatus.Healthy)]
    [InlineData("11.0.1", null, SystemHealthStatus.Healthy)]
    public void Runtime_OlderThanBuildIsDegraded(string runtime, string? builtWith, SystemHealthStatus expected)
    {
        Assert.Equal(expected, HostSystemRules.EvaluateRuntime(Version.Parse(runtime), HostSystemRules.ParseVersion(builtWith)));
    }

    [Theory]
    [InlineData("11.0.1", "11.0.1")]
    [InlineData("11.0.1-servicing.26053.18", "11.0.1")]
    [InlineData("11.0.1+abc123", "11.0.1")]
    [InlineData("11.0", "11.0.0")]
    [InlineData("", null)]
    [InlineData("abc", null)]
    public void ParseVersion_KeepsThreeParts(string text, string? expected)
    {
        Assert.Equal(expected is null ? null : Version.Parse(expected), HostSystemRules.ParseVersion(text));
    }

    [Fact]
    public void BuildMetadata_IsTheSdkRuntimeVersion()
    {
        // MyProject.Web.csproj 的 AssemblyMetadata 由 SDK 填入，建置過就一定有值。
        Assert.NotNull(HostSystemRules.ParseVersion(HostSystemInfoReader.BuiltWithRuntime()));
    }

    private static HostRun Run(double hoursAgo, double? stoppedHoursAgo, bool current = false, int pid = 1)
        => new(pid, Now.AddHours(-hoursAgo).UtcDateTime, stoppedHoursAgo is { } stopped ? Now.AddHours(-stopped).UtcDateTime : null, current);

    [Fact]
    public void Restarts_GracefulRecyclesAreFine()
    {
        var summary = HostSystemRules.EvaluateRestarts([Run(30, 20), Run(20, 1), Run(1, null, current: true)], Now.UtcDateTime);

        Assert.Equal(2, summary.Starts);
        Assert.Equal(0, summary.AbnormalExits);
        Assert.Equal(SystemHealthStatus.Healthy, summary.Status);
    }

    [Fact]
    public void Restarts_AnExitWithoutStopIsDegraded()
    {
        // 前一次在 24 小時前啟動，但沒有正常關閉，下一次啟動在 24 小時內：算一次非正常結束。
        var summary = HostSystemRules.EvaluateRestarts([Run(30, null), Run(2, null, current: true)], Now.UtcDateTime);

        Assert.Equal(1, summary.Starts);
        Assert.Equal(1, summary.AbnormalExits);
        Assert.Equal(SystemHealthStatus.Degraded, summary.Status);
    }

    [Fact]
    public void Restarts_OldCrashesAndTheCurrentProcessDoNotCount()
    {
        var summary = HostSystemRules.EvaluateRestarts([Run(60, null), Run(50, 1), Run(1, null, current: true)], Now.UtcDateTime);

        Assert.Equal(0, summary.AbnormalExits);
        Assert.Equal(SystemHealthStatus.Healthy, summary.Status);
    }

    [Theory]
    [InlineData(3, SystemHealthStatus.Healthy)]
    [InlineData(4, SystemHealthStatus.Degraded)]
    public void Restarts_FourStartsIsDegraded(int starts, SystemHealthStatus expected)
    {
        var runs = Enumerable.Range(0, starts)
            .Select(i => Run(20 - i * 5, i == starts - 1 ? null : 20 - i * 5 - 1, current: i == starts - 1))
            .ToList();

        var summary = HostSystemRules.EvaluateRestarts(runs, Now.UtcDateTime);

        Assert.Equal(starts, summary.Starts);
        Assert.Equal(0, summary.AbnormalExits);
        Assert.Equal(expected, summary.Status);
    }

    [Fact]
    public void SystemInfo_ReadsThisMachine()
    {
        var info = HostSystemInfoReader.Read();

        Assert.False(string.IsNullOrWhiteSpace(info.OsDescription));
        Assert.Equal(Environment.Version.ToString(), info.RuntimeVersion);
        Assert.True(info.HostUptime > TimeSpan.Zero);
        Assert.True(info.ThreadCount > 0);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            Assert.NotNull(info.RebootPending);
        }
    }
}
