using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;
using MyProject.Dtos.Admins;
using MyProject.Models.AdapterModel;
using MyProject.Models.Admins;
using MyProject.Models.Systems;
using MyProject.Share.Helpers;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Commons;
using MyProject.Web.Components.Commons;
using MyProject.Web.Components.Views.Admins;

namespace MyProject.Web.Client.Views.Admins
{
    /// <summary>
    /// 角色管理（0.10.4 起在 WASM 執行，WASM 遷移 M5）。畫面、權限矩陣與對話窗流程照 Server 版，資料改走 <see cref="RoleApi"/>（只限管理員）：
    /// 名稱規則、預設角色保護、仍是主要角色不可刪、並行衝突與稽核都在伺服器的 <c>RoleViewService</c>。
    /// </summary>
    public partial class RoleViewView
    {
        /// <summary>伺服器連不連得上（0.10.63 起）：連不上時開窗方法直接說明、不開窗。</summary>
        [Inject]
        public ServerReachability Reachability { get; set; } = default!;

        [Inject]
        public RoleApi Api { get; set; } = default!;

        [Inject]
        public PagePermissions Permissions { get; set; } = default!;

        [Inject]
        public ModalService modalService { get; set; } = default!;

        [Inject]
        public NotificationService notificationService { get; set; } = default!;

        [Inject]
        public ILogger<RoleViewView> logger { get; set; } = default!;

        /// <summary>清單條件的網址與記憶（0.10.71 起，可用性報告 S2）：回到清單時關鍵字、頁碼、排序與「顯示已刪除」還在。</summary>
        [Inject]
        public ListQueryNavigator ListQueryNavigator { get; set; } = default!;

        /// <summary>空白的權限矩陣（伺服器的 options；新增時用）。</summary>
        RolePermissionDto emptyPermission = new();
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

        List<RoleViewAdapterModel> roleViewAdapterModels = new();
        IEnumerable<RoleViewAdapterModel> selectedRows = [];
        readonly BatchDeleteProgress batchDelete = new();

        string modalTitle = "角色維護";
        bool modalVisible = false;
        RoleViewAdapterModel CurrentRecord = new();
        public EditContext? LocalEditContext { get; set; }
        bool isNewRecordMode;

        /// <summary>
        /// 未儲存變更偵測。開窗時 Capture、按取消／儲存時比對，
        /// 「改了又改回原值」視為無變更，不會白問使用者一次。
        /// </summary>
        private readonly FormDirtyTracker dirtyTracker = new();

        /// <summary>版本衝突合併時說出「兩邊都改過」的欄位（屬性→畫面上的欄位名稱，StaleEditFlow，0.10.68 起）。</summary>
        private static readonly Dictionary<string, string> FieldLabels = new()
        {
            [nameof(RoleViewAdapterModel.Name)] = "名稱",
            [nameof(RoleViewAdapterModel.RolePermission)] = "權限",
            [nameof(RoleViewAdapterModel.TabViewJson)] = "權限",
            [nameof(RoleViewAdapterModel.DefaultTeams)] = "預設團隊",
            [nameof(RoleViewAdapterModel.RequireTwoFactor)] = "要求兩步驟驗證",
        };

        /// <summary>存檔的回饋：儲存中轉圈、成功直接關窗、清單列淡綠標示（0.10.62 起，FormSaveFeedback）。</summary>
        private readonly FormSaveFeedback saveFeedback = new();

        /// <summary>清單上剛存的那一列淡綠色（Table 的 RowClassName）。</summary>
        string SavedRowClass(RowData<RoleViewAdapterModel> row) => saveFeedback.RowClass(row.Data.Id);
        string RoleMessage = string.Empty;
        bool isAccessChecked;

        /// <summary>第一次讀清單結束了沒（成功或失敗都算）：還沒時表格顯示骨架列（0.10.60 起，LoadingPlaceholders）。</summary>
        bool hasLoaded;

        /// <summary>對話窗「先開窗、再讀資料」的狀態（0.10.60 起）。</summary>
        readonly FormLoadGate formLoad = new();


        /// <summary>開頁時的清單條件（網址 → 這次登入記住的 → 預設）；欄位的 DefaultSortOrder 也用它。</summary>
        ListQueryState initialQuery = new();
        ListQueryPage? listQuery;

        /// <summary>原本的預設排序：名稱由小到大（與預設相同的排序不寫進網址）。</summary>
        static readonly ListSort DefaultSort = new(nameof(RoleViewAdapterModel.Name), SortDirection.Ascending);

        protected override async Task OnInitializedAsync()
        {
            logger.LogTrace("Initializing role view management.");

            // 登入檢查已由版面（ClientMainLayout）完成；沒有權限的開頁稽核由伺服器在開頁紀錄時寫（shell/page-view）。
            if (!Permissions.IsAdmin)
            {
                isAccessChecked = true;
                RoleMessage = "你沒有權限存取此頁面";
                logger.LogWarning("Role view denied because current user is not an administrator.");
                return;
            }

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

        /// <summary>
        /// 表單的「預設團隊」選項與空白的權限矩陣（0.10.15 起：開頁、每次開窗、存檔失敗後都重讀 —— 別人可能剛新增或停用了團隊；
        /// 速查表「畫面選項資料一致性」，<c>FormOptionsConventionTests</c> 守門）。回傳是否讀到。
        /// </summary>
        private async Task<bool> LoadFormOptionsAsync()
        {
            var options = await Api.OptionsAsync();
            if (options.Success && options.Data is { } data)
            {
                availableTeams = data.Teams;
                emptyPermission = data.EmptyPermission;
                return true;
            }

            ViewNotification.Error(notificationService, $"讀取團隊與權限選項失敗：{options.UserMessage()}");
            return false;
        }

        /// <summary>重新讀取；回傳是否成功（失敗時已顯示通知）。</summary>
        public async Task<bool> ReloadAsync(bool recordSearch = false)
        {
            // 換頁、排序、搜尋、切換與刪除後都會走到這裡：勾選只在目前這一頁有效（0.9.132 起）。
            selectedRows = [];
            listQuery?.Save(ListQueryState.ForList(searchText, _pageIndex, sortField, sortDirection, showDeleted, DefaultSort));
            logger.LogDebug(
                "Reloading role views. HasSearch={HasSearch}, SearchLength={SearchLength}, SortField={SortField}, SortDirection={SortDirection}, PageIndex={PageIndex}, PageSize={PageSize}",
                string.IsNullOrWhiteSpace(searchText) == false,
                searchText.Length,
                sortField,
                sortDirection,
                _pageIndex,
                _pageSize);

            // 「顯示已刪除」開啟時改讀已刪除的資料（0.9.95 起）；搜尋稽核由伺服器寫（只有按「搜尋」才帶 RecordSearch）。
            var result = await Api.SearchAsync(new RoleSearchRequestDto
            {
                Keyword = searchText,
                SortBy = sortDirection is "Ascending" or "Descending" ? sortField : null,
                SortDescending = sortDirection == "Descending",
                PageIndex = _pageIndex,
                PageSize = _pageSize,
                Deleted = showDeleted,
                RecordSearch = recordSearch,
            });
            hasLoaded = true;
            if (!result.Success || result.Data is null)
            {
                ViewNotification.Error(notificationService, result.UserMessage());
                return false;
            }

            roleViewAdapterModels = result.Data.Items.Select(RoleDtoMapper.ToModel).ToList();
            _total = result.Data.TotalCount;
            logger.LogDebug("Role view list reloaded successfully. Count={Count}", _total);
            StateHasChanged();
            return true;
        }

        async Task OnTableChange(QueryModel<RoleViewAdapterModel> args)
        {
            _pageIndex = args.PageIndex;

            (sortField, sortDirection) = TableSortHelper.ResolveSort(args.SortModel);

            logger.LogDebug("Role view table changed. PageIndex={PageIndex}, SortField={SortField}, SortDirection={SortDirection}", _pageIndex, sortField, sortDirection);
            await ReloadAsync();
        }


        async Task OnSearchAsync()
        {
            _pageIndex = 1;
            logger.LogDebug("Role view search triggered. HasSearch={HasSearch}, SearchLength={SearchLength}", string.IsNullOrWhiteSpace(searchText) == false, searchText.Length);
            await ReloadAsync(recordSearch: true);
        }

        async Task OnRefreshAsync()
        {
            logger.LogDebug("Role view refresh triggered.");
            if (await ReloadAsync())
            {
                ViewNotification.Success(notificationService, "已更新最新資料");
            }
        }

        /// <summary>開修改窗：向伺服器讀這一筆的最新矩陣與版本號（伺服器寫「查看」稽核）。</summary>
        async Task OnEditAsync(RoleViewAdapterModel roleViewAdapterModel)
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            // 0.10.60 起先開窗（窗內顯示骨架），再讀選項與這一筆；讀的期間使用者關窗就丟掉結果（FormLoadGate）。
            var load = formLoad.Begin();
            modalTitle = "修改角色";
            modalVisible = true;
            await LoadFormOptionsAsync();
            var result = await Api.GetAsync(roleViewAdapterModel.Id);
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
            CurrentRecord = RoleDtoMapper.ToModel(result.Data);
            InitExpandedGroups();
            // ⚠️ 必須是讀完前的最後一步：任何預設值都要先塞完，否則會被當成使用者的變更。
            dirtyTracker.Capture(CurrentRecord);

            formLoad.Complete(load);
            logger.LogDebug("Opened edit modal for role view. RoleViewId={RoleViewId}", roleViewAdapterModel.Id);
        }

        /// <summary>
        /// 包住實際邏輯以捕捉未預期的例外：先前這些寫入操作完全沒有 try/catch，
        /// 例外會直接拆掉 Blazor circuit，使用者只看到畫面斷線、日誌上也留不下任何痕跡。
        /// </summary>
        async Task OnDeleteAsync(RoleViewAdapterModel roleViewAdapterModel)
        {
            try
            {
                await OnDeleteCoreAsync(roleViewAdapterModel);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while deleting role.");
                ViewNotification.UnexpectedError(notificationService, "刪除角色時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        async Task OnDeleteCoreAsync(RoleViewAdapterModel roleViewAdapterModel)
        {
            logger.LogInformation("Delete role view requested. RoleViewId={RoleViewId}, Name={RoleName}", roleViewAdapterModel.Id, roleViewAdapterModel.Name);

            var ok = await ConfirmDialog.AskSoftDeleteRecordAsync(modalService, roleViewAdapterModel.Name);

            if (!ok)
            {
                logger.LogDebug("Role view delete cancelled by user. RoleViewId={RoleViewId}", roleViewAdapterModel.Id);
                return;
            }

            var result = await Api.DeleteAsync(roleViewAdapterModel.Id);
            if (!result.Success)
            {
                // 0.9.93 之前這裡不看結果，失敗也顯示「刪除成功」（例如角色仍是某些使用者的主要角色時根本刪不掉）。
                logger.LogInformation("Role view delete rejected. RoleViewId={RoleViewId}, Message={Message}", roleViewAdapterModel.Id, result.Message);
                ViewNotification.Error(notificationService, result.Message);
                return;
            }

            logger.LogInformation("Role view delete completed. RoleViewId={RoleViewId}", roleViewAdapterModel.Id);

            ViewNotification.Deleted(notificationService, $"已刪除「{roleViewAdapterModel.Name}」",
                DeleteUndo.For([roleViewAdapterModel.Id], Api.RestoreAsync, () => ReloadAsync(), notificationService, logger));

            await ReloadAsync();
        }

        /// <summary>「刪除選取」（0.9.132 起）：逐筆呼叫刪除 API，規則與稽核同單筆刪除。</summary>
        async Task OnBatchDeleteAsync()
        {
            try
            {
                var items = selectedRows.ToList();
                if (items.Count == 0 || !await BatchDelete.AskAsync(modalService, items.Select(x => x.Name).ToList(), restorable: true))
                {
                    return;
                }

                var outcome = await BatchDelete.RunAsync(items, x => x.Id.ToString(), x => x.Name,
                    x => Api.DeleteAsync(x.Id), logger, batchDelete);
                BatchDelete.Notify(notificationService, outcome,
                    DeleteUndo.For(outcome.DeletedFrom(items).Select(x => x.Id).ToList(), Api.RestoreAsync, () => ReloadAsync(), notificationService, logger));
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while batch deleting roles.");
                ViewNotification.UnexpectedError(notificationService, "刪除角色時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
            finally
            {
                batchDelete.Finish();
            }
        }

        /// <summary>
        /// 「還原選取」（0.10.71 起，可用性報告 S2）：已刪除清單逐筆呼叫還原 API，規則與稽核同單筆還原。
        /// </summary>
        async Task OnBatchRestoreAsync()
        {
            try
            {
                var items = selectedRows.ToList();
                if (items.Count == 0 || !await BatchRestore.AskAsync(modalService, items.Select(x => x.Name).ToList()))
                {
                    return;
                }

                var outcome = await BatchRestore.RunAsync(items, x => x.Id.ToString(), x => x.Name,
                    x => Api.RestoreAsync(x.Id), logger, batchDelete);
                BatchRestore.Notify(notificationService, outcome);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while batch restoring roles.");
                ViewNotification.UnexpectedError(notificationService, "還原角色時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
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

        async Task OnRestoreAsync(RoleViewAdapterModel record)
        {
            try
            {
                var ok = await ConfirmDialog.AskAsync(modalService, "確認還原", $"要還原「{record.Name}」嗎？", "還原");
                if (!ok)
                {
                    return;
                }

                var result = await Api.RestoreAsync(record.Id);
                if (!result.Success)
                {
                    logger.LogInformation("Role view restore rejected. RoleViewId={RoleViewId}, Message={Message}", record.Id, result.Message);
                    ViewNotification.Error(notificationService, result.Message);
                    return;
                }

                logger.LogInformation("Role view restore completed. RoleViewId={RoleViewId}", record.Id);
                ViewNotification.Success(notificationService, "還原成功");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while restoring role view.");
                ViewNotification.UnexpectedError(notificationService, "還原角色時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        async Task OnPurgeAsync(RoleViewAdapterModel record)
        {
            try
            {
                var ok = await ConfirmDialog.AskIrreversibleAsync(
                    modalService,
                    "永久刪除",
                    $"永久刪除「{record.Name}」後無法復原，它的權限設定與「額外角色」關聯也會一併刪除。確定要永久刪除嗎？",
                    "永久刪除",
                    record.Name);
                if (!ok)
                {
                    return;
                }

                var result = await Api.PurgeAsync(record.Id);
                if (!result.Success)
                {
                    logger.LogInformation("Role view purge rejected. RoleViewId={RoleViewId}, Message={Message}", record.Id, result.Message);
                    ViewNotification.Error(notificationService, result.Message);
                    return;
                }

                logger.LogInformation("Role view purge completed. RoleViewId={RoleViewId}", record.Id);
                ViewNotification.Success(notificationService, "已永久刪除");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while purging role view.");
                ViewNotification.UnexpectedError(notificationService, "永久刪除角色時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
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
            modalTitle = "新增角色";
            modalVisible = true;
            await LoadFormOptionsAsync();
            if (!formLoad.IsCurrent(load))
            {
                return;
            }

            CurrentRecord = new();
            CurrentRecord.RolePermission = RoleDtoMapper.ToModel(emptyPermission);

            isNewRecordMode = true;
            InitExpandedGroups();
            // ⚠️ 必須是讀完前的最後一步：任何預設值都要先塞完，否則會被當成使用者的變更。
            dirtyTracker.Capture(CurrentRecord);

            formLoad.Complete(load);
            logger.LogDebug("Opened create modal for role view.");
        }

        /// <summary>
        /// 清單的「複製」（0.9.139 起）：以這一列為範本開新增視窗，名稱、預設團隊、兩步驟驗證、權限都帶入且可修改，
        /// 存檔走一般新增流程（確認儲存、名稱重複檢查、Role.Create 稽核）。
        /// </summary>
        async Task OnCopyAsync(RoleViewAdapterModel source)
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            // 0.10.60 起先開窗（窗內顯示骨架），再讀選項（FormLoadGate）。
            var load = formLoad.Begin();
            modalTitle = $"複製角色（來源：{source.Name}）";
            modalVisible = true;
            await LoadFormOptionsAsync();
            if (!formLoad.IsCurrent(load))
            {
                return;
            }

            CurrentRecord = RolePermissionMatrix.CreateCopy(source);
            // 複製出來的是新角色：已停用或已刪除的預設團隊不帶過去（伺服器也會擋下新選的停用團隊）。
            CurrentRecord.DefaultTeams = CurrentRecord.DefaultTeams.Where(t => availableTeams.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();

            isNewRecordMode = true;
            InitExpandedGroups();
            // ⚠️ 必須是讀完前的最後一步：任何預設值都要先塞完，否則會被當成使用者的變更。
            dirtyTracker.Capture(CurrentRecord);

            formLoad.Complete(load);
            logger.LogDebug("Opened copy modal for role view. SourceRoleViewId={RoleViewId}, SourceName={RoleName}", source.Id, source.Name);
        }

        /// <summary>
        /// 包住實際邏輯以捕捉未預期的例外：先前這些寫入操作完全沒有 try/catch，
        /// 例外會直接拆掉 Blazor circuit，使用者只看到畫面斷線、日誌上也留不下任何痕跡。
        /// </summary>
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
                "儲存角色時發生未預期的錯誤，請稍後再試或聯絡系統管理員。");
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
                    logger.LogInformation("Role view form validation failed. Error={Error}", error);
                }

                ViewNotification.ValidationErrors(notificationService, [.. allErrors]);

                return false;
            }

            // 一個字都沒改就按儲存：不值得白寫一筆，也不該白跳一次確認窗。
            if (isNewRecordMode == false && dirtyTracker.IsDirty(CurrentRecord) == false)
            {
                logger.LogDebug("Role save skipped because nothing changed. RoleViewId={RoleViewId}", CurrentRecord.Id);
                ViewNotification.Info(notificationService, "沒有任何變更，未進行儲存。");

                return true;
            }

            // 儲存前的二次確認。排在資料庫前置檢查之前：使用者若選「再檢查」，
            // 就不必白跑一次資料庫來回。
            if (await FormEditConfirm.AskSaveAsync(modalService) == false)
            {
                logger.LogDebug("Role save cancelled at save confirmation. RoleViewId={RoleViewId}", CurrentRecord.Id);
                return false;
            }

            // 名稱重複、預設角色不可改名等規則由伺服器在存檔前檢查（任何一項不過就什麼都不存），訊息與 Server 版相同。
            // 送出期間「儲存」轉圈、不能再按（FormSaveFeedback）。
            VerifyRecordResult actionResult;
            int savedId = CurrentRecord.Id;
            if (isNewRecordMode)
            {
                (actionResult, var created) = await saveFeedback.WhileSavingAsync(StateHasChanged, () => Api.CreateReturningAsync(RoleDtoMapper.ToDto(CurrentRecord)));
                savedId = created?.Id ?? 0;
            }
            else
            {
                actionResult = await saveFeedback.WhileSavingAsync(StateHasChanged, () => Api.UpdateAsync(RoleDtoMapper.ToDto(CurrentRecord)));
            }

            if (isNewRecordMode)
            {
                if (!actionResult.Success)
                {
                    // 0.9.92 之前這裡不看結果，失敗也顯示「新增成功」。
                    logger.LogInformation("Role view create rejected. Name={RoleName}, Message={Message}", CurrentRecord.Name, actionResult.Message);
                    ViewNotification.Error(notificationService, actionResult.Message);
                    await LoadFormOptionsAsync(); // 失敗可能是選的預設團隊剛被停用：讓下拉換成最新的選項
                    return false;
                }

                logger.LogInformation("Role view create submitted. Name={RoleName}", CurrentRecord.Name);
            }
            else
            {
                if (!actionResult.Success)
                {
                    // 別人在開窗後改過這一筆（0.10.68 起）：窗不關，問要不要載入最新資料，你改的欄位保留。
                    if (StaleEditFlow.IsStale(actionResult))
                    {
                        if (await StaleEditFlow.ReloadAsync(modalService, notificationService, logger, actionResult.Message, CurrentRecord,
                                async () => StaleLatest.From(await Api.GetAsync(CurrentRecord.Id), RoleDtoMapper.ToModel),
                                dirtyTracker.Rebase, FieldLabels) is { } merged)
                        {
                            CurrentRecord = merged;
                        }

                        return false;
                    }

                    // 0.9.92 之前這裡不看結果，失敗也顯示「修改成功」；0.9.93 起的並行衝突訊息也走這裡，表單維持開啟。
                    logger.LogInformation("Role view update rejected. RoleViewId={RoleViewId}, Message={Message}", CurrentRecord.Id, actionResult.Message);
                    ViewNotification.Error(notificationService, actionResult.Message);
                    await LoadFormOptionsAsync(); // 失敗可能是選的預設團隊剛被停用：讓下拉換成最新的選項
                    return false;
                }

                logger.LogInformation("Role view update submitted. RoleViewId={RoleViewId}, Name={RoleName}", CurrentRecord.Id, CurrentRecord.Name);
            }

            ViewNotification.Success(notificationService, isNewRecordMode ? "新增成功" : "修改成功");
            dirtyTracker.Clear();

            // 存檔成功直接關窗，結果由右下角提示卡告知；清單在背景重讀（失敗時 ReloadAsync 自己會顯示錯誤），讀回來後剛存的那一列淡綠（0.10.62 起）。
            _ = ReloadAsync();
            _ = saveFeedback.HighlightAsync(savedId, () => InvokeAsync(StateHasChanged));

            return true;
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

            if (modalVisible)
            {
                return;
            }

            dirtyTracker.Clear();
            logger.LogDebug("Role view modal cancelled.");
        }

        /// <summary>換頁前使用者選了「放棄變更」（UnsavedChangesGuard，0.10.68 起）：關窗、清掉快照。</summary>
        private void DiscardForNavigation()
        {
            modalVisible = false;
            dirtyTracker.Clear();
        }

        public void OnEditContestChanged(EditContext context)
        {
            LocalEditContext = context;
        }

        private void OnRoleTeamsChanged(IEnumerable<string> values)
        {
            CurrentRecord.DefaultTeams = values?.ToList() ?? [];
        }

        /// <summary>
        /// 展開中的權限群組。開窗時有勾選的群組展開、完全沒勾的收合；只是畫面狀態，不屬於表單資料。
        /// </summary>
        private readonly HashSet<RolePermissionGroup> expandedGroups = [];

        private void InitExpandedGroups()
        {
            expandedGroups.Clear();
            expandedGroups.UnionWith(CurrentRecord.RolePermission.Groups.Where(RolePermissionMatrix.HasAnyGrant));
        }

        private void ToggleGroup(RolePermissionGroup group)
        {
            if (!expandedGroups.Remove(group))
            {
                expandedGroups.Add(group);
            }
        }

        private void OnPermissionGroupChanged(RolePermissionGroup group, bool value)
        {
            group.Enable = value;

            if (value)
            {
                // 勾了群組通常接著要勾底下的項目，順手展開。
                expandedGroups.Add(group);
                return;
            }

            foreach (var permission in group.Permissions)
            {
                permission.Enable = false;
            }
        }

        private void OnPermissionItemChanged(RolePermissionGroup group, RolePermissionNode role, bool value)
        {
            role.Enable = value;

            if (value)
            {
                group.Enable = true;
            }
        }

        /// <summary>權限矩陣的動作欄（代碼 → 顯示名）。</summary>
        private static readonly (string Key, string Label)[] PermissionActionItems =
        [
            (PermissionActions.View, "檢視"),
            (PermissionActions.Create, "新增"),
            (PermissionActions.Edit, "修改"),
            (PermissionActions.Delete, "刪除"),
        ];

        private void OnPermissionActionChanged(RolePermissionGroup group, RolePermissionNode node, string action, bool value)
        {
            node.Actions ??= new Dictionary<string, bool>();
            node.Actions[action] = value;

            if (value)
            {
                group.Enable = true;
            }
        }
    }
}
