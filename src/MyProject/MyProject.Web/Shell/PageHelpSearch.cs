using System.Text;
using System.Text.RegularExpressions;
using MyProject.Dtos.Shell;

namespace MyProject.Web.Shell;

/// <summary>
/// 操作說明的全文搜尋（0.10.72 起，可用性報告 S5）。純函式、不碰 IO：呼叫端先依權限挑出看得到的頁面
/// （<see cref="PageHelpService.IsVisibleRoute"/>）再交進來；行為由 PageHelpSearchTests 覆蓋。
/// </summary>
/// <remarks>
/// 比對單位是「頁＋章節＋小節」：開頭摘要（<see cref="HelpSearchHitDto.Section"/> 空字串）、每個章節開頭（小節為 null）、
/// 每個 <c>### </c> 小節各算一筆。比對對象是去掉 Markdown 符號的純文字加上章節與小節標題（頁名只用來排序，否則頁名裡的詞會讓那一頁每一段都命中），以空白分出的詞全部都要出現，不分大小寫。
/// </remarks>
public static class PageHelpSearch
{
    /// <summary>查詢字串上限（去頭尾空白後）。</summary>
    public const int MaxQueryLength = 50;

    /// <summary>一次最多回傳的筆數。</summary>
    public const int MaxResults = 30;

    /// <summary>片段在命中處前後各取幾個字。</summary>
    public const int SnippetRadius = 40;

    private static readonly Regex LinkPattern = new(@"\[([^\]]*)\]\([^)]*\)", RegexOptions.Compiled);
    private static readonly Regex WhitespacePattern = new(@"\s+", RegexOptions.Compiled);

    /// <summary>一頁可搜尋的內容。</summary>
    public sealed record Page(string Route, string Title, PageHelpDocument Document);

    /// <summary>把查詢字串切成詞（全形空白也算）；空白字串回空陣列。</summary>
    public static string[] Terms(string? query)
        => (query ?? string.Empty)
            .Replace('　', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static List<HelpSearchHitDto> Search(IEnumerable<Page> pages, string? query)
    {
        var terms = Terms(query);
        if (terms.Length == 0)
        {
            return [];
        }

        var groups = new List<(bool TitleHit, int Order, List<HelpSearchHitDto> Hits)>();
        var order = 0;
        foreach (var page in pages)
        {
            var hits = Units(page)
                .Where(unit => terms.All(term => unit.Haystack.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .Select(unit => new HelpSearchHitDto
                {
                    Route = page.Route,
                    Title = page.Title,
                    Section = unit.Section,
                    Subsection = unit.Subsection,
                    Snippet = Snippet(unit.Body, terms),
                })
                .ToList();
            if (hits.Count > 0)
            {
                groups.Add((terms.All(term => page.Title.Contains(term, StringComparison.OrdinalIgnoreCase)), order, hits));
            }

            order++;
        }

        // 頁名命中的頁面在前，其次是命中筆數多的，再依說明索引的順序；同一頁的結果排在一起、照文件順序。
        return groups
            .OrderByDescending(x => x.TitleHit)
            .ThenByDescending(x => x.Hits.Count)
            .ThenBy(x => x.Order)
            .SelectMany(x => x.Hits)
            .Take(MaxResults)
            .ToList();
    }

    /// <summary>去掉 Markdown 符號成為純文字（標題的 #、表格的 |、粗體、行內程式碼、引言、連結語法），空白合併成一格。</summary>
    public static string PlainText(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Contains("---", StringComparison.Ordinal) && line.Trim().Trim('|', '-', ':', ' ').Length == 0)
            {
                continue;
            }

            line = LinkPattern.Replace(line, "$1");
            line = line.TrimStart();
            line = line.TrimStart('#', '>').TrimStart();
            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                line = line[2..];
            }

            line = line.Replace("**", string.Empty, StringComparison.Ordinal)
                .Replace("`", string.Empty, StringComparison.Ordinal)
                .Replace('|', ' ');
            builder.Append(line).Append(' ');
        }

        return WhitespacePattern.Replace(builder.ToString(), " ").Trim();
    }

    /// <summary>第一個命中的詞前後各 <see cref="SnippetRadius"/> 字；本文沒有命中（只命中標題）時取開頭。</summary>
    public static string Snippet(string body, IReadOnlyList<string> terms)
    {
        if (body.Length == 0)
        {
            return string.Empty;
        }

        var first = terms
            .Select(term => (Index: body.IndexOf(term, StringComparison.OrdinalIgnoreCase), term.Length))
            .Where(x => x.Index >= 0)
            .OrderBy(x => x.Index)
            .FirstOrDefault((Index: 0, Length: 0));
        var start = Math.Max(0, first.Index - SnippetRadius);
        var end = Math.Min(body.Length, first.Index + first.Length + SnippetRadius);
        return (start > 0 ? "…" : string.Empty) + body[start..end].Trim() + (end < body.Length ? "…" : string.Empty);
    }

    private sealed record Unit(string Section, string? Subsection, string Body, string Haystack);

    private static IEnumerable<Unit> Units(Page page)
    {
        var preamble = PlainText(page.Document.Preamble);
        if (preamble.Length > 0)
        {
            yield return new Unit(string.Empty, null, preamble, preamble);
        }

        foreach (var section in page.Document.Sections)
        {
            var (intro, subsections) = PageHelpMarkdownParser.SplitSubsections(section.Markdown);
            var introText = PlainText(intro);
            if (introText.Length > 0)
            {
                yield return new Unit(section.Heading, null, introText, $"{section.Heading} {introText}");
            }

            foreach (var subsection in subsections)
            {
                var body = PlainText(subsection.Markdown);
                yield return new Unit(section.Heading, subsection.Heading, body, $"{section.Heading} {subsection.Heading} {body}");
            }
        }
    }
}
