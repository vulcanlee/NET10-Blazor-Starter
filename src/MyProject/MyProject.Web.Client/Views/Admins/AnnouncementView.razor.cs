using System.Diagnostics;
using AntDesign;
using AntDesign.TableModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using MyProject.AccessDatas.Models;
using MyProject.Dtos.Admins;
using MyProject.Models.AdapterModel;
using MyProject.Share.Helpers;
using MyProject.Web.Client.Api;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Commons;
using MyProject.Web.Client.Layout;
using MyProject.Web.Components.Commons;

namespace MyProject.Web.Client.Views.Admins
{
    /// <summary>
    /// 公告管理（0.9.100 起；0.10.6 起在 WASM 執行，WASM 遷移 M7）：新增、修改、刪除公告。管理員專屬：權限鍵刻意不進角色矩陣，以 IsAdmin 判斷。
    /// 資料改走 <see cref="AnnouncementApi"/>：驗證、稽核、公告快取失效與通知都在伺服器。
    /// 時間都是伺服器的本地時間；「現在」（狀態與新增時的預設開始時間）用伺服器的時鐘，不用瀏覽器的。
    /// </summary>
    public partial class AnnouncementView
    {
        /// <summary>伺服器連不連得上（0.10.63 起）：連不上時開窗方法直接說明、不開窗。</summary>
        [Inject]
        public ServerReachability Reachability { get; set; } = default!;

        [Inject]
        public AnnouncementApi Api { get; set; } = default!;

        /// <summary>存檔或刪除後請外框的公告橫幅立即重讀（0.10.6 起；Server 版是即時的）。</summary>
        [Inject]
        public ClientAnnouncementSignal AnnouncementSignal { get; set; } = default!;

        [Inject]
        public PagePermissions Permissions { get; set; } = default!;

        [Inject]
        public ModalService modalService { get; set; } = default!;

        [Inject]
        public NotificationService notificationService { get; set; } = default!;

        [Inject]
        public ILogger<AnnouncementView> logger { get; set; } = default!;

        private List<AnnouncementAdapterModel> items = [];
        private IEnumerable<AnnouncementAdapterModel> selectedRows = [];
        private readonly BatchDeleteProgress batchDelete = new();
        private Table<AnnouncementAdapterModel>? table;
        private List<AnnouncementTargetOptionDto> roleOptions = [];
        private List<AnnouncementTargetOptionDto> teamOptions = [];
        private bool isLoading;

        /// <summary>第一次讀取結束了沒（成功或失敗都算）：還沒時表格顯示骨架列（0.10.60 起，LoadingPlaceholders）。</summary>
        private bool hasLoaded;
        private string RoleMessage = string.Empty;
        private bool isAccessChecked;

        /// <summary>對話窗「先開窗、再讀選項」的狀態與標題（0.10.60 起；標題在開窗當下就定，不等資料）。</summary>
        private readonly FormLoadGate formLoad = new();
        private string modalTitle = "新增公告";

        /// <summary>上次讀取時伺服器的「現在」（本地時間）與讀到的時刻；之後的「現在」＝它加上經過的時間。</summary>
        private DateTime serverNowAtLoad;
        private long loadedTimestamp = Stopwatch.GetTimestamp();

        private bool modalVisible;
        private AnnouncementAdapterModel editing = new();
        private string openedSnapshot = string.Empty;

        /// <summary>開窗時的模型 JSON：版本衝突時「載入最新資料並保留我的修改」的比對基準（StaleEditMerge，0.10.68 起）。</summary>
        private string openedJson = string.Empty;

        /// <summary>版本衝突合併時說出「兩邊都改過」的欄位（屬性→畫面上的欄位名稱，StaleEditFlow，0.10.68 起）。</summary>
        private static readonly Dictionary<string, string> FieldLabels = new()
        {
            [nameof(AnnouncementAdapterModel.Title)] = "標題",
            [nameof(AnnouncementAdapterModel.Content)] = "內容",
            [nameof(AnnouncementAdapterModel.StartAt)] = "開始時間",
            [nameof(AnnouncementAdapterModel.EndAt)] = "結束時間",
            [nameof(AnnouncementAdapterModel.TargetKind)] = "對象",
            [nameof(AnnouncementAdapterModel.TargetId)] = "對象",
        };
        private string errorMessage = string.Empty;

        protected override async Task OnInitializedAsync()
        {
            isAccessChecked = true;

            // 沒有權限的開頁稽核由伺服器在開頁紀錄時寫（shell/page-view）；權限未通過前不呼叫任何 API。
            if (!Permissions.IsAdmin)
            {
                RoleMessage = MagicObjectHelper.你沒有權限存取此頁面;
                logger.LogWarning("Announcement view denied because the current user is not an administrator.");
                return;
            }

            await ReloadAsync();
        }

        /// <summary>重新讀取；回傳是否成功（失敗時已顯示通知）。</summary>
        private async Task<bool> ReloadAsync()
        {
            // 重新整理與刪除後都會走到這裡：勾選只在目前這一頁有效（0.9.132 起）。
            selectedRows = [];
            isLoading = true;
            try
            {
                var result = await Api.GetAllAsync();
                if (result.Success && result.Data is { } data)
                {
                    items = data.Items.Select(AnnouncementDtoMapper.ToModel).ToList();
                    roleOptions = data.Roles;
                    teamOptions = data.Teams;
                    serverNowAtLoad = data.ServerNow;
                    loadedTimestamp = Stopwatch.GetTimestamp();
                    return true;
                }

                logger.LogWarning("Failed to load announcements. Message={Message}", result.UserMessage());
                ViewNotification.Error(notificationService, $"讀取公告失敗：{result.UserMessage()}");
                return false;
            }
            finally
            {
                isLoading = false;
                hasLoaded = true;
                // 存檔後在背景重讀（不等待）時沒有事件替它重畫，要自己畫，剛存的那一則才會淡綠（0.10.65 起）。
                StateHasChanged();
            }
        }

        private async Task OnRefreshAsync()
        {
            if (await ReloadAsync())
            {
                ViewNotification.Info(notificationService, "已更新最新資料");
            }
        }

        /// <summary>伺服器的「現在」（本地時間）。</summary>
        private DateTime ServerNow() => serverNowAtLoad + Stopwatch.GetElapsedTime(loadedTimestamp);

        /// <summary>
        /// 對象的角色、團隊選項（0.10.15 起：開窗、存檔失敗後重讀 —— 別人可能剛新增、刪除了角色或停用了團隊；
        /// 速查表「畫面選項資料一致性」，<c>FormOptionsConventionTests</c> 守門）。選項與清單同一個端點，這裡只換選項，不動清單。
        /// </summary>
        private async Task<bool> LoadFormOptionsAsync()
        {
            var result = await Api.GetAllAsync();
            if (result.Success && result.Data is { } data)
            {
                roleOptions = data.Roles;
                teamOptions = data.Teams;
                return true;
            }

            ViewNotification.Error(notificationService, $"讀取角色與團隊選項失敗：{result.UserMessage()}");
            return false;
        }

        private async Task OnAddAsync()
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            // 0.10.60 起先開窗（窗內顯示骨架），再讀選項（FormLoadGate）。
            var load = formLoad.Begin();
            modalTitle = "新增公告";
            modalVisible = true;
            await LoadFormOptionsAsync();
            if (!formLoad.IsCurrent(load))
            {
                return;
            }

            var now = ServerNow();
            Open(new AnnouncementAdapterModel
            {
                StartAt = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0),
                TargetKind = AnnouncementTargetKinds.All,
            });
            formLoad.Complete(load);
        }

        private async Task OnEditAsync(AnnouncementAdapterModel item)
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            var load = formLoad.Begin();
            modalTitle = "修改公告";
            modalVisible = true;
            await LoadFormOptionsAsync();
            if (!formLoad.IsCurrent(load))
            {
                return;
            }

            Open(new AnnouncementAdapterModel
            {
                Id = item.Id,
                Title = item.Title,
                Content = item.Content,
                StartAt = item.StartAt,
                EndAt = item.EndAt,
                TargetKind = item.TargetKind,
                TargetId = item.TargetId,
                ConcurrencyStamp = item.ConcurrencyStamp,
            });
            formLoad.Complete(load);
        }

        /// <summary>
        /// 「複製」（0.10.64 起）：以這一則為範本開新增視窗，改完按「儲存」才建立（規則見 <see cref="RecordCopies.Announcement"/>：
        /// 從現在上架、上架長度不變；對象已不在選項裡就清掉讓使用者重選）。和修改一樣用清單上的這一則。
        /// </summary>
        private async Task OnCopyAsync(AnnouncementAdapterModel item)
        {
            if (Reachability.BlockIfUnreachable(notificationService))
            {
                return;
            }

            var load = formLoad.Begin();
            modalTitle = $"複製公告（來源：{item.Title}）";
            modalVisible = true;
            await LoadFormOptionsAsync();
            if (!formLoad.IsCurrent(load))
            {
                return;
            }

            var targets = item.TargetKind == AnnouncementTargetKinds.Role ? roleOptions : teamOptions;
            Open(RecordCopies.Announcement(item, ServerNow(), targets.Select(x => x.Id)));
            formLoad.Complete(load);
            logger.LogDebug("Opened copy modal for announcement. SourceAnnouncementId={AnnouncementId}", item.Id);
        }

        private void Open(AnnouncementAdapterModel model)
        {
            editing = model;
            openedSnapshot = Snapshot(model);
            openedJson = StaleEditMerge.ToJson(model);
            errorMessage = string.Empty;
        }

        /// <summary>存檔的回饋（0.10.65 起，同其他資料頁）：「儲存」轉圈、成功直接關窗、清單上剛存的那一則淡綠。</summary>
        private readonly FormSaveFeedback saveFeedback = new();

        private string SavedRowClass(RowData<AnnouncementAdapterModel> row) => saveFeedback.RowClass(row.Data.Id);

        private async Task OnModalOkAsync()
        {
            // 第一行先把 Visible 搶回來（見 FormModalFlow）。
            modalVisible = true;
            modalVisible = await FormModalFlow.RunOkAsync(SaveAsync, logger, notificationService, "儲存公告時發生未預期的錯誤，請稍後再試或聯絡系統管理員。");
        }

        private async Task OnModalCancelAsync()
        {
            modalVisible = true;
            if (formLoad.IsLoading)
            {
                // 讀取中關窗：還沒有任何輸入，不必問；之後回來的資料丟掉（0.10.60 起）。
                formLoad.Cancel();
                modalVisible = false;
                return;
            }

            modalVisible = await FormModalFlow.ConfirmCloseAsync(modalService, Snapshot(editing) != openedSnapshot);
        }

        /// <summary>存檔（建立者由伺服器取目前登入的帳號；伺服器寫 <c>Announcement.Create</c>／<c>Update</c> 稽核）。</summary>
        private async Task<bool> SaveAsync()
        {
            // 讀取中「儲存」已停用；萬一還是走到這裡，不存、窗留著。
            if (formLoad.IsLoading || saveFeedback.IsSaving)
            {
                return false;
            }

            errorMessage = string.Empty;
            var isNew = editing.Id == 0;
            var result = await saveFeedback.WhileSavingAsync(StateHasChanged, () => isNew ? Api.AddAsync(editing) : Api.UpdateAsync(editing));
            if (!result.Success)
            {
                // 別人在開窗後改過這一則（0.10.68 起）：窗不關，問要不要載入最新資料，你改的欄位保留。
                if (StaleEditFlow.IsStale(result))
                {
                    if (await StaleEditFlow.ReloadAsync(modalService, notificationService, logger, result.Message, editing, LoadLatestAsync, RebaseOnto, FieldLabels) is { } merged)
                    {
                        editing = merged;
                    }

                    return false;
                }

                errorMessage = result.Message;
                await LoadFormOptionsAsync(); // 失敗可能是選的角色或團隊剛被刪除、停用：讓下拉換成最新的選項
                return false;
            }

            ViewNotification.Success(notificationService, isNew ? "已新增公告。" : "已更新公告。");
            AnnouncementSignal.RequestRefresh();

            // 存檔成功直接關窗，清單在背景重讀，讀回來後剛存的那一則淡綠（0.10.65 起；新增時 AddAsync 已把新的 Id 寫回 editing）。
            _ = ReloadAsync();
            _ = saveFeedback.HighlightAsync(editing.Id, () => InvokeAsync(StateHasChanged));
            return true;
        }

        private async Task OnDeleteAsync(AnnouncementAdapterModel item)
        {
            try
            {
                var ok = await ConfirmDialog.AskDestructiveAsync(modalService, "刪除公告", $"要刪除「{item.Title}」嗎？刪除後立即不再顯示，無法復原。", "刪除");
                if (!ok)
                {
                    return;
                }

                var result = await Api.DeleteAsync(item.Id, item.ConcurrencyStamp);
                if (!result.Success)
                {
                    ViewNotification.Caution(notificationService, result.Message);
                    await ReloadAsync();
                    return;
                }

                ViewNotification.Success(notificationService, $"已刪除「{item.Title}」。");
                await ReloadAsync();
                AnnouncementSignal.RequestRefresh();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while deleting an announcement.");
                ViewNotification.UnexpectedError(notificationService, "刪除公告時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
        }

        /// <summary>
        /// 本頁在畫面上分頁（DataSource 不變），換頁時不會經過 <see cref="ReloadAsync"/>，要自己清掉勾選。
        /// </summary>
        private void OnPageIndexChange(PaginationEventArgs args) => table?.SetSelection(Array.Empty<AnnouncementAdapterModel>());

        /// <summary>
        /// 「刪除選取」（0.9.132 起）：逐筆呼叫單筆刪除（帶各自的版本戳記，每筆一列稽核由伺服器寫）。
        /// </summary>
        private async Task OnBatchDeleteAsync()
        {
            try
            {
                var selected = selectedRows.ToList();
                if (selected.Count == 0 || !await BatchDelete.AskAsync(modalService, selected.Select(x => x.Title).ToList(), restorable: false,
                        note: "刪除後立即不再顯示。"))
                {
                    return;
                }

                var outcome = await BatchDelete.RunAsync(selected, x => x.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), x => x.Title,
                    item => Api.DeleteAsync(item.Id, item.ConcurrencyStamp), logger, batchDelete);

                BatchDelete.Notify(notificationService, outcome);
                await ReloadAsync();
                AnnouncementSignal.RequestRefresh();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception while batch deleting announcements.");
                ViewNotification.UnexpectedError(notificationService, "刪除公告時發生未預期的錯誤，請稍後再試或聯絡系統管理員。", ex);
            }
            finally
            {
                batchDelete.Finish();
            }
        }

        private string StatusText(AnnouncementAdapterModel item) => StateOf(item) switch
        {
            0 => "未開始",
            1 => "進行中",
            _ => "已結束",
        };

        private static StatusTone ToneOf(int state) => state switch
        {
            0 => StatusTone.Neutral,
            1 => StatusTone.Positive,
            _ => StatusTone.Muted,
        };

        private int StateOf(AnnouncementAdapterModel item)
        {
            var now = ServerNow();
            return now < item.StartAt ? 0 : item.EndAt is { } end && now >= end ? 2 : 1;
        }

        /// <summary>讀回伺服器上這一則的最新內容（公告沒有單筆讀取，從清單找）。</summary>
        private async Task<StaleLatest<AnnouncementAdapterModel>> LoadLatestAsync()
        {
            var result = await Api.GetAllAsync();
            if (!result.Success || result.Data is null)
            {
                return new StaleLatest<AnnouncementAdapterModel>(null, false, result.UserMessage());
            }

            var latest = result.Data.Items.FirstOrDefault(x => x.Id == editing.Id);
            return latest is null
                ? new StaleLatest<AnnouncementAdapterModel>(null, true, null)
                : new StaleLatest<AnnouncementAdapterModel>(AnnouncementDtoMapper.ToModel(latest), false, null);
        }

        /// <summary>以開窗時的內容為原本合併；之後的「有沒有變更」改以最新資料為準。</summary>
        private StaleEditMergeResult<AnnouncementAdapterModel> RebaseOnto(AnnouncementAdapterModel mine, AnnouncementAdapterModel latest)
        {
            var result = StaleEditMerge.Rebase(openedJson, mine, latest);
            openedJson = StaleEditMerge.ToJson(latest);
            openedSnapshot = Snapshot(latest);
            return result;
        }

        /// <summary>換頁前使用者選了「放棄變更」（UnsavedChangesGuard，0.10.68 起）：關窗。</summary>
        private void DiscardForNavigation() => modalVisible = false;

        private static string Snapshot(AnnouncementAdapterModel x)
            => string.Join('|', x.Title, x.Content, x.StartAt.ToString("O"), x.EndAt?.ToString("O"), x.TargetKind, x.TargetId);
    }
}
