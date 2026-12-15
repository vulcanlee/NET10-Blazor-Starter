using MyProject.Dtos.Commons;
using MyProject.Models.AdapterModel;
using MyProject.Models.Systems;
using MyProject.Web.Client.Api;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Client;

/// <summary>
/// 版本衝突時「載入最新資料並保留我的修改」（0.10.68 起，可用性報告 P2，使用者 2026/12/14 決定）：
/// 我改過的欄位留我的、沒改的換成最新的、兩邊都改的以我的為準並列出（<see cref="StaleEditMerge"/>、<see cref="FormDirtyTracker.Rebase{T}"/>），
/// 以及前端怎麼從 API 的回應分辨「版本衝突」與其他 409（<see cref="StaleEditFlow.IsStale(VerifyRecordResult)"/>）。
/// </summary>
public sealed class StaleEditMergeTests
{
    private static CategoryAdapterModel Opened() => new()
    {
        Id = 7,
        Name = "原名稱",
        Description = "原描述",
        Teams = ["研發部"],
        IsEnabled = true,
        ConcurrencyStamp = "stamp-1",
    };

    [Fact]
    public void Rebase_ShouldKeepMyChanges_AndTakeTheirOtherChanges_IncludingTheNewStamp()
    {
        var opened = Opened();
        var mine = opened.Clone();
        mine.Description = "我改的描述";
        var latest = opened.Clone();
        latest.Name = "對方改的名稱";
        latest.ConcurrencyStamp = "stamp-2";

        var result = StaleEditMerge.Rebase(StaleEditMerge.ToJson(opened), mine, latest);

        Assert.Equal("我改的描述", result.Merged.Description);
        Assert.Equal("對方改的名稱", result.Merged.Name);
        Assert.Equal("stamp-2", result.Merged.ConcurrencyStamp); // 再存一次就不會又衝突
        Assert.Equal([nameof(CategoryAdapterModel.Description)], result.KeptMine);
        Assert.Empty(result.BothChanged);
    }

    [Fact]
    public void Rebase_WhenBothChangedTheSameField_ShouldKeepMine_AndReportIt()
    {
        var opened = Opened();
        var mine = opened.Clone();
        mine.Name = "我的名稱";
        var latest = opened.Clone();
        latest.Name = "對方的名稱";

        var result = StaleEditMerge.Rebase(StaleEditMerge.ToJson(opened), mine, latest);

        Assert.Equal("我的名稱", result.Merged.Name);
        Assert.Equal([nameof(CategoryAdapterModel.Name)], result.BothChanged);
    }

    [Fact]
    public void Rebase_WhenBothMadeTheSameChange_ShouldNotReportItAsBothChanged()
    {
        var opened = Opened();
        var mine = opened.Clone();
        mine.IsEnabled = false;
        var latest = opened.Clone();
        latest.IsEnabled = false;

        var result = StaleEditMerge.Rebase(StaleEditMerge.ToJson(opened), mine, latest);

        Assert.False(result.Merged.IsEnabled);
        Assert.Empty(result.BothChanged);
    }

    [Fact]
    public void Rebase_ShouldCompareAListAsOneValue()
    {
        var opened = Opened();
        var mine = opened.Clone();
        mine.Teams = ["研發部", "業務部"];
        var latest = opened.Clone();
        latest.Teams = ["管理部"];

        var result = StaleEditMerge.Rebase(StaleEditMerge.ToJson(opened), mine, latest);

        Assert.Equal(["研發部", "業務部"], result.Merged.Teams);
        Assert.Equal([nameof(CategoryAdapterModel.Teams)], result.BothChanged);
    }

    [Fact]
    public void DirtyTrackerRebase_ShouldMergeFromTheCapturedSnapshot_AndThenCompareWithTheLatest()
    {
        var tracker = new FormDirtyTracker();
        var opened = Opened();
        tracker.Capture(opened);
        var mine = opened.Clone();
        mine.Description = "我改的描述";
        var latest = opened.Clone();
        latest.Name = "對方改的名稱";
        latest.ConcurrencyStamp = "stamp-2";

        var merged = tracker.Rebase(mine, latest).Merged;

        Assert.Equal("我改的描述", merged.Description);
        Assert.True(tracker.IsDirty(merged), "保留下來的修改還沒存，關窗時仍要問");
        Assert.False(tracker.IsDirty(latest.Clone()), "改回和最新資料一樣時就不算有變更");
    }

    [Fact]
    public void SummaryText_ShouldNameEachFieldOnce_AndCallUnknownOnesOtherFields()
    {
        var labels = new Dictionary<string, string> { ["TargetKind"] = "對象", ["TargetId"] = "對象", ["Title"] = "標題" };
        var merged = new StaleEditMergeResult<object>(new object(), ["TargetKind", "TargetId", "Title"], ["TargetKind", "TargetId", "Secret"]);

        Assert.Equal("保留了你改的「對象」「標題」，其他欄位換成最新的值，", StaleEditFlow.MergedSummary(merged, labels));
        Assert.Equal("「對象」「其他欄位」", StaleEditFlow.BothChangedText(merged, labels));
        Assert.Null(StaleEditFlow.BothChangedText(new StaleEditMergeResult<object>(new object(), [], []), labels));
    }

    [Fact]
    public void IsStale_ShouldOnlyMatchTheStaleVersionCode_NotOther409s()
    {
        Assert.True(StaleEditFlow.IsStale(new VerifyRecordResult { Success = false, Kind = VerifyRecordErrorKind.StaleVersion }));
        Assert.False(StaleEditFlow.IsStale(new VerifyRecordResult { Success = false, Kind = VerifyRecordErrorKind.Conflict }));

        Assert.True(StaleEditFlow.IsStale(new ApiResult<object> { Success = false, StatusCode = 409, ErrorCode = ApiErrorCodes.StaleVersion }));
        Assert.False(StaleEditFlow.IsStale(new ApiResult<object> { Success = false, StatusCode = 409, ErrorMessage = "分類名稱已存在，無法新增。" }));

        // 實體 API 的回應經 ToVerify 轉成 VerifyRecordResult 時要保留這個分辨。
        var stale = new ApiResult<object> { Success = false, StatusCode = 409, ErrorCode = ApiErrorCodes.StaleVersion, ErrorMessage = "x" }.ToVerify();
        Assert.Equal(VerifyRecordErrorKind.StaleVersion, stale.Kind);
    }
}
