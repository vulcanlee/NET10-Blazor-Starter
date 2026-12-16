using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyProject.AccessDatas;
using MyProject.AccessDatas.Models;
using MyProject.Business.Helpers;
using MyProject.Models.Systems;
using MyProject.Dtos.Admins;
using MyProject.Web.Client.Views.Admins;
using MyProject.Web.DataRetention;
using MyProject.Web.Scheduling.Jobs;

namespace MyProject.Tests;

/// <summary>
/// 「資料保留與清理」頁（0.9.133 起），以真正的主機驗證：每一列都讀得到（沒有「讀取失敗」）、順序與負責的作業正確、
/// 系統備份沒有「立即清理」、沒有作業的列也沒有；以及確認窗的文字。
/// </summary>
[Collection(nameof(IntegrationHostCollection))]
public sealed class DataRetentionOverviewServiceTests : IClassFixture<ApiTestApplicationFactory>
{
    private readonly ApiTestApplicationFactory factory;

    public DataRetentionOverviewServiceTests(ApiTestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task Overview_ShouldListEveryKindOfData_WithItsJob()
    {
        using var scope = factory.Services.CreateScope();
        var overview = await scope.ServiceProvider.GetRequiredService<DataRetentionOverviewService>().GetOverviewAsync();

        Assert.Equal(
            ["deleted-project", "deleted-category", "deleted-team", "deleted-user", "deleted-role",
             "exception-log", "token-usage", "ai-call-log", "agent-conversation", "admin-patrol-report", "capacity-snapshot", "audit-log", "notification", "email-log", "refresh-session", "backup", "job-run", "nlog", "announcement"],
            overview.Rows.Select(x => x.Key).ToArray());
        Assert.All(overview.Rows, row => Assert.Null(row.Error));

        string? JobOf(string key) => overview.Rows.Single(x => x.Key == key).JobName;
        Assert.All(overview.Rows.Where(x => x.Key.StartsWith("deleted-", StringComparison.Ordinal)), row => Assert.Equal(SoftDeletePurgeJob.JobName, row.JobName));
        Assert.Equal(ExceptionLogRetentionJob.JobName, JobOf("exception-log"));
        Assert.Equal(TokenUsageLogRetentionJob.JobName, JobOf("token-usage"));
        Assert.Equal(AiCallLogRetentionJob.JobName, JobOf("ai-call-log"));
        Assert.Equal(AiAgentConversationRetentionJob.JobName, JobOf("agent-conversation"));
        Assert.Equal(AdminPatrolReportRetentionJob.JobName, JobOf("admin-patrol-report"));
        Assert.Equal("/system-reports", overview.Rows.Single(x => x.Key == "admin-patrol-report").ManageUrl);
        Assert.Equal(AdminPatrolReportRetentionJob.JobName, JobOf("capacity-snapshot"));
        Assert.Equal("/system-reports", overview.Rows.Single(x => x.Key == "capacity-snapshot").ManageUrl);
        Assert.Equal(AuditLogRetentionJob.JobName, JobOf("audit-log"));
        Assert.Equal(NotificationRetentionJob.JobName, JobOf("notification"));
        Assert.Equal(EmailLogRetentionJob.JobName, JobOf("email-log"));
        Assert.Equal("/email-logs", overview.Rows.Single(x => x.Key == "email-log").ManageUrl);
        Assert.Equal(RefreshSessionRetentionJob.JobName, JobOf("refresh-session"));
        Assert.Equal("/myusers", overview.Rows.Single(x => x.Key == "refresh-session").ManageUrl);
        Assert.Equal(SystemBackupJob.JobName, JobOf("backup"));
        Assert.All(overview.Rows.Where(x => x.JobName is not null), row => Assert.NotNull(row.Job));

        // 「立即清理」：備份與沒有作業的列沒有這個按鈕（既不能按、也沒有不能按的原因）。
        foreach (var key in new[] { "backup", "job-run", "nlog", "announcement" })
        {
            var row = overview.Rows.Single(x => x.Key == key);
            Assert.False(row.CanPurgeNow);
            Assert.Null(row.PurgeDisabledReason);
        }

        Assert.All(overview.Rows.Where(x => x.Key != "notification"), row => Assert.NotNull(row.ManageUrl));
        Assert.Equal("/projects?deleted=1", overview.Rows.Single(x => x.Key == "deleted-project").ManageUrl);
    }

    [Fact]
    public async Task Overview_ShouldOfferCustomPurge_ExceptForBackupLogFilesAndAnnouncements()
    {
        using var scope = factory.Services.CreateScope();
        var overview = await scope.ServiceProvider.GetRequiredService<DataRetentionOverviewService>().GetOverviewAsync();

        Assert.Equal(["admin-patrol-report", "capacity-snapshot", "refresh-session", "backup", "nlog", "announcement"], overview.Rows.Where(x => !x.CanCustomPurge).Select(x => x.Key).ToArray());
    }

    /// <summary>
    /// 「自訂清除」（0.9.134 起）：每一種資料塞一筆 2000 年的（遠早於其他測試的資料），
    /// 預覽「刪除 2001-01-01 之前」必須正好是 1，清除也正好刪掉這 1 筆；已刪除資料只清那一種。
    /// </summary>
    [Theory]
    [InlineData("exception-log")]
    [InlineData("token-usage")]
    [InlineData("ai-call-log")]
    [InlineData("agent-conversation")]
    [InlineData("audit-log")]
    [InlineData("notification")]
    [InlineData("email-log")]
    [InlineData("job-run")]
    [InlineData("deleted-category")]
    [InlineData("deleted-team")]
    public async Task CustomPurge_ShouldRemoveExactlyWhatThePreviewSaid(string rowKey)
    {
        var old = new DateTime(2000, 6, 1);
        await SeedOldRowAsync(rowKey, old);
        var cutoff = new CustomPurgeCutoff(null, new DateOnly(2001, 1, 1));

        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<DataRetentionOverviewService>();
        var preview = await service.PreviewCustomAsync(rowKey, cutoff);
        var outcome = await service.PurgeCustomAsync(rowKey, cutoff, CancellationToken.None);

        Assert.Equal(1, preview);
        Assert.Equal(preview, outcome.Removed);
        Assert.False(outcome.Failed);
        Assert.Equal(0, await service.PreviewCustomAsync(rowKey, cutoff));
    }

    [Fact]
    public async Task CustomPurge_ForDeletedCategories_ShouldLeaveOtherKindsAlone()
    {
        var old = new DateTime(2000, 6, 1);
        await SeedOldRowAsync("deleted-team", old);
        await SeedOldRowAsync("deleted-category", old);
        var cutoff = new CustomPurgeCutoff(null, new DateOnly(2001, 1, 1));

        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<DataRetentionOverviewService>();
        Assert.Equal(1, (await service.PurgeCustomAsync("deleted-category", cutoff, CancellationToken.None)).Removed);

        Assert.Equal(1, await service.PreviewCustomAsync("deleted-team", cutoff));
        await service.PurgeCustomAsync("deleted-team", cutoff, CancellationToken.None);
    }

    private async Task SeedOldRowAsync(string rowKey, DateTime old)
    {
        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<BackendDBContext>>().CreateDbContextAsync();
        var tag = Guid.NewGuid().ToString("N");
        switch (rowKey)
        {
            case "exception-log":
                db.ExceptionLog.Add(new ExceptionLog { Signature = tag, ExceptionType = "System.Exception", Message = "m", Source = ExceptionSources.Unknown, OccurrenceCount = 1, FirstOccurredAt = old, LastOccurredAt = old });
                break;
            case "token-usage":
                db.TokenUsageLog.Add(new TokenUsageLog { OccurredAt = old, Operation = "op", CallKind = "chat", Provider = "p", Model = "m", RawUsageFile = $"200006/{tag}.json" });
                break;
            case "ai-call-log":
                db.AiCallLog.Add(new AiCallLog { CallId = Guid.NewGuid(), OccurredAt = old, Operation = "op", Provider = "p", Model = "m", Success = true });
                break;
            case "agent-conversation":
                db.AiAgentConversation.Add(new AiAgentConversation { ConversationId = Guid.NewGuid(), UserId = 1, Account = "a", AgentName = "x", Title = tag, CreatedAt = old, UpdatedAt = old });
                break;
            case "audit-log":
                db.AuditLog.Add(new AuditLog { Action = AuditActions.Email.Test, OccurredAt = old, Success = true });
                break;
            case "notification":
                var userId = await db.MyUser.Select(x => x.Id).FirstAsync();
                db.Notification.Add(new Notification { RecipientUserId = userId, Category = "T", Title = tag, CreatedAtUtc = old });
                break;
            case "email-log":
                db.EmailOutbox.Add(new EmailOutbox { CreatedAtUtc = old, Kind = "Test", To = "a@example.com", Subject = tag, Status = EmailOutboxStatus.Sent });
                db.EmailOutbox.Add(new EmailOutbox { CreatedAtUtc = old, Kind = "Test", To = "b@example.com", Subject = tag, Status = EmailOutboxStatus.Pending }); // 待寄的不清
                break;
            case "job-run":
                db.JobRun.Add(new JobRun { JobName = "Probe", Trigger = JobRunTriggers.Manual, StartedAtUtc = old, Status = JobRunStatuses.Succeeded });
                break;
            case "deleted-category":
                db.Category.Add(new Category { Name = $"舊分類-{tag}", IsDeleted = true, DeletedAt = old });
                break;
            case "deleted-team":
                db.Team.Add(new Team { Name = $"舊團隊-{tag}", IsDeleted = true, DeletedAt = old });
                break;
        }

        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData("/projects")]
    [InlineData("/categories")]
    [InlineData("/teams")]
    [InlineData("/myusers")]
    [InlineData("/roleviews")]
    public void ManagePages_ForSoftDeletedData_ShouldHonorTheDeletedQuery(string route)
    {
        // 「前往」帶 ?deleted=1：頁面沒有接這個參數的話，只會落在一般清單，使用者還得自己按「顯示已刪除」。
        // 0.10.9 起頁面只在 MyProject.Web.Client。
        var pages = SourceTree.UiFiles("*.razor")
            .Select(File.ReadAllText)
            .Where(text => text.Contains($"@page \"{route}\"", StringComparison.Ordinal))
            .ToList();

        // 0.10.71 起由頁面裡的檢視經 ListQueryNavigator 讀（與其他清單條件同一份網址，鍵仍是 deleted）。
        var page = Assert.Single(pages);
        var view = System.Text.RegularExpressions.Regex.Match(page, @"<(\w+View)\s*/>").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(view), $"{route} 的頁面沒有放清單檢視。");
        var viewCode = File.ReadAllText(Assert.Single(SourceTree.UiFiles($"{view}.razor.cs")));
        Assert.Contains("ListQueryNavigator.Open()", viewCode, StringComparison.Ordinal);
        Assert.Contains("showDeleted = initialQuery.Deleted", viewCode, StringComparison.Ordinal);
        Assert.Equal("deleted", MyProject.Web.Components.Commons.ListQueryState.DeletedKey);
    }

    [Fact]
    public void ConfirmContent_ForSoftDeletedData_ShouldListAllFiveKinds()
    {
        var rows = new[] { "已刪除的專案", "已刪除的分類", "已刪除的團隊", "已刪除的使用者", "已刪除的角色" }
            .Select((label, i) => new DataRetentionRowDto { Key = $"k{i}", Label = label, Expected = i, JobName = SoftDeletePurgeJob.JobName, RuleText = "刪除超過 90 天後永久刪除" })
            .ToList();

        var content = DataRetentionView.BuildConfirmContent(rows[0], rows, expected: 10);

        Assert.All(rows, row => Assert.Contains($"・{row.Label}：", content, StringComparison.Ordinal));
        Assert.Contains("共最多 10 筆", content, StringComparison.Ordinal);
        Assert.EndsWith("此動作無法復原。", content, StringComparison.Ordinal);
    }

    /// <summary>WASM 版（0.10.6 起）不參考 Web：已刪除資料的作業名稱與自訂清除的條件文字是抄過去的，要與伺服器一致。</summary>
    [Fact]
    public void ClientCopies_ShouldMatchTheServer()
    {
        Assert.Equal(SoftDeletePurgeJob.JobName, DataRetentionView.SoftDeletePurgeJobName);
        Assert.Equal(new CustomPurgeCutoff(30, null).Describe(), DataRetentionView.Describe(new CustomPurgeRequestDto { KeepDays = 30 }));
        Assert.Equal(new CustomPurgeCutoff(null, new DateOnly(2026, 1, 2)).Describe(), DataRetentionView.Describe(new CustomPurgeRequestDto { BeforeDate = new DateOnly(2026, 1, 2) }));
        Assert.Equal(
            Enum.GetNames<FolderUsageStatus>().Order(),
            new[] { "NotConfigured", "Missing", "Ok", "Partial" }.Order());
    }

    [Fact]
    public void ConfirmContent_ForOtherData_ShouldGiveTheRuleAndCount()
    {
        var row = new DataRetentionRowDto { Key = "audit-log", Label = "稽核紀錄", Note = "連同詳細內容檔", Expected = 87, JobName = AuditLogRetentionJob.JobName, RuleText = "保留 365 天" };

        var content = DataRetentionView.BuildConfirmContent(row, [row], expected: 87);

        Assert.StartsWith("將依目前的保留規則（保留 365 天）刪除「稽核紀錄」中約 87 筆，連同詳細內容檔。", content, StringComparison.Ordinal);
    }
}
