using System.Globalization;
using System.Text;
using AntDesign;
using Microsoft.AspNetCore.Components;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 一頁清單的查詢條件（0.10.71 起，可用性報告 S2，使用者 2026/12/16 決定）：關鍵字、篩選、頁碼、排序、「顯示已刪除」，
/// 以網址查詢字串的形式保存（<c>?q=…&amp;page=2&amp;sort=Name&amp;dir=desc&amp;deleted=1</c>）。
/// 預設值（第 1 頁、空白關鍵字、沒有排序）不寫進網址，網址保持乾淨；多選值用重複的鍵（<c>cat=A&amp;cat=B</c>），
/// 時間用不帶時差的 ISO 格式（<c>yyyy-MM-ddTHH:mm:ss</c>，畫面時間本來就是使用者當地的時間）。
/// 讀網址、記憶與寫回網址見 <see cref="ListQueryNavigator"/>。
/// </summary>
public sealed class ListQueryState
{
    /// <summary>關鍵字（CRUD 清單的搜尋框）。</summary>
    public const string KeywordKey = "q";

    /// <summary>頁碼（1 起算；1 不寫）。</summary>
    public const string PageKey = "page";

    /// <summary>排序欄位（AdapterModel 的屬性名稱）。</summary>
    public const string SortKey = "sort";

    /// <summary>排序方向：<c>asc</c>／<c>desc</c>。</summary>
    public const string DirectionKey = "dir";

    /// <summary>「顯示已刪除」：<c>1</c>。「資料保留與清理」頁的「前往」連結也帶這個鍵（0.9.133 起）。</summary>
    public const string DeletedKey = "deleted";

    private const string DateTimeFormat = "yyyy-MM-ddTHH:mm:ss";

    private readonly List<KeyValuePair<string, string>> pairs = [];

    public bool IsEmpty => pairs.Count == 0;

    /// <summary>解析網址查詢字串（可帶或不帶開頭的 <c>?</c>）；空值與壞掉的項目略過。</summary>
    public static ListQueryState Parse(string? query)
    {
        var state = new ListQueryState();
        foreach (var part in (query ?? string.Empty).TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = part.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }

            var key = Decode(part[..index]);
            var value = Decode(part[(index + 1)..]);
            if (key.Length > 0 && value.Length > 0)
            {
                state.pairs.Add(new(key, value));
            }
        }

        return state;
    }

    /// <summary>轉回查詢字串（不含 <c>?</c>）；沒有任何條件時是空字串。</summary>
    public string ToQueryString()
    {
        var sb = new StringBuilder();
        foreach (var (key, value) in pairs)
        {
            if (sb.Length > 0)
            {
                sb.Append('&');
            }

            sb.Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        }

        return sb.ToString();
    }

    /// <summary>CRUD 清單共用的四項：關鍵字、頁碼、排序（與 <paramref name="defaultSort"/> 相同時不寫）與「顯示已刪除」。</summary>
    public static ListQueryState ForList(string? keyword, int page, string? sortField, string? sortDirection, bool deleted, ListSort? defaultSort)
        => new ListQueryState().Set(KeywordKey, keyword).SetPage(page).SetSort(sortField, sortDirection, defaultSort).SetFlag(DeletedKey, deleted);

    public string Keyword => GetString(KeywordKey);

    public int Page => int.TryParse(GetString(PageKey), NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page >= 1 ? page : 1;

    public bool Deleted => GetFlag(DeletedKey);

    /// <summary>記住的排序：（欄位, <see cref="SortDirection"/> 的文字）；沒有時回 <c>("", "None")</c>，與 <see cref="TableSortHelper.ResolveSort"/> 相同。</summary>
    public (string Field, string Direction) Sort
    {
        get
        {
            var sortField = GetString(SortKey);
            var direction = GetString(DirectionKey) switch
            {
                "asc" => nameof(SortDirection.Ascending),
                "desc" => nameof(SortDirection.Descending),
                _ => null,
            };
            return sortField.Length > 0 && direction is not null ? (sortField, direction) : (string.Empty, "None");
        }
    }

    /// <summary>
    /// 欄位的 <c>DefaultSortOrder</c>：有記住的排序時只有那一欄有方向；沒有記住時用頁面原本的預設排序 <paramref name="defaultSort"/>。
    /// 用開頁時讀到的條件（不是目前的排序），表格之後的排序由使用者點選決定。每個 Sortable 欄位都要這樣寫（<c>ListQueryStateConventionTests</c> 守門）。
    /// </summary>
    public SortDirection? SortOrderOf(string field, ListSort? defaultSort)
    {
        var (sortField, direction) = Sort;
        if (sortField.Length == 0)
        {
            return defaultSort is { } d && string.Equals(d.Field, field, StringComparison.Ordinal) ? d.Direction : null;
        }

        if (!string.Equals(sortField, field, StringComparison.Ordinal))
        {
            return null;
        }

        return direction == nameof(SortDirection.Descending) ? SortDirection.Descending : SortDirection.Ascending;
    }

    public string GetString(string key) => pairs.LastOrDefault(x => x.Key == key).Value ?? string.Empty;

    public bool GetFlag(string key) => GetString(key) == "1";

    public List<string> GetList(string key) => pairs.Where(x => x.Key == key).Select(x => x.Value).ToList();

    public DateTime? GetDateTime(string key)
        => DateTime.TryParseExact(GetString(key), DateTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;

    /// <summary>空白不寫。</summary>
    public ListQueryState Set(string key, string? value)
    {
        Remove(key);
        if (!string.IsNullOrWhiteSpace(value))
        {
            pairs.Add(new(key, value.Trim()));
        }

        return this;
    }

    /// <summary>第 1 頁不寫。</summary>
    public ListQueryState SetPage(int page)
        => Set(PageKey, page > 1 ? page.ToString(CultureInfo.InvariantCulture) : null);

    /// <summary>false 不寫。</summary>
    public ListQueryState SetFlag(string key, bool on) => Set(key, on ? "1" : null);

    /// <summary>沒有排序（方向不是 Ascending／Descending）或與頁面的預設排序 <paramref name="defaultSort"/> 相同時兩個鍵都不寫（網址保持乾淨）。</summary>
    public ListQueryState SetSort(string? field, string? direction, ListSort? defaultSort = null)
    {
        var dir = direction switch
        {
            nameof(SortDirection.Ascending) => "asc",
            nameof(SortDirection.Descending) => "desc",
            _ => null,
        };
        var hasSort = dir is not null && !string.IsNullOrWhiteSpace(field);
        if (hasSort && defaultSort is { } d && string.Equals(d.Field, field, StringComparison.Ordinal) && d.Direction.ToString() == direction)
        {
            hasSort = false;
        }

        return Set(SortKey, hasSort ? field : null).Set(DirectionKey, hasSort ? dir : null);
    }

    public ListQueryState SetList(string key, IEnumerable<string>? values)
    {
        Remove(key);
        foreach (var value in values ?? [])
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                pairs.Add(new(key, value.Trim()));
            }
        }

        return this;
    }

    public ListQueryState SetDateTime(string key, DateTime? value)
        => Set(key, value?.ToString(DateTimeFormat, CultureInfo.InvariantCulture));

    private void Remove(string key) => pairs.RemoveAll(x => x.Key == key);

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' ')).Trim();
}

/// <summary>
/// 清單條件的網址與記憶（0.10.71 起，可用性報告 S2）。scoped：WASM 一個分頁只有一個，登出、登入都整頁重新載入，記憶跟著清掉。
///
/// 頁面在權限判定完後呼叫 <see cref="Open"/>：網址有查詢字串就用網址的（可分享、可加書籤、「返回」帶回來），
/// 沒有就用這次登入記住的（從選單再點進來），都沒有就是預設值。每次重讀清單時呼叫 <see cref="ListQueryPage.Save"/>：
/// 記住條件，並以 <c>replace</c> 改寫網址（不在瀏覽器歷程多塞一筆，「返回」直接回上一頁）。
/// 只改查詢字串不會重建頁面元件，也不算換頁（右下角的「復原」卡、開頁紀錄都只看路徑）。
/// </summary>
public sealed class ListQueryNavigator
{
    private readonly NavigationManager navigation;
    private readonly Dictionary<string, string> remembered = new(StringComparer.OrdinalIgnoreCase);

    public ListQueryNavigator(NavigationManager navigation) => this.navigation = navigation;

    /// <summary>目前這一頁的條件（網址 → 記憶 → 預設），與之後寫回用的 <see cref="ListQueryPage"/>。</summary>
    public ListQueryPage Open()
    {
        var uri = new Uri(navigation.Uri);
        var query = uri.Query.TrimStart('?');
        if (query.Length == 0)
        {
            remembered.TryGetValue(uri.AbsolutePath, out var saved);
            query = saved ?? string.Empty;
        }

        return new ListQueryPage(this, uri.AbsolutePath, ListQueryState.Parse(query));
    }

    internal void Save(string path, ListQueryState state)
    {
        var query = state.ToQueryString();
        remembered[path] = query;

        // 已經離開這一頁（例如讀取途中換頁）：只記住，不改別頁的網址。
        var uri = new Uri(navigation.Uri);
        if (!string.Equals(uri.AbsolutePath, path, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Query.TrimStart('?'), query, StringComparison.Ordinal))
        {
            return;
        }

        navigation.NavigateTo(query.Length == 0 ? path : $"{path}?{query}", replace: true);
    }
}

/// <summary>一頁清單開頁時的條件（<see cref="Initial"/>）與寫回（<see cref="Save"/>）；由 <see cref="ListQueryNavigator.Open"/> 取得。</summary>
public sealed class ListQueryPage
{
    private readonly ListQueryNavigator navigator;
    private readonly string path;

    internal ListQueryPage(ListQueryNavigator navigator, string path, ListQueryState initial)
    {
        this.navigator = navigator;
        this.path = path;
        Initial = initial;
    }

    /// <summary>開頁時的條件；欄位的 <c>DefaultSortOrder</c> 也用它（<see cref="ListQueryState.SortOrderOf"/>）。</summary>
    public ListQueryState Initial { get; }

    /// <summary>記住目前的條件並改寫網址。</summary>
    public void Save(ListQueryState state) => navigator.Save(path, state);
}

/// <summary>清單的預設排序（例如更新時間由新到舊）：欄位的 <c>DefaultSortOrder</c> 與「網址不寫預設排序」共用同一份。</summary>
public readonly record struct ListSort(string Field, SortDirection Direction);
