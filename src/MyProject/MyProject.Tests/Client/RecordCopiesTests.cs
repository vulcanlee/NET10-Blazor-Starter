using MyProject.AccessDatas.Models;
using MyProject.Models.AdapterModel;
using MyProject.Web.Client.Commons;

namespace MyProject.Tests.Client;

/// <summary>清單「複製」的範本規則（0.10.64 起，使用者 2026/12/13 決定，見 <see cref="RecordCopies"/>）。</summary>
public sealed class RecordCopiesTests
{
    [Fact]
    public void CopyName_ShouldAppendTheSuffix_AndShortenTheSourceToFitTheLimit()
    {
        Assert.Equal("業務 - 複本", RecordCopies.CopyName("業務", 100));
        Assert.Equal(" - 複本", RecordCopies.CopyName(null, 100));

        var copied = RecordCopies.CopyName(new string('甲', 100), 100);
        Assert.Equal(100, copied.Length);
        Assert.EndsWith(RecordCopies.NameSuffix, copied, StringComparison.Ordinal);
    }

    [Fact]
    public void Category_ShouldKeepOnlySelectableTeams_AndBeEnabled()
    {
        var source = new CategoryAdapterModel
        {
            Id = 7,
            Name = "硬體",
            Description = "說明",
            Teams = ["業務部", "已停用部"],
            IsEnabled = false,
            ConcurrencyStamp = "x",
        };

        var copy = RecordCopies.Category(source, ["業務部", "研發部"]);

        Assert.Equal(0, copy.Id);
        Assert.Equal("硬體 - 複本", copy.Name);
        Assert.Equal("說明", copy.Description);
        Assert.Equal(["業務部"], copy.Teams);
        Assert.True(copy.IsEnabled);
        Assert.Equal(string.Empty, copy.ConcurrencyStamp);
        Assert.Equal(["業務部", "已停用部"], source.Teams); // 來源不受影響
    }

    [Fact]
    public void Team_ShouldClearTheCode_KeepAnAvailableParent_AndBeEnabled()
    {
        var source = new TeamAdapterModel { Id = 3, Name = "北區", Code = "N01", Description = "說明", ParentId = 1, IsEnabled = false };

        var copy = RecordCopies.Team(source, [1, 2]);
        Assert.Equal("北區 - 複本", copy.Name);
        Assert.Null(copy.Code);
        Assert.Equal("說明", copy.Description);
        Assert.Equal(1, copy.ParentId);
        Assert.True(copy.IsEnabled);
        Assert.Equal(0, copy.Id);

        Assert.Null(RecordCopies.Team(source, [2]).ParentId);
    }

    [Fact]
    public void Project_ShouldResetProgress_DropFiles_AndKeepOnlySelectableOptions()
    {
        var source = new ProjectAdapterModel
        {
            Id = 9,
            Title = new string('案', ProjectAdapterModel.ProjectTitleMaxLength),
            Description = "說明",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = "已完成",
            Priority = "高",
            CompletionPercentage = 100,
            Owner = "王小明",
            Categories = ["硬體", "已停用分類"],
            Teams = ["業務部", "別人的團隊"],
            Files = [new ProjectFileAdapterModel()],
        };

        var copy = RecordCopies.Project(source, ["硬體"], ["業務部"]);

        Assert.Equal(ProjectAdapterModel.ProjectTitleMaxLength, copy.Title.Length);
        Assert.EndsWith(RecordCopies.NameSuffix, copy.Title, StringComparison.Ordinal);
        Assert.Equal("說明", copy.Description);
        Assert.Equal(source.StartDate, copy.StartDate);
        Assert.Equal(source.EndDate, copy.EndDate);
        Assert.Equal("未開始", copy.Status);
        Assert.Equal(0, copy.CompletionPercentage);
        Assert.Equal("高", copy.Priority);
        Assert.Equal("王小明", copy.Owner);
        Assert.Equal(["硬體"], copy.Categories);
        Assert.Equal(["業務部"], copy.Teams);
        Assert.Empty(copy.Files);
        Assert.Equal(0, copy.Id);
    }

    [Fact]
    public void Announcement_ShouldStartNow_AndKeepTheSameDuration()
    {
        var source = new AnnouncementAdapterModel
        {
            Id = 4,
            Title = "停機公告",
            Content = "內容",
            StartAt = new DateTime(2026, 1, 1, 9, 0, 0),
            EndAt = new DateTime(2026, 1, 8, 9, 0, 0),
            TargetKind = AnnouncementTargetKinds.Team,
            TargetId = 5,
            ConcurrencyStamp = "x",
        };
        var now = new DateTime(2026, 12, 13, 10, 30, 45);

        var copy = RecordCopies.Announcement(source, now, [5]);

        Assert.Equal(0, copy.Id);
        Assert.Equal("停機公告 - 複本", copy.Title);
        Assert.Equal("內容", copy.Content);
        Assert.Equal(new DateTime(2026, 12, 13, 10, 30, 0), copy.StartAt);
        Assert.Equal(new DateTime(2026, 12, 20, 10, 30, 0), copy.EndAt);
        Assert.Equal(AnnouncementTargetKinds.Team, copy.TargetKind);
        Assert.Equal(5, copy.TargetId);
        Assert.Equal(string.Empty, copy.ConcurrencyStamp);
    }

    [Fact]
    public void Announcement_WithoutEndOrWithAGoneTarget_ShouldLeaveThemEmpty()
    {
        var source = new AnnouncementAdapterModel
        {
            Title = "公告",
            StartAt = new DateTime(2026, 1, 1),
            TargetKind = AnnouncementTargetKinds.Role,
            TargetId = 8,
        };

        var copy = RecordCopies.Announcement(source, new DateTime(2026, 12, 13, 8, 0, 0), [1, 2]);

        Assert.Null(copy.EndAt);
        Assert.Equal(AnnouncementTargetKinds.Role, copy.TargetKind);
        Assert.Null(copy.TargetId);

        var forAll = RecordCopies.Announcement(new AnnouncementAdapterModel { TargetKind = AnnouncementTargetKinds.All }, DateTime.Now, []);
        Assert.Equal(AnnouncementTargetKinds.All, forAll.TargetKind);
        Assert.Null(forAll.TargetId);
    }
}
