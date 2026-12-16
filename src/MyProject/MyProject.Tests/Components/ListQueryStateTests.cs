using AntDesign;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MyProject.Business.Factories;
using MyProject.Web.Components.Commons;

namespace MyProject.Tests.Components;

/// <summary>
/// 回到清單時條件還在（0.10.71 起，可用性報告 S2，使用者 2026/12/16 決定）：
/// 條件與網址查詢字串的互換（<see cref="ListQueryState"/>）、網址 → 這次登入記住的 → 預設（<see cref="ListQueryNavigator"/>）、
/// 排序回到上次那一欄（<see cref="ListQueryState.SortOrderOf"/>），以及已刪除清單的「還原選取」（<see cref="BatchRestore"/>）。
/// 頁面是否都接上由 <c>ListQueryStateConventionTests</c> 守門；實機另以臨時腳本驗證（見 docs/changelog/2026-12-16-回到清單時條件還在.md）。
/// </summary>
public sealed class ListQueryStateTests : ComponentTestBase
{
    private static readonly ListSort UpdatedDescending = new("UpdatedAt", SortDirection.Descending);

    [Fact]
    public void State_ShouldRoundTripThroughTheQueryString_AndLeaveDefaultsOut()
    {
        var state = ListQueryState.ForList("研發 部", page: 3, "Name", "Descending", deleted: true, UpdatedDescending)
            .SetList("cat", ["硬體", "A&B"])
            .SetDateTime("from", new DateTime(2026, 12, 16, 8, 30, 0));

        var query = state.ToQueryString();
        Assert.Equal("q=%E7%A0%94%E7%99%BC%20%E9%83%A8&page=3&sort=Name&dir=desc&deleted=1&cat=%E7%A1%AC%E9%AB%94&cat=A%26B&from=2026-12-16T08%3A30%3A00", query);

        var parsed = ListQueryState.Parse("?" + query);
        Assert.Equal("研發 部", parsed.Keyword);
        Assert.Equal(3, parsed.Page);
        Assert.Equal(("Name", "Descending"), parsed.Sort);
        Assert.True(parsed.Deleted);
        Assert.Equal(["硬體", "A&B"], parsed.GetList("cat"));
        Assert.Equal(new DateTime(2026, 12, 16, 8, 30, 0), parsed.GetDateTime("from"));

        // 第 1 頁、空白關鍵字、沒有排序、與預設相同的排序、沒有「顯示已刪除」都不寫：網址保持乾淨。
        Assert.Equal(string.Empty, ListQueryState.ForList("  ", 1, "UpdatedAt", "Descending", false, UpdatedDescending).ToQueryString());
        Assert.Equal(string.Empty, ListQueryState.ForList(null, 1, "Name", "None", false, null).ToQueryString());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=abc")]
    [InlineData("page=-2")]
    [InlineData("sort=Name&dir=sideways")]
    [InlineData("deleted=yes&from=2026-13-40T99:00:00")]
    [InlineData("=x&&q=&broken")]
    public void Parse_ShouldIgnoreBrokenValues_AndFallBackToDefaults(string query)
    {
        var state = ListQueryState.Parse(query);

        Assert.Equal(1, state.Page);
        Assert.Equal((string.Empty, "None"), state.Sort);
        Assert.False(state.Deleted);
        Assert.Null(state.GetDateTime("from"));
        Assert.Equal(string.Empty, state.Keyword);
    }

    [Fact]
    public void SortOrderOf_ShouldGiveADirectionToOneColumnOnly()
    {
        // 沒有記住排序：只有頁面的預設排序那一欄有方向。
        var fresh = ListQueryState.Parse(string.Empty);
        Assert.Equal(SortDirection.Descending, fresh.SortOrderOf("UpdatedAt", UpdatedDescending));
        Assert.Null(fresh.SortOrderOf("Name", UpdatedDescending));
        Assert.Null(fresh.SortOrderOf("Name", null));

        // 記住了排序：只有那一欄有方向，預設那一欄不再亮（畫面上只會有一個排序箭頭）。
        var remembered = ListQueryState.Parse("sort=Name&dir=asc");
        Assert.Equal(SortDirection.Ascending, remembered.SortOrderOf("Name", UpdatedDescending));
        Assert.Null(remembered.SortOrderOf("UpdatedAt", UpdatedDescending));
    }

    [Fact]
    public void Navigator_ShouldPreferTheAddress_ThenWhatWasRemembered_ThenDefaults()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        var navigator = new ListQueryNavigator(navigation);

        navigation.NavigateTo("/categories");
        Assert.True(navigator.Open().Initial.IsEmpty);

        // 讀取清單時寫回：網址換成目前的條件（replace，不多一筆歷程）。
        var page = navigator.Open();
        page.Save(ListQueryState.ForList("研發", 2, null, null, false, null));
        Assert.EndsWith("/categories?q=%E7%A0%94%E7%99%BC&page=2", navigation.Uri, StringComparison.Ordinal);

        // 從選單再點進來（網址沒有條件）：套回這次登入記住的。
        navigation.NavigateTo("/teams");
        navigation.NavigateTo("/categories");
        var back = navigator.Open().Initial;
        Assert.Equal("研發", back.Keyword);
        Assert.Equal(2, back.Page);

        // 網址有條件（分享的連結、書籤、「資料保留與清理」的 ?deleted=1）：以網址為準。
        navigation.NavigateTo("/categories?deleted=1");
        var linked = navigator.Open().Initial;
        Assert.True(linked.Deleted);
        Assert.Equal(string.Empty, linked.Keyword);
    }

    [Fact]
    public void Navigator_AfterLeavingThePage_ShouldRememberButNotRewriteTheOtherPagesAddress()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        var navigator = new ListQueryNavigator(navigation);
        navigation.NavigateTo("/categories");
        var page = navigator.Open();

        navigation.NavigateTo("/teams");
        page.Save(ListQueryState.ForList("研發", 1, null, null, false, null));

        Assert.EndsWith("/teams", navigation.Uri, StringComparison.Ordinal);
        navigation.NavigateTo("/categories");
        Assert.Equal("研發", navigator.Open().Initial.Keyword);
    }

    [Fact]
    public async Task BatchRestore_ShouldRestoreEachRecord_AndStopWhenAsked()
    {
        var progress = new BatchDeleteProgress();
        var restored = new List<int>();

        var outcome = await BatchRestore.RunAsync([1, 2, 3, 4], x => x.ToString(), x => $"第 {x} 筆", x =>
        {
            restored.Add(x);
            if (x == 2)
            {
                progress.Stop();
            }

            return Task.FromResult(x == 1 ? VerifyRecordResultFactory.Build(false, "名稱已被使用") : VerifyRecordResultFactory.Build(true));
        }, NullLogger.Instance, progress);

        Assert.Equal([1, 2], restored);
        Assert.Equal(1, outcome.Succeeded);
        Assert.Equal(2, outcome.Remaining);
        Assert.Equal("已還原 1 筆，1 筆未還原：\n・第 1 筆：名稱已被使用\n其餘 2 筆未還原（已停止）", BatchDelete.BuildResultText(outcome, "還原"));
        Assert.Equal("已還原 3 筆", BatchDelete.BuildResultText(new BatchDeleteOutcome(3, [], null), "還原"));
        Assert.Equal("確定要還原以下 2 筆紀錄嗎？\n・甲\n・乙", BatchRestore.BuildConfirmContent(["甲", "乙"]));
    }

    [Fact]
    public void RestoreButton_ShouldSayRestore_AndNotBeRed()
    {
        var progress = new BatchDeleteProgress();
        var cut = Render<BatchDeleteButton>(p => p
            .Add(x => x.Restore, true)
            .Add(x => x.Count, 3)
            .Add(x => x.Progress, progress));

        Assert.Equal("還原選取（3）", cut.Find("button").TextContent.Trim());
        Assert.DoesNotContain("ant-btn-dangerous", cut.Find("button").ClassName);

        cut.InvokeAsync(() => BatchRestore.RunAsync([1, 2], x => x.ToString(), x => x.ToString(),
            _ => new TaskCompletionSource<MyProject.Models.Systems.VerifyRecordResult>().Task, NullLogger.Instance, progress));
        cut.WaitForAssertion(() => Assert.Equal("還原中0／2", string.Concat(cut.Find(".batch-delete-progress").TextContent.Where(c => !char.IsWhiteSpace(c)))));
    }
}
