using MyProject.AccessDatas.Models;
using MyProject.Models.AdapterModel;

namespace MyProject.Web.Client.Commons;

/// <summary>
/// 清單「複製」的範本（0.10.64 起，使用者 2026/12/13 決定）：以一筆現有資料帶入新增視窗，使用者改完按「儲存」才建立。
/// 規則集中在這裡（各頁的 <c>OnCopyAsync</c> 只負責開窗與讀資料）：
/// 名稱加「 - 複本」、一律啟用、只帶目前還能選的選項；Id、併發戳記、時間戳記一律不帶。
/// 角色（<c>RolePermissionMatrix.CreateCopy</c>）與使用者（伺服器的複製草稿）有自己的規則，不在這裡。
/// </summary>
public static class RecordCopies
{
    /// <summary>複製出來的名稱字尾。</summary>
    public const string NameSuffix = " - 複本";

    /// <summary>「原名稱 - 複本」；超過欄位上限時截短原名稱，字尾保留。</summary>
    public static string CopyName(string? name, int maxLength)
    {
        var source = (name ?? string.Empty).Trim();
        var room = Math.Max(0, maxLength - NameSuffix.Length);
        return (source.Length > room ? source[..room].TrimEnd() : source) + NameSuffix;
    }

    /// <summary>分類：描述照抄；適用團隊只留 <paramref name="selectableTeams"/> 裡還有的；一律啟用。</summary>
    public static CategoryAdapterModel Category(CategoryAdapterModel source, IEnumerable<string> selectableTeams)
        => new()
        {
            Name = CopyName(source.Name, 100),
            Description = source.Description,
            Teams = KeepSelectable(source.Teams, selectableTeams),
            IsEnabled = true,
        };

    /// <summary>團隊：描述照抄；代號不可重複所以留空；上層團隊不在候選裡就清空；成員不複製（成員在使用者管理設定）；一律啟用。</summary>
    public static TeamAdapterModel Team(TeamAdapterModel source, IEnumerable<int> selectableParentIds)
        => new()
        {
            Name = CopyName(source.Name, 100),
            Code = null,
            Description = source.Description,
            ParentId = source.ParentId is { } parentId && selectableParentIds.Contains(parentId) ? parentId : null,
            IsEnabled = true,
        };

    /// <summary>
    /// 專案：描述、開始／結束日期、優先度、負責人照抄；分類與團隊只留還能選的；
    /// 狀態重設「未開始」、完成度 0%；附件不複製。
    /// </summary>
    public static ProjectAdapterModel Project(ProjectAdapterModel source, IEnumerable<string> selectableCategories, IEnumerable<string> selectableTeams)
        => new()
        {
            Title = CopyName(source.Title, ProjectAdapterModel.ProjectTitleMaxLength),
            Description = source.Description,
            StartDate = source.StartDate,
            EndDate = source.EndDate,
            Status = ProjectAdapterModel.StatusOptions[0],
            Priority = source.Priority,
            CompletionPercentage = 0,
            Owner = source.Owner,
            Categories = KeepSelectable(source.Categories, selectableCategories),
            Teams = KeepSelectable(source.Teams, selectableTeams),
            Files = [],
        };

    /// <summary>
    /// 公告：內容、對象照抄（對象已不在選項裡就清掉，讓使用者重選）；
    /// 上架時間是現在（取到分鐘，同新增），下架時間依原公告的上架長度往後推（原本沒有下架就留空）。
    /// </summary>
    public static AnnouncementAdapterModel Announcement(AnnouncementAdapterModel source, DateTime now, IEnumerable<int> selectableTargetIds)
    {
        var startAt = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Kind);
        return new AnnouncementAdapterModel
        {
            Title = CopyName(source.Title, 100),
            Content = source.Content,
            StartAt = startAt,
            EndAt = source.EndAt is { } endAt ? startAt + (endAt - source.StartAt) : null,
            TargetKind = source.TargetKind,
            TargetId = source.TargetKind == AnnouncementTargetKinds.All
                || source.TargetId is { } targetId && selectableTargetIds.Contains(targetId)
                ? source.TargetId
                : null,
        };
    }

    private static List<string> KeepSelectable(IEnumerable<string> values, IEnumerable<string> selectable)
    {
        var allowed = new HashSet<string>(selectable, StringComparer.OrdinalIgnoreCase);
        return values.Where(allowed.Contains).ToList();
    }
}
