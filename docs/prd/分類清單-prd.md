# 分類清單 PRD

- 文件版本：1.23
- 文件狀態：已實作
- 現行系統版本：0.10.76
- 首次實作版本：0.3.0
- 最後核對日期：2026/12/17

## 一、目標與範圍

提供「分類（Category）」主資料的維護能力，讓具權限的管理者在 `/categories` 頁面完成分類的查詢、新增、修改、刪除。分類為獨立主資料，無外鍵關聯，`Name` 唯一（不分大小寫）；亦可透過 `GetAllEnabledNamesAsync()` 供其他頁面下拉選用啟用中的分類名稱。

0.4.40 起，分類可指定**適用團隊**（`Teams`，多值），用以限定哪些團隊看得到這個分類，避免使用者的分類下拉清單塞滿用不到的項目。詳細可見性規則見第八節。

非範圍：
- 不做分類的階層／樹狀結構（純平面清單）。
- 不做與其他實體的外鍵關聯或參照完整性檢查（刪除前無被引用檢查）。
- 不做匯入、批次修改（0.9.107 起有匯出 Excel；0.9.132 起可勾選後「刪除選取」，0.10.71 起已刪除的可「還原選取」，見 §三）。（0.9.94 起刪除為軟刪除，可還原，見 §三。）

> 0.10.2 起（WASM 遷移 M3）本頁改在 **WebAssembly** 執行：畫面放在 `MyProject.Web.Client`，資料一律經 `/api/v1/Category`（`CategoryController`）取得與存檔，Server 版頁面已刪除；畫面、欄位、規則與錯誤訊息不變。

## 二、使用者與入口

| 項目 | 內容 |
| --- | --- |
| 路由 | `/categories`（`MyProject.Web.Client` 的 `Pages/CategoryPage.razor`，WASM 版外框 `ClientMainLayout`；0.10.2 起） |
| 選單路徑 | 資料定義（id=5）> 分類清單（id=51 選單項，`url=/categories`）；0.10.75 起只看得到群組裡一頁的人，側邊選單攤平、直接顯示「分類清單」 |
| 選單→權限對應 | `SidebarMenuService.MenuPermissionMap[51] = 角色_分類清單` |
| UI 頁面權限 | 頁面鍵「分類清單」（0.10.2 起 `PagePermissions.CanAccessPage`，使用者資料來自 `/me`；規則同 `PermissionRules`，管理員短路） |
| API 動作級權限 | `分類清單:view` / `分類清單:create` / `分類清單:edit` / `分類清單:delete` |
| 主要使用者 | 具「分類清單」角色權限的後台管理者；系統管理員無條件可存取 |
| 操作說明 | 頂欄頁名旁的「操作說明」按鈕（0.9.66 起；WASM 版為 `ClientPageHelpDialog`）；內容為 `Datas/Help/categories.md`，於 `Datas/HelpTopics.json` 登記 `/categories` |

（`Menu.json` 的 id 與 `MenuPermissionMap` 的 key 皆為 51，且 `MenuPermissionConsistencyTests` 強制兩邊 id 集合完全相等。）

## 三、畫面與欄位

單頁清單 + Modal 表單（`CategoryViewView`）：

- 工具列：新增（需 `分類清單:create`）、重新整理、匯出 Excel（0.9.107 起，見[通用匯出](通用匯出-prd.md)）、刪除選取與「顯示已刪除」（需 `分類清單:delete`）；右側為關鍵字輸入（0.10.17 起按 Enter 就搜尋，`ListSearchEnterConventionTests`）、清空搜尋（有輸入時才出現）、搜尋。
- 搜尋：關鍵字比對 `Name` 或 `Description`（`Contains`）。
- 排序：可排序欄位 `Name`、`IsEnabled`、`UpdatedAt`；預設以 `UpdatedAt` 遞減、再以 `Id` 遞減。
- 分頁：`PageSize` 取自 `MagicObjectHelper.PageSize`（10 筆），`RemoteDataSource=true` 由服務端分頁。
- 清單欄位：名稱、描述、適用團隊、啟用狀態（`StatusPill` 徽章：啟用／停用；0.9.120 起有 `分類清單:edit` 時點徽章直接切換，停用先確認，`CategoryService.SetEnabledAsync` 只改狀態並換版本號、檢查團隊範圍、稽核 `Category.Enable`／`Category.Disable`；已是目標狀態時回成功、不寫稽核；沒有修改權限或在「顯示已刪除」時為不可點的一般標籤）、更新時間、操作（依序為修改〔需 `分類清單:edit`〕、複製〔0.10.64 起，需 `分類清單:create`〕、刪除〔需 `分類清單:delete`〕、異動歷程，無權限時不顯示按鈕）。
- 新增／編輯表單（`form-modal` 大量資料輸入對話窗，見 [對話窗 UI 設計規範](../architecture/對話窗%20UI%20設計規範.md)；「分類資料」一區）：
  - 名稱 `Name`（必填，最長 100；0.10.15 起輸入後即時檢查重複〔`AsyncFieldCheck` 呼叫 `POST check`，衝突訊息顯示在欄位下方，按「儲存」會等檢查完成；`AsyncFieldCheckTests`〕）
  - 啟用狀態 `IsEnabled`（Switch，預設啟用）
  - 描述 `Description`（選填，最長 2000，獨占整行）
  - 適用團隊 `Teams`（多選，選填，獨占整行；選項為啟用中的團隊；不設定表示所有團隊皆可使用）。0.10.15 起每次開窗（新增、修改）與存檔失敗後都重讀團隊選項（`LoadFormOptionsAsync`，`FormOptionsConventionTests`）；存檔時伺服器擋下**新選的**已停用或已刪除團隊，回 400「所選的團隊「X」已不存在或已停用，請重新選擇（選項已更新）。」（`SelectedOptionGuard`；原本就掛著的不擋）。
- 儲存流程（`SaveAsync`）依序為：表單驗證 → 修改模式下若沒有任何變更，提示「沒有任何變更，未進行儲存。」並關窗 →
  儲存確認「確定要儲存這筆紀錄嗎？」（「儲存」／「再檢查」）→ 名稱重複檢查 → 團隊確認（見下）→ 寫入；寫入失敗會顯示原因且不關窗。
  寫入時「儲存」轉圈、不能再按；成功後直接關窗、右下角綠色「新增成功／修改成功」，清單上剛存的那一列淡綠約 3 秒（0.10.62 起，`FormSaveFeedback`）。
- 新增／修改窗的標題列有說明鈕（0.10.72 起，`DialogHelpButton`），直接打開這一頁操作說明的「新增／修改分類視窗」小節。
- **複製**（0.10.64 起，操作欄「修改」後面，需 `分類清單:create`）：以這一筆為範本開新增視窗，標題「複製分類（來源：…）」。帶入規則在 `RecordCopies.Category`：名稱「原名稱 - 複本」（超過 100 字時截短原名稱）、描述照抄、適用團隊只帶現在能選的、一律啟用。範本內容不算修改，直接取消不問、不產生資料；按「儲存」走新增流程。
- 開窗前先檢查連線（0.10.63 起，`ServerReachability`）：伺服器連不上時按「新增」「修改」「複製」不開窗，提示「目前無法連線到伺服器，這個操作無法執行，請看畫面上方的說明。」。
- 取消／✕／ESC：有未儲存變更時先詢問是否放棄（`FormDirtyTracker`；改了又改回原值視為無變更）；點遮罩不會關窗。
- 刪除：`ConfirmDialog.AskSoftDeleteRecordAsync` 二次確認「確定要刪除「{名稱}」嗎？刪除後可在工具列的「顯示已刪除」中還原。」（0.10.67 起寫出名稱），並檢查結果（0.9.93 之前不看結果，失敗也顯示「刪除成功」）。
- **刪除為軟刪除**（0.9.94 起）：刪除只標記 `IsDeleted`／`DeletedAt`／`DeletedBy`，所有查詢經全域過濾器自動排除；工具列「顯示已刪除」（需刪除權限）列出已刪除的分類，可「還原」或「永久刪除」。還原時重新檢查唯一性，衝突就擋下並說明（名稱：去空白、不分大小寫）。刪除與還原都會換新版本號（正在編輯的人存檔會得到衝突訊息）；刪除、還原、永久刪除都在伺服器端檢查團隊範圍。稽核：`*.Delete`（軟刪除）、`*.Restore`、`*.Purge`。Web API 的 `DELETE` 也是軟刪除，之後對它的 GET／PUT／DELETE 回 404；0.10.2 起 API 另有 `POST {id}/restore` 與 `DELETE {id}/purge`（都要刪除權限，見 §四）。
- **刪除後復原與批次停止**（0.10.70 起，可用性報告 S6）：刪除成功的右下角提示（單筆「已刪除「{名稱}」」、多筆「已刪除 N 筆」）上有「復原」，停留 15 秒、換頁就收起，按下逐筆呼叫還原 API（`DeleteUndo`，不再確認，結果「已復原 N 筆」）；「刪除選取」執行中顯示「刪除中 n／N」與「停止」，按下做完當下那一筆就停（`BatchDeleteProgress`）。
- **回到清單時條件還在、已刪除可批次還原**（0.10.71 起，可用性報告 S2）：搜尋的關鍵字、頁碼、排序與「顯示已刪除」寫進網址（`?q=…&page=2&sort=…&dir=asc&deleted=1`，與預設相同的不寫），也在這次登入記住（`ListQueryNavigator`），從選單回來仍是同樣的清單；登出或重新登入後清空。「顯示已刪除」時有勾選欄，勾選後「還原選取（N）」：確認後逐筆呼叫既有的還原 API（權限同刪除），顯示「還原中 n／N」並可停止，結果「已還原 N 筆」或列出原因。
- **自動永久刪除**（0.9.97 起）：刪除超過 `SoftDeleteSettings:PurgeAfterDays`（預設 90 天，`0`＝不自動）的分類，由排程作業「已刪除資料清理」（`SoftDeletePurgeService`）永久刪除；系統層級清除，不看團隊範圍。每次有刪到時寫一筆彙總稽核 `Category.AutoPurge`（筆數、天數、觸發方式、`#Id 名稱` 清單）。見 [排程作業 PRD](排程作業-prd.md)。
- **永久刪除的確認要輸入那一筆的名稱**（0.10.67 起 `ConfirmDialog.AskIrreversibleAsync`，打對才能按「永久刪除」）。
- 唯一索引 `IX_Category_Name` 為部分索引（`WHERE "IsDeleted" = 0`）：已刪除的名稱可以重新建立。
- 儲存前團隊確認（0.4.40 起；0.4.41 起改排在名稱重複檢查之後）：`ConfirmTeamBindingAsync` 會在兩種情況擇一提出警告，
  確認鈕為「仍要儲存」、取消鈕為「回去編輯」（取消時 Modal 保持開啟、表單內容不消失）：
  1. 完全未指定適用團隊 —— 這筆會成為所有人都看得到的公用分類。
  2. 指定的團隊與自己所屬團隊沒有交集 —— 存檔後自己就會在清單上看不到它。
- **異動歷程**（0.9.173 起）：每列操作欄最後一顆「異動歷程」（`AuditHistoryButton`，圖示 `history`），一般清單與「顯示已刪除」都有；**只有管理員看得到**（有本頁權限的一般使用者也看不到；權限鍵不上架角色矩陣）。按下開「異動歷程：<名稱>」窗（`AuditHistoryDialog.ShowAsync("Category", Id, 名稱)`，標題顯示分類名稱（`Name`）），左側列出這一筆的異動（排除換頁、搜尋、查看等瀏覽類，每頁 10 筆），右側顯示點選那一筆的摘要與修改前後差異；打開寫 `Audit.Search`、點一筆寫 `Audit.View`（摘要含 `via=history`）。目標類型 `Category` 必須與服務寫稽核的 `TargetType` 相同。詳見 [稽核紀錄 PRD §3.4](稽核紀錄-prd.md)。

## 四、內部系統運作

- UI 路徑（0.10.2 起，WASM）：`CategoryViewView` → `CategoryApi`（`MyProject.Web.Client/Api`，經 `ApiClient` 帶 Bearer Token）→ `CategoryController`。DTO 與畫面模型的轉換集中在 `CategoryDtoMapper`（WASM 頁面與 Controller 共用）。
- API 路徑：`CategoryController` → `CategoryService` → `BackendDBContext`（0.10.2 起與畫面同一個服務：團隊範圍、名稱規則、並行衝突、軟刪除與稽核只有一份；`CategoryRepository` 已刪除），回傳 `ApiResult<T>` / `PagedResult<T>`。
  端點：`GET {id}`（寫查看稽核）、`POST search`（`Deleted` 顯示已刪除需刪除權限，否則 403；`RecordSearch` 為 true 時寫搜尋稽核；`SortBy` 不分大小寫）、`GET options`（表單用的啟用中團隊名稱與自己的團隊範圍）、`POST check`（存檔前名稱檢查，新增要新增權限、修改要修改權限）、`POST`、`PUT {id}`、`PUT {id}/enabled`、`DELETE {id}`（軟刪除）、`POST {id}/restore`、`DELETE {id}/purge`、`POST export`。完整清單見 [Web API 端點目錄](../architecture/Web%20API%20端點目錄.md)。
- Entity `Category`（`Id/Name/Description/Teams/IsEnabled/CreatedAt/UpdatedAt`，另有樂觀並行 `ConcurrencyStamp` 與軟刪除 `IsDeleted/DeletedAt/DeletedBy`），DbSet 為 `context.Category`。`Teams` 以換行分隔字串儲存（`TagStringHelper`），`CategoryMapper`（0.10.23 起 Mapperly）以 `[MapProperty(..., Use = ...)]` 在 `List<string>` 與字串間轉換。
- 查詢一律 `AsNoTracking()`；每個方法以 `IDbContextFactory<BackendDBContext>` 建立獨立 context、用完即棄（0.4.36 起，不再需要清追蹤）。
- 編輯前於 UI 以 `CurrentRecord = model.Clone()` 複製，避免污染清單資料；`UpdateAsync` 保留原 `CreatedAt`、更新 `UpdatedAt`，以 `Entry(item).State = Modified` 提交；刪除以 `SoftDeleteHelper.MarkDeleted` 標記（軟刪除），永久刪除才 `Remove`。
- 稽核（0.9.78 起，LOG-14）：新增、修改、刪除成功後各寫一筆 `Category.Create`／`Category.Update`／`Category.Delete`（代碼定義於 `AuditActions`，目標為 `Category`／Id），可在「稽核紀錄」頁查詢；點狀態標籤切換另寫 `Category.Enable`／`Category.Disable`（0.9.120 起），匯出寫 `Category.Export`（0.9.107 起）。
  由 `CategoryService` 寫入（操作者取自 `CurrentUserService`，API 請求由 `ApiActorMiddleware` 依存取 Token 填入；內容 `name=分類名稱`）；0.10.2 起 Web API 與畫面寫的稽核相同（之前由 `CategoryController` 另寫，API 刪除不帶名稱）。查看（`GET {id}`）、搜尋（`RecordSearch`）、匯出的稽核由 `CategoryController` 寫。寫入失敗（含唯一索引擋下）不留稽核。
- 模型變更需在 `MyProject.AccessDatas/Migrations/` 產生 SQLite migration（本專案只支援 SQLite）。

## 五、權限與安全

- API 一律 `[Authorize(JwtBearer)]`；每個動作以 `[HasPermission(MagicObjectHelper.角色_分類清單, PermissionActions.*)]` 做動作級授權。
- 權限鍵組合規則 `頁面:動作`（`PermissionKey.For`）：`分類清單:view`、`分類清單:create`、`分類清單:edit`、`分類清單:delete`。裸鍵「分類清單」代表該頁全部動作（向後相容）。
- 無權限回 403，且維持 `ApiResult` 格式；系統管理員短路（不需個別權限）。
- UI 與 API 共用單一 RBAC 權威來源：UI 以 `CanAccessPage`（頁面鍵）控制進入頁面、以 `<RequirePermission>` 元件（0.9.110 起，規則同 `PermissionRules.CanAccessAction(使用者, 角色_分類清單, 動作)`）控制新增／修改／刪除按鈕是否顯示；0.10.2 起頁面在 WASM 執行，判斷經 `PagePermissions`（`/me` 回傳的權限），這只是畫面顯示，實際操作一律由 API 以 JWT Bearer 與動作鍵把關。
- 頁面被權限擋下時顯示「你沒有權限存取此頁面」，並寫一筆 `Permission.Denied` 稽核（目標 `Page`／`/categories`，0.9.78 起；0.10.2 起由伺服器在開頁紀錄 `POST /api/v1/shell/page-view` 時寫，內容 `via=WASM`）。

## 六、錯誤與邊界

- 名稱重複：新增／修改前以 `BeforeAddCheckAsync` / `BeforeUpdateCheckAsync` 比對（先以 `NameNormalizer` 去除前後空白，再 `ToLower()` 不分大小寫，修改時排除自身），重複回「分類名稱已存在，無法新增／修改。」。API 端走同一個檢查，重複回 409 Conflict（0.10.2 起訊息與畫面相同）；修改時先確認在團隊範圍內（範圍外 404），再比對名稱。
- 名稱正規化與唯一索引（0.4.41 起）：寫入前一律 `Trim()`（`CategoryMapper.ToEntity` 的 `NameNormalizer`，0.10.23 起 Mapperly），資料庫另有 `IX_Category_Name` 唯一索引兜底。前置檢查與寫入不在同一個交易裡，並發時由索引擋下，訊息經 `UniqueConstraintHelper` 轉譯為「分類名稱已存在，無法儲存。」。UI 會檢查 `AddAsync` / `UpdateAsync` 的回傳值後才顯示成功。
  名稱重複屬使用者錯誤（0.9.78 起，LOG-11）：只記 `Information`、不帶例外物件，不會進「系統例外紀錄」。
  - ⚠️ 沿革：0.4.41 之前是「檢查時 Trim、寫入時不 Trim」，「技術文件 」（尾隨空白）會原樣入庫，之後「技術文件」再也比不到它，兩筆看起來一模一樣的資料同時存在。
- 找不到資料：修改／刪除時查無記錄回「找不到要修改／刪除的分類資料」；API 回 404 NotFound（`VerifyRecordResult.Kind` 決定狀態碼，見 [Web API 設計慣例](../architecture/Web%20API%20設計慣例.md)）。
- 驗證失敗：`DataAnnotations`（名稱必填、長度上限）由 `EditContext.Validate()` 於 Modal 攔截並逐條通知。
- 路由 ID 與 Payload ID 不一致：API `Update` 回 400 ValidationError。
- 例外：Service 以 try/catch 記 `Error` 並回 `VerifyRecordResult(false, "新增／修改／刪除分類失敗。")`；API 以 `ApiServerError` 回 500。畫面上未預期的例外由 `FormModalFlow`／刪除流程的 try/catch 攔下，顯示通用錯誤訊息，不會讓整頁出錯。
- **並行衝突**（0.9.93 起，樂觀並行）：開啟編輯後若別人先存檔或刪除了同一筆，存檔時回 409「這筆資料在你編輯期間已被其他人修改或刪除。」並帶 `ErrorCode = STALE_VERSION`（0.10.68 起，與名稱重複等其他 409 分開），
  Modal 維持開啟、輸入不會遺失；0.10.68 起跳「別人剛改過這筆資料」，按「載入最新資料」後你改過的欄位保留、其他欄位換成最新的值、兩邊都改的列出，檢查後再存一次（`StaleEditFlow`）。API 的 `PUT` 必須帶 GET 取得的 `ConcurrencyStamp`：沒帶回 400、與資料庫不符回 409。
- **換頁攔截**（0.10.68 起）：編輯視窗有未儲存的變更時，返回鍵等站內換頁先問「放棄變更」、關分頁或重新整理出瀏覽器提示（`UnsavedChangesGuard`）。
  屬使用者情境（LOG-11）：只記 `Information`，不進「系統例外紀錄」。

## 七、驗收與測試

對應測試檔 `src/MyProject/MyProject.Tests/CategoryServiceTests.cs`：

- `BeforeAddCheckAsync_WithUniqueName_ShouldSucceed`：唯一名稱可新增。
- `BeforeAddCheckAsync_WithDuplicateName_ShouldFail`：重複名稱被拒。
- `BeforeAddCheckAsync_WithDuplicateNameDifferentCase_ShouldFail`：大小寫不同仍視為重複。
- `BeforeUpdateCheckAsync_WithSameRecordSameName_ShouldSucceed`：同一筆用原名可通過。
- `BeforeUpdateCheckAsync_WithNameUsedByOtherRecord_ShouldFail`：名稱被他筆占用被拒。
- `AddAsync_ShouldPersistCategory`：新增後可查回並保留描述與啟用狀態。
- `AddAsync_WithUntrimmedName_ShouldPersistTrimmedName` / `AddAsync_WithFullWidthSpace_ShouldPersistTrimmedName`：寫入前正規化（含全形空白 U+3000）。
- `BeforeAddCheckAsync_AfterAddingUntrimmedName_ShouldRejectTrimmedName`：0.4.41 修正的破口重現。
- `AddAsync_WithDuplicateName_ShouldReturnFriendlyMessage`：略過前置檢查直接寫，驗證唯一索引兜底與訊息轉譯。

對應測試檔 `src/MyProject/MyProject.Tests/CategoryServiceTeamVisibilityTests.cs`（0.4.40 新增）：

- `GetAsync_Admin_ShouldSeeAllCategories`：管理員看到全部。
- `GetAsync_NonAdminWithoutTeams_ShouldSeeAllCategories`：**沒有團隊的使用者看到全部**（與紀錄相反的規則）。
- `GetAsync_NonAdminWithTeams_ShouldSeeOnlyPublicOrIntersectingCategories`：只看到公用分類與有交集的分類。
- `GetAllEnabledNamesAsync_NonAdminWithTeams_ShouldFilterByTeamAndSkipDisabled`：下拉清單同時受團隊與啟用狀態過濾。
- `GetAllEnabledNamesAsync_NonAdminWithoutTeams_ShouldReturnAllEnabled`：未綁團隊者在**下拉清單**路徑也看得到全部。
- `GetById_NonAdmin_ShouldDenyCategoryOutsideTeamScope`：單筆守門回空模型。
- `BeforeAddCheckAsync_WithNameOfInvisibleCategory_ShouldStillFail`：名稱唯一性仍為全域比對。
- `AddAsync_ShouldRoundTripTeamsBetweenListAndStoredString` / `UpdateAsync_WithEmptyTeams_ShouldStoreNullAsPublicCategory`：`Teams` 的 List↔字串往返。

對應測試檔 `src/MyProject/MyProject.Tests/StatusToggleServiceTests.cs`（0.9.120 新增，與團隊、使用者共用）：

- `Category_SetEnabled_ShouldChangeStatusAndAudit`：只改狀態、換版本號並寫 `Category.Disable`。
- `Category_SetEnabled_OutsideTeamScope_ShouldBeDenied`：團隊範圍外的分類被擋下。

測試以 SQLite in-memory + `EnsureCreatedAsync` 建立隔離環境，物件對應是 `CategoryMapper` 的靜態方法（0.10.23 起 Mapperly，不必另外設定）；存取範圍以 `FakeRecordAccessScopeProvider` 替身指定。

對應測試檔 `src/MyProject/MyProject.Tests/CategoryTeamApiTests.cs`（0.10.2 起，取代已刪除的 `CategoryTeamRepositoryUniquenessTests`）：API 的完整生命週期與每個動作只寫一筆稽核、版本號過期回 409、名稱重複（不分大小寫與空白）回 409、還原撞名 409、永久刪除只限已刪除、找不到 404、搜尋排序與稽核、匯出內容與清單一致、團隊範圍、只能看的角色寫入一律 403、沒有刪除權限看已刪除 403、檢查端點與範圍外寫入不透露別隊資料、沒權限開 WASM 頁寫權限拒絕稽核。

- `AuditHistoryConventionTests.DataPage_ShouldOfferAuditHistoryOnEveryRow`（0.9.173）：兩個分支各一顆「異動歷程」、頁尾一個對話窗、目標類型為 `Category`；元件行為見 `Components/AuditHistoryTests`。
- `Client/RecordCopiesTests`、`Client/CopyRecordConventionTests`（0.10.64 起）：複製的帶入規則（「原名稱 - 複本」、只帶能選的團隊、一律啟用），有「新增」的頁面都要有「複製」。

## 八、分類的團隊可見性（0.4.40 起）

| 情境 | 結果 |
| --- | --- |
| 分類未指定適用團隊（`Teams` 為 null／空） | 公用分類，所有人可見 |
| 使用者為系統管理員 | 看得到全部分類 |
| 使用者未綁定任何團隊 | 看得到全部分類 |
| 使用者有團隊 | 看得到「公用分類」＋「適用團隊與自己所屬團隊有交集」的分類 |

- 「使用者的團隊」＝其**所有**所屬團隊的聯集（`UserTeam` ∪ 角色 `DefaultTeamsJson`），0.9.105 起再加上它們所有的下屬團隊，由 `IEffectiveTeamResolver` 計算、經 `IRecordAccessScopeProvider` 取得。系統沒有「目前團隊／切換團隊」的概念。
- 規則集中在 `RecordTeamScope.ApplyCategory`／`CanAccessCategory`（0.9.105 起；`CategoryService.ApplyTeamVisibility`／`IsVisible` 轉呼叫它們）。修改也檢查既有分類在範圍內；非管理員新加的適用團隊必須在自己範圍內、有指定的不可改成留空（`RecordTeamScope.CheckAssignment`）。
- ⚠️ **「未綁團隊的使用者看得到全部」與紀錄（Project）的規則相反** —— 紀錄是「只看得到公開紀錄」。分類可見性是下拉清單的便利性過濾，不是安全邊界（安全邊界為 RBAC），故刻意採寬鬆規則。
- 名稱唯一性檢查**不**套團隊過濾，避免「看不到卻建得出同名分類」。
- 專案編輯畫面的分類下拉，會額外把「這筆專案已貼、但目前使用者看不到」的分類列出並加註「（已限定其他團隊）」，避免使用者一存檔就把它靜默清掉。
- Web API 路徑（`CategoryController`）0.9.105 起套用同一套規則（之前**不**做行級過濾）：範圍外 404、指派範圍外 400；0.10.2 起直接呼叫 `CategoryService`，與畫面同一份程式。

## 九、相關程式與文件

- `src/MyProject/MyProject.Web.Client/Pages/CategoryPage.razor`（0.10.2 起，WASM）
- `src/MyProject/MyProject.Web.Client/Views/Categories/CategoryViewView.razor`
- `src/MyProject/MyProject.Web.Client/Views/Categories/CategoryViewView.razor.cs`（頁面權限檢查）
- `src/MyProject/MyProject.Web.Client/Api/CategoryApi.cs`、`CrudApi.cs`、`CategoryDtoMapper.cs`（呼叫 API 與 DTO 轉換）
- `src/MyProject/MyProject.Web/Controllers/CategoryController.cs`（`[HasPermission]` 動作鍵）
- `src/MyProject/MyProject.Business/Services/DataAccess/CategoryService.cs`（AddAsync / 前置檢查）
- `src/MyProject/MyProject.AccessDatas/Models/Category.cs`（Entity 欄位）
- `src/MyProject/MyProject.Dtos/Models/CategoryCreateUpdateDto.cs`、`CategoryDto.cs`、`CategoryFormOptionsDto.cs`、`src/MyProject/MyProject.Dtos/Commons/CategorySearchRequestDto.cs`
- `src/MyProject/MyProject.Share/Helpers/MagicObjectHelper.cs`、`src/MyProject/MyProject.Share/Helpers/PermissionKeys.cs`
- `src/MyProject/MyProject.Web/Shell/SidebarMenuService.cs`（0.10.10 起；之前在 `Components/Layout/`）、`src/MyProject/MyProject.Web/Datas/Menu.json`
- `src/MyProject/MyProject.Tests/CategoryServiceTests.cs`、`src/MyProject/MyProject.Tests/CategoryServiceTeamVisibilityTests.cs`、`src/MyProject/MyProject.Tests/StatusToggleServiceTests.cs`
- `src/MyProject/MyProject.Tests/CategoryTeamApiTests.cs`、`src/MyProject/MyProject.Tests/CategoryTeamUniqueIndexMigrationTests.cs`
- `src/MyProject/MyProject.Business/Helpers/NameNormalizer.cs`、`src/MyProject/MyProject.Business/Helpers/UniqueConstraintHelper.cs`
- `src/MyProject/MyProject.Web.Client/Commons/TeamBindingConfirm.cs`（儲存前團隊確認對話窗，與專案編輯頁共用；0.10.2 起放在 Client，命名空間不變）
- `src/MyProject/MyProject.Business/Helpers/AuditActions.cs`（`Category.*` 稽核代碼：Create／Update／Enable／Disable／Delete／Restore／Purge／AutoPurge／Export）
- `src/MyProject/MyProject.Web/Datas/Help/categories.md`（頁面操作說明）
- 交叉連結：[../architecture/Web API 設計慣例.md](../architecture/Web%20API%20設計慣例.md)、[../architecture/資料模型與資料庫.md](../architecture/資料模型與資料庫.md)、[../prd/紀錄分類與團隊權控-prd.md](../prd/紀錄分類與團隊權控-prd.md)
