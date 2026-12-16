using AntDesign;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MyProject.Dtos.Shell;
using MyProject.Web.Client.Api;
using MyProject.Web.Components.Commons;

namespace MyProject.Web.Client.Commons;

/// <summary>
/// WASM 外框的操作說明視窗（0.10.1 起，WASM 遷移 M2）。標記、樣式、字體大小與 Server 版 <c>PageHelpDialog</c> 相同；
/// 哪個路由有說明由版面傳入的主題清單決定，內容在打開時才向 <c>/api/v1/shell/help</c> 取得。
/// </summary>
/// <remarks>
/// 0.10.72 起（可用性報告 S5）：
/// <list type="bullet">
/// <item>打開時先看「一分鐘看懂」（開頭摘要），左側仍可點「全部」與各章節。</item>
/// <item>左上的搜尋框搜尋全部說明（<c>/api/v1/shell/help/search</c>，伺服器只找目前使用者看得到的頁面）；
/// 點結果在窗內看那一篇的那一段，別頁的說明上方有「前往這一頁」與「回到本頁說明」。</item>
/// <item>編輯窗標題列的 <see cref="DialogHelpButton"/> 經 <see cref="PageHelpLauncher"/> 開到那個視窗的小節；
/// <see cref="ModalZIndex"/> 高於一般對話窗，從編輯窗打開時疊在上面，關掉後回到編輯窗、輸入的內容還在。</item>
/// </list>
/// </remarks>
public partial class ClientPageHelpDialog : IDisposable
{
    /// <summary>「相關頁面」章節的標題（與 Server 版的 <c>PageHelpMarkdownParser.RelatedPagesHeading</c> 相同）。</summary>
    internal const string RelatedPagesHeading = "六、相關頁面";

    /// <summary>搜尋文字上限（與伺服器 <c>PageHelpSearch.MaxQueryLength</c> 相同）。</summary>
    internal const int MaxQueryLength = 50;

    /// <summary>伺服器一次最多回傳的筆數（與 <c>PageHelpSearch.MaxResults</c> 相同），到上限時提示多打一個詞。</summary>
    internal const int MaxResults = 30;

    /// <summary>
    /// 高於 AntDesign 對話窗（1000），從編輯窗打開時疊在上面；與頂端的進度條、連線狀態列同層（1001），
    /// 低於右下角提示卡與通知（1010）。
    /// </summary>
    internal const int ModalZIndex = 1001;

    private const string AllSectionsKey = "__all__";
    private const string SummaryKey = "__summary__";

    [Inject]
    private ApiClient Api { get; set; } = default!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = default!;

    [Inject]
    private ILogger<ClientPageHelpDialog> Logger { get; set; } = default!;

    [Inject]
    private IJSRuntime JS { get; set; } = default!;

    [Inject]
    private PageHelpLauncher Launcher { get; set; } = default!;

    [Inject]
    private NotificationService NotificationService { get; set; } = default!;

    /// <summary>每個頁面的說明主題（由版面以 <c>/api/v1/shell/info</c> 取得）。</summary>
    [Parameter]
    public IReadOnlyList<HelpTopicDto> Topics { get; set; } = [];

    private HelpTopicDto? topic;
    private HelpTopicDto? viewingTopic;
    private HelpDocumentDto? document;
    private bool visible;
    private string activeSection = SummaryKey;
    private string? focusSubsection;
    private string searchText = string.Empty;
    private string searchedText = string.Empty;
    private string[] searchTerms = [];
    private List<HelpSearchHitDto>? searchResults;
    private bool isSearching;
    private PageHelpFontSize fontSize = PageHelpFontSize.Medium;
    private bool fontSizeLoaded;

    private string ModalTitle => (viewingTopic ?? topic) is { } shown ? $"{shown.Title}・操作說明" : "操作說明";

    private bool IsViewingOtherPage
        => viewingTopic is not null && topic is not null
           && !string.Equals(Normalize(viewingTopic.Route), Normalize(topic.Route), StringComparison.OrdinalIgnoreCase);

    private string ContentKey => searchResults is not null ? $"search:{searchedText}" : $"{viewingTopic?.Route}|{activeSection}|{focusSubsection}";

    private IEnumerable<HelpSectionDto> VisibleSections
        => document is null
            ? []
            : activeSection == AllSectionsKey
                ? document.Sections
                : document.Sections.Where(x => x.Heading == activeSection);

    private HelpSubsectionDto? FocusedSubsection
        => focusSubsection is null
            ? null
            : document?.Sections.FirstOrDefault(x => x.Heading == activeSection)?.Subsections.FirstOrDefault(x => x.Heading == focusSubsection);

    protected override void OnInitialized()
    {
        NavigationManager.LocationChanged += OnLocationChanged;
        Launcher.Requested += OpenSubsectionAsync;
    }

    protected override void OnParametersSet() => ResolveTopic();

    /// <summary>依路由找說明主題：路徑去掉 query 與錨點、前後的斜線，不分大小寫完全相同（與 Server 版相同的比對）。</summary>
    internal static HelpTopicDto? MatchTopic(IReadOnlyList<HelpTopicDto> topics, string? path)
    {
        var normalized = Normalize(path);
        return topics.FirstOrDefault(x => string.Equals(Normalize(x.Route), normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 把片段依搜尋詞切成「一般文字／命中」交錯的段落（不分大小寫），畫面以 <c>&lt;mark&gt;</c> 標示命中；
    /// 一律輸出文字，不組 HTML。
    /// </summary>
    internal static List<(string Text, bool Hit)> Highlight(string text, IReadOnlyList<string> terms)
    {
        var segments = new List<(string Text, bool Hit)>();
        var position = 0;
        while (position < text.Length)
        {
            var next = terms
                .Where(term => term.Length > 0)
                .Select(term => (Index: text.IndexOf(term, position, StringComparison.OrdinalIgnoreCase), term.Length))
                .Where(x => x.Index >= 0)
                .OrderBy(x => x.Index)
                .ThenByDescending(x => x.Length)
                .FirstOrDefault((Index: -1, Length: 0));
            if (next.Index < 0)
            {
                segments.Add((text[position..], false));
                break;
            }

            if (next.Index > position)
            {
                segments.Add((text[position..next.Index], false));
            }

            segments.Add((text.Substring(next.Index, next.Length), true));
            position = next.Index + next.Length;
        }

        return segments;
    }

    /// <summary>把搜尋文字切成詞（全形空白也算，與伺服器 <c>PageHelpSearch.Terms</c> 相同）。</summary>
    internal static string[] Terms(string? query)
        => (query ?? string.Empty)
            .Replace('　', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string Normalize(string? path)
        => (path ?? string.Empty).Split('?', '#')[0].Trim().Trim('/');

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        // 只有路徑變了才關窗（0.10.72 起）：清單讀取時會把條件寫回網址（ListQueryNavigator，只改 query），
        // 那不是換頁，說明窗不該因此被關掉。
        var previous = topic;
        ResolveTopic();
        if (ReferenceEquals(previous, topic) && previous is not null)
        {
            return;
        }

        visible = false;
        document = null;
        viewingTopic = null;
        ResetView();
        InvokeAsync(StateHasChanged);
    }

    private void ResolveTopic()
        => topic = MatchTopic(Topics, NavigationManager.ToBaseRelativePath(NavigationManager.Uri));

    private void ResetView()
    {
        activeSection = SummaryKey;
        focusSubsection = null;
        searchResults = null;
        searchText = string.Empty;
        searchedText = string.Empty;
        searchTerms = [];
    }

    private async Task OpenAsync()
    {
        if (topic is null)
        {
            return;
        }

        ResetView();
        if (!await LoadDocumentAsync(topic))
        {
            return;
        }

        await LoadFontSizeAsync();
        visible = true;
    }

    /// <summary>編輯窗的說明鈕：載入目前這一頁的說明，直接顯示那個小節；找不到小節（不該發生，守門測試擋）就顯示開頭摘要。</summary>
    private async Task OpenSubsectionAsync(string subsection)
    {
        if (topic is null)
        {
            return;
        }

        ResetView();
        if (!await LoadDocumentAsync(topic))
        {
            return;
        }

        FocusSubsection(subsection);
        await LoadFontSizeAsync();
        visible = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task<bool> LoadDocumentAsync(HelpTopicDto target)
    {
        var result = await Api.GetAsync<HelpDocumentDto>($"api/v1/shell/help?route={Uri.EscapeDataString(target.Route)}");
        if (!result.Success || result.Data is null)
        {
            Logger.LogWarning("Page help could not be loaded. Route={Route}, Status={Status}", target.Route, result.StatusCode);
            return false;
        }

        document = result.Data;
        viewingTopic = target;
        if (activeSection == SummaryKey && string.IsNullOrWhiteSpace(document.PreambleHtml))
        {
            activeSection = AllSectionsKey;
        }

        return true;
    }

    private void FocusSubsection(string subsection)
    {
        var section = document?.Sections.FirstOrDefault(x => x.Subsections.Any(s => s.Heading == subsection));
        if (section is null)
        {
            Logger.LogWarning("Page help subsection not found. Route={Route}, Subsection={Subsection}", viewingTopic?.Route, subsection);
            return;
        }

        activeSection = section.Heading;
        focusSubsection = subsection;
    }

    private void Close() => visible = false;

    private async Task OnSearchKeyDownAsync(KeyboardEventArgs e)
    {
        if (e.Key is "Enter" or "NumpadEnter")
        {
            await SearchAsync();
        }
    }

    private async Task SearchAsync()
    {
        var query = searchText.Trim();
        if (query.Length == 0 || isSearching)
        {
            return;
        }

        isSearching = true;
        try
        {
            var result = await Api.GetAsync<List<HelpSearchHitDto>>($"api/v1/shell/help/search?q={Uri.EscapeDataString(query)}");
            if (!result.Success || result.Data is null)
            {
                ViewNotification.Error(NotificationService, result.UserMessage());
                return;
            }

            searchedText = query;
            searchTerms = Terms(query);
            searchResults = result.Data;
        }
        finally
        {
            isSearching = false;
        }
    }

    private async Task OpenHitAsync(HelpSearchHitDto hit)
    {
        var sameDocument = viewingTopic is not null
                           && string.Equals(Normalize(viewingTopic.Route), Normalize(hit.Route), StringComparison.OrdinalIgnoreCase);
        if (!sameDocument && !await LoadDocumentAsync(new HelpTopicDto { Route = hit.Route, Title = hit.Title }))
        {
            return;
        }

        searchResults = null;
        focusSubsection = null;
        activeSection = hit.Section.Length == 0 ? SummaryKey : hit.Section;
        if (hit.Subsection is not null)
        {
            FocusSubsection(hit.Subsection);
        }
    }

    private async Task BackToCurrentPageAsync()
    {
        if (topic is null)
        {
            return;
        }

        ResetView();
        await LoadDocumentAsync(topic);
    }

    private static string HitPath(HelpSearchHitDto hit)
    {
        var parts = new List<string> { hit.Title, hit.Section.Length == 0 ? "一分鐘看懂" : hit.Section };
        if (hit.Subsection is not null)
        {
            parts.Add(hit.Subsection);
        }

        return string.Join(" › ", parts);
    }

    private async Task LoadFontSizeAsync()
    {
        if (fontSizeLoaded)
        {
            return;
        }

        fontSizeLoaded = true;
        try
        {
            fontSize = PageHelpFontSizes.Parse(await JS.InvokeAsync<string?>("localStorage.getItem", PageHelpFontSizes.StorageKey));
        }
        catch (JSException ex)
        {
            Logger.LogDebug(ex, "Page help font size could not be read; using the default.");
        }
    }

    private async Task SetFontSizeAsync(PageHelpFontSize size)
    {
        fontSize = size;
        try
        {
            await JS.InvokeVoidAsync("localStorage.setItem", PageHelpFontSizes.StorageKey, PageHelpFontSizes.ToStored(size));
        }
        catch (JSException ex)
        {
            Logger.LogDebug(ex, "Page help font size could not be saved.");
        }
    }

    private string FontButtonCssClass(PageHelpFontSize size)
        => fontSize == size ? "page-help-font-button page-help-font-button-active" : "page-help-font-button";

    private void SelectSection(string sectionKey)
    {
        searchResults = null;
        focusSubsection = null;
        activeSection = sectionKey;
    }

    private void ShowWholeSection() => focusSubsection = null;

    private bool IsNavActive(string sectionKey) => searchResults is null && activeSection == sectionKey;

    private string NavCssClass(string sectionKey)
        => IsNavActive(sectionKey) ? "page-help-nav-item page-help-nav-item-active" : "page-help-nav-item";

    private void NavigateTo(string route)
    {
        visible = false;
        NavigationManager.NavigateTo(route);
    }

    public void Dispose()
    {
        NavigationManager.LocationChanged -= OnLocationChanged;
        Launcher.Requested -= OpenSubsectionAsync;
        GC.SuppressFinalize(this);
    }
}
