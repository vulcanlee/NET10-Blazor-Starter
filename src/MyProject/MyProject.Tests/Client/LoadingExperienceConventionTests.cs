using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 換頁與載入體驗（0.10.60 起，使用者 2026/12/11 決定）：網路慢時不要整片空白。
/// <list type="number">
/// <item><b>先畫框架</b>：權限判定（同步）完就 <c>isAccessChecked = true</c>，之後才讀資料；選項與清單能平行就平行讀。</item>
/// <item><b>表格骨架</b>：清單第一次讀資料時，表格的 EmptyTemplate 是 <c>LoadingPlaceholders.TableFirstLoad(hasLoaded)</c>。</item>
/// <item><b>先開窗再讀</b>：開窗方法在第一個 await 之前就開窗（<c>FormLoadGate</c>），窗內以 <c>FormLoading</c> 顯示骨架、「儲存」停用。</item>
/// <item><b>背景請求不閃進度條</b>：定期更新、忙碌時自動更新、推播、打字時的欄位檢查在 <c>ClientActivity.Background()</c> 裡。</item>
/// </list>
/// </summary>
public sealed class LoadingExperienceConventionTests
{
    /// <summary>不套表格骨架的表格（檔名 → 理由）。</summary>
    private static readonly Dictionary<string, string> TablesWithoutSkeleton = new(StringComparer.Ordinal)
    {
        ["TokenUsageGroupTable.razor"] = "子元件：資料由用量頁讀完才傳進來，讀取中的骨架在用量頁。",
    };

    /// <summary>資料到了才畫表格的頁面：表格本身不必套骨架，讀取中改以 <c>LoadingPlaceholders.Block</c> 顯示骨架。</summary>
    private static readonly string[] DrawnAfterData =
    [
        "SystemHealthView.razor",
        "DatabaseUsageView.razor",
        "SystemParameterView.razor",
        "PromptTemplateView.razor",
    ];

    /// <summary>OnInitializedAsync 在 isAccessChecked = true 之前就要 await 的畫面（檔名 → 理由）。</summary>
    private static readonly Dictionary<string, string> AwaitBeforeFrame = new(StringComparer.Ordinal)
    {
    };

    /// <summary>開窗前就要 await 的開窗方法（「檔名:方法」→ 理由）。</summary>
    private static readonly Dictionary<string, string> AwaitBeforeOpening = new(StringComparer.Ordinal)
    {
        ["AiCallLogDetailModal.razor.cs:OnCopyAsync"] = "不是開窗：把區塊文字複製到剪貼簿。",
        ["ExceptionAiAnalysisModal.razor.cs:OnCopyAsync"] = "不是開窗：把分析結果複製到剪貼簿。",
    };

    public static TheoryData<string> ViewMarkupWithTables()
    {
        var data = new TheoryData<string>();
        foreach (var path in ViewFiles("*.razor").Where(p => File.ReadAllText(p).Contains("<Table", StringComparison.Ordinal)))
        {
            data.Add(Path.GetFileName(path));
        }

        return data;
    }

    public static TheoryData<string> ViewCodeWithAccessCheck()
    {
        var data = new TheoryData<string>();
        foreach (var path in ViewFiles("*.razor.cs").Where(p => File.ReadAllText(p).Contains("isAccessChecked = true", StringComparison.Ordinal)))
        {
            data.Add(Path.GetFileName(path));
        }

        return data;
    }

    public static TheoryData<string> ViewCodeWithOpeners()
    {
        var data = new TheoryData<string>();
        foreach (var path in ViewFiles("*.razor.cs").Where(p => Regex.IsMatch(File.ReadAllText(p), @"\bTask On(Add|Edit|Copy)Async\(")))
        {
            data.Add(Path.GetFileName(path));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ViewMarkupWithTables))]
    public void ListTables_ShouldShowASkeletonOnTheFirstLoad(string file)
    {
        if (TablesWithoutSkeleton.ContainsKey(file))
        {
            return;
        }

        var markup = File.ReadAllText(FindView(file));
        if (DrawnAfterData.Contains(file))
        {
            Assert.True(
                markup.Contains("@LoadingPlaceholders.Block", StringComparison.Ordinal),
                $"{file} 的表格資料到了才畫：讀取中要以 @LoadingPlaceholders.Block 顯示骨架。");
            return;
        }

        foreach (Match table in Regex.Matches(markup, @"<Table\b[^>]*>"))
        {
            Assert.True(
                table.Value.Contains("EmptyTemplate=\"@LoadingPlaceholders.TableFirstLoad(", StringComparison.Ordinal),
                $"{file} 的表格沒有第一次讀取的骨架（EmptyTemplate=\"@LoadingPlaceholders.TableFirstLoad(hasLoaded)\"）；不適用時登記在 TablesWithoutSkeleton 並寫理由。");
            Assert.DoesNotMatch(@"\bLoading=""@isLoading""", table.Value);
        }
    }

    [Theory]
    [MemberData(nameof(ViewCodeWithAccessCheck))]
    public void Views_ShouldDrawTheFrameBeforeWaitingForData(string file)
    {
        if (AwaitBeforeFrame.ContainsKey(file))
        {
            return;
        }

        var code = File.ReadAllText(FindView(file));
        var body = MethodBody(code, "OnInitializedAsync");
        Assert.True(body is not null, $"{file} 找不到 OnInitializedAsync。");

        var opened = body!.LastIndexOf("isAccessChecked = true", StringComparison.Ordinal);
        var firstAwait = Regex.Match(body, @"\bawait\b");
        Assert.True(
            opened >= 0 && (!firstAwait.Success || firstAwait.Index > opened),
            $"{file} 在 isAccessChecked = true 之前就 await：資料回來前內容區整片空白。權限判定是同步的，判定完就開；不得已時登記在 AwaitBeforeFrame 並寫理由。");
    }

    [Theory]
    [MemberData(nameof(ViewCodeWithOpeners))]
    public void DialogOpeners_ShouldOpenBeforeWaitingForData(string file)
    {
        var code = File.ReadAllText(FindView(file));
        foreach (var opener in Regex.Matches(code, @"\bTask (?<name>On(Add|Edit|Copy)Async)\(").Select(m => m.Groups["name"].Value).Distinct())
        {
            if (AwaitBeforeOpening.ContainsKey($"{file}:{opener}"))
            {
                continue;
            }

            var body = MethodBody(code, opener);
            Assert.True(body is not null, $"{file} 找不到 {opener}。");
            var firstAwait = Regex.Match(body!, @"\bawait\b(?! Task\.CompletedTask)");
            if (!firstAwait.Success)
            {
                continue;
            }

            var before = body![..firstAwait.Index];
            Assert.True(
                Regex.IsMatch(before, @"\bvar load = \w+\.Begin\(\);") && Regex.IsMatch(before, @"\b\w*[vV]isible = true;"),
                $"{file} 的 {opener} 先 await 才開窗：按下後沒有任何回饋。先 formLoad.Begin() 並開窗，窗內以 FormLoading 顯示骨架；不得已時登記在 AwaitBeforeOpening 並寫理由。");
        }
    }

    [Theory]
    [MemberData(nameof(ViewCodeWithOpeners))]
    public void DialogsThatLoadFirst_ShouldShowTheSkeletonAndDisableSaving(string file)
    {
        var code = File.ReadAllText(FindView(file));
        if (!code.Contains("formLoad.Begin()", StringComparison.Ordinal))
        {
            return;
        }

        var markup = File.ReadAllText(FindView(file[..^3]));
        Assert.Contains("<FormLoading Loading=\"@formLoad.IsLoading\"", markup, StringComparison.Ordinal);
        Assert.Contains("Disabled = formLoad.IsLoading", markup, StringComparison.Ordinal);
        Assert.Contains("if (formLoad.IsLoading)", code, StringComparison.Ordinal);
        Assert.Contains("formLoad.Cancel();", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Layout", "PeriodicRefresh.cs")]
    [InlineData("Layout", "BusyAutoRefresh.cs")]
    [InlineData("Layout", "ClientPushConnection.cs")]
    [InlineData("Commons", "AsyncFieldCheck.cs")]
    public void BackgroundRequests_ShouldNotDriveTheTopProgressBar(string folder, string file)
    {
        var code = File.ReadAllText(Path.Combine(SourceTree.Client, folder, file));

        Assert.Contains("ClientActivity.Background()", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ApiClient_ShouldCountForegroundRequests_AndExcludeStreams()
    {
        var code = File.ReadAllText(Path.Combine(SourceTree.Client, "Api", "ApiClient.cs"));

        Assert.Contains("activity?.Begin()", MethodBody(code, "TrackAsync"), StringComparison.Ordinal);
        Assert.Contains("ClientActivity.Background()", MethodBody(code, "SendStreamOnceAsync"), StringComparison.Ordinal);
    }

    [Fact]
    public void RootComponent_ShouldHostTheTopProgressBar()
        => Assert.Contains("<ClientTopProgress />", File.ReadAllText(Path.Combine(SourceTree.Client, "ClientRoutes.razor")), StringComparison.Ordinal);

    [Fact]
    public void CrudGeneratorTemplate_ShouldFollowTheLoadingRules()
    {
        var folder = Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__");
        var markup = File.ReadAllText(Path.Combine(folder, "__Name__ViewView.razor.tmpl"));
        var code = File.ReadAllText(Path.Combine(folder, "__Name__ViewView.razor.cs.tmpl"));

        Assert.Contains("EmptyTemplate=\"@LoadingPlaceholders.TableFirstLoad(hasLoaded)\"", markup, StringComparison.Ordinal);
        Assert.Contains("<FormLoading Loading=\"@formLoad.IsLoading\"", markup, StringComparison.Ordinal);
        Assert.Contains("Disabled = formLoad.IsLoading", markup, StringComparison.Ordinal);
        Assert.Contains("hasLoaded = true;", code, StringComparison.Ordinal);
        // 0.10.63 起最前面可先擋下連不上伺服器的情況（ServerReachability.BlockIfUnreachable，同步、不開窗）。
        Assert.Matches(@"Task OnEditAsync\([^)]*\)\s*\{(\s*if \(Reachability\.BlockIfUnreachable\(\w+\)\)\s*\{\s*return;\s*\})?(\s*//[^\r\n]*)?\s*var load = formLoad\.Begin\(\);", code);
        Assert.Contains("formLoad.Cancel();", code, StringComparison.Ordinal);
    }

    private static IEnumerable<string> ViewFiles(string pattern)
        => Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), pattern, SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string FindView(string file)
        => ViewFiles(file).Single();

    /// <summary>方法本體（以大括號配對；字串與註解裡的大括號在這些檔案裡不會不成對）。</summary>
    private static string? MethodBody(string code, string method)
    {
        var match = Regex.Match(code, $@"\b{method}\([^)]*\)\s*(where[^{{]*)?\{{");
        if (!match.Success)
        {
            return null;
        }

        var depth = 0;
        for (var i = match.Index + match.Length - 1; i < code.Length; i++)
        {
            depth += code[i] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return code[(match.Index + match.Length)..i];
            }
        }

        return null;
    }
}
