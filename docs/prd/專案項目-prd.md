# 專案項目 PRD

- 文件版本：1.23
- 文件狀態：已實作
- 現行系統版本：0.10.76
- 首次實作版本：既有腳手架核心功能
- 最後核對日期：2026/12/17

## 一、目標與範圍

提供「專案項目（Project）」的建立、查詢、修改、刪除與附件管理能力，同時作為新增其他領域 CRUD 模組時的參考樣板。

- 範圍：清單查詢（關鍵字搜尋、分類／團隊過濾、排序、分頁）、單筆維護（含表單驗證）、多檔附件上傳／下載／刪除、動作級授權與團隊可見範圍控管。
- 非範圍：專案間的相依關係／甘特圖、工時統計、跨專案報表、附件線上預覽；本模組本身不含 AI 功能（全站的 AI 能力見 [AI 日誌分析](../features/AI日誌分析.md)、[AI 例外分析](../features/AI例外分析.md) 與 [Token 用量](Token用量-prd.md)）。

## 二、使用者與入口

| 項目 | 內容 |
|------|------|
| UI 路由 | `/projects`（0.10.3 起以 WebAssembly 執行：`MyProject.Web.Client/Pages/ProjectPage.razor`，版面 `ClientMainLayout`；之前的 Server 版 `ProjectPage.razor`＋`MainLayout` 已刪除） |
| REST API | `api/v1/Project`（JWT Bearer；沒有版本號的 `api/Project` 已移除） |
| 選單路徑 | `Menu.json` 是專案管理（id=2）→ 專案項目（id=21）；群組只有這一個子項，0.10.75 起側邊選單攤平，直接顯示「專案項目」（`SidebarMenuService.FilterAuthorizedMenuItems`，群組裡加了第二頁就會回來） |
| 權限鍵 | 資源鍵「專案項目」（`MagicObjectHelper.角色_專案項目`），動作 `view`／`create`／`edit`／`delete`；管理員短路 |
| 主要使用者 | 具「專案項目」對應動作權限的登入者；管理員可見全部 |
| 操作說明 | 頂欄頁名旁的「操作說明」按鈕（0.9.66 起；0.10.9 起為 `ClientPageHelpDialog`）；內容為 `Datas/Help/projects.md`，於 `Datas/HelpTopics.json` 登記 `/projects` |

> 頁面進入檢查用 `Permissions.CanAccessPage(角色_專案項目)`（0.10.3 起 WASM 版經 `PagePermissions`；通過條件：管理員、裸鍵「專案項目」或 `專案項目:view`），工具列與操作鈕再以 `RequirePermission`（`CanAccessAction(角色_專案項目, 動作)`）個別控管。群組鍵「專案管理功能」（`角色_專案管理`）只用於側邊選單的群組節點（`MenuPermissionMap[2]`）。
> 頁面被擋下時顯示「你沒有權限存取此頁面」，並寫一筆 `Permission.Denied` 稽核（目標 `Page`／`/projects`，0.9.78 起；0.10.3 起由伺服器在 `POST /api/v1/shell/page-view` 寫，detail `via=WASM`）。
> 0.9.142～0.10.21 另有 Agent 測試台與工作流程的專案工具、「產生／清除測試專案」可建立、修改、刪除專案，0.10.22 起已移除。

## 三、畫面與欄位

- 工具列：新增（需 `專案項目:create`）、重新整理、匯出 Excel（0.9.107 起，見[通用匯出](通用匯出-prd.md)）、刪除選取與「顯示已刪除」（需 `專案項目:delete`）；右側為分類過濾（多選）、團隊過濾（多選）、關鍵字輸入（0.10.17 起按 Enter 就搜尋，`ListSearchEnterConventionTests`）、清空搜尋（有輸入時才出現）、搜尋。分類／團隊過濾一變更就回到第 1 頁重新查詢；兩者的選項都只列啟用中的項目（分類另受團隊可見性過濾）。
- 清單欄位（`ProjectViewView.razor`）：標題、結束日期、狀態、優先級、完成百分比、負責人、操作（0.10.75 起只留 6 個關鍵欄、`ScrollX` 1890 → 960，可用性報告 S4；描述、開始日期、分類、團隊、建立時間、更新時間在修改窗看，搜尋仍比對描述，分類與團隊用過濾器）（操作欄依序為修改〔需 `專案項目:edit`〕、複製〔0.10.64 起，需 `專案項目:create`〕、刪除〔需 `專案項目:delete`〕、異動歷程，無權限時不顯示按鈕）；標題預設遞增排序。0.9.30 起「狀態」以 `StatusPill` 徽章呈現（已完成＝綠、進行中＝梅、暫緩＝琥珀、未開始＝灰，其他值如「等待」為中性色）。
- 可排序欄位（`ProjectService.cs`）：Title、StartDate、EndDate、Status、Priority、CompletionPercentage、Owner、CreatedAt、UpdatedAt；未指定或不認得的排序一律退回 `UpdatedAt` 遞減、再以 `Id` 遞減。Web API 的 `SortBy` 0.10.3 起不分大小寫、走同一份排序。
- 搜尋比對欄位（`ProjectService.cs`）：Title、Description、Status、Priority、Owner（關鍵字先去除前後空白）；「顯示已刪除」清單比對相同欄位（0.9.136 起；之前漏了 Status、Priority），固定依刪除時間由新到舊。Web API 0.10.3 起比對相同欄位（之前只比對標題與描述），原有的 `Owner`／`Status`／`Priority`／開始日期區間／完成百分比區間條件保留（`ProjectListFilter`），另可依 `Categories`／`Teams` 篩選（符合任一）。
- 分頁：`RemoteDataSource`，預設每頁 `MagicObjectHelper.PageSize`（8 筆）。
- 編輯表單（`form-modal` 大量資料輸入對話窗，見 [對話窗 UI 設計規範](../architecture/對話窗%20UI%20設計規範.md)），分四區（`Project` 實體 / `ProjectCreateUpdateDto`）：
  - 基本資料：標題（必填；0.10.3 起不可與其他未刪除的專案同名，見第六節；0.10.17 起上限 200 字：輸入框 `MaxLength` 擋住新輸入，伺服器在新增或改標題時檢查〔`ProjectService.TitleTooLong`，去頭尾空白後計〕，API 回 400「專案標題長度不可超過 200 字元。」；以前存下的長標題只改其他欄位時照常可存）、負責人（必填；0.9.107 起 Web API 的 `owner` 也必填，不帶回 400）、描述（獨占整行）。
  - 排程與進度：開始日期、結束日期（都可不填；0.10.3 起 Web API 也可不填）、狀態（必填，`StatusOptions`：未開始／進行中／已完成／暫緩／等待）、優先級（必填，`PriorityOptions`：低／中／高）、完成百分比（0-100）。
  - 分類與團隊：分類（多值標籤）、團隊（多值標籤，不設定＝公開；選項為啟用中的團隊，非管理員只列自己範圍內的〔含下屬團隊〕加上這筆原本就有的，0.9.105 起）。
    0.10.15 起每次開窗（新增、修改）與存檔失敗後都重讀分類、團隊選項（`LoadFormOptionsAsync`；按「重新整理」時連工具列的分類、團隊過濾一起重讀，`FormOptionsConventionTests`）；存檔時伺服器擋下**新選的**已停用或已刪除分類／團隊，回 400「所選的分類「X」已不存在或已停用，請重新選擇（選項已更新）。」（`SelectedOptionGuard`；原本就掛著的不擋）。
  - 專案附件：見下方「附件」。
- 新增時的預設值：狀態「未開始」、優先級「中」、完成百分比 0；**團隊預填目前使用者範圍裡最上層的團隊**（0.9.105 起範圍含下屬團隊，全帶會讓專案對所有下屬公開；已停用、不在選項內的略過）。
- **指派與修改的範圍檢查**（0.9.105 起，`RecordTeamScope`）：非管理員新加的團隊必須在自己範圍內、有團隊的專案不可改成公開；修改前檢查既有專案在範圍內（之前修改不檢查）。Web API 套用同一套規則，範圍外 404、指派範圍外 400。
- 儲存流程（`SaveAsync`）依序為：表單驗證 → 修改模式下若沒有任何變更（含待上傳／待移除附件），提示「沒有任何變更，未進行儲存。」並關窗 →
  儲存確認「確定要儲存這筆紀錄嗎？」（「儲存」／「再檢查」）→ 團隊確認（見下）→ 前置檢查 `BeforeAddCheckAsync`／`BeforeUpdateCheckAsync` → 寫入；任一步失敗都不關窗。
  寫入時「儲存」轉圈、不能再按；成功後直接關窗、右下角綠色「新增成功／修改成功」，清單上剛存的那一列淡綠約 3 秒（0.10.62 起，`FormSaveFeedback`）。有附件要上傳時，視窗最上方顯示「正在上傳附件 35%（350 MB／1.0 GB）」，傳完顯示「上傳完成，伺服器處理中…」（0.10.65 起，只顯示進度、不能取消）。
- 新增／修改窗的標題列有說明鈕（0.10.72 起，`DialogHelpButton`），直接打開這一頁操作說明的「新增／修改專案視窗」小節。
- **複製**（0.10.64 起，操作欄「修改」後面，需 `專案項目:create`）：以這一筆為範本開新增視窗，標題「複製專案（來源：…）」；和修改一樣先向伺服器重讀這一筆。帶入規則在 `RecordCopies.Project`：標題「原標題 - 複本」（超過 200 字時截短原標題）、描述、開始／結束日期、優先級、負責人照抄；狀態重設「未開始」、完成百分比 0；分類與團隊只帶新專案現在能選的；附件不複製（附件區提示「附件不會複製，可在這裡另外加入。」）。範本內容不算修改，直接取消不問、不產生資料；按「儲存」走新增流程。
- 開窗前先檢查連線（0.10.63 起，`ServerReachability`）：伺服器連不上時按「新增」「修改」「複製」不開窗，提示「目前無法連線到伺服器，這個操作無法執行，請看畫面上方的說明。」。
- 取消／✕／ESC：有未儲存變更時先詢問是否放棄（`FormDirtyTracker`，附件異動也算變更）；點遮罩不會關窗。
- 刪除：以 `ConfirmDialog.AskSoftDeleteRecordAsync` 二次確認「確定要刪除「{標題}」嗎？刪除後可在工具列的「顯示已刪除」中還原。」（0.10.67 起寫出標題），並檢查結果。
- **刪除為軟刪除**（0.9.94 起）：刪除只標記 `IsDeleted`／`DeletedAt`／`DeletedBy`，所有查詢經全域過濾器自動排除；工具列「顯示已刪除」（需刪除權限）列出已刪除的專案，可「還原」或「永久刪除」。還原時檢查標題（0.10.3 起）：已有未刪除的同名專案時擋下「已有同名的專案「X」，無法還原。請先將現有的同名專案改名後再還原。」（API 回 409，與分類相同）。刪除與還原都會換新版本號（正在編輯的人存檔會得到衝突訊息）；刪除、還原、永久刪除都在伺服器端檢查團隊範圍。稽核：`*.Delete`（軟刪除）、`*.Restore`、`*.Purge`。Web API 的 `DELETE` 也是軟刪除，之後對它的 GET／PUT／DELETE 回 404；0.10.3 起 API 另有 `POST {id}/restore` 與 `DELETE {id}/purge`（都要刪除權限）；API 的已刪除清單也套用 `Categories`／`Teams` 篩選（0.10.71 起 WASM 頁面在「顯示已刪除」時也送這兩個條件；之前不送、篩選隱藏）。
- **刪除後復原與批次停止**（0.10.70 起，可用性報告 S6）：刪除成功的右下角提示（單筆「已刪除「{名稱}」」、多筆「已刪除 N 筆」）上有「復原」，停留 15 秒、換頁就收起，按下逐筆呼叫還原 API（`DeleteUndo`，不再確認，結果「已復原 N 筆」）；「刪除選取」執行中顯示「刪除中 n／N」與「停止」，按下做完當下那一筆就停（`BatchDeleteProgress`）。
- **回到清單時條件還在、已刪除可批次還原**（0.10.71 起，可用性報告 S2）：搜尋的關鍵字、頁碼、排序與「顯示已刪除」寫進網址（`?q=…&page=2&sort=…&dir=asc&deleted=1`，與預設相同的不寫），也在這次登入記住（`ListQueryNavigator`），從選單回來仍是同樣的清單；登出或重新登入後清空。分類、團隊過濾一起記住（`cat`、`team`），而且「顯示已刪除」時照樣顯示並套用。「顯示已刪除」時有勾選欄，勾選後「還原選取（N）」：確認後逐筆呼叫既有的還原 API（權限同刪除），顯示「還原中 n／N」並可停止，結果「已還原 N 筆」或列出原因。
- **自動永久刪除**（0.9.97 起）：刪除超過 `SoftDeleteSettings:PurgeAfterDays`（預設 90 天，`0`＝不自動）的專案，由排程作業「已刪除資料清理」（`SoftDeletePurgeService`）永久刪除；系統層級清除，不看團隊範圍。每次有刪到時寫一筆彙總稽核 `Project.AutoPurge`（筆數、天數、觸發方式、`#Id 名稱` 清單）。附件資料列隨 Cascade 刪除，實體檔在提交成功後經 `ProjectFileStore` 刪除；刪不掉只計數（孤兒檔），不算失敗。見 [排程作業 PRD](排程作業-prd.md)。
- **永久刪除的確認要輸入那一筆的標題**（0.10.67 起 `ConfirmDialog.AskIrreversibleAsync`，打對才能按「永久刪除」）。
- 附件：軟刪除期間**保留**實體檔但無法下載（`GetFileDownloadAsync` 查不到父專案就回 null —— 不能交給團隊檢查，`IsTeamAccessible(null)` 的語意是「公開」）；永久刪除時**先提交資料庫、成功後才刪實體檔**（0.9.93 之前是先刪檔）；編輯時移除附件也改為存檔成功後才刪檔（0.9.97 起，之前是先刪檔）。刪除實體檔一律經 `ProjectFileStore`（0.9.97 起），路徑解析後跑出 `ProjectFilePath` 根目錄就拒絕（之前只有下載有檢查）。
- **分類下拉的可選項目（0.4.40 起）**＝「目前使用者可見的分類」∪「本筆專案已貼、但已限定其他團隊的分類」，
  後者顯示為「分類名稱（已限定其他團隊）」（`ProjectViewView.BuildModalCategoryOptions` / `CategoryOptionLabel`）。
  若不列出後者，AntDesign 的多選 `Select` 會把它視為未知值，使用者一存檔就被靜默清掉。
  可見性規則見 [分類清單 PRD](分類清單-prd.md) 第八節。
- **儲存前團隊確認（0.4.40 起）**：驗證通過後，若「團隊」為空，以 `TeamBindingConfirm.AskAsync` 提出警告
  「此專案未指定團隊，將對所有使用者公開可見。確定要這樣儲存嗎？」，
  確認鈕「仍要儲存」、取消鈕「回去編輯」；取消時 Modal 保持開啟、表單內容不消失。
- 附件：「專案附件」區一次可多選，單檔上限 1 GB（`ProjectService.MaxUploadFileSize`，經表單選項 API 傳給畫面，超過即提示並略過；0.10.67 起選檔框 `accept` 只列允許的副檔名）；待上傳清單可移除，已上傳檔案可點檔名下載或標記移除。待上傳與待移除的檔案都在按「儲存」後才真正寫入／刪除。
  0.10.3 起（WASM）：選的檔案留在瀏覽器（`BrowserFiles`＋`browser-files.js`，不讀進 WASM 記憶體），儲存時以 multipart 送 `POST`／`PUT api/v1/Project`，資料與附件在同一次存檔寫入；點檔名先申請一次性下載票證（`POST api/v1/Project/files/{fileId}/ticket`），再由暫時的 `<a download>` 讓瀏覽器原生下載（60 秒、只能用一次、不支援續傳；0.10.10 起雙站台（前端與 API 不同來源）時瀏覽器會忽略 `download` 屬性，改由 `browser-files.js` 以 `fetch` 取回、在瀏覽器記憶體組成 blob 網址存檔（不經 WASM 記憶體；檔案先整個下載完才存檔），失敗時畫面顯示伺服器的訊息、留在原頁）。選檔時就依 `GET options` 的 `AllowedExtensions` 擋下類型不符的檔案（「檔案 X 的類型不在允許清單中。」，不加進待上傳清單），儲存時伺服器再檢查一次。之前是以 Cookie 驗證的 `/api/project-files/{id}/download`（新分頁開啟、支援續傳），已移除。
- **附件副檔名白名單（0.4.35 起）**：不在白名單內的檔案由 `UploadFileTypePolicy.IsAllowed` 直接拒收；
  儲存的 `ContentType` 一律由 `UploadFileTypePolicy.ResolveContentType` **依副檔名決定**，
  不採用呼叫端提供的值（避免偽裝）。白名單可經 `SystemSettings.Upload.AllowedExtensions` 覆寫，
  留空則採內建預設（不含 `.html`／`.svg`／`.exe` 等可執行或可內嵌腳本的型別）。
  詳見 [檔案上傳機制](../features/檔案上傳機制.md)。
- **異動歷程**（0.9.173 起）：每列操作欄最後一顆「異動歷程」（`AuditHistoryButton`，圖示 `history`），一般清單與「顯示已刪除」都有；**只有管理員看得到**（有本頁權限的一般使用者也看不到；權限鍵不上架角色矩陣）。按下開「異動歷程：<名稱>」窗（`AuditHistoryDialog.ShowAsync("Project", Id, 名稱)`，標題顯示專案標題（`Title`）），左側列出這一筆的異動（排除換頁、搜尋、查看等瀏覽類，每頁 10 筆），右側顯示點選那一筆的摘要與修改前後差異；打開寫 `Audit.Search`、點一筆寫 `Audit.View`（摘要含 `via=history`）。目標類型 `Project` 必須與服務寫稽核的 `TargetType` 相同。詳見 [稽核紀錄 PRD §3.4](稽核紀錄-prd.md)。

## 四、內部系統運作

- 資料流（0.10.3 起）：`ProjectPage.razor`（WASM）→ `ProjectViewView`（`.razor.cs`）→ `ProjectApi`（`MyProject.Web.Client/Api`）→ `ProjectController` → `ProjectService` → `BackendDBContext.Project`。畫面與其他 API 呼叫端走同一個服務，規則與稽核只有一份；DTO 與畫面模型的對應在 `ProjectDtoMapper`（WASM 與 Controller 共用）。`ProjectRepository` 已刪除（0.10.2 之前 API 走 `ProjectController` → `ProjectRepository`，與畫面是兩條路徑）。
- 讀取：清單 `GetAsync(DataRequest)` 使用 `AsNoTracking`；單筆 `GetAsync(int)` 以 `Include(x => x.Files)` 帶附件（API 的 `GET {id}` 回傳 `Files`，不含伺服器上的存放路徑）。
- 編輯前處理：開啟修改視窗時以 `GET api/v1/Project/{id}`（`ProjectService.GetAsync(id)`）重新取得資料（含附件），再 `Clone()` 一份作為編輯對象（非重用清單物件），並清空待上傳／待移除清單（`ProjectViewView.razor.cs`）。
- DbContext 生命週期：每個方法以 `IDbContextFactory<BackendDBContext>` 建立獨立 context、用完即棄（0.4.36 起，不再需要清追蹤）；附件的寫入與移除沿用 `AddAsync`／`UpdateAsync` 的同一個 context。
- 附件 Adapter：Controller 把 multipart 的 `files` 轉成 `ProjectUploadFileInput`（FileName/ContentType/FileSize/Content）傳入；Service 依主表 `CreatedAt` 年／月建立目錄，檔名以 GUID 產生，落地後寫入 `ProjectFile`；刪除主表為軟刪除、實體檔保留，永久刪除時先提交資料庫、成功後才經 `ProjectFileStore` 刪實體檔（見上方「附件」）。細節見 [檔案上傳機制](../features/檔案上傳機制.md)。
- 稽核（0.9.78 起，LOG-14）：成功後寫入，代碼定義於 `AuditActions`，可在「稽核紀錄」頁查詢。

  | 事件 | 動作代碼 | 寫入點 | 內容 |
  |------|----------|--------|------|
  | 新增／修改／刪除（軟刪除）專案 | `Project.Create`／`Project.Update`／`Project.Delete` | `ProjectService`（0.10.3 起畫面與 API 同一處寫、每個動作一筆；操作者取自 `CurrentUserService`）| `title=標題` |
  | 查看、搜尋（0.10.3 起）| `Project.View`／`Project.Search` | `ProjectController`（`GET {id}`；搜尋只在 `RecordSearch=true` 時寫）| 瀏覽類，要開「稽核：記錄瀏覽類事件」才記 |
  | 還原／永久刪除專案（0.9.94 起）| `Project.Restore`／`Project.Purge` | `ProjectService.RestoreAsync`／`PurgeAsync` | `title=標題`；永久刪除另含 `files=附件數` |
  | 自動永久刪除（0.9.97 起）| `Project.AutoPurge` | 排程作業「已刪除資料清理」 | 每次一筆彙總（見 §三）|
  | 匯出 Excel（0.9.107 起）| `Project.Export` | `ProjectController.Export`（0.10.3 起；`BusinessExports.WriteAuditAsync`）| 見[通用匯出](通用匯出-prd.md) |
  | 上傳附件 | `Project.FileUpload` | `ProjectService.AddAsync`／`UpdateAsync` | `count=筆數`，沒有上傳就不寫 |
  | 移除附件 | `Project.FileDelete` | `ProjectService.UpdateAsync` | `count=筆數`，沒有移除就不寫 |
  | 下載附件（0.4.31 起）| `Project.FileDownload` | `DownloadsController`（0.10.3 起，兌換下載票證時；之前是 `ProjectFileController`）| 目標 `ProjectFile`、`file=原始檔名` |
- Migration：模型異動需在 `MyProject.AccessDatas/Migrations/` 產生 SQLite migration（本專案只支援 SQLite）。

## 五、權限與安全

- 動作級授權：`ProjectController` 各端點標註 `[HasPermission(角色_專案項目, 動作)]`（`ProjectController.cs`）；無權限回 403 且維持 `ApiResult` 結構；管理員短路。
- UI 與 API 共用同一 RBAC 權威（`IPermissionChecker`）。
- 團隊可見範圍：非管理員清單以 `RecordTeamScope.Apply`（內部用 `TagStringHelper.BuildTeamAccessPredicate`）只看到公開（無團隊）或與自身團隊交集的專案；單筆／附件下載以 `RecordTeamScope.CanAccess`（內部用 `TagStringHelper.IsTeamAccessible`）守門，越界回空模型或 `null`（`ProjectService.cs`）。
- Web API 0.9.105 起套用同一套 `RecordTeamScope` 規則（之前**不做**列級過濾），0.10.3 起直接呼叫 `ProjectService`：範圍外 404、指派範圍外 400；修改、刪除、還原先查範圍（範圍外 404）再比對標題。⚠️ 但標題是**全系統**唯一（不分團隊），所以 409 仍會透露「某個你看不到的團隊有這個標題的專案」——這是全系統唯一的取捨，已接受。詳見 [紀錄分類與團隊權控 PRD](紀錄分類與團隊權控-prd.md)。
- Web API 的刪除與畫面路徑一樣是軟刪除（0.9.94 起），附件保留；0.9.93 之前 API 的硬刪除不會刪實體檔，會留下孤兒檔。「顯示已刪除」的搜尋與匯出要刪除權限，否則 403。
- 附件下載（0.10.3 起）：申請票證要 `專案項目:view` 且看得到附件；兌換 `GET api/v1/downloads/{ticket}`（匿名）時依發票證時的使用者與安全戳記重新載入使用者，重查 `專案項目:view`、團隊範圍、專案是否已刪除、實體檔是否存在、路徑逃脫；任何失敗都回同一個 404「下載連結無效或已過期，請回到頁面重新下載。」（不讓外部推斷哪些 Id 存在）。見 [認證授權與權限機制](../security/認證授權與權限機制.md)「一次性下載票證」。

## 六、錯誤與邊界

- **標題重複**（0.10.3 起，使用者決定畫面與 API 統一擋）：新增時、或修改且標題真的有變時，與另一筆未刪除專案的標題相同（去頭尾空白、英文不分大小寫）就擋下：「專案名稱已存在，無法新增。」／「專案名稱已存在，無法修改。」（API 回 409）。以前留下的同名專案不改標題仍可存檔。檢查在 `ProjectService.BeforeAddCheckAsync`／`BeforeUpdateCheckAsync`，所以直接呼叫 `AddAsync` 的程式不受影響。還原也擋（見第三節）。
  `AddAsync`／`UpdateAsync` 存檔時以 `NameNormalizer.Normalize` 去掉標題前後的空白、Tab、全形空白，空白不能繞過檢查。
  ⚠️ 已知限制：唯一性只在程式檢查，資料庫沒有唯一索引，兩個同時送出的新增可能都通過；標題全系統唯一，409 可能透露範圍外有同名專案（見第五節）。0.10.2 之前只有 Web API 擋（`ProjectRepository.ExistsByNameAsync`），畫面允許同名。
- 路由 ID 與 payload ID 不一致：`Update` 回 400。
- 結束日期早於開始日期、狀態／優先級不合法、完成百分比超出 0-100、未設定附件根目錄：`BeforeAddCheckAsync`／`BeforeUpdateCheckAsync` 回失敗訊息（如「結束日期不可早於開始日期。」）；0.10.3 起 Web API 也經這裡，回 400、訊息與畫面相同。
- 附件超過 1GB：前端即時提示並略過（「X 超過每個檔案 1 GB 的大小上限。」），後端再次驗證（「檔案 X 超過 1GB 限制」，API 回 400）。一次存檔的請求上限 4 GB（`ProjectController.MaxRequestBytes`，IIS 端由 `web.config` 的 `requestLimits` 放寬）。
- 附件副檔名不在白名單：後端直接拒收（`UploadFileTypePolicy`），回「檔案 X 的類型不在允許清單中。」。
- 附件落地失敗：0.10.3 起資料與附件在**同一個資料庫交易**（`AddAsync`／`UpdateAsync`）：任何一步失敗就整筆回滾（新增的專案不建立、修改回到修改前、版本號不變，使用者直接再按「儲存」即可），這次寫出的實體檔刪除，標記移除的實體檔只在提交後才刪；回「專案附件儲存失敗」。0.10.2 之前失敗時專案本身已存檔、附件沒存，也沒有稽核紀錄。
- 0.9.94 起刪除為軟刪除，不再有「仍有關聯資料（FK 衝突）」的情況，`ProjectController.Delete` 攔截 FK 錯誤回 400 的分支已移除。
- 例外：Service try/catch 記 `Error` 並回「新增／修改／刪除專案失敗。」；畫面上未預期的例外由 `FormModalFlow`／刪除流程的 try/catch 攔下，顯示通用錯誤訊息。WASM 連不上伺服器時顯示「目前無法連線到伺服器，請稍後再試。」（0.10.63 起已確定連不上時請求不送出，回「目前無法連線到伺服器，這個操作沒有執行。」，畫面上方另有連線狀態列），視窗與輸入保留。
- **並行衝突**（0.9.93 起，樂觀並行）：開啟編輯後若別人先存檔或刪除了同一筆，存檔時回 409「這筆資料在你編輯期間已被其他人修改或刪除。」並帶 `ErrorCode = STALE_VERSION`（0.10.68 起，與名稱重複等其他 409 分開），
  Modal 維持開啟、輸入不會遺失；0.10.68 起跳「別人剛改過這筆資料」，按「載入最新資料」後你改過的欄位保留、其他欄位換成最新的值、兩邊都改的列出，檢查後再存一次（`StaleEditFlow`）。API 的 `PUT` 必須帶 GET 取得的 `ConcurrencyStamp`：沒帶回 400、與資料庫不符回 409。
- **換頁攔截**（0.10.68 起）：編輯視窗有未儲存的變更時，返回鍵等站內換頁先問「放棄變更」、關分頁或重新整理出瀏覽器提示（`UnsavedChangesGuard`）。
  屬使用者情境（LOG-11）：只記 `Information`，不進「系統例外紀錄」。

## 七、驗收與測試

- `MyProject.Tests/ProjectServiceTeamAccessTests.cs`：管理員可見全部（3 筆）、非管理員僅見公開＋交集團隊、無團隊者僅見公開、團隊過濾、單筆越界守門回空模型。
- `MyProject.Tests/ProjectServiceTeamAccessTests.cs`（附件下載，5 支）：
  `GetFileDownloadAsync_Admin_ShouldReturnStreamWithOriginalName`、`_UnknownId_ShouldReturnNull`、
  `_NonAdminOutsideTeam_ShouldReturnNull`、`_WhenPhysicalFileMissing_ShouldReturnNull`、
  **`_WhenRelativePathEscapesRoot_ShouldReturnNull`**（路徑逃脫防護，屬安全不變量）。
- `MyProject.Tests/ProjectServiceTeamAccessTests.cs`（移除附件）：`UpdateAsync_RemovingAnAttachmentWhosePathEscapesTheRoot_ShouldNotDeleteTheOutsideFile`、`UpdateAsync_WhenRemovingAnAttachmentFailsToSave_ShouldKeepThePhysicalFile`（0.9.97 起經 `ProjectFileStore`、存檔成功後才刪檔）。
- `MyProject.Tests/ProjectServiceTeamAccessTests.cs`（排序退回）：`GetAsync_WithUnknownSortField_ShouldFallBackToDefaultOrder`、`GetAsync_WithNullSortDescending_ShouldFallBackToDefaultOrder`（0.4.46）。
- `MyProject.Tests/UploadFileTypePolicyTests.cs`：副檔名白名單與 ContentType 對應，
  含 `DefaultAllowedExtensions_ShouldNotContainScriptableTypes`。
- `MyProject.Tests/DataAccessServiceLifetimeTests.cs`：`ProjectService` 不得注入 `BackendDBContext`（須走 `IDbContextFactory`）。
- `MyProject.Tests/PermissionCheckerTests.cs`、`RbacBackfillServiceTests.cs`：動作級授權鍵與 RBAC 回填涵蓋「專案項目」。
- `AuditHistoryConventionTests.DataPage_ShouldOfferAuditHistoryOnEveryRow`（0.9.173）：兩個分支各一顆「異動歷程」、頁尾一個對話窗、目標類型為 `Project`；元件行為見 `Components/AuditHistoryTests`。
- `MyProject.Tests/ProjectServiceSaveTests.cs`（0.10.3 起，5 支）：新增時附件失敗整筆回滾、修改時附件失敗回滾且可直接重存、標題存檔時去掉前後空白、還原撞名 409、已刪除清單套用分類／團隊篩選。
- `MyProject.Tests/ProjectApiTests.cs`（0.10.3 起，20 支）：Swagger 文件產得出來、沒帶 Content-Type 回 401／415、`text/json` 與 `application/problem+json` 照常接受；含附件的完整生命週期且每個動作只記一筆稽核、JSON 新增仍可用、標題重複 409（不分大小寫，舊的同名資料不改標題仍可存）、畫面規則回 400、副檔名不允許回 400 且什麼都不存、版本號過期回 409 且不存附件、搜尋與畫面一致並保留原有篩選、匯出、只能看的角色可讀可下載但寫入一律 403、團隊範圍外的專案與附件看不到、下載票證只能用一次、停用帳號／撤銷工作階段／刪除專案後票證 404、舊的 Cookie 下載端點已移除、表單選項。
- `MyProject.Tests/DownloadTicketServiceTests.cs`（6 支）：一次性下載票證帶的內容、60 秒到期、無法猜測且網址安全、同時兌換只成功一次、過期的在下次發票證時清掉，以及 multipart 動作放寬了請求上限；`WebConfigTests`：`web.config` 的 `requestLimits` 與 `ProjectController.MaxRequestBytes` 一致。
- `MyProject.Tests/Client/RecordCopiesTests.cs`、`Client/CopyRecordConventionTests.cs`（0.10.64 起）：複製的帶入規則（狀態未開始、0%、附件不帶、只帶能選的分類與團隊），有「新增」的頁面都要有「複製」。
- 實機情境：`scripts/e2e/m04-projects.mjs`（P1～P18，另有 P2b、P4p〔上傳進度〕、P9b）與 `m04-views.mjs`（截圖比對），結果見 [WASM 遷移計畫](../migration/WASM遷移計畫.md) 的 M4 測試報告。

## 八、相關程式與文件

- `src/MyProject/MyProject.Web.Client/Pages/ProjectPage.razor`（0.10.3 起 WASM）
- `src/MyProject/MyProject.Web.Client/Views/Projects/ProjectViewView.razor`、`ProjectViewView.razor.cs`
- `src/MyProject/MyProject.Web.Client/Api/ProjectApi.cs`、`ProjectDtoMapper.cs`；`Commons/BrowserFiles.cs`、`wwwroot/js/browser-files.js`（附件上傳與下載）
- `src/MyProject/MyProject.Business/Services/DataAccess/ProjectService.cs`
- `src/MyProject/MyProject.Web/Controllers/ProjectController.cs`、`DownloadsController.cs`；`MyProject.Web/Downloads/DownloadTicketService.cs`；`MyProject.Web/web.config`
- `src/MyProject/MyProject.AccessDatas/Models/Project.cs`、`ProjectFile.cs`
- `src/MyProject/MyProject.Models/AdapterModel/ProjectAdapterModel.cs`（`StatusOptions`／`PriorityOptions`）
- `src/MyProject/MyProject.Share/Helpers/MagicObjectHelper.cs`
- `src/MyProject/MyProject.Business/Helpers/AuditActions.cs`（`Project.*` 稽核代碼）
- `src/MyProject/MyProject.Web/Datas/Help/projects.md`（頁面操作說明）
- 交叉連結：[Web API 設計慣例](../architecture/Web%20API%20設計慣例.md)、[檔案上傳機制](../features/檔案上傳機制.md)、[紀錄分類與團隊權控](紀錄分類與團隊權控-prd.md)

> 附件下載 0.10.3 起改用一次性下載票證（`POST api/v1/Project/files/{fileId}/ticket` → `GET api/v1/downloads/{ticket}`），端點細節見 [Web API 端點目錄](../architecture/Web%20API%20端點目錄.md) 第三節。0.4.31～0.10.2 用的是以 Cookie 驗證的 `ProjectFileController`（`api/project-files`、`api/v1/project-files`，`GET {id}/download`），已刪除；0.4.31 之前沒有下載端點，附件下載一律 404。
