namespace MyProject.Tests.Client;

/// <summary>
/// 確認強度跟後果成正比（0.10.67 起，可用性報告 P4；使用者 2026/12/13 決定）：
/// 永久刪除單筆、清空全部、依日期／天數批次清除、資料保留的清理，一律 <c>ConfirmDialog.AskIrreversibleAsync</c>
/// （要打字才能按：永久刪除打那一筆的名稱，其他打「確認」），不可退回一般的紅色確認；CRUD 產生器樣板照做。
/// 另外，七個查詢頁的日期區間一律經 <c>DateRangeRules</c>（選擇器擋、按查詢時再擋），不再讓「結束早於開始」默默查出空結果。
/// </summary>
public sealed class IrreversibleConfirmConventionTests
{
    /// <summary>無法復原的動作的處理方法名稱。</summary>
    private static readonly string[] IrreversibleMethods = ["Task OnPurgeAsync(", "Task OnClearAllAsync("];

    /// <summary>方法裡第一個出現的確認方式（往後看這麼多字）。</summary>
    private const int Window = 1500;

    /// <summary>查詢頁與它們的起訖欄位。</summary>
    public static TheoryData<string, string, string> QueryPages => new()
    {
        { "Views/Admins/AuditLogView", "startTime", "endTime" },
        { "Views/Admins/EmailLogView", "startTime", "endTime" },
        { "Views/Admins/ExceptionLogView", "startTime", "endTime" },
        { "Views/Admins/SystemReportView", "fromDate", "toDate" },
        { "Views/Analytics/LogViewerView", "startTime", "endTime" },
        { "Views/Analytics/AiCallLogView", "startDate", "endDate" },
        { "Views/Analytics/TokenUsageView", "startDate", "endDate" },
    };

    [Fact]
    public void PurgeAndClearAll_ShouldRequireTyping()
    {
        var files = Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor.cs", SearchOption.AllDirectories)
            .Append(Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__", "__Name__ViewView.razor.cs.tmpl"));

        var found = 0;
        var violations = new List<string>();
        foreach (var file in files)
        {
            var code = File.ReadAllText(file);
            foreach (var method in IrreversibleMethods)
            {
                for (var at = code.IndexOf(method, StringComparison.Ordinal); at >= 0; at = code.IndexOf(method, at + 1, StringComparison.Ordinal))
                {
                    found++;
                    var body = code.Substring(at, Math.Min(Window, code.Length - at));
                    if (FirstConfirm(body) is not ("AskIrreversibleAsync(" or "DestructiveAction.RunAsync("))
                    {
                        violations.Add($"{Path.GetFileName(file)} {method.TrimEnd('(')}");
                    }
                }
            }
        }

        // 使用者、角色、分類、團隊、專案、樣板的永久刪除，稽核與例外的清除，以及四個日誌頁的清空全部。
        Assert.True(found >= 12, $"只找到 {found} 個永久刪除／清空方法，比對規則可能失效");
        Assert.True(violations.Count == 0,
            "無法復原的動作要用 ConfirmDialog.AskIrreversibleAsync（永久刪除打名稱、其他打 ConfirmDialog.ConfirmWord）"
                + "或 DestructiveAction.RunAsync，不要用 AskDestructiveAsync／AskAsync：" + string.Join("、", violations));
    }

    [Fact]
    public void BatchPurgeAndRetention_ShouldRequireTyping()
    {
        var destructiveAction = File.ReadAllText(SourceTree.UiFile("Commons/DestructiveAction.cs"));
        Assert.Contains("ConfirmDialog.AskIrreversibleAsync(", destructiveAction, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfirmDialog.AskDestructiveAsync(", destructiveAction, StringComparison.Ordinal);

        var retention = File.ReadAllText(SourceTree.UiFile("Views/Admins/DataRetentionView.razor.cs"));
        Assert.Contains("AskIrreversibleAsync(ModalService, \"立即清理\"", retention, StringComparison.Ordinal);
        Assert.Contains("AskIrreversibleAsync(ModalService, \"自訂清除\"", retention, StringComparison.Ordinal);
        Assert.DoesNotContain("AskDestructiveAsync(", retention, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(QueryPages))]
    public void QueryPages_ShouldBlockReversedDateRanges(string page, string start, string end)
    {
        var markup = File.ReadAllText(SourceTree.UiFile(page + ".razor"));
        var code = File.ReadAllText(SourceTree.UiFile(page + ".razor.cs"));

        Assert.Contains($"DisabledDate=\"@DateRangeRules.NotAfter({end})\"", markup, StringComparison.Ordinal);
        Assert.Contains($"DisabledDate=\"@DateRangeRules.NotBefore({start})\"", markup, StringComparison.Ordinal);
        Assert.Contains($"DateRangeRules.BlockIfReversed(", code, StringComparison.Ordinal);
        Assert.Contains($", {start}, {end})", code, StringComparison.Ordinal);
    }

    private static string? FirstConfirm(string body)
    {
        string[] kinds = ["AskIrreversibleAsync(", "DestructiveAction.RunAsync(", "AskDestructiveAsync(", "AskAsync(", "AskSoftDeleteRecordAsync("];
        return kinds
            .Select(kind => (Kind: kind, At: body.IndexOf(kind, StringComparison.Ordinal)))
            .Where(x => x.At >= 0)
            .OrderBy(x => x.At)
            .Select(x => x.Kind)
            .FirstOrDefault();
    }
}
