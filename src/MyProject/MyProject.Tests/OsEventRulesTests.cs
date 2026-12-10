using Microsoft.Extensions.Logging.Abstractions;
using MyProject.Web.Health;

namespace MyProject.Tests;

/// <summary>
/// 系統健康監控的「作業系統事件」（0.10.56 起）：只算挑過的來源與編號、只算本網站的程序與集區、嚴重事件 24 小時內才是異常。
/// </summary>
public sealed class OsEventRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private const string ContentRoot = @"C:\Sites\MyProject\";

    /// <summary>本網站兩次執行：PID 100 正常關閉，PID 200 是目前的程序。</summary>
    private static readonly OsEventContext Context = new(
        [
            new HostRun(100, Now.AddDays(-3).UtcDateTime, Now.AddDays(-2).UtcDateTime, IsCurrent: false),
            new HostRun(200, Now.AddDays(-2).UtcDateTime, null, IsCurrent: true),
        ],
        "MyProjectPool",
        ContentRoot);

    private static OsEvent Event(
        string log, string provider, int id, TimeSpan ago, int? processId = null, string[]? data = null, string message = "", int level = 2)
        => new(Now - ago, log, provider, id, level, processId, data ?? [], message);

    [Fact]
    public void SiteCrash_OnlyCountsThisSitesProcesses()
    {
        var ours = Event("Application", ".NET Runtime", 1026, TimeSpan.FromHours(1), processId: 200);
        var other = Event("Application", ".NET Runtime", 1026, TimeSpan.FromHours(1), processId: 999);
        // PID 100 在 2 天前就正常關閉了，之後同一個 PID 的事件不是本網站的。
        var reusedPid = Event("Application", ".NET Runtime", 1026, TimeSpan.FromHours(1), processId: 100);

        Assert.Equal(OsEventKind.SiteCrash, OsEventRules.Classify(ours, Context));
        Assert.Null(OsEventRules.Classify(other, Context));
        Assert.Null(OsEventRules.Classify(reusedPid, Context));
    }

    [Fact]
    public void ApplicationError_ReadsTheFaultingProcessIdFromTheData()
    {
        static string[] Data(string pid) => ["w3wp.exe", "", "", "", "", "", "", "", pid];

        Assert.Equal(OsEventKind.SiteCrash, OsEventRules.Classify(
            Event("Application", "Application Error", 1000, TimeSpan.FromHours(1), processId: 4, data: Data("200")), Context));
        Assert.Equal(OsEventKind.SiteCrash, OsEventRules.Classify(
            Event("Application", "Application Error", 1000, TimeSpan.FromHours(1), processId: 4, data: Data("0xc8")), Context));
        Assert.Null(OsEventRules.Classify(
            Event("Application", "Application Error", 1000, TimeSpan.FromHours(1), processId: 200, data: Data("999")), Context));
    }

    [Fact]
    public void ModuleErrors_MatchByProcessOrContentRoot_AndOnlyErrorLevel()
    {
        var byPath = Event("Application", "IIS AspNetCore Module V2", 1011, TimeSpan.FromHours(1),
            message: @"Application '/LM/W3SVC/2/ROOT' with physical root 'C:\Sites\MyProject\' failed to load coreclr.");
        var otherSite = Event("Application", "IIS AspNetCore Module V2", 1011, TimeSpan.FromHours(1),
            message: @"Application '/LM/W3SVC/3/ROOT' with physical root 'C:\Sites\Other\' failed.");
        var information = Event("Application", "IIS AspNetCore Module V2", 1001, TimeSpan.FromHours(1), processId: 200, level: 4);

        Assert.Equal(OsEventKind.SiteStartFailure, OsEventRules.Classify(byPath, Context));
        Assert.Null(OsEventRules.Classify(otherSite, Context));
        Assert.Null(OsEventRules.Classify(information, Context));
    }

    [Fact]
    public void AppPoolEvents_MatchThisSitesPool()
    {
        Assert.Equal(OsEventKind.AppPoolFailure, OsEventRules.Classify(
            Event("System", "Microsoft-Windows-WAS", 5011, TimeSpan.FromDays(2), data: ["myprojectpool", "4321"]), Context));
        Assert.Null(OsEventRules.Classify(
            Event("System", "Microsoft-Windows-WAS", 5011, TimeSpan.FromDays(2), data: ["OtherPool", "4321"]), Context));
        Assert.Equal(OsEventKind.AppPoolFailure, OsEventRules.Classify(
            Event("System", "Microsoft-Windows-WAS", 5011, TimeSpan.FromHours(1), data: ["DefaultAppPool", "200"]),
            Context with { AppPoolName = null }));
    }

    [Theory]
    [InlineData("disk", 7, OsEventKind.DiskError)]
    [InlineData("disk", 51, OsEventKind.DiskError)]
    [InlineData("Ntfs", 55, OsEventKind.DiskError)]
    [InlineData("disk", 153, OsEventKind.DiskRetry)]
    [InlineData("Microsoft-Windows-Kernel-Power", 41, OsEventKind.UnexpectedShutdown)]
    [InlineData("EventLog", 6008, OsEventKind.UnexpectedShutdown)]
    [InlineData("Microsoft-Windows-Time-Service", 129, OsEventKind.TimeSync)]
    public void MachineEvents_AreClassifiedWithoutSiteMatching(string provider, int id, OsEventKind expected)
    {
        Assert.Equal(expected, OsEventRules.Classify(Event("System", provider, id, TimeSpan.FromHours(1)), Context));
    }

    [Fact]
    public void UnlistedEvents_AreIgnored()
    {
        Assert.Null(OsEventRules.Classify(Event("System", "disk", 11, TimeSpan.FromHours(1)), Context));
        Assert.Null(OsEventRules.Classify(Event("System", "Service Control Manager", 7031, TimeSpan.FromHours(1)), Context));
        Assert.Null(OsEventRules.Classify(Event("Application", "disk", 7, TimeSpan.FromHours(1)), Context));
    }

    [Fact]
    public void Evaluate_SevereWithin24Hours_IsUnhealthy_OtherwiseDegraded()
    {
        static SystemHealthStatus Evaluate(params OsEvent[] events)
            => OsEventRules.Evaluate(OsEventRules.Match(events, Context, Now), Now);

        Assert.Equal(SystemHealthStatus.Healthy, Evaluate());
        Assert.Equal(SystemHealthStatus.Unhealthy, Evaluate(Event("System", "disk", 7, TimeSpan.FromHours(23))));
        Assert.Equal(SystemHealthStatus.Degraded, Evaluate(Event("System", "disk", 7, TimeSpan.FromHours(25))));
        Assert.Equal(SystemHealthStatus.Degraded, Evaluate(Event("System", "EventLog", 6008, TimeSpan.FromHours(1))));
        Assert.Equal(SystemHealthStatus.Degraded, Evaluate(Event("System", "EventLog", 6008, TimeSpan.FromDays(6.9))));
        // 7 天以前的不算。
        Assert.Equal(SystemHealthStatus.Healthy, Evaluate(Event("System", "disk", 7, TimeSpan.FromDays(7.1))));
    }

    [Fact]
    public void Match_ReturnsNewestFirst()
    {
        var matches = OsEventRules.Match(
            [Event("System", "EventLog", 6008, TimeSpan.FromDays(3)), Event("System", "disk", 153, TimeSpan.FromHours(2))],
            Context,
            Now);

        Assert.Equal([OsEventKind.DiskRetry, OsEventKind.UnexpectedShutdown], matches.Select(x => x.Kind));
    }

    [Theory]
    [InlineData("1234", 1234)]
    [InlineData("0x4d2", 1234)]
    [InlineData(" 0X4D2 ", 1234)]
    [InlineData("", null)]
    [InlineData("w3wp.exe", null)]
    public void ParseProcessId_AcceptsDecimalAndHex(string value, int? expected)
    {
        Assert.Equal(expected, OsEventRules.ParseProcessId(value));
    }

    [Fact]
    public void Query_ListsEveryProviderOfTheLog()
    {
        var query = OsEventReader.BuildQuery("System");

        Assert.Contains("timediff(@SystemTime) <= 604800000", query, StringComparison.Ordinal);
        Assert.Contains("(Provider[@Name='disk'] and (EventID=7 or EventID=51))", query, StringComparison.Ordinal);
        Assert.Contains("(Provider[@Name='Microsoft-Windows-WAS'] and (EventID=5002 or EventID=5009 or EventID=5010 or EventID=5011))", query, StringComparison.Ordinal);
        Assert.DoesNotContain(".NET Runtime", query, StringComparison.Ordinal);
        Assert.Contains("Provider[@Name='IIS AspNetCore Module V2']", OsEventReader.BuildQuery("Application"), StringComparison.Ordinal);
    }

    [Fact]
    public void Reader_ReadsThisMachine_OrExplainsWhyNot()
    {
        var result = new OsEventReader(TimeProvider.System, NullLogger<OsEventReader>.Instance).Read();

        if (OperatingSystem.IsWindows())
        {
            // 開發機與測試主機都讀得到事件記錄；讀不到時 Unavailable 會寫原因。
            Assert.Null(result.Unavailable);
            Assert.All(result.Events, x => Assert.True(x.Time >= DateTimeOffset.UtcNow - OsEventRules.Window - TimeSpan.FromMinutes(1)));
        }
        else
        {
            Assert.NotNull(result.Unavailable);
            Assert.Empty(result.Events);
        }
    }
}
