using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MyProject.AccessDatas;
using MyProject.AccessDatas.Models;
using MyProject.Business.Helpers;
using MyProject.Dtos.Auths;
using MyProject.Dtos.Commons;
using MyProject.Dtos.Shell;
using MyProject.Share.Helpers;
using MyProject.Web.Shell;
using MyProject.Web.Controllers;

namespace MyProject.Tests;

/// <summary>
/// WASM 外框與個人資料頁用的 API（0.10.1 起，WASM 遷移 M2）：系統資訊、選單、操作說明、開頁稽核、錯誤回報、
/// 自己的通知與公告、個人資料。用真的主機與資料庫，以 API 登入取得的存取 Token 呼叫。
/// </summary>
[Collection(nameof(IntegrationHostCollection))]
public sealed class ShellApiIntegrationTests : IClassFixture<ApiTestApplicationFactoryWithBrowsingAudit>
{
    private readonly ApiTestApplicationFactoryWithBrowsingAudit factory;

    public ShellApiIntegrationTests(ApiTestApplicationFactoryWithBrowsingAudit factory)
    {
        this.factory = factory;
    }

    [Theory]
    [InlineData("/api/v1/shell/info")]
    [InlineData("/api/v1/shell/menu")]
    [InlineData("/api/v1/shell/help?route=/Profile")]
    [InlineData("/api/v1/shell/help/search?q=help")]
    [InlineData("/api/v1/notifications/summary")]
    [InlineData("/api/v1/announcements/active")]
    [InlineData("/api/v1/profile")]
    public async Task Endpoints_WithoutAToken_ShouldReturnApiResult401(string url)
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<ApiResult<object>>())!.Success);
    }

    [Theory]
    [InlineData("POST", "/api/v1/shell/page-view")]
    [InlineData("POST", "/api/v1/shell/client-reports")]
    [InlineData("POST", "/api/v1/notifications/1/read")]
    [InlineData("POST", "/api/v1/notifications/read-all")]
    [InlineData("DELETE", "/api/v1/notifications/1")]
    [InlineData("DELETE", "/api/v1/notifications/read")]
    [InlineData("POST", "/api/v1/announcements/1/dismiss")]
    [InlineData("PUT", "/api/v1/profile/name")]
    public async Task WriteEndpoints_WithoutAToken_ShouldReturnApiResult401(string method, string url)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), url) { Content = JsonContent.Create(new { }) };

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<ApiResult<object>>())!.Success);
    }

    [Fact]
    public async Task Info_ShouldIncludeTheVersionAndTheHelpTopics()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: true));

        var info = await GetAsync<ShellInfoDto>(client, "/api/v1/shell/info");

        Assert.False(string.IsNullOrWhiteSpace(info.SystemName));
        Assert.False(string.IsNullOrWhiteSpace(info.SystemVersion));
        Assert.Contains(info.HelpTopics, x => x.Route == "/Profile" && x.Title == "個人資料");
    }

    /// <summary>0.10.2 起：WASM 啟動前讀伺服器（zh-TW）的日期時間格式，不需登入。</summary>
    [Fact]
    public async Task Culture_ShouldReturnTheServerDateTimeFormat_WithoutSigningIn()
    {
        using var client = factory.CreateClient();

        var format = await GetAsync<DateTimeFormatDto>(client, "/api/v1/shell/culture");

        var server = new System.Globalization.CultureInfo("zh-TW").DateTimeFormat;
        Assert.Equal(server.ShortDatePattern, format.ShortDatePattern);
        Assert.Equal(server.LongTimePattern, format.LongTimePattern);
        Assert.Equal(server.AMDesignator, format.AMDesignator);
        Assert.Equal(server.PMDesignator, format.PMDesignator);
    }

    [Fact]
    public async Task Menu_ShouldBeFilteredByPermissions_LikeTheServerSidebar()
    {
        using var admin = await SignedInClientAsync(await AddUserAsync(isAdmin: true));
        using var plain = await SignedInClientAsync(await AddUserAsync(isAdmin: false));

        var adminMenu = await GetAsync<ShellMenuDto>(admin, "/api/v1/shell/menu");
        var plainMenu = await GetAsync<ShellMenuDto>(plain, "/api/v1/shell/menu");

        Assert.Contains(Flatten(adminMenu.Items), x => x.Url.Trim('/') == "myusers");
        Assert.DoesNotContain(Flatten(plainMenu.Items), x => x.Url.Trim('/') == "myusers");
        Assert.True(Flatten(adminMenu.Items).Count() > Flatten(plainMenu.Items).Count());
        Assert.Contains("myusers", adminMenu.AllMenuUrls, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(SidebarMenuService.MenuPermissionMap.Keys, id => Flatten(adminMenu.Items).Any(x => x.Id == id));
    }

    /// <summary>
    /// 只剩一個子項的群組直接攤平（0.10.75 起，可用性報告 S4）：例如「系統管理 › 管理助理 › 系統管理助理」變成「系統管理 › 系統管理助理」；
    /// 側邊選單沒有登出項。只看選單檔與 API 的結果，不寫死群組名稱：CRUD 產生器在群組裡加了第二頁，群組就該回來。
    /// </summary>
    [Fact]
    public async Task Menu_ShouldFlattenGroupsWithOneVisibleItem_AndHaveNoLogout()
    {
        using var admin = await SignedInClientAsync(await AddUserAsync(isAdmin: true));
        var menu = await GetAsync<ShellMenuDto>(admin, "/api/v1/shell/menu");
        var shown = Flatten(menu.Items).ToList();

        Assert.DoesNotContain(shown, x => x.SubMenu.Count == 1);
        Assert.DoesNotContain(shown, x => x.Url.Contains("logout", StringComparison.OrdinalIgnoreCase));

        // 選單檔裡只有一個子項的群組（管理員全部看得到）：群組不見、子項還在；兩個以上的群組照舊。
        using var document = JsonDocument.Parse(File.ReadAllText(SourceTree.WebFile(Path.Combine("Datas", "Menu.json"))));
        var groups = Groups(document.RootElement).ToList();
        Assert.Contains(groups, x => x.ChildIds.Count == 1);
        var flattened = groups.Where(x => x.ChildIds.Count == 1).Select(x => x.Id).ToHashSet();
        foreach (var (id, childIds) in groups)
        {
            Assert.Equal(!flattened.Contains(id), shown.Any(x => x.Id == id));
            Assert.All(childIds.Where(x => !flattened.Contains(x)), childId => Assert.Contains(shown, x => x.Id == childId));
        }

        static IEnumerable<(int Id, List<int> ChildIds)> Groups(JsonElement items)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (item.TryGetProperty("subMenu", out var sub) && sub.GetArrayLength() > 0)
                {
                    yield return (item.GetProperty("id").GetInt32(), sub.EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToList());
                    foreach (var nested in Groups(sub))
                    {
                        yield return nested;
                    }
                }
            }
        }
    }

    [Fact]
    public async Task Help_ShouldReturnRenderedSections_AndRejectUnknownRoutes()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: true));

        var help = await GetAsync<HelpDocumentDto>(client, "/api/v1/shell/help?route=/Profile");
        Assert.Equal("個人資料", help.Title);
        Assert.Equal(7, help.Sections.Count);
        Assert.All(help.Sections, x => Assert.DoesNotContain("<script", x.Html, StringComparison.OrdinalIgnoreCase));

        var missing = await client.GetAsync("/api/v1/shell/help?route=/no-such-page");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    /// <summary>0.10.72 起：章節帶 <c>### </c> 小節，編輯窗的說明鈕直接開到那一段。</summary>
    [Fact]
    public async Task Help_ShouldIncludeTheSubsectionsOfEachSection()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: true));

        var help = await GetAsync<HelpDocumentDto>(client, "/api/v1/shell/help?route=/categories");

        var buttons = help.Sections.Single(x => x.Heading.StartsWith("三、", StringComparison.Ordinal));
        var dialog = Assert.Single(buttons.Subsections, x => x.Heading == "新增／修改分類視窗");
        Assert.Contains("<table", dialog.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<h3", dialog.Html, StringComparison.Ordinal);
    }

    /// <summary>
    /// 0.10.72 起（可用性報告 S5）：搜尋全部說明只找看得到的頁面 —— 管理員找得到使用者管理，一般使用者找不到；
    /// 不在選單的頁面（變更密碼）誰都找得到。
    /// </summary>
    [Fact]
    public async Task HelpSearch_ShouldOnlyReturnPagesTheUserCanOpen()
    {
        using var admin = await SignedInClientAsync(await AddUserAsync(isAdmin: true));
        using var plain = await SignedInClientAsync(await AddUserAsync(isAdmin: false));

        var adminHits = await GetAsync<List<HelpSearchHitDto>>(admin, $"/api/v1/shell/help/search?q={Uri.EscapeDataString("鎖定")}");
        var plainHits = await GetAsync<List<HelpSearchHitDto>>(plain, $"/api/v1/shell/help/search?q={Uri.EscapeDataString("鎖定")}");

        Assert.Contains(adminHits, x => x.Route == "/myusers");
        Assert.DoesNotContain(plainHits, x => x.Route == "/myusers");
        Assert.Contains(plainHits, x => x.Route == "/ChangePassword");
        Assert.All(adminHits.Concat(plainHits), x => Assert.Contains("鎖定", x.Snippet, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("%20%20")]
    [InlineData("123456789012345678901234567890123456789012345678901")]
    public async Task HelpSearch_WithABlankOrTooLongQuery_ShouldReturn400WithTheReason(string query)
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: false));

        var response = await client.GetAsync($"/api/v1/shell/help/search?q={query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiResult<object>>();
        Assert.False(body!.Success);
        Assert.Contains(body.Errors!.SelectMany(x => x.Value), x => x.Contains("搜尋", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PageView_ShouldWriteThePageViewAudit_WithoutTheQueryString()
    {
        var user = await AddUserAsync(isAdmin: false);
        using var client = await SignedInClientAsync(user);

        var response = await client.PostAsJsonAsync("/api/v1/shell/page-view", new PageViewRequestDto { Path = "/Profile?tab=1", From = "/App" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var context = await CreateContextAsync();
        Assert.True(await context.AuditLog.AnyAsync(x =>
            x.Action == AuditActions.Page.View && x.ActorUserId == user.Id && x.TargetId == "/Profile" && x.Detail == "from=/App"));
    }

    [Theory]
    [InlineData("/Auths/Google/Login")]
    [InlineData("/MyUser")]
    [InlineData("/no-such-page")]
    public async Task PageView_ShouldIgnorePagesThatAreNotWasmPages(string path)
    {
        // API 只收 WASM 頁面的路徑（0.10.9 起也只有 WASM 頁面），不讓人用 API 偽造任意路徑。
        var user = await AddUserAsync(isAdmin: false);
        using var client = await SignedInClientAsync(user);

        var response = await client.PostAsJsonAsync("/api/v1/shell/page-view", new PageViewRequestDto { Path = path, From = "/Profile" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var context = await CreateContextAsync();
        Assert.False(await context.AuditLog.AnyAsync(x => x.Action == AuditActions.Page.View && x.ActorUserId == user.Id));
    }

    [Fact]
    public async Task PageView_ShouldStopRecording_AfterThePerMinuteLimit()
    {
        var user = await AddUserAsync(isAdmin: false);
        using var client = await SignedInClientAsync(user);

        for (var i = 0; i < ShellController.PageViewsPerMinute + 5; i++)
        {
            await client.PostAsJsonAsync("/api/v1/shell/page-view", new PageViewRequestDto { Path = "/Profile", From = "/App" });
        }

        await using var context = await CreateContextAsync();
        Assert.Equal(ShellController.PageViewsPerMinute, await context.AuditLog.CountAsync(x => x.Action == AuditActions.Page.View && x.ActorUserId == user.Id));
    }

    /// <summary>
    /// 0.10.36 以前前端用的舊端點 <c>client-errors</c> 在 0.10.43 移除（前端改送 <c>client-reports</c>）：
    /// 已登入送出也不會被處理，回應和一個從來不存在的網址相同。
    /// </summary>
    [Fact]
    public async Task LegacyClientErrors_ShouldBeGone()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: false));
        var body = new { Kind = "error", Message = "boom", Path = "/Profile" };

        var legacy = await client.PostAsJsonAsync("/api/v1/shell/client-errors", body);
        var neverExisted = await client.PostAsJsonAsync("/api/v1/shell/no-such-endpoint", body);

        Assert.False(legacy.IsSuccessStatusCode);
        Assert.Equal(neverExisted.StatusCode, legacy.StatusCode);
    }

    /// <summary>
    /// 錯誤的上限跨請求以使用者計算（每個 API 請求是不同的 scope；0.10.43 起由舊端點 <c>client-errors</c> 的測試改寫）：
    /// 一筆一個請求送，超過上限的不算完成；另一位使用者不受影響。
    /// </summary>
    [Fact]
    public async Task ClientReports_ErrorLimit_ShouldBePerUser_AcrossRequests()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: false));
        var limit = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<MyProject.Web.Configuration.ClientErrorReportingSettings>>().CurrentValue.MaxPerCircuitPerMinute;

        var done = new List<bool>();
        for (var i = 0; i < limit + 3; i++)
        {
            var result = await PostReportsAsync(client, [new ClientReportDto { Id = $"e{i}", Kind = "error", Message = $"boom {i}", Path = "/Profile" }]);
            done.Add(result.DoneIds.Contains($"e{i}"));
        }

        Assert.True(done.Take(limit).All(x => x));
        Assert.True(done.Skip(limit).All(x => !x));

        using var other = await SignedInClientAsync(await AddUserAsync(isAdmin: false));
        var otherResult = await PostReportsAsync(other, [new ClientReportDto { Id = "o1", Kind = "error", Message = "boom", Path = "/Profile" }]);
        Assert.Equal(["o1"], otherResult.DoneIds);
    }

    /// <summary>瀏覽器端回報批次（0.10.36 起）：錯誤與事件都處理，回傳處理完的項目，前端才從暫存區移除。</summary>
    [Fact]
    public async Task ClientReports_ShouldAcknowledgeProcessedItems()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: false));

        var result = await PostReportsAsync(client,
        [
            new ClientReportDto { Id = "e1", Kind = "caught", Message = "boom", Path = "/Profile", TraceCode = "ABCD1234" },
            new ClientReportDto { Id = "n1", Kind = "network", BrowserOnline = true, FailedCalls = 3, Paths = ["/api/v1/shell/info?x=1"] },
            new ClientReportDto { Kind = "resource", Message = "img", Source = "/images/missing.png" },
        ]);

        Assert.Equal(["e1", "n1"], result.DoneIds);   // 沒有 Id 的照樣處理，只是無從回報
        Assert.Null(result.RetryAfterSeconds);
    }

    /// <summary>錯誤每分鐘的上限用 <c>ClientErrorReporting:MaxPerCircuitPerMinute</c>；被限流的那筆與之後的都不算完成，請前端稍後再送（不會遺失）。事件另外計數。</summary>
    [Fact]
    public async Task ClientReports_ErrorsOverTheLimit_ShouldBeLeftForLater_WhileEventsHaveTheirOwnLimit()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: false));
        var limit = factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<MyProject.Web.Configuration.ClientErrorReportingSettings>>().CurrentValue.MaxPerCircuitPerMinute;

        var errors = Enumerable.Range(0, limit + 2).Select(i => new ClientReportDto { Id = $"e{i}", Kind = "error", Message = $"boom {i}" }).ToList();
        var result = await PostReportsAsync(client, errors);

        Assert.Equal(errors.Take(limit).Select(x => x.Id), result.DoneIds);
        Assert.Equal(ShellController.ReportRetryAfterSeconds, result.RetryAfterSeconds);

        var events = await PostReportsAsync(client, [new ClientReportDto { Id = "csp", Kind = "csp", Message = "script-src", Source = "inline" }]);
        Assert.Equal(["csp"], events.DoneIds);
    }

    [Fact]
    public async Task ClientReports_ShouldProcessAtMostOneBatchSize()
    {
        using var client = await SignedInClientAsync(await AddUserAsync(isAdmin: false));
        var items = Enumerable.Range(0, ShellController.MaxReportsPerBatch + 5)
            .Select(i => new ClientReportDto { Id = $"r{i}", Kind = "resource", Message = "img", Source = $"/images/{i}.png" }).ToList();

        var result = await PostReportsAsync(client, items);

        Assert.Equal(items.Take(ShellController.MaxReportsPerBatch).Select(x => x.Id), result.DoneIds);
    }

    /// <summary>每個回應都帶追蹤碼（0.10.36 起）；失敗的 ApiResult 帶的 TraceId 是同一個碼。</summary>
    [Fact]
    public async Task EveryResponse_ShouldCarryItsTraceCode()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/shell/info");

        var header = Assert.Single(response.Headers.GetValues(MyProject.Web.Extensions.ApplicationBuilderExtensions.TraceCodeHeaderName));
        Assert.True(MyProject.Web.Diagnostics.TraceCode.IsValid(header));
        if ((await response.Content.ReadFromJsonAsync<ApiResult<object>>())!.TraceId is { } traceId)
        {
            Assert.Equal(header, traceId);
        }

        // 同一個連線的下一個請求是另一個碼。
        var next = await client.GetAsync("/api/v1/shell/info");
        Assert.NotEqual(header, Assert.Single(next.Headers.GetValues(MyProject.Web.Extensions.ApplicationBuilderExtensions.TraceCodeHeaderName)));
    }

    private static async Task<ClientReportBatchResultDto> PostReportsAsync(HttpClient client, List<ClientReportDto> items)
    {
        var response = await client.PostAsJsonAsync("/api/v1/shell/client-reports", new ClientReportBatchDto { Items = items });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResult<ClientReportBatchResultDto>>())!.Data!;
    }

    [Fact]
    public async Task Notifications_ShouldOnlyExposeMyOwn_AndDropUnsafeLinks()
    {
        var me = await AddUserAsync(isAdmin: false);
        var other = await AddUserAsync(isAdmin: false);
        int mine, unsafeLink;
        await using (var context = await CreateContextAsync())
        {
            var a = new Notification { RecipientUserId = me.Id, Category = "系統", Title = "給我的", Link = "/Profile", CreatedAtUtc = DateTime.UtcNow };
            var b = new Notification { RecipientUserId = me.Id, Category = "系統", Title = "外部連結", Link = "https://evil.example/", CreatedAtUtc = DateTime.UtcNow };
            context.Notification.AddRange(a, b, new Notification { RecipientUserId = other.Id, Category = "系統", Title = "別人的", CreatedAtUtc = DateTime.UtcNow });
            await context.SaveChangesAsync();
            mine = a.Id;
            unsafeLink = b.Id;
        }

        using var client = await SignedInClientAsync(me);
        var summary = await GetAsync<NotificationSummaryDto>(client, "/api/v1/notifications/summary");
        Assert.Equal(2, summary.UnreadCount);
        Assert.DoesNotContain(summary.Latest, x => x.Title == "別人的");
        Assert.Equal("/Profile", summary.Latest.Single(x => x.Id == mine).Link);
        Assert.Null(summary.Latest.Single(x => x.Id == unsafeLink).Link);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/notifications/{mine}/read", null)).StatusCode);
        Assert.Equal(1, (await GetAsync<NotificationSummaryDto>(client, "/api/v1/notifications/summary")).UnreadCount);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync("/api/v1/notifications/read")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/notifications/read-all", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/v1/notifications/{unsafeLink}")).StatusCode);
        Assert.Empty((await GetAsync<NotificationSummaryDto>(client, "/api/v1/notifications/summary")).Latest);
    }

    /// <summary>
    /// 0.9.136 的修正（0.10.9 起由 API 守門，Server 版鈴鐺的元件測試已隨 Server 外框刪除）：
    /// 最新 10 則全部未讀、但更舊的有已讀時，「清除已讀」仍要可以按 —— <c>HasRead</c> 看的是全部通知，不是只看 <c>Latest</c>。
    /// </summary>
    [Fact]
    public async Task NotificationSummary_HasRead_ShouldCountOlderReadNotifications_BeyondTheLatestTen()
    {
        var me = await AddUserAsync(isAdmin: false);
        var now = DateTime.UtcNow;
        await using (var context = await CreateContextAsync())
        {
            context.Notification.Add(new Notification { RecipientUserId = me.Id, Category = "系統", Title = "舊的已讀", CreatedAtUtc = now.AddHours(-1), ReadAtUtc = now.AddMinutes(-30) });
            for (var i = 0; i < 10; i++)
            {
                context.Notification.Add(new Notification { RecipientUserId = me.Id, Category = "系統", Title = $"未讀 {i}", CreatedAtUtc = now.AddMinutes(i) });
            }

            await context.SaveChangesAsync();
        }

        using var client = await SignedInClientAsync(me);
        var summary = await GetAsync<NotificationSummaryDto>(client, "/api/v1/notifications/summary");
        Assert.Equal(10, summary.Latest.Count);
        Assert.DoesNotContain(summary.Latest, x => x.Title == "舊的已讀");
        Assert.True(summary.HasRead);
    }

    [Fact]
    public async Task Notifications_OfAnotherUser_ShouldNotBeReadOrDeleted()
    {
        var me = await AddUserAsync(isAdmin: false);
        var other = await AddUserAsync(isAdmin: false);
        int theirs;
        await using (var context = await CreateContextAsync())
        {
            var n = new Notification { RecipientUserId = other.Id, Category = "系統", Title = "別人的", CreatedAtUtc = DateTime.UtcNow };
            context.Notification.Add(n);
            await context.SaveChangesAsync();
            theirs = n.Id;
        }

        using var client = await SignedInClientAsync(me);
        await client.PostAsync($"/api/v1/notifications/{theirs}/read", null);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/v1/notifications/{theirs}")).StatusCode);

        await using var check = await CreateContextAsync();
        var row = await check.Notification.SingleAsync(x => x.Id == theirs);
        Assert.Null(row.ReadAtUtc);
    }

    [Fact]
    public async Task Announcements_ShouldShowActiveOnes_UntilDismissed()
    {
        var me = await AddUserAsync(isAdmin: false);
        int id;
        await using (var context = await CreateContextAsync())
        {
            var announcement = new Announcement
            {
                Title = $"公告 {Guid.NewGuid():N}",
                Content = "內容",
                StartAtUtc = DateTime.UtcNow.AddMinutes(-5),
                TargetKind = AnnouncementTargetKinds.All,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
                ConcurrencyStamp = Guid.NewGuid().ToString("N"),
            };
            context.Announcement.Add(announcement);
            await context.SaveChangesAsync();
            id = announcement.Id;
        }

        factory.Services.GetRequiredService<AnnouncementCache>().Invalidate();
        using var client = await SignedInClientAsync(me);
        Assert.Contains(await GetAsync<List<ActiveAnnouncementDto>>(client, "/api/v1/announcements/active"), x => x.Id == id);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/announcements/{id}/dismiss", null)).StatusCode);
        Assert.DoesNotContain(await GetAsync<List<ActiveAnnouncementDto>>(client, "/api/v1/announcements/active"), x => x.Id == id);
    }

    /// <summary>
    /// 通知鈴鐺與個人資料頁的本地時間不可帶時差（0.10.6 起，M7 發現 M2 留下的問題）：帶 +08:00 送出時，WASM 會換成瀏覽器的時區，
    /// 伺服器與瀏覽器時區不同時時間就錯。比照 M5 起的規則，一律以 Kind=Unspecified 送出。
    /// </summary>
    [Fact]
    public async Task NotificationsProfileAndShellInfo_ShouldSendLocalTimesWithoutAnOffset()
    {
        var me = await AddUserAsync(isAdmin: false);
        await using (var context = await CreateContextAsync())
        {
            context.Notification.Add(new Notification { RecipientUserId = me.Id, Category = "系統", Title = "時差", CreatedAtUtc = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        using var client = await SignedInClientAsync(me);
        var texts = new[]
        {
            await (await client.GetAsync("/api/v1/notifications/summary")).Content.ReadAsStringAsync(),
            await (await client.GetAsync("/api/v1/profile")).Content.ReadAsStringAsync(),
            // 「關於」的啟動時間（M7 獨立審查補）。
            await (await client.GetAsync("/api/v1/shell/info")).Content.ReadAsStringAsync(),
        };

        var offset = new System.Text.RegularExpressions.Regex(@"T\d{2}:\d{2}:\d{2}(\.\d+)?[+-]\d{2}:\d{2}");
        var envelope = new System.Text.RegularExpressions.Regex("\"timestamp\":\"[^\"]*\"");
        Assert.All(texts, text => Assert.False(offset.IsMatch(envelope.Replace(text, string.Empty)), text));
    }

    [Fact]
    public async Task Profile_ShouldShowMyDataAndLogins_AndUpdateTheNameWithTheConcurrencyStamp()
    {
        var me = await AddUserAsync(isAdmin: false);
        using var client = await SignedInClientAsync(me);

        var profile = await GetAsync<ProfileDto>(client, "/api/v1/profile");
        Assert.Equal(me.Account, profile.Account);
        Assert.True(profile.HasLocalPassword);
        Assert.Contains(profile.RecentLogins, x => x.Action == "登入" && x.Success);

        var stale = await client.PutAsJsonAsync("/api/v1/profile/name", new UpdateProfileNameDto { Name = "新名字", ConcurrencyStamp = "stale" });
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);

        var updated = await client.PutAsJsonAsync("/api/v1/profile/name", new UpdateProfileNameDto { Name = "新名字", ConcurrencyStamp = profile.ConcurrencyStamp });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("新名字", (await GetAsync<ProfileDto>(client, "/api/v1/profile")).Name);
    }

    private static IEnumerable<MenuItemDto> Flatten(IEnumerable<MenuItemDto> items)
        => items.SelectMany(x => new[] { x }.Concat(Flatten(x.SubMenu)));

    private static async Task<T> GetAsync<T>(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResult<T>>())!.Data!;
    }

    private async Task<HttpClient> SignedInClientAsync(MyUser user)
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/Auth/login", new LoginRequestDto { Account = user.Account, Password = "Passw0rd-1" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = (await login.Content.ReadFromJsonAsync<ApiResult<TokenResponseDto>>())!.Data!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    private async Task<MyUser> AddUserAsync(bool isAdmin)
    {
        await using var context = await CreateContextAsync();
        var role = await context.RoleView.FirstAsync(x => x.Name == MagicObjectHelper.預設角色);
        var account = $"shell-{Guid.NewGuid():N}";
        var user = new MyUser
        {
            Account = account,
            Name = "Shell " + account[^6..],
            Password = SecurePasswordHasher.HashPassword("Passw0rd-1"),
            Status = true,
            IsAdmin = isAdmin,
            RoleViewId = role.Id,
            PasswordChangedAtUtc = DateTime.UtcNow,
        };
        context.MyUser.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    private Task<BackendDBContext> CreateContextAsync()
        => factory.Services.GetRequiredService<IDbContextFactory<BackendDBContext>>().CreateDbContextAsync();
}

/// <summary>開啟瀏覽類稽核（換頁、搜尋、查看；預設關閉）的測試主機，用來驗證 WASM 頁面的開頁稽核。</summary>
public sealed class ApiTestApplicationFactoryWithBrowsingAudit : ApiTestApplicationFactory
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        // 註冊順序在 base 之後，因此覆寫得掉 base 加進去的設定。
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AuditLogSettings:RecordBrowsing"] = "true",
            });
        });
    }
}
