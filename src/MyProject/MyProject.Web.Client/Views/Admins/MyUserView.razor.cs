using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MyProject.Dtos.Admins;
using MyProject.Models.AdapterModel;
using MyProject.Share.Helpers;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Commons;
using MyProject.Web.Components.Commons;

namespace MyProject.Web.Client.Views.Admins
{
    /// <summary>
    /// 使用者管理（0.10.4 起在 WASM 執行，WASM 遷移 M5）。畫面、對話窗流程與提示訊息照 Server 版，資料改走 <see cref="UserApi"/>（只限管理員）：
    /// support 與自己的保護、密碼原則、角色與團隊、並行衝突與稽核都在伺服器的 <c>MyUserService</c>；每列可用的操作與鎖定文字由伺服器算好帶來。
    /// </summary>
    public partial class MyUserView
    {
        /// <summary>伺服器連不連得上（0.10.63 起）：連不上時開窗方法直接說明、不開窗。</summary>
        [Inject]
        public ServerReachability Reachability { get; set; } = default!;

        [Inject]
        public IJSRuntime JSRuntime { get; set; } = default!;

        [Inject]
        public UserApi Api { get; set; } = default!;

        [Inject]
        public PagePermissions Permissions { get; set; } = default!;

        [Inject]
        public ModalService modalService { get; set; } = default!;

        [Inject]
        public NotificationService notificationService { get; set; } = default!;

        [Inject]
        public NavigationManager NavigationManager { get; set; } = default!;

        [Inject]
        public ClientSession Session { get; set; } = default!;

        [Inject]
        public ILogger<MyUserView> logger { get; set; } = default!;

        /// <summary>清單條件的網址與記憶（0.10.71 起，可用性報告 S2）：回到清單時關鍵字、頁碼、排序與「顯示已刪除」還在。</summary>
        [Inject]
        public ListQueryNavigator ListQueryNavigator { get; set; } = default!;

        /// <summary>匯出 Excel：與清單同一個查詢（伺服器產生檔案並寫稽核），超過上限筆數時顯示原因。</summary>
        private async Task OnExportExcelAsync()
        {
            var outcome = await Api.ExportAsync(BuildRequest());
            var download = await JSRuntime.SaveDownloadAsync(outcome, notificationService, "匯出失敗", cautionOnBadRequest: true);
            if (download.Error is { } ex)
            {
                logger.LogError(ex, "User export failed.");
            }
            else if (download.Saved)
            {
                logger.LogInformation("User export downloaded. Bytes={Bytes}", download.Bytes);
            }
        }

        /// <summary>每一列由伺服器算好的可用操作與鎖定文字（清單換頁時一起更新）。</summary>
        Dictionary<int, UserDto> rows = [];

        UserDto Row(MyUserAdapterModel record) => rows.TryGetValue(record.Id, out var row) ? row : new UserDto();

        /// <summary>密碼規則說明（伺服器的 options）。</summary>
        string passwordRule = string.Empty;

        /// <summary>新增時預設的角色（伺服器的 options）。</summary>
        int? defaultRoleId;

        List<string> availableTeams = new();
        ITable? table;
        /// <summary>「異動歷程」對話窗（0.9.173 起），由每列的 AuditHistoryButton 叫出。</summary>
        AuditHistoryDialog historyDialog = default!;
        int _pageIndex = 1;
        int _pageSize = MagicObjectHelper.PageSize;
        int _total = 0;
        string searchText = string.Empty;
        string sortField = string.Empty;
        string sortDirection = "None";

        List<MyUserAdapterModel> myUserAdapterModels = new();
        IEnumerable<MyUserAdapterModel> selectedRows = [];
        readonly BatchDeleteProgress batchDelete = new();
        List<RoleViewAdapterModel> roleViewAdapterModels = new();

        string modalTitle = "使用者維護";
        bool modalVisible = false;
        MyUserAdapterModel CurrentRecord = new();
        public EditContext? LocalEditContext { get; set; }
        bool isNewRecordMode;
        string RoleMessage = string.Empty;
        bool isAccessChecked;

        /// <summary>第一次讀清單結束了沒（成功或失敗都算）：還沒時表格顯示骨架列（0.10.60 起，LoadingPlaceholders）。</summary>
        bool hasLoaded;

        /// <summary>修改／新增窗與複製窗「先開窗、再讀資料」的狀態（0.10.60 起）。</summary>
        readonly FormLoadGate formLoad = new();
        readonly FormLoadGate copyLoad = new();

        /// <summary>
        /// 未儲存變更偵測。開窗時 Capture、按取消／儲存時比對，
        /// 「改了又改回原值」視為無變更，不會白問使用者一次。
        /// </summary>
        private readonly FormDirtyTracker dirtyTracker = new();

        /// <summary>版本衝突合併時說出「兩邊都改過」的欄位（屬性→畫面上的欄位名稱，StaleEditFlow，0.10.68 起）。</summary>
        private static readonly Dictionary<string, string> FieldLabels = new()
        {
            [nameof(MyUserAdapterModel.Account)] = "帳號",
            [nameof(MyUserAdapterModel.Password)] = "密碼",
            [nameof(MyUserAdapterModel.Name)] = "名稱",
            [nameof(MyUserAdapterModel.Email)] = "Email",
            [nameof(MyUserAdapterModel.RoleViewId)] = "角色",
            [nameof(MyUserAdapterModel.AdditionalRoleIds)] = "額外角色",
            [nameof(MyUserAdapterModel.TeamNames)] = "團隊",
            [nameof(MyUserAdapterModel.Status)] = "啟用",
            [nameof(MyUserAdapterModel.IsAdmin)] = "管理員",
        };

        /// <summary>存檔的回饋：儲存中轉圈、成功直接關窗、清單列淡綠標示（0.10.62 起，FormSaveFeedback）。</summary>
        private readonly FormSaveFeedback saveFeedback = new();

        /// <summary>清單上剛存的那一列淡綠色（Table 的 RowClassName）。</summary>
        string SavedRowClass(RowData<MyUserAdapterModel> row) => saveFeedback.RowClass(row.Data.Id);


        /// <summary>開頁時的清單條件（網址 → 這次登入記住的 → 預設）；欄位的 DefaultSortOrder 也用它。</summary>
        ListQueryState initialQuery = new();
        ListQueryPage? listQuery;

        /// <summary>原本的預設排序：帳號由小到大（與預設相同的排序不寫進網址）。</summary>
        static readonly ListSort DefaultSort = new(nameof(MyUserAdapterModel.Account), SortDirection.Ascending);

        protected override async Task OnInitializedAsync()
        {
            logger.LogTrace("Initializing user management view.");

            // 登入檢查已由版面（ClientMainLayout）完成；沒有權限的開頁稽核由伺服器在開頁紀錄時寫（shell/page-view）。
            if (!Permissions.IsAdmin)
            {
                isAccessChecked = true;
                RoleMessage = "你沒有權限存取此頁面";
                logger.LogWarning("User management view denied because current user is not an administrator.");
                return;
            }

            // ⚠️ 勾選欄要在表格第一次畫出來之前定案（見分類頁的說明）：它只看權限與「顯示已刪除」，不必等選項。
            // 0.10.60 起權限判定完就畫出框架，選項與清單平行讀（之前要等選項讀完才畫，內容區整片空白）。
            // 回到清單時條件還在（0.10.71 起）：網址或這次登入記住的關鍵字、頁碼、排序與「顯示已刪除」（含「資料保留與清理」頁帶的 ?deleted=1）。
            listQuery = ListQueryNavigator.Open();
            initialQuery = listQuery.Initial;
            searchText = initialQuery.Keyword;
            _pageIndex = initialQuery.Page;
            (sortField, sortDirection) = initialQuery.Sort;
            showDeleted = initialQuery.Deleted;
            isAccessChecked = true;
            await Task.WhenAll(LoadFormOptionsAsync(), ReloadAsync());
        }

        /// <summary>目前的搜尋、排序、分頁與「顯示已刪除」（清單與匯出共用）。</summary>
        UserSearchRequestDto BuildRequest(bool recordSearch = false) => new()
        {
            Keyword = searchText,
            SortBy = sortDirection is "Ascending" or "Descending" ? sortField : null,
            SortDescending = sortDirection == "Descending",
            PageIndex = _pageIndex,
            PageSize = _pageSize,
            Deleted = showDeleted,
            RecordSearch = recordSearch,
        };

        /// <summary>重新讀取；回傳是否成功（失敗時已顯示通知）。</summary>
        public async Task<bool> ReloadAsync(bool recordSearch = false)
        {
            // 換頁、排序、搜尋、切換與刪除後都會走到這裡：勾選只在目前這一頁有效（0.9.132 起）。
            selectedRows = [];
            listQuery?.Save(ListQueryState.ForList(searchText, _pageIndex, sortField, sortDirection, showDeleted, DefaultSort));
            logger.LogDebug(
                "Reloading users. HasSearch={HasSearch}, SearchLength={SearchLength}, SortField={SortField}, SortDirection={SortDirection}, PageIndex={PageIndex}, PageSize={PageSize}",
                string.IsNullOrWhiteSpace(searchText) == false,
                searchText.Length,
                sortField,
                sortDirection,
                _pageIndex,
                _pageSize);

            // 「顯示已刪除」開啟時改讀已刪除的資料（0.9.95 起）；搜尋稽核由伺服器寫（只有按「搜尋」才帶 RecordSearch）。
            var result = await Api.SearchAsync(BuildRequest(recordSearch));
            hasLoaded = true;
            if (!result.Success || result.Data is null)
            {
                ViewNotification.Error(notificationService, result.UserMessage());
                return false;
            }

            rows = result.Data.Items.ToDictionary(x => x.Id);
            myUserAdapterModels = result.Data.Items.Select(UserDtoMapper.ToModel).ToList();
            _total = result.Data.TotalCount;
            logger.LogDebug("User list reloaded successfully. Count={Count}", _total);
            StateHasChanged();
            return true;
        }

        async Task OnTableChange(QueryModel<MyUserAdapterModel> args)
        {
            _pageIndex = args.PageIndex;

            (sortField, sortDirection) = TableSortHelper.ResolveSort(args.SortModel);

            logger.LogDebug("User table changed. PageIndex={PageIndex}, SortField={SortField}, SortDirection={SortDirection}", _pageIndex, sortField, sortDirection);
            await ReloadAsync();
        }


        async Task OnSearchAsync()
        {
            _pageIndex = 1;
            logger.LogDebug("User search triggered. HasSearch={HasSearch}, SearchLength={SearchLength}", string.IsNullOrWhiteSpace(searchText) == false, searchText.Length);
            await ReloadAsync(recordSearch: true);
        }

        async Task OnRefreshAsync()
        {
            logger.LogDebug("User refresh triggered.");
            if (await ReloadAsync())
            {
                ViewNotification.Success(notificationService, "已更新最新資料");
            }
        }

        /// <summary>開修改窗：向伺服器讀這一筆的最新資料、額外角色、團隊與版本號（伺服器寫「查看」稽核）。</summary>
        async Task OnEditAsync(MyUserAdapterModel myUserAdapterModel)
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            // 0.10.60 起先開窗（窗內顯示骨架），再讀選項與這一筆；讀的期間使用者關窗就丟掉結果（FormLoadGate）。
            var load = formLoad.Begin();
            modalTitle = "修改使用者";
            modalVisible = true;
            await LoadFormOptionsAsync();
            var result = await Api.GetAsync(myUserAdapterModel.Id);
            if (!formLoad.IsCurrent(load))
            {
                return;
            }

            if (!result.Success || result.Data is null)
            {
                formLoad.Cancel();
                modalVisible = false;
                ViewNotification.Error(notificationService, result.UserMessage());
                await ReloadAsync();
                return;
            }

            isNewRecordMode = false;
            CurrentRecord = UserDtoMapper.ToModel(result.Data);

            // ⚠️ 必須是讀完前（formLoad.Complete 之前）的最後一步：任何預設值與關聯資料都要先塞完，
            //    否則那些值會被當成「使用者的變更」。
            dirtyTracker.Capture(CurrentRecord);

            formLoad.Complete(load);
            logger.LogDebug("Opened edit modal for user. UserId={UserId}", myUserAdapterModel.Id);
        }

        /// <summary>
        /// 包住實際邏輯以捕捉未預期的例外：先前這些寫入操作完全沒有 try/catch，
        /// 例外會直接拆掉 Blazor circuit，使用者只看到畫面斷線、日誌上也留不下任何痕跡。
        /// </summary>
        async Task OnDeleteAsync(MyUserAdapterModel myUserAdapterModel)
        {
            try
            {
                await OnDeleteCoreAsync(myUserAdapterModel);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while deleting user.");
                ViewNotification.UnexpectedError(notificationService, "刪除使用者時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        async Task OnDeleteCoreAsync(MyUserAdapterModel myUserAdapterModel)
        {
            logger.LogInformation("Delete user requested. UserId={UserId}, Account={Account}", myUserAdapterModel.Id, myUserAdapterModel.Account);

            var ok = await ConfirmDialog.AskSoftDeleteRecordAsync(modalService, myUserAdapterModel.Account);

            if (!ok)
            {
                logger.LogDebug("User delete cancelled by user. UserId={UserId}", myUserAdapterModel.Id);
                return;
            }

            var result = await Api.DeleteAsync(myUserAdapterModel.Id);
            if (!result.Success)
            {
                // 0.9.93 之前這裡不看結果，失敗也顯示「刪除成功」。
                logger.LogInformation("User delete rejected. UserId={UserId}, Message={Message}", myUserAdapterModel.Id, result.Message);
                ViewNotification.Error(notificationService, result.Message);
                return;
            }

            logger.LogInformation("User delete completed. UserId={UserId}", myUserAdapterModel.Id);

            ViewNotification.Deleted(notificationService, $"已刪除「{myUserAdapterModel.Account}」",
                DeleteUndo.For([myUserAdapterModel.Id], Api.RestoreAsync, () => ReloadAsync(), notificationService, logger));

            await ReloadAsync();
        }

        /// <summary>管理員替使用者輸入新密碼時，自動勾選「下次登入須變更密碼」（仍可取消勾選）。</summary>
        void OnPasswordTyped()
        {
            if (!string.IsNullOrEmpty(CurrentRecord.Password))
            {
                CurrentRecord.MustChangePassword = true;
            }
        }

        /// <summary>鎖定中（伺服器依它的時區算好「鎖定至 HH:mm」帶來；瀏覽器的時區不一定相同）。</summary>
        bool IsLocked(MyUserAdapterModel record) => !string.IsNullOrEmpty(Row(record).LockedText);

        /// <summary>
        /// 收進「更多」的低頻動作（0.10.75 起，可用性報告 S4）：列上只留修改、複製、異動歷程。
        /// 這一列不能做的不列出（規則與之前列上的按鈕相同，伺服器仍會再檢查）。
        /// </summary>
        IReadOnlyList<RowMoreAction> MoreActions(MyUserAdapterModel record) =>
        [
            new("解鎖", "lock_open", () => OnUnlockAsync(record), IsLocked(record)),
            new("強制登出", "logout", () => OnForceLogoutAsync(record), CanForceLogout(record)),
            new("重設兩步驟驗證", "phonelink_erase", () => OnResetTwoFactorAsync(record), CanResetTwoFactor(record)),
            new("刪除", "delete", () => OnDeleteAsync(record), Row(record).CanDelete, Danger: true),
        ];

        string LockedText(MyUserAdapterModel record) => Row(record).LockedText ?? string.Empty;

        /// <summary>
        /// 點狀態標籤切換啟用／停用（0.9.120 起）：停用先確認，啟用直接切換。
        /// ⚠️ 走切換狀態的 API（只改狀態），不可用清單列呼叫修改（會清掉這個人的額外角色與團隊）。
        /// </summary>
        async Task OnToggleStatusAsync(MyUserAdapterModel record)
        {
            try
            {
                var enable = !record.Status;
                if (!enable && !await ConfirmDialog.AskAsync(modalService, "停用使用者",
                        $"要停用「{record.Account}」嗎？他所有已登入的瀏覽器與 API 會被登出，之後也不能再登入，直到重新啟用。", "停用"))
                {
                    return;
                }

                var result = await Api.SetEnabledAsync(record.Id, enable);
                if (!result.Success)
                {
                    logger.LogInformation("User status change rejected. UserId={UserId}, Message={Message}", record.Id, result.Message);
                    ViewNotification.Error(notificationService, result.Message);
                }
                else
                {
                    ViewNotification.Success(notificationService, $"已{(enable ? "啟用" : "停用")}「{record.Account}」");
                }

                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while changing user status.");
                ViewNotification.UnexpectedError(notificationService, "切換使用者狀態時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        /// <summary>自己那一列不顯示「強制登出」（要登出自己請用右上角的登出；伺服器也擋）。</summary>
        bool CanForceLogout(MyUserAdapterModel record) => Row(record).CanForceLogout;

        async Task OnForceLogoutAsync(MyUserAdapterModel record)
        {
            try
            {
                var ok = await ConfirmDialog.AskDestructiveAsync(modalService, "強制登出", $"要讓「{record.Account}」所有已登入的瀏覽器與 API 都登出嗎？他需要重新登入。", "強制登出");
                if (!ok)
                {
                    return;
                }

                var result = await Api.ForceLogoutAsync(record.Id);
                if (!result.Success)
                {
                    ViewNotification.Error(notificationService, result.Message);
                    return;
                }

                logger.LogInformation("User force logout requested from list. UserId={UserId}", record.Id);
                ViewNotification.Success(notificationService, $"已強制登出「{record.Account}」。");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while forcing a user to log out.");
                ViewNotification.UnexpectedError(notificationService, "強制登出時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        /// <summary>只在對方已啟用時顯示；自己那一列不顯示（自己到「兩步驟驗證」頁停用或重新設定；伺服器也擋）。</summary>
        bool CanResetTwoFactor(MyUserAdapterModel record) => Row(record).CanResetTwoFactor;

        async Task OnResetTwoFactorAsync(MyUserAdapterModel record)
        {
            try
            {
                var ok = await ConfirmDialog.AskDestructiveAsync(modalService, "重設兩步驟驗證",
                    $"要清除「{record.Account}」的驗證器設定與備用碼嗎？對方所有已登入的地方都會登出，下次登入只需要密碼（若角色要求使用，會被帶去重新設定）。", "重設");
                if (!ok)
                {
                    return;
                }

                var result = await Api.ResetTwoFactorAsync(record.Id);
                if (!result.Success)
                {
                    ViewNotification.Error(notificationService, result.Message);
                    return;
                }

                ViewNotification.Success(notificationService, $"已重設「{record.Account}」的兩步驟驗證。");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while resetting two-factor authentication.");
                ViewNotification.UnexpectedError(notificationService, "重設兩步驟驗證時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        async Task OnUnlockAsync(MyUserAdapterModel record)
        {
            try
            {
                var ok = await ConfirmDialog.AskAsync(modalService, "解除鎖定", $"要解除「{record.Account}」的登入鎖定嗎？他可以立刻再登入。", "解鎖");
                if (!ok)
                {
                    return;
                }

                var result = await Api.UnlockAsync(record.Id);
                if (!result.Success)
                {
                    ViewNotification.Error(notificationService, result.Message);
                }
                else
                {
                    logger.LogInformation("User unlocked from list. UserId={UserId}", record.Id);
                    ViewNotification.Success(notificationService, $"已解除「{record.Account}」的鎖定。");
                }

                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while unlocking user.");
                ViewNotification.UnexpectedError(notificationService, "解除鎖定時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        /// <summary>
        /// 「刪除選取」（0.9.132 起）：逐筆呼叫刪除 API，規則與稽核同單筆刪除。
        /// 清單與結果通知只列帳號：通知內文會寫進日誌，日誌不記姓名。
        /// </summary>
        async Task OnBatchDeleteAsync()
        {
            try
            {
                var items = selectedRows.ToList();
                if (items.Count == 0 || !await BatchDelete.AskAsync(modalService, items.Select(x => x.Account).ToList(), restorable: true))
                {
                    return;
                }

                var outcome = await BatchDelete.RunAsync(items, x => x.Id.ToString(), x => x.Account,
                    x => Api.DeleteAsync(x.Id), logger, batchDelete);
                BatchDelete.Notify(notificationService, outcome,
                    DeleteUndo.For(outcome.DeletedFrom(items).Select(x => x.Id).ToList(), Api.RestoreAsync, () => ReloadAsync(), notificationService, logger));
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while batch deleting users.");
                ViewNotification.UnexpectedError(notificationService, "刪除使用者時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
            finally
            {
                batchDelete.Finish();
            }
        }

        /// <summary>
        /// 「還原選取」（0.10.71 起，可用性報告 S2）：已刪除清單逐筆呼叫還原 API，規則與稽核同單筆還原。
        /// 清單與結果通知只列帳號：通知內文會寫進日誌，日誌不記姓名。
        /// </summary>
        async Task OnBatchRestoreAsync()
        {
            try
            {
                var items = selectedRows.ToList();
                if (items.Count == 0 || !await BatchRestore.AskAsync(modalService, items.Select(x => x.Account).ToList()))
                {
                    return;
                }

                var outcome = await BatchRestore.RunAsync(items, x => x.Id.ToString(), x => x.Account,
                    x => Api.RestoreAsync(x.Id), logger, batchDelete);
                BatchRestore.Notify(notificationService, outcome);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while batch restoring users.");
                ViewNotification.UnexpectedError(notificationService, "還原使用者時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
            finally
            {
                batchDelete.Finish();
            }
        }

        bool showDeleted;

        async Task OnToggleDeletedAsync()
        {
            showDeleted = !showDeleted;
            _pageIndex = 1;
            await ReloadAsync();
        }

        async Task OnRestoreAsync(MyUserAdapterModel record)
        {
            try
            {
                var ok = await ConfirmDialog.AskAsync(modalService, "確認還原", $"要還原「{record.Account}」嗎？", "還原");
                if (!ok)
                {
                    return;
                }

                var result = await Api.RestoreAsync(record.Id);
                if (!result.Success)
                {
                    logger.LogInformation("User restore rejected. UserId={UserId}, Message={Message}", record.Id, result.Message);
                    ViewNotification.Error(notificationService, result.Message);
                    return;
                }

                logger.LogInformation("User restore completed. UserId={UserId}", record.Id);
                ViewNotification.Success(notificationService, "還原成功");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while restoring user.");
                ViewNotification.UnexpectedError(notificationService, "還原使用者時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        async Task OnPurgeAsync(MyUserAdapterModel record)
        {
            try
            {
                var ok = await ConfirmDialog.AskIrreversibleAsync(
                    modalService,
                    "永久刪除",
                    $"永久刪除「{record.Account}」後無法復原，他的角色與團隊設定也會一併刪除。確定要永久刪除嗎？",
                    "永久刪除",
                    record.Account);
                if (!ok)
                {
                    return;
                }

                var result = await Api.PurgeAsync(record.Id);
                if (!result.Success)
                {
                    logger.LogInformation("User purge rejected. UserId={UserId}, Message={Message}", record.Id, result.Message);
                    ViewNotification.Error(notificationService, result.Message);
                    return;
                }

                logger.LogInformation("User purge completed. UserId={UserId}", record.Id);
                ViewNotification.Success(notificationService, "已永久刪除");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while purging user.");
                ViewNotification.UnexpectedError(notificationService, "永久刪除使用者時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        async Task OnAddAsync(bool continueOnCapturedContext)
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            // 0.10.60 起先開窗（窗內顯示骨架），再讀選項（FormLoadGate）。
            var load = formLoad.Begin();
            modalTitle = "新增使用者";
            modalVisible = true;
            await LoadFormOptionsAsync();
            if (!formLoad.IsCurrent(load))
            {
                return;
            }

            CurrentRecord = new();
            if (defaultRoleId is { } roleId)
            {
                CurrentRecord.RoleViewId = roleId;
            }
            else if (roleViewAdapterModels.Any())
            {
                CurrentRecord.RoleViewId = roleViewAdapterModels.First().Id;
            }

            isNewRecordMode = true;
            // 新帳號的密碼是管理員設的，預設要求本人第一次登入時換掉（0.9.101 起）。
            CurrentRecord.MustChangePassword = true;

            // ⚠️ 必須是讀完前的最後一步：預設角色已經塞完才拍快照。
            dirtyTracker.Capture(CurrentRecord);

            formLoad.Complete(load);
            logger.LogDebug("Opened create modal for user.");
        }

        /// <summary>
        /// 「儲存」按鈕。
        ///
        /// ⚠️ 第一行的 modalVisible = true 不可移動，也不可在它之前 await：
        /// AntDesign 在呼叫本方法**之前**就已送出 VisibleChanged(false)，這一行是在同一個
        /// render batch 內把它搶回來（那個 false 從來不會被畫出來，所以不會閃爍）。
        /// 之後的開關一律由 FormModalFlow 的回傳值決定 —— 失敗路徑只要 return false。
        /// ⚠️ args 可能是 null，不要解參考它。
        /// </summary>
        private async Task OnModalOKHandleAsync(MouseEventArgs args)
        {
            modalVisible = true;
            modalVisible = await FormModalFlow.RunOkAsync(
                SaveAsync,
                logger,
                notificationService,
                "儲存使用者時發生未預期的錯誤，請稍後再試或聯絡系統管理員。");
        }

        /// <summary>
        /// 實際存檔。回傳 true 表示已完成、可以關窗；
        /// 任何驗證失敗或使用者中止都 return false，不必再碰 modalVisible。
        /// </summary>
        private async Task<bool> SaveAsync()
        {
            // 讀取中「儲存」已停用；萬一還是走到這裡（例如鍵盤），不存、窗留著。
            if (formLoad.IsLoading || saveFeedback.IsSaving)
            {
                return false;
            }

            if (LocalEditContext is not null && await LocalEditContext.ValidateAsync() == false) // .NET 11：Validate() 已過時，ValidateAsync 也會跑非同步驗證
            {
                IEnumerable<string> allErrors = LocalEditContext.GetValidationMessages();

                foreach (var error in allErrors)
                {
                    logger.LogInformation("User form validation failed. Error={Error}", error);
                }

                ViewNotification.ValidationErrors(notificationService, [.. allErrors]);

                return false;
            }

            if (isNewRecordMode && string.IsNullOrWhiteSpace(CurrentRecord.Password))
            {
                logger.LogInformation("User create validation failed because password is empty. Account={Account}", CurrentRecord.Account);
                ViewNotification.ValidationError(notificationService, "新增使用者時必須輸入密碼。");

                return false;
            }

            // 一個字都沒改就按儲存：不值得白寫一筆，也不該白跳一次確認窗。
            if (isNewRecordMode == false && dirtyTracker.IsDirty(CurrentRecord) == false)
            {
                logger.LogDebug("User save skipped because nothing changed. UserId={UserId}", CurrentRecord.Id);
                ViewNotification.Info(notificationService, "沒有任何變更，未進行儲存。");

                return true;
            }

            // 儲存前的二次確認。排在資料庫前置檢查之前：使用者若選「再檢查」，
            // 就不必白跑一次資料庫來回。
            if (await FormEditConfirm.AskSaveAsync(modalService) == false)
            {
                logger.LogDebug("User save cancelled at save confirmation. UserId={UserId}", CurrentRecord.Id);
                return false;
            }

            if (await ConfirmTeamBindingAsync(CurrentRecord) == false)
            {
                logger.LogDebug("User save cancelled at team confirmation. UserId={UserId}", CurrentRecord.Id);
                return false;
            }

            // 帳號重複、密碼原則、角色是否存在等規則由伺服器在存檔前檢查（任何一項不過就什麼都不存），訊息與 Server 版相同。
            // 送出期間「儲存」轉圈、不能再按（FormSaveFeedback）。
            int savedId = CurrentRecord.Id;
            if (isNewRecordMode)
            {
                var (actionResult, created) = await saveFeedback.WhileSavingAsync(StateHasChanged, () => Api.CreateReturningAsync(UserDtoMapper.ToDto(CurrentRecord)));
                savedId = created?.Id ?? 0;
                if (!actionResult.Success)
                {
                    // 0.9.92 之前這裡不看結果，失敗也顯示「新增成功」。
                    logger.LogInformation("User create rejected. Account={Account}, Message={Message}", CurrentRecord.Account, actionResult.Message);
                    ViewNotification.Error(notificationService, actionResult.Message);
                    await LoadFormOptionsAsync(); // 失敗可能是選的角色或團隊剛被刪除、停用：讓下拉換成最新的選項
                    return false;
                }

                logger.LogInformation("User create submitted. Account={Account}", CurrentRecord.Account);
            }
            else
            {
                var updateResult = await saveFeedback.WhileSavingAsync(StateHasChanged, () => Api.UpdateAsync(UserDtoMapper.ToDto(CurrentRecord)));
                if (!updateResult.Success)
                {
                    // 別人在開窗後改過這一筆（0.10.68 起）：窗不關，問要不要載入最新資料，你改的欄位保留。
                    if (StaleEditFlow.IsStale(updateResult))
                    {
                        if (await StaleEditFlow.ReloadAsync(modalService, notificationService, logger, updateResult.UserMessage(), CurrentRecord,
                                async () => StaleLatest.From(await Api.GetAsync(CurrentRecord.Id), UserDtoMapper.ToModel),
                                dirtyTracker.Rebase, FieldLabels) is { } merged)
                        {
                            CurrentRecord = merged;
                        }

                        return false;
                    }

                    // 0.9.92 之前這裡不看結果，失敗也顯示「修改成功」；0.9.93 起的並行衝突訊息也走這裡，表單維持開啟。
                    logger.LogInformation("User update rejected. UserId={UserId}, Message={Message}", CurrentRecord.Id, updateResult.UserMessage());
                    ViewNotification.Error(notificationService, updateResult.UserMessage());
                    await LoadFormOptionsAsync(); // 失敗可能是選的角色或團隊剛被刪除、停用：讓下拉換成最新的選項
                    return false;
                }

                logger.LogInformation("User update submitted. UserId={UserId}, Account={Account}", CurrentRecord.Id, CurrentRecord.Account);

                // 管理員改了自己的密碼、角色或管理員身分：自己的工作階段版本已換掉。0.10.8 起伺服器直接回這台的新 Token（舊的一串已撤銷），
                // 存起來後整頁重新載入：選單、權限與右上角都換成新的身分（與 Server 版換發登入後回到本頁相同）。
                if (updateResult.Data?.Tokens is { } renewedTokens)
                {
                    ViewNotification.Success(notificationService, "修改成功");
                    await Session.ApplyTokensAsync(renewedTokens);
                    NavigationManager.Refresh(forceReload: true);
                    return true;
                }
            }

            ViewNotification.Success(notificationService, isNewRecordMode ? "新增成功" : "修改成功");
            dirtyTracker.Clear();

            // 存檔成功直接關窗，結果由右下角提示卡告知；清單在背景重讀（失敗時 ReloadAsync 自己會顯示錯誤），讀回來後剛存的那一列淡綠（0.10.62 起）。
            _ = ReloadAsync();
            _ = saveFeedback.HighlightAsync(savedId, () => InvokeAsync(StateHasChanged));

            return true;
        }

        /// <summary>
        /// 儲存前對「團隊欄位留空」提出警告。使用者的有效團隊＝直接綁定的團隊 ∪ 其所有角色的
        /// 預設團隊（見 EffectiveTeamResolver），所以留空不等於沒有團隊 —— 訊息依角色實際有沒有
        /// 預設團隊分成兩種措辭。管理員不受團隊行級過濾，提醒對他沒有意義，直接放行。
        /// 回傳 true 表示可以繼續儲存。
        /// </summary>
        private async Task<bool> ConfirmTeamBindingAsync(MyUserAdapterModel record)
        {
            if (record.TeamNames.Count > 0 || record.IsAdmin)
            {
                return true;
            }

            List<int> roleIds = new(record.AdditionalRoleIds);
            if (record.RoleViewId.HasValue)
            {
                roleIds.Add(record.RoleViewId.Value);
            }

            List<string> inheritedTeams = roleViewAdapterModels
                .Where(x => roleIds.Contains(x.Id))
                .SelectMany(x => x.DefaultTeams)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            string content = inheritedTeams.Count > 0
                ? $"未直接指定團隊，此使用者將沿用其角色的預設團隊（{string.Join("、", inheritedTeams)}）。確定要這樣儲存嗎？"
                : "未直接指定團隊，且其角色也沒有預設團隊，此使用者將只能看到無團隊標記的公開紀錄。確定要這樣儲存嗎？";

            return await TeamBindingConfirm.AskAsync(modalService, content);
        }

        /// <summary>
        /// 取消／✕／ESC 的共用出口（遮罩已由 MaskClosable="false" 擋掉，不會走到這裡）。
        /// 有未儲存變更時先問過使用者；無變更直接關閉，不打擾。
        ///
        /// ⚠️ 第一行的 modalVisible = true 不可移動：AntDesign 呼叫本方法前已送出
        /// VisibleChanged(false)，要讓「繼續編輯」留住整窗輸入就得在這裡搶回來。
        /// ⚠️ args 可能是 null（ESC／✕ 走 Config.OnCancel.Invoke(null)），不要解參考它。
        /// </summary>
        private async Task OnModalCancelHandleAsync(MouseEventArgs args)
        {
            modalVisible = true;
            if (formLoad.IsLoading)
            {
                // 讀取中關窗：還沒有任何輸入，不必問；之後回來的資料丟掉（0.10.60 起）。
                formLoad.Cancel();
                modalVisible = false;
                return;
            }

            modalVisible = await FormModalFlow.ConfirmCloseAsync(modalService, dirtyTracker.IsDirty(CurrentRecord));

            if (modalVisible == false)
            {
                dirtyTracker.Clear();
                logger.LogDebug("User modal cancelled. UserId={UserId}", CurrentRecord.Id);
            }
        }

        /// <summary>換頁前使用者選了「放棄變更」（UnsavedChangesGuard，0.10.68 起）：關窗、清掉快照。</summary>
        private void DiscardForNavigation()
        {
            modalVisible = false;
            dirtyTracker.Clear();
        }

        /// <summary>同上，複製使用者的視窗。</summary>
        private void DiscardCopyForNavigation()
        {
            copyModalVisible = false;
            copyDirtyTracker.Clear();
        }

        public void OnEditContestChanged(EditContext context)
        {
            LocalEditContext = context;
        }

        private void OnAdditionalRolesChanged(IEnumerable<int> values)
        {
            CurrentRecord.AdditionalRoleIds = values?.ToList() ?? new List<int>();
        }

        private void OnUserTeamsChanged(IEnumerable<string> values)
        {
            CurrentRecord.TeamNames = values?.ToList() ?? new List<string>();
        }

        #region 複製使用者（0.9.127 起）

        string copyModalTitle = "複製使用者";
        bool copyModalVisible;
        MyUserAdapterModel copyRecord = new();
        string copySourceAccount = string.Empty;
        List<string> copySkippedTeams = new();
        EditContext? copyEditContext;
        bool copyPasswordVisible;
        bool copyResultVisible;
        string copyResultText = string.Empty;
        private readonly FormDirtyTracker copyDirtyTracker = new();

        /// <summary>唯讀摘要的角色欄：主要角色在前、額外角色在後。</summary>
        string CopyRoleSummary
        {
            get
            {
                var names = new List<string>();
                if (roleViewAdapterModels.FirstOrDefault(r => r.Id == copyRecord.RoleViewId) is { } primary)
                {
                    names.Add($"{primary.Name}（主）");
                }

                names.AddRange(roleViewAdapterModels.Where(r => copyRecord.AdditionalRoleIds.Contains(r.Id)).Select(r => r.Name));
                return names.Count > 0 ? string.Join("、", names) : "（無）";
            }
        }

        /// <summary>
        /// 清單的「複製」：以這一列為範本開精簡窗。角色、團隊、狀態、管理員照抄（唯讀），
        /// 帳號、名稱、密碼、Email 留空；support 不會有這個按鈕，伺服器端仍會再擋一次。
        /// </summary>
        async Task OnCopyAsync(MyUserAdapterModel source)
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            try
            {
                // 0.10.60 起先開窗（窗內顯示骨架），再讀選項與範本（FormLoadGate）。
                var load = copyLoad.Begin();
                copyModalTitle = $"複製使用者（來源：{source.Account} {source.Name}）";
                copyModalVisible = true;
                await LoadFormOptionsAsync();
                var copy = await Api.CopyDraftAsync(source.Id);
                if (!copyLoad.IsCurrent(load))
                {
                    return;
                }

                if (!copy.Success || copy.Data is null)
                {
                    copyLoad.Cancel();
                    copyModalVisible = false;
                    ViewNotification.Caution(notificationService, "這位使用者不能當作複製範本，或已不存在，請重新整理後再試。");
                    return;
                }

                copyRecord = UserDtoMapper.ToModel(copy.Data.Draft);
                copySkippedTeams = copy.Data.SkippedTeamNames;
                copySourceAccount = source.Account;
                copyPasswordVisible = false;

                // ⚠️ 必須是讀完前的最後一步：範本內容不算使用者的變更。
                copyDirtyTracker.Capture(copyRecord);

                copyLoad.Complete(load);
                logger.LogDebug("Opened copy modal for user. SourceUserId={SourceUserId}, SourceAccount={SourceAccount}", source.Id, source.Account);
            }
            catch (Exception ex)
            {
                copyLoad.Cancel();
                copyModalVisible = false;
                logger.LogError(ex, "Unhandled exception while opening user copy modal.");
                ViewNotification.UnexpectedError(notificationService, "開啟複製視窗時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        /// <summary>「產生」：向伺服器要一組符合密碼原則的隨機密碼（伺服器不存）。</summary>
        async Task OnGeneratePassword()
        {
            var result = await Api.GeneratePasswordAsync();
            if (!result.Success || string.IsNullOrEmpty(result.Data))
            {
                ViewNotification.Error(notificationService, result.UserMessage());
                return;
            }

            copyRecord.Password = result.Data;
            copyPasswordVisible = true;
        }

        /// <summary>「建立」：第一行搶回 Visible 的理由同 <see cref="OnModalOKHandleAsync"/>。</summary>
        private async Task OnCopyModalOKHandleAsync(MouseEventArgs args)
        {
            copyModalVisible = true;
            copyModalVisible = await FormModalFlow.RunOkAsync(
                SaveCopyAsync,
                logger,
                notificationService,
                "建立使用者時發生未預期的錯誤，請稍後再試或聯絡系統管理員。");
        }

        /// <summary>
        /// 複製建立。刻意省掉一般新增的「確認儲存」：帶入的設定已列在窗內，按「建立」就是確認；
        /// 只在管理員、團隊留空、Email 已有人用這三種情況多問一次。
        /// </summary>
        private async Task<bool> SaveCopyAsync()
        {
            if (copyLoad.IsLoading || saveFeedback.IsSaving)
            {
                return false;
            }

            if (copyEditContext is not null && await copyEditContext.ValidateAsync() == false) // .NET 11：Validate() 已過時，ValidateAsync 也會跑非同步驗證
            {
                foreach (var error in copyEditContext.GetValidationMessages())
                {
                    logger.LogInformation("User copy form validation failed. Error={Error}", error);
                }

                ViewNotification.ValidationErrors(notificationService, [.. copyEditContext.GetValidationMessages()]);

                return false;
            }

            if (string.IsNullOrWhiteSpace(copyRecord.Password))
            {
                ViewNotification.ValidationError(notificationService, "新增使用者時必須輸入密碼。");
                return false;
            }

            if (copyRecord.IsAdmin && !await ConfirmDialog.AskAsync(modalService, "建立管理員帳號",
                    $"範本「{copySourceAccount}」是管理員，新帳號也會是管理員：略過所有權限檢查，並能使用「系統管理」底下的所有畫面。確定要建立嗎？", "建立"))
            {
                return false;
            }

            if (await ConfirmTeamBindingAsync(copyRecord) == false)
            {
                return false;
            }

            // 與 Server 版相同的順序：先檢查帳號是否已存在，再問「Email 已有人使用」。
            var precheck = await Api.CheckAsync(UserDtoMapper.ToDto(copyRecord));
            if (!precheck.Success)
            {
                logger.LogInformation("User copy pre-check failed. Message={Message}", precheck.Message);
                ViewNotification.Error(notificationService, precheck.Message);
                await LoadFormOptionsAsync(); // 失敗可能是選的角色或團隊剛被刪除、停用：讓下拉換成最新的選項
                DropUnavailableCopyTeams();
                return false;
            }

            if (!string.IsNullOrWhiteSpace(copyRecord.Email))
            {
                var lookup = await Api.AccountsUsingEmailAsync(copyRecord.Email);
                var usedBy = lookup.Data ?? [];
                if (usedBy.Count > 0 && !await ConfirmDialog.AskAsync(modalService, "Email 已有人使用",
                        $"「{copyRecord.Email.Trim()}」已被 {string.Join("、", usedBy)} 使用，忘記密碼的重設信會寄到同一個信箱。仍要建立嗎？", "仍要建立"))
                {
                    return false;
                }
            }

            // 帳號重複、密碼原則等規則由伺服器在建立前檢查，訊息與 Server 版相同。
            var copyDto = UserDtoMapper.ToDto(copyRecord);
            copyDto.CopiedFromAccount = copySourceAccount;
            var actionResult = await saveFeedback.WhileSavingAsync(StateHasChanged, () => Api.CreateAsync(copyDto)); // 「建立」轉圈、不能再按（0.10.65 起）
            if (!actionResult.Success)
            {
                logger.LogInformation("User copy rejected. Account={Account}, Message={Message}", copyRecord.Account, actionResult.Message);
                ViewNotification.Error(notificationService, actionResult.Message);
                await LoadFormOptionsAsync(); // 失敗可能是選的角色或團隊剛被刪除、停用：讓下拉換成最新的選項
                DropUnavailableCopyTeams();
                return false;
            }

            logger.LogInformation("User created by copy. Account={Account}, SourceAccount={SourceAccount}", copyRecord.Account, copySourceAccount);
            ViewNotification.Success(notificationService, "新增成功");

            // 給系統根網址就好：未登入的人打開首頁，開場畫面會自動導到登入頁（0.9.128 起）。
            copyResultText = $"登入網址：{NavigationManager.BaseUri}{Environment.NewLine}帳號：{copyRecord.Account}{Environment.NewLine}密碼：{copyRecord.Password}"
                + (copyRecord.MustChangePassword ? $"{Environment.NewLine}第一次登入後會要求變更密碼。" : string.Empty);
            copyRecord = new();
            copyDirtyTracker.Clear();

            await ReloadAsync();
            copyResultVisible = true;
            await CopyResultToClipboardAsync();
            return true;
        }

        private async Task OnCopyModalCancelHandleAsync(MouseEventArgs args)
        {
            copyModalVisible = true;
            if (copyLoad.IsLoading)
            {
                copyLoad.Cancel();
                copyModalVisible = false;
                return;
            }

            copyModalVisible = await FormModalFlow.ConfirmCloseAsync(modalService, copyDirtyTracker.IsDirty(copyRecord));

            if (copyModalVisible == false)
            {
                copyRecord = new();
                copyDirtyTracker.Clear();
            }
        }

        public void OnCopyEditContextChanged(EditContext context)
        {
            copyEditContext = context;
        }

        /// <summary>交付窗的「複製」：複製後不關窗（第一行搶回 Visible，理由同上）。</summary>
        private async Task OnCopyResultCopyAsync(MouseEventArgs args)
        {
            copyResultVisible = true;
            await CopyResultToClipboardAsync();
        }

        /// <summary>關窗時把含明碼的交付文字清掉。</summary>
        private void OnCopyResultClose(MouseEventArgs args)
        {
            copyResultVisible = false;
            copyResultText = string.Empty;
        }

        /// <summary>
        /// 走 appClipboard.copyText。建立成功時的自動複製不是使用者手勢觸發的，部分瀏覽器會拒絕，
        /// 這時請使用者按交付窗的「複製」再試一次。
        /// </summary>
        private async Task CopyResultToClipboardAsync()
        {
            try
            {
                if (await JSRuntime.InvokeAsync<bool>("appClipboard.copyText", copyResultText))
                {
                    ViewNotification.Info(notificationService, "已將登入資訊複製到剪貼簿。");
                }
                else
                {
                    ViewNotification.Warning(notificationService, "瀏覽器拒絕存取剪貼簿，請按「複製」再試一次，或手動選取複製。");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to copy created user credentials to clipboard.");
                ViewNotification.Warning(notificationService, "瀏覽器拒絕存取剪貼簿，請按「複製」再試一次，或手動選取複製。");
            }
        }

        #endregion

        /// <summary>帳號欄位的非同步檢查（<see cref="AsyncFieldCheck"/>，0.10.15 起）：只在新增時檢查（伺服器的檢查端點只處理新帳號）。</summary>
        private Task<string?> CheckAccountAvailableAsync()
            => isNewRecordMode ? Api.AccountConflictAsync(UserDtoMapper.ToDto(CurrentRecord)) : Task.FromResult<string?>(null);

        /// <summary>
        /// 複製窗的團隊是唯讀的（照範本帶入）：開窗後範本的團隊被停用時，伺服器擋下並說明，這裡把它從要建立的資料拿掉，
        /// 窗內的團隊清單跟著更新，再按一次就能建立（0.10.15 起，否則只能關窗重來）。
        /// </summary>
        private void DropUnavailableCopyTeams()
            => copyRecord.TeamNames = copyRecord.TeamNames.Where(t => availableTeams.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();

        /// <summary>複製建立時帳號欄位的非同步檢查。</summary>
        private Task<string?> CheckCopyAccountAvailableAsync() => Api.AccountConflictAsync(UserDtoMapper.ToDto(copyRecord));

        /// <summary>
        /// 角色、團隊、預設角色與密碼規則（伺服器的 options）：開頁、每次開窗（新增、修改、複製）、存檔失敗後都重讀 —— 角色與團隊可能剛被別人改過
        /// （0.10.15 起統一名稱與規則，速查表「畫面選項資料一致性」，<c>FormOptionsConventionTests</c> 守門）。
        /// </summary>
        private async Task LoadFormOptionsAsync()
        {
            var options = await Api.OptionsAsync();
            if (!options.Success || options.Data is not { } data)
            {
                ViewNotification.Error(notificationService, $"讀取角色與團隊選項失敗：{options.UserMessage()}");
                return;
            }

            roleViewAdapterModels = data.Roles.Select(x => new RoleViewAdapterModel { Id = x.Id, Name = x.Name, DefaultTeams = x.DefaultTeams }).ToList();
            availableTeams = data.Teams;
            defaultRoleId = data.DefaultRoleId;
            passwordRule = data.PasswordRule;
            logger.LogDebug("Loaded role views for user view. Count={Count}", roleViewAdapterModels.Count);
        }
    }
}
