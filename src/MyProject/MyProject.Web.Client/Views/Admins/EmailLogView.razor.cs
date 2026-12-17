using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using MyProject.Dtos.Admins;
using MyProject.Share.Helpers;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Commons;
using MyProject.Web.Components.Commons;

namespace MyProject.Web.Client.Views.Admins
{
    /// <summary>
    /// 寄信紀錄（0.9.167 起；0.10.4 起在 WASM 執行，WASM 遷移 M5）：資料表 <c>EmailOutbox</c> 同時是寄信佇列，這一頁唯讀列出每封信的收件者、主旨與結果。
    /// 內文加密且寄出或放棄後就清除，所以沒有「查看內容」也沒有「重新寄送」。舊紀錄由排程作業與「資料保留與清理」頁清除。
    /// 資料走 <see cref="EmailLogApi"/>（只限管理員）；與 Server 版相同不寫稽核。
    /// </summary>
    public partial class EmailLogView
    {
        internal sealed record Option(string Value, string Label, string Color = "default");

        /// <summary>狀態與種類的代碼與伺服器的 <c>EmailOutboxStatus</c>、<c>EmailKinds</c> 相同（Client 不參考 AccessDatas，所以寫在這裡）。</summary>
        internal static readonly IReadOnlyList<Option> Statuses =
        [
            new("Pending", "待寄", "blue"),
            new("Sent", "已寄出", "green"),
            new("Failed", "失敗", "red"),
            new("Skipped", "未寄出（寄信停用）"),
        ];

        internal static readonly IReadOnlyList<Option> Kinds =
        [
            new("Notification", "站內通知"),
            new("PasswordReset", "重設密碼"),
            new("PasswordChanged", "密碼已變更"),
            new("ExceptionAlert", "例外告警"),
            new("Test", "測試信"),
            new("SystemReport", "系統巡檢報告"),
        ];

        /// <summary>
        /// 種類篩選的選項（0.10.77 起不含「測試信」）：系統健康監控的寄送測試信刻意不寫寄信紀錄（同步寄出、結果當場顯示並寫稽核），
        /// 選了永遠查不到。<see cref="Kinds"/> 仍保留它，舊資料的種類照樣顯示中文。
        /// </summary>
        internal static readonly IReadOnlyList<Option> KindFilters = Kinds.Where(x => x.Value != "Test").ToList();

        [Inject]
        public EmailLogApi Api { get; set; } = default!;

        [Inject]
        public PagePermissions Permissions { get; set; } = default!;

        [Inject]
        public NotificationService NotificationService { get; set; } = default!;

        [Inject]
        public ILogger<EmailLogView> Logger { get; set; } = default!;

        /// <summary>查詢條件的網址與記憶（0.10.71 起，可用性報告 S2）：回到這頁時條件、頁碼與排序還在。</summary>
        [Inject]
        public ListQueryNavigator ListQueryNavigator { get; set; } = default!;

        /// <summary>開頁時的條件（網址 → 這次登入記住的 → 預設）；欄位的 DefaultSortOrder 也用它。</summary>
        private ListQueryState initialQuery = new();
        private ListQueryPage? listQuery;


        private bool isAccessChecked;
        private bool isLoading;

        /// <summary>第一次讀取結束了沒（成功或失敗都算）：還沒時表格顯示骨架列（0.10.60 起，LoadingPlaceholders）。</summary>
        private bool hasLoaded;
        private List<EmailLogItemDto> items = [];
        private int _pageIndex = 1;
        private int _pageSize = MagicObjectHelper.PageSize;
        private int _total;
        private DateTime? startTime;
        private DateTime? endTime;
        private string selectedStatus = string.Empty;
        private string selectedKind = string.Empty;
        private string keyword = string.Empty;

        public string RoleMessage { get; set; } = string.Empty;

        protected override async Task OnInitializedAsync()
        {
            isAccessChecked = true;

            // 管理員專屬（收件者是個資）：權限未通過前不讀任何資料；沒有權限的開頁稽核由伺服器在開頁紀錄時寫（shell/page-view）。
            if (!Permissions.IsAdmin)
            {
                RoleMessage = MagicObjectHelper.你沒有權限存取此頁面;
                Logger.LogWarning("Email log view denied because the current user is not an administrator.");
                return;
            }

            // 回到這頁時條件還在（0.10.71 起）：網址或這次登入記住的查詢條件、頁碼與排序。
            listQuery = ListQueryNavigator.Open();
            initialQuery = listQuery.Initial;
            ApplyQuery(initialQuery);

            await ReloadAsync();
        }

        /// <summary>重新讀取；回傳是否成功（失敗時已顯示通知）。</summary>
        private async Task<bool> ReloadAsync()
        {
            listQuery?.Save(CurrentQuery());
            isLoading = true;
            StateHasChanged();
            try
            {
                var result = await Api.SearchAsync(new EmailLogSearchRequestDto
                {
                    // 起訖時間當成伺服器的本地時間送出（不帶時差），理由同稽核紀錄頁。
                    FromLocal = ClientCulture.Unzoned(startTime),
                    ToLocal = ClientCulture.Unzoned(endTime),
                    Status = selectedStatus,
                    Kind = selectedKind,
                    Keyword = keyword,
                    PageIndex = _pageIndex,
                    PageSize = _pageSize,
                });
                if (result.Success && result.Data is { } page)
                {
                    items = page.Items;
                    _total = page.TotalCount;
                    return true;
                }

                ViewNotification.Error(NotificationService, $"載入寄信紀錄失敗：{result.UserMessage()}");
                items = [];
                _total = 0;
                return false;
            }
            finally
            {
                isLoading = false;
                hasLoaded = true;
            }
        }

        /// <summary>目前的條件 → 網址（0.10.71 起）。</summary>
        private ListQueryState CurrentQuery() => new ListQueryState()
            .SetDateTime("from", startTime).SetDateTime("to", endTime)
            .Set("status", selectedStatus).Set("kind", selectedKind).Set(ListQueryState.KeywordKey, keyword)
            .SetPage(_pageIndex);

        /// <summary>網址 → 工具列與清單狀態（0.10.71 起）。</summary>
        private void ApplyQuery(ListQueryState query)
        {
            startTime = query.GetDateTime("from");
            endTime = query.GetDateTime("to");
            selectedStatus = query.GetString("status");
            selectedKind = query.GetString("kind");
            keyword = query.Keyword;
            _pageIndex = query.Page;
        }

        private async Task OnTableChange(QueryModel<EmailLogItemDto> args)
        {
            _pageIndex = args.PageIndex;
            _pageSize = args.PageSize;
            await ReloadAsync();
        }

        private async Task OnSearchAsync()
        {
            // 日期區間顛倒就不查（0.10.67 起，DateRangeRules）。
            if (DateRangeRules.BlockIfReversed(NotificationService, startTime, endTime))
            {
                return;
            }

            _pageIndex = 1;
            Logger.LogDebug("Email logs searched. HasSearch={HasSearch}, SearchLength={SearchLength}",
                string.IsNullOrWhiteSpace(keyword) == false, keyword.Length);
            await ReloadAsync();
        }

        private async Task OnRefreshAsync()
        {
            if (await ReloadAsync())
            {
                ViewNotification.Success(NotificationService, "已更新最新資料");
            }
        }

        private static string KindLabel(string kind) => Kinds.FirstOrDefault(x => x.Value == kind)?.Label ?? kind;

        private static string StatusLabel(string status) => Statuses.FirstOrDefault(x => x.Value == status)?.Label ?? status;

        private static string StatusColor(string status) => Statuses.FirstOrDefault(x => x.Value == status)?.Color ?? "default";
    }
}
