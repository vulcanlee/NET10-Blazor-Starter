using System.Text.RegularExpressions;

namespace MyProject.Tests;

/// <summary>
/// 一個清單只能有一欄宣告預設排序（0.9.165）。
///
/// 背景：帳號管理曾有 4 欄、角色管理 3 欄同時宣告 <c>DefaultSortOrder</c>。伺服器端排序只取第一個
/// 有方向的欄位（<c>TableSortHelper.GetCurrentSortModel</c>），但畫面上可能好幾欄都亮著排序箭頭，
/// 使用者看不出實際依哪一欄排序。建置與其他測試都抓不到，所以以本測試守門。
/// 一個檔案只放一張表，因此以檔案為單位檢查。
///
/// 0.10.71 起（可用性報告 S2）會記住排序的清單，每個 Sortable 欄位都寫
/// <c>DefaultSortOrder="@initialQuery.SortOrderOf(nameof(…), DefaultSort)"</c>：它只對一欄回傳方向
/// （記住的那一欄，沒有記住時是頁面的 <c>DefaultSort</c>），由 <c>ListQueryStateTests</c> 鎖住；
/// 這裡只數寫死的 <c>SortDirection.…</c>，而且兩種寫法不能混用。
/// </summary>
public sealed class TableDefaultSortConventionTests
{
    private static readonly Regex LiteralDefaultSortOrder = new(@"\bDefaultSortOrder\s*=\s*""SortDirection\.", RegexOptions.Compiled);
    private static readonly Regex RememberedDefaultSortOrder = new(@"\bDefaultSortOrder\s*=\s*""@initialQuery\.SortOrderOf\(", RegexOptions.Compiled);

    [Fact]
    public void EachRazorFile_ShouldDeclareAtMostOneDefaultSortOrder()
    {
        var counts = SourceTree.UiFiles("*.razor")
            .Select(path =>
            {
                var text = File.ReadAllText(path);
                return (Path: Path.GetRelativePath(SourceTree.Client, path),
                    Literal: LiteralDefaultSortOrder.Matches(text).Count,
                    Remembered: RememberedDefaultSortOrder.Matches(text).Count);
            })
            .ToList();

        // 防空跑：掃描路徑失效（或畫面搬走）時不能變成永遠通過 —— 兩種寫法都至少要找到一張清單。
        Assert.Contains(counts, x => x.Literal > 0);
        Assert.Contains(counts, x => x.Remembered > 0);

        var violations = counts
            .Where(x => x.Literal > 1 || (x.Literal > 0 && x.Remembered > 0))
            .Select(x => x.Remembered > 0
                ? $"{x.Path}：記住排序的清單不可再寫死 SortDirection（預設排序寫在 DefaultSort）"
                : $"{x.Path}：{x.Literal} 欄")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "以下清單有多欄宣告 DefaultSortOrder，只保留實際預設排序的那一欄："
                + Environment.NewLine
                + string.Join(Environment.NewLine, violations));
    }
}
