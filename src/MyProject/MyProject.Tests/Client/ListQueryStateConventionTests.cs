using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 回到清單時條件還在（0.10.71 起，可用性報告 S2，使用者 2026/12/16 決定），新頁面或複製舊頁面時容易漏掉：
/// <list type="bullet">
/// <item>清單與查詢頁開頁時經 <c>ListQueryNavigator.Open()</c> 讀網址（或這次登入記住的）條件，每次讀取時 <c>listQuery?.Save(…)</c> 寫回網址。</item>
/// <item>這些頁面每個 Sortable 欄位的 <c>DefaultSortOrder</c> 由開頁條件決定（<c>initialQuery.SortOrderOf(…, DefaultSort)</c>），排序才回得來。</item>
/// <item>軟刪除的清單在「顯示已刪除」時可「還原選取」（<c>BatchRestore.RunAsync</c> 傳進度物件並 <c>Finish()</c>）。</item>
/// <item><c>Pages/*Page.razor</c> 不再自己讀 <c>?deleted=1</c>（由檢視經 <c>ListQueryNavigator</c> 讀，鍵相同）。</item>
/// </list>
/// 經 <see cref="SourceTree"/> 讀 WASM 原始碼與 CRUD 產生器樣板。
/// </summary>
public sealed class ListQueryStateConventionTests
{
    /// <summary>軟刪除的 CRUD 清單（「顯示已刪除」可還原）。</summary>
    private static readonly string[] CrudViews =
    [
        "Views/Categories/CategoryViewView",
        "Views/Teams/TeamViewView",
        "Views/Projects/ProjectViewView",
        "Views/Admins/MyUserView",
        "Views/Admins/RoleViewView",
    ];

    /// <summary>有篩選條件的查詢頁。</summary>
    private static readonly string[] QueryViews =
    [
        "Views/Admins/AuditLogView",
        "Views/Admins/EmailLogView",
        "Views/Admins/ExceptionLogView",
        "Views/Admins/SystemReportView",
        "Views/Analytics/AiCallLogView",
        "Views/Analytics/LogViewerView",
        "Views/Analytics/TokenUsageView",
    ];

    private static string TemplateFile(string extension)
        => Path.Combine(SourceTree.Scripts, "crud-templates", "Web.Client", "Views", "__Plural__", "__Name__ViewView" + extension);

    /// <summary>（名稱, 程式碼, 標記）：12 頁加上 CRUD 樣板。</summary>
    private static IEnumerable<(string Name, string Code, string Markup)> Pages(IEnumerable<string> views, bool withTemplate)
    {
        foreach (var view in views)
        {
            yield return (view, File.ReadAllText(SourceTree.UiFile(view + ".razor.cs")), File.ReadAllText(SourceTree.UiFile(view + ".razor")));
        }

        if (withTemplate)
        {
            yield return ("CRUD 樣板", File.ReadAllText(TemplateFile(".razor.cs.tmpl")), File.ReadAllText(TemplateFile(".razor.tmpl")));
        }
    }

    [Fact]
    public void ListAndQueryPages_ShouldRestoreAndSaveTheirConditions()
    {
        var violations = Pages(CrudViews.Concat(QueryViews), withTemplate: true)
            .SelectMany(page => new[]
            {
                !page.Code.Contains("ListQueryNavigator.Open()", StringComparison.Ordinal)
                    ? $"{page.Name}：開頁時要經 ListQueryNavigator.Open() 讀網址或記住的條件。" : null,
                !page.Code.Contains("listQuery?.Save(", StringComparison.Ordinal)
                    ? $"{page.Name}：讀取清單時要 listQuery?.Save(…) 把條件寫回網址並記住。" : null,
            })
            .OfType<string>()
            .ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void SortableColumns_ShouldTakeTheirDefaultOrderFromTheRememberedConditions()
    {
        var columns = Pages(CrudViews.Concat(QueryViews), withTemplate: true)
            .SelectMany(page => Regex.Matches(page.Markup, @"<Column\b[^>]*\bSortable\b[^>]*>", RegexOptions.Singleline)
                .Select(match => (page.Name, Tag: match.Value)))
            .ToList();

        Assert.True(columns.Count >= 30, $"只找到 {columns.Count} 個可排序欄位，比對規則可能失效。");
        var violations = columns
            .Where(x => !x.Tag.Contains("DefaultSortOrder=\"@initialQuery.SortOrderOf(nameof(", StringComparison.Ordinal)
                        || !x.Tag.Contains(", DefaultSort)\"", StringComparison.Ordinal))
            .Select(x => $"{x.Name}：可排序欄位要寫 DefaultSortOrder=\"@initialQuery.SortOrderOf(nameof(…), DefaultSort)\"（回到清單時排序還在）：{Regex.Replace(x.Tag, @"\s+", " ")}")
            .ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    /// <summary>
    /// 網址帶回的下拉條件要看得到：選項非同步讀的下拉，AntDesign 在「先有值、後有選項」時不會補顯示（篩選有套用、畫面卻空白），
    /// 所以這些下拉用 <c>@key="(選項, nameof(欄位))"</c> 在選項讀到後重建；同一頁的 key 不可重複（重複會讓整頁渲染失敗）。
    /// </summary>
    [Theory]
    [InlineData("Views/Admins/AuditLogView.razor", "actionOptions", "targetTypeOptions")]
    [InlineData("Views/Analytics/AiCallLogView.razor", "filterOptions.Operations", "filterOptions.Models")]
    [InlineData("Views/Analytics/TokenUsageView.razor", "filterOptions.Operations", "filterOptions.CallKinds", "filterOptions.Models")]
    [InlineData("Views/Projects/ProjectViewView.razor", "availableCategories", "availableTeams")]
    public void SelectsWithLoadedOptions_ShouldBeRebuiltWhenTheOptionsArrive(string view, params string[] optionSources)
    {
        var markup = File.ReadAllText(SourceTree.UiFile(view));
        var selects = Regex.Matches(markup, @"<Select\b.*?</Select>", RegexOptions.Singleline).Select(match => match.Value).ToList();

        var violations = optionSources
            .Select(source => (Source: source, Select: selects.SingleOrDefault(select => select.Contains($"@foreach (var ", StringComparison.Ordinal) && select.Contains($" in {source})", StringComparison.Ordinal))))
            .Select(x => x.Select is null
                ? $"{view}：找不到以 {x.Source} 為選項的下拉，比對規則可能失效。"
                : !Regex.IsMatch(x.Select, @"^<Select\b[^>]*@key=""\(\w+, nameof\(\w+\)\)""")
                    ? $"{view}：以 {x.Source} 為選項的下拉要有 @key=\"(選項, nameof(欄位))\"（網址帶回的條件才顯示得出來）。" : null)
            .OfType<string>()
            .ToList();
        var keys = Regex.Matches(markup, @"@key=""([^""]+)""").Select(match => match.Groups[1].Value).ToList();
        violations.AddRange(keys.GroupBy(key => key).Where(group => group.Count() > 1).Select(group => $"{view}：@key=\"{group.Key}\" 重複。"));

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void SoftDeleteLists_ShouldOfferBatchRestore_WithProgress()
    {
        var violations = Pages(CrudViews, withTemplate: true)
            .SelectMany(page => new[]
            {
                !Regex.IsMatch(page.Markup, @"<BatchDeleteButton Restore=""true""(?:(?!/>).)*\bProgress=""@batchDelete""(?:(?!/>).)*OnBatchRestoreAsync", RegexOptions.Singleline)
                    ? $"{page.Name}：「顯示已刪除」時工具列要有 <BatchDeleteButton Restore=\"true\" Progress=\"@batchDelete\" …>（還原選取）。" : null,
                !Regex.IsMatch(page.Code, @"BatchRestore\.RunAsync\([^;]*,\s*batchDelete\);", RegexOptions.Singleline)
                    ? $"{page.Name}：BatchRestore.RunAsync 要傳同一個進度物件 batchDelete（顯示「還原中 n／N」與「停止」）。" : null,
                Regex.IsMatch(page.Markup, @"@if \(!showDeleted[^)]*\)\s*\{\s*<Selection", RegexOptions.Singleline)
                    ? $"{page.Name}：勾選欄要一直都在（已刪除的資料也要能勾選後還原），不要依 showDeleted 增減。" : null,
            })
            .OfType<string>()
            .ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    /// <summary>
    /// 一次性的深連結參數（例如 AI 對話紀錄的 <c>?callId=</c>）：清單第一次讀取時 <c>listQuery?.Save</c> 會把網址換成目前的條件、
    /// 拿掉這個參數，頁面隨即把參數改回 null。所以檢視要在 <c>OnInitializedAsync</c> 的第一個 await 之前把它記到自己的欄位
    /// （<c>OnParametersSet</c> 要等 <c>OnInitializedAsync</c> 整個跑完才執行，那時參數已是 null；之後參數再帶值時由它記），
    /// 之後只看那個欄位（實機：m06-ops 的深連結不再自動開明細窗）。新的深連結參數請比照並加進這裡。
    /// </summary>
    [Fact]
    public void DeepLinkParameters_ShouldBeCapturedBeforeTheAddressIsRewritten()
    {
        var shells = SourceTree.UiFiles("*Page.razor")
            .Select(path => File.ReadAllText(path))
            .Where(text => CrudViews.Concat(QueryViews).Any(view => Regex.IsMatch(text, $@"<{Path.GetFileName(view)}[\s/]")))
            .ToList();
        var queryParameters = shells
            .SelectMany(text => Regex.Matches(text, @"SupplyParameterFromQuery\(Name = ""(\w+)""\)").Select(match => match.Groups[1].Value))
            .ToList();

        Assert.True(shells.Count >= 12, $"只找到 {shells.Count} 個頁面，比對規則可能失效。");
        Assert.Equal(["callId", "legacyReport", "report"], queryParameters.Order(StringComparer.Ordinal));

        // （檢視, 參數屬性, 自己的欄位）：系統巡檢報告頁的通知連結 0.10.77 起加入。
        (string View, string Parameter, string Pending)[] deepLinks =
        [
            ("Views/Analytics/AiCallLogView.razor.cs", "InitialCallId", "pendingCallId"),
            ("Views/Admins/SystemReportView.razor.cs", "InitialReportId", "pendingReportId"),
            ("Views/Admins/SystemReportView.razor.cs", "InitialLegacyReportId", "pendingLegacyReportId"),
        ];

        foreach (var (view, parameter, pending) in deepLinks)
        {
            var code = File.ReadAllText(SourceTree.UiFile(view));
            var afterRender = Regex.Match(code, @"OnAfterRenderAsync\(bool firstRender\)\s*\{.*?\n        \}", RegexOptions.Singleline).Value;
            // 去掉註解行再找（註解裡可能寫著「await」）。
            var initialized = Regex.Replace(
                Regex.Match(code, @"OnInitializedAsync\(\)\s*\{.*?\n        \}", RegexOptions.Singleline).Value,
                @"^\s*//.*$", string.Empty, RegexOptions.Multiline);
            var captured = initialized.IndexOf($"{pending} = {parameter};", StringComparison.Ordinal);
            var firstAwait = initialized.IndexOf("await ", StringComparison.Ordinal);
            Assert.True(captured >= 0 && (firstAwait < 0 || captured < firstAwait),
                $"{view} 要在 OnInitializedAsync 的第一個 await 之前 {pending} = {parameter};（清單讀取會把網址換掉、參數變成 null）。");
            // 同一個 OnParametersSet 裡（不跨出方法的結尾大括號）。
            Assert.Matches(new Regex($@"OnParametersSet\(\)\s*\{{(?:(?!\n        \}}).)*?if \({parameter} is \{{ \}} \w+\)\s*\{{\s*{pending} = \w+;", RegexOptions.Singleline), code);
            Assert.Contains(pending, afterRender, StringComparison.Ordinal);
            Assert.DoesNotContain(parameter, afterRender, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PageShells_ShouldNotReadTheDeletedFlagThemselves()
    {
        var pages = SourceTree.UiFiles("*Page.razor")
            .Select(path => (Name: Path.GetFileName(path), Text: File.ReadAllText(path)))
            .ToList();

        Assert.NotEmpty(pages);
        var violations = pages
            .Where(x => x.Text.Contains("SupplyParameterFromQuery(Name = \"deleted\")", StringComparison.Ordinal)
                        || x.Text.Contains("InitialShowDeleted", StringComparison.Ordinal))
            .Select(x => $"{x.Name}：?deleted=1 由檢視經 ListQueryNavigator 讀（與其他條件同一份），頁面不要再自己讀。")
            .ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }
}
