using System.Text.RegularExpressions;
using AntDesign;
using MyProject.Web.Client.Commons;

namespace MyProject.Tests.Client;

/// <summary>
/// 伺服器連不上時（0.10.63 起，使用者 2026/12/12 決定）：畫面上方的連線狀態列常駐說明（<c>ClientOfflineBar</c>，見 <c>PwaStatusBarTests</c>），
/// <c>ApiClient</c> 不送出一般請求（見 <c>ClientSessionTests</c>），開編輯窗之前先擋下（<see cref="ServerReachability.BlockIfUnreachable"/>）。
/// </summary>
public sealed class ServerReachabilityTests
{
    private static ServerReachability Create() => new(delay: (_, cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken));

    [Fact]
    public void BlockIfUnreachable_ShouldLetThingsThrough_WhileTheServerIsReachable()
    {
        using var reachability = Create();
        var flashes = 0;
        reachability.Flashed += () => flashes++;

        Assert.False(reachability.BlockIfUnreachable(new NotificationService()));
        Assert.Equal(0, flashes);
    }

    [Fact]
    public void BlockIfUnreachable_ShouldExplainAndFlash_WhileTheServerIsUnreachable()
    {
        using var reachability = Create();
        var flashes = 0;
        reachability.Flashed += () => flashes++;
        reachability.ReportUnreachable("HttpRequestException: offline");

        Assert.True(reachability.BlockIfUnreachable(new NotificationService()));
        Assert.Equal(1, flashes);
    }

    [Fact]
    public async Task Reports_ShouldOnlyRaiseChangedOnTransitions_AndKeepTheFirstOutageTime()
    {
        using var reachability = Create();
        var changes = 0;
        reachability.Changed += () =>
        {
            Interlocked.Increment(ref changes);
            return Task.CompletedTask;
        };

        reachability.ReportReachable();
        Assert.Equal(0, Volatile.Read(ref changes));

        reachability.ReportUnreachable("HttpRequestException: offline");
        var since = reachability.Since;
        await Task.Yield();
        reachability.ReportUnreachable("HTTP 503");

        Assert.Equal(since, reachability.Since);
        Assert.Equal("HTTP 503", reachability.LastError);
        Assert.Equal(1, Volatile.Read(ref changes)); // 只有「開始倒數」那一次

        reachability.ReportReachable();
        Assert.False(reachability.IsUnreachable);
        Assert.Null(reachability.NextRetryAt);
        Assert.Equal(2, Volatile.Read(ref changes));
    }

    /// <summary>自動探測是背景輪詢：不推動頂端進度條（<see cref="ClientActivity.Background"/>，CLAUDE.md 的規則）。</summary>
    [Fact]
    public async Task Probe_ShouldRunAsABackgroundRequest()
    {
        using var reachability = new ServerReachability(delay: (_, _) => Task.CompletedTask);
        var probed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        reachability.UseProbe(() =>
        {
            probed.TrySetResult(ClientActivity.IsInBackground);
            reachability.ReportReachable();
            return Task.CompletedTask;
        });

        reachability.ReportUnreachable("HttpRequestException: offline");

        Assert.True(await probed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void RetryDelays_ShouldGrowAndStopAtThirtySeconds()
        => Assert.Equal([5, 10, 20, 30], ServerReachability.RetryDelays.Select(x => (int)x.TotalSeconds));

    /// <summary>
    /// 有編輯窗的頁面（經 <c>FormLoadGate</c> 先開窗再讀）與 CRUD 產生器樣板：開窗方法第一件事是確認伺服器連得上，
    /// 連不上就說明、不開窗（不要讓使用者填了半天才發現存不了）。
    /// </summary>
    [Fact]
    public void OpenDialogMethods_ShouldFirstCheckTheServerIsReachable()
    {
        var files = Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains("formLoad.Begin()", StringComparison.Ordinal))
            .Append(Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__", "__Name__ViewView.razor.cs.tmpl"))
            .ToList();
        Assert.True(files.Count >= 7, $"只找到 {files.Count} 個檔案");

        var missing = new List<string>();
        foreach (var file in files)
        {
            var code = File.ReadAllText(file);
            foreach (Match opener in Regex.Matches(code, @"\bTask (?<name>On(Add|Edit|Copy)Async)\([^)]*\)\s*\{(?<body>[^\r\n]*\r?\n[^\r\n]*)"))
            {
                if (!Regex.IsMatch(opener.Groups["body"].Value, @"^\s*if \(Reachability\.BlockIfUnreachable\(\w+\)\)"))
                {
                    missing.Add($"{Path.GetFileName(file)}.{opener.Groups["name"].Value}");
                }
            }
        }

        Assert.True(missing.Count == 0, "開窗方法的第一行要是 if (Reachability.BlockIfUnreachable(…)) { return; }：" + string.Join("、", missing));
    }
}
