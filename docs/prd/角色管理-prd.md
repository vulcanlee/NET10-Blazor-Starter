# 角色管理 PRD

- 文件版本：1.21
- 文件狀態：已實作
- 現行系統版本：0.10.76
- 首次實作版本：既有腳手架核心功能
- 最後核對日期：2026/12/17

## 一、目標與範圍

提供管理員維護角色（`RoleView`）與其**動作粒度權限矩陣**的能力，並設定角色預設團隊。角色權限以權限鍵集合表示，透過 RBAC 雙寫落地為 `RolePermissionMap`，成為 UI 與 API 動作級授權（`[HasPermission]`／`IPermissionChecker`）的單一權威來源。

- **範圍**：`/roleviews` 角色維護頁、`RoleViewService` CRUD、`RolePermissionService` 權限矩陣序列化、`RbacWriteService.SyncRolePermissionsAsync` 雙寫、稽核寫入。
- **非範圍**：使用者與角色的指派見 [使用者管理](使用者管理-prd.md)；登入與帳號安全見 [登入與帳號流程](登入與帳號流程-prd.md)；紀錄層級的團隊可視性見 [紀錄分類與團隊權控](紀錄分類與團隊權控-prd.md)。

## 二、使用者與入口

| 路由 | 選單 | 所需權限 | 主要使用者 |
|------|------|----------|-----------|
| `/roleviews` | 系統管理 → 帳號與權限 → 角色管理（`Menu.json` id=32；0.9.113 起）| 僅管理員（0.10.4 起 WASM 頁以 `PagePermissions.IsAdmin` 判斷、API 以 `[AdminOnly]` 擋；之前是 `AuthenticationStateHelper.CheckIsAdmin`）| 系統管理員 |

- 0.10.4 起本頁以 WebAssembly 執行（WASM 遷移 M5，`MyProject.Web.Client/Pages/RoleViewPage.razor`，版面 `ClientMainLayout`；Server 版已刪除），畫面、按鈕、對話窗與訊息和之前相同。`RoleViewView` 以 `PagePermissions.IsAdmin` 判斷，非管理員顯示共用的 `AccessDeniedNotice`（「你沒有權限存取此頁面」＋需要什麼權限、該找誰＋「回首頁」，0.10.66 起）並停止載入，`Permission.Denied` 稽核由伺服器在 `POST /api/v1/shell/page-view` 寫。

> **0.4.33 起**：`角色管理` 權限鍵刻意**不列入角色矩陣**（比照「統計與分析」群組，0.9.113 起改名「監控與診斷」）。
> 此前該鍵可被勾選卻永遠無效（頁面以 `CheckIsAdmin` 守門），屬於「死權限」。
> 由 `MyProject.Tests/AdminOnlyPermissionTests.cs` 守門，請勿補上。

- 角色本身以管理員身分閘控；此處編輯出來的權限鍵，才是各業務 API 控制器 `[HasPermission("頁面", "動作")]` 的授權依據。
- 0.10.4 起有管理員專用的 Web API `api/v1/roles`（`RolesController`，JWT Bearer＋`[AdminOnly]`；非管理員回 403 並寫一筆 `Permission.Denied`，detail「需要管理員」），走與畫面相同的 `RoleViewService`，端點見 [Web API 端點目錄](../architecture/Web%20API%20端點目錄.md)；之前沒有 `RoleView` API 控制器。
  權限矩陣在 API 上是樹狀 DTO（`RolePermissionDto`：群組 → 頁面 → 動作，`Dtos/Admins/RoleDtos.cs`），伺服器轉成權限鍵後照舊寫入（規則不變）；`POST search` 的每列含矩陣（「複製」直接用它），`GET {id}` 寫 `Role.View`，`GET options` 回啟用中的團隊與空白矩陣。失敗依 `VerifyRecordResult.Kind` 對應：找不到 404、重複／衝突 409、規則不符 400、未預期 500。
  **只採納權限目錄**（審查發現）：`RolesController` 把送來的矩陣套到 `RolePermissionService.InitializePermissionSetting()` 的範本上，目錄裡沒有的群組、頁面、動作一律忽略——之前 API 呼叫端可以多塞「稽核紀錄」等管理員專屬鍵，讓它被授予。修改不再覆寫建立時間（`CreateAt`）；名稱必填由伺服器再驗一次（400）；`[ApiValidationFilter]` 擋每頁筆數 1～200 以外與頁碼 < 1。
  角色的變更不換任何人的工作階段版本：有效權限每個請求重新讀取，下一個請求就生效。

## 三、畫面與欄位

- **清單**：遠端分頁 `Table`，欄位 名稱、建立時間、更新時間，可排序；工具列含新增、重新整理、「顯示已刪除」切換（0.9.95 起）、搜尋、清空搜尋（搜尋比對名稱；0.10.17 起在搜尋框按 Enter 就搜尋，`ListSearchEnterConventionTests`）；每列操作為修改、複製（0.9.139 起）、刪除。
- **複製**（0.9.139 起）：以該列為範本開啟新增視窗（標題「複製角色（來源：…）」），`RolePermissionMatrix.CreateCopy` 帶入名稱「原名稱 - 複本」、預設團隊、需要兩步驟驗證與權限（深複製），不帶 Id、版本號與軟刪除欄位；全部欄位可修改，存檔走一般新增流程（確認儲存、`BeforeAddCheckAsync` 名稱唯一、`Role.Create` 稽核）。「預設角色」也可以當範本。0.10.15 起複製不帶已停用或已刪除的預設團隊。
- **維護表單**（Modal）：
  - 視窗標題旁有說明鈕（0.10.72 起，`DialogHelpButton`），按下在說明窗只顯示操作說明「新增／修改角色視窗」那一小節，編輯窗與輸入都還在。
  - 名稱（必填，唯一；0.9.171 起去頭尾空白、不分大小寫）。
  - 預設團隊（多選團隊名稱；不設定表示僅能看到無團隊的公開紀錄）。0.10.15 起每次開窗（新增、修改、複製）與存檔失敗後都重讀團隊選項（`LoadFormOptionsAsync`，`FormOptionsConventionTests`）；存檔時伺服器擋下**新選的**已停用或已刪除團隊，回 400「所選的團隊「X」已不存在或已停用，請重新選擇（選項已更新）。」（`SelectedOptionGuard`；原本就掛著的不擋）。
  - 「需要兩步驟驗證」（0.9.104 起，`RoleView.RequireTwoFactor`）：有這個角色（主要或額外）的人必須開啟兩步驟驗證，還沒設定的人下一次換頁被帶到設定頁；稽核 detail 帶 `requireTwoFactor=`。見[兩步驟驗證](兩步驟驗證-prd.md)。
  - **動作粒度權限矩陣**（角色項目）：依 `RolePermissionService` 的群組結構呈現。每個群組（母項，如「專案管理功能」「資料定義管理功能」；0.9.142～0.10.21 另有「AI 助理」群組（Agent 測試台、Agent 工作流程），0.10.22 起已移除；系統管理及其子群組不上架矩陣；0.10.17 起沒有「首頁」——每個登入的人都能開（`PermissionRules.OpenToEveryone`）；0.10.75 起也沒有「登出」——側邊選單不再有登出，只留右上角使用者選單，人人都有；既有角色存著的「首頁」「登出」鍵留著無妨）有一個群組核取方塊；群組下每個頁面節點提供「（全部）」核取方塊，以及四個動作核取方塊：檢視、新增、修改、刪除（`view/create/edit/delete`）。⚠️ 0.9.37 之前還有第五個「匯出」，但全系統沒有任何地方檢查 `export`，屬「勾了等於沒勾」的死權限，已下架並由 `AdminOnlyPermissionTests` 守門；要重新上架必須**先**有會檢查它的程式。
- **矩陣呈現**（0.9.139 起）：群組下每個頁面一張卡片、固定兩欄（640px 以下單欄），第一行「（全部）」、第二行四個動作；有子項目的群組可摺疊，開窗時只展開有任何勾選的群組（`RolePermissionMatrix.HasAnyGrant`），勾選群組時自動展開。展開狀態只是畫面狀態，不影響未儲存變更判斷。
- **矩陣互動語意**：勾「（全部）」等同該頁裸鍵、代表全部動作，並停用個別動作核取方塊（舊制相容），停用的動作顯示為打勾（0.9.139 起，`RolePermissionMatrix.IsActionShownChecked`；`Actions` 不動，取消「（全部）」後回到原本的個別勾選）；勾任一動作或頁面會自動點亮所屬群組；取消群組會連帶清掉其下所有頁面權限。
- **異動歷程**（0.9.173 起）：每列操作欄最後一顆「異動歷程」（`AuditHistoryButton`，圖示 `history`），一般清單與「顯示已刪除」都有；**只有管理員看得到**（這一頁本來就只有管理員能進來）。按下開「異動歷程：<名稱>」窗（`AuditHistoryDialog.ShowAsync("RoleView", Id, 名稱)`，標題顯示角色名稱（`Name`）），左側列出這一筆的異動（排除換頁、搜尋、查看等瀏覽類，每頁 10 筆），右側顯示點選那一筆的摘要與修改前後差異；打開寫 `Audit.Search`、點一筆寫 `Audit.View`（摘要含 `via=history`）。目標類型 `RoleView` 必須與服務寫稽核的 `TargetType` 相同。詳見 [稽核紀錄 PRD §3.4](稽核紀錄-prd.md)。

## 四、內部系統運作

WASM View（`RoleViewView`）→ `RoleApi` → `RolesController`（`api/v1/roles`）→ `RoleViewService` → `BackendDBContext`：

- **矩陣 ↔ 權限鍵**（`RolePermissionService`）：`GetPermissionInput` 將勾選狀態轉為權限鍵清單——群組名、裸頁面鍵（＝全動作），或 `PermissionKey.For(頁面, 動作)`（如「專案項目:edit」）；`SetPermissionInput` 反向回填矩陣。清單序列化為 `RoleView.TabViewJson`。
- **新增／修改**（`AddAsync`／`UpdateAsync`）：以 `GetPermissionInputToJson` 產生 `TabViewJson` 存檔；再 `ParsePermissionKeys` 解析並呼叫 `RbacWriteService.SyncRolePermissionsAsync` 雙寫至 `RolePermissionMap`；寫 `Role.Create`／`Role.Update` 稽核（含權限鍵數）。
- **RBAC 雙寫**（`RbacWriteService.SyncRolePermissionsAsync`）：`EnsurePermissionsAsync` 對缺漏的權限鍵自動補建 `Permission` 列，再對 `RolePermissionMap` 差異化增刪，使角色權限與矩陣一致。
- **刪除**（`DeleteAsync`，0.9.95 起為軟刪除）：追蹤載入 → 禁止刪除「預設角色」→ 仍有**未刪除**使用者（含停用者）以它為主要角色就擋下，訊息列出人數與前 5 個帳號（使用者決定；刪了的話那些人每次換頁都會被登出）→ `MarkDeleted` 存檔 → **存檔後再數一次**，期間若有人被設成這個主要角色就還原並擋下。事前檢查不可省略：只靠事後複查會先寫入再還原，版本號被換掉，正在編輯這個角色的人存檔時會被誤判為衝突。`RolePermissionMap` 與額外角色的 `UserRole` 保留。
- **已刪除清單／還原／永久刪除**（0.9.95 起）：還原時與有效角色同名（完全比對）就擋下。永久刪除只能對已刪除的角色；任何使用者（**含已刪除的**，`IgnoreQueryFilters` 計算）仍以它為主要角色就擋下並列出帳號（`MyUser.RoleViewId` 是 Restrict 外鍵）。刪除與還原都會換新版本號；登入、權限判斷、下拉選單都經全域過濾器而看不到已刪除的資料。稽核：`Role.Delete`（軟刪除）、`Role.Restore`、`Role.Purge`。
- **刪除後復原與批次停止**（0.10.70 起，可用性報告 S6）：刪除成功的右下角提示（單筆「已刪除「{名稱}」」、多筆「已刪除 N 筆」）上有「復原」，停留 15 秒、換頁就收起，按下逐筆呼叫還原 API（`DeleteUndo`，不再確認，結果「已復原 N 筆」）；「刪除選取」執行中顯示「刪除中 n／N」與「停止」，按下做完當下那一筆就停（`BatchDeleteProgress`）。
- **回到清單時條件還在、已刪除可批次還原**（0.10.71 起，可用性報告 S2）：搜尋的關鍵字、頁碼、排序與「顯示已刪除」寫進網址（`?q=…&page=2&sort=…&dir=asc&deleted=1`，與預設相同的不寫），也在這次登入記住（`ListQueryNavigator`），從選單回來仍是同樣的清單；登出或重新登入後清空。「顯示已刪除」時有勾選欄，勾選後「還原選取（N）」：確認後逐筆呼叫既有的還原 API（權限同刪除），顯示「還原中 n／N」並可停止，結果「已還原 N 筆」或列出原因。
- **自動永久刪除**（0.9.97 起）：刪除超過 `SoftDeleteSettings:PurgeAfterDays`（預設 90 天，`0`＝不自動）的角色，由排程作業「已刪除資料清理」（`SoftDeletePurgeService`）永久刪除；系統層級清除，不看團隊範圍。每次有刪到時寫一筆彙總稽核 `Role.AutoPurge`（筆數、天數、觸發方式、`#Id 名稱` 清單）。「預設角色」永遠不刪；任何使用者（含尚未到期的已刪除使用者）仍以它為主要角色時留到之後再刪，同一輪中使用者先於角色處理。見 [排程作業 PRD](排程作業-prd.md)。
- **永久刪除的確認要輸入那一筆的名稱**（0.10.67 起 `ConfirmDialog.AskIrreversibleAsync`，打對才能按「永久刪除」）。
- **啟動回填**（`RbacBackfillService.RunAsync`）：開機時由 `RolePermissionService` 建立權限目錄（`Permission`，含 `GroupName`／`SortOrder`），並依各角色 `TabViewJson` 補寫 `RolePermissionMap`，冪等。
- **權限判定**（`PermissionChecker`）：使用者角色取自 `UserRole`（多角色）並容錯併入 legacy `RoleViewId`；join `RolePermissionMap`／**`RoleView`（0.9.95 起，排除已刪除的角色）**／`Permission` 得有效權限鍵集合；管理員短路回 true；擁有裸頁面鍵者視為具該頁全部動作。
- **前置檢查**：`BeforeAddCheckAsync`／`BeforeUpdateCheckAsync` 檢查角色名稱唯一性（0.9.171 起去頭尾空白、不分大小寫，還原時同規則）。資料庫有部分唯一索引 `IX_RoleView_Name` 兜底，違反時回「角色名稱已存在（不分大小寫），無法儲存。」；升級時既有的重複名稱，後建的改名為「原名 (重複-Id)」。
- **預設角色**：`Get預設新建帳號角色Async` 以名稱「預設角色」查詢，供新使用者預帶。0.9.95 起不可刪除；`DefaultRoleViewSeeder` 以 `IgnoreQueryFilters` 查找並優先取未刪除的列，找到已刪除的就還原（不會重建第二個帶全部權限的預設角色）。
  建立預設角色與升級時自動加入新頁面，預設角色拿到權限矩陣上的全部頁面（0.9.142～0.10.21 曾以 `NotGrantedToDefaultRole` 略過「AI 助理」群組，0.10.22 起隨該群組移除）。

> ℹ️ 0.9.136 起 `RoleViewService.AddAsync`／`UpdateAsync` 以工廠建立的 context 開一個交易：存 `RoleView`（含 `TabViewJson`）→
> `RbacWriteService.SyncRolePermissionsAsync(context, …)` 用**同一個 context** 寫 `RolePermissionMap` → 提交；權限對應寫入失敗時整筆回復。
> 之前兩者各用自己的 context 存檔，可能只成功一半。`RbacWriteService` 不帶 context 的多載仍用 DI 注入的 scoped context（給測試與其他呼叫端）。
- **「預設角色」不可改名**（0.9.136 起）：`BeforeUpdateCheckAsync` 與 `UpdateAsync` 都擋，訊息「「預設角色」是系統內建的角色，不可改名。」，不換版本號；權限與其他欄位照常可改。原因：系統以名稱找它，改名後啟動時會重建一個帶全部權限的新「預設角色」。

## 五、權限與安全

- RBAC 表（`Permission`／`RolePermissionMap`／`UserRole`）為 UI 與 API 共用的**單一權威**；登入後 `ICurrentUserLoader`（每個 API 請求由 `ApiActorMiddleware` 呼叫；0.10.8 以前 Server 頁另有 `AuthenticationStateHelper`）以 `IPermissionChecker.GetEffectivePermissionKeysAsync` 載入有效權限鍵（多角色聯集）。
- 動作級授權：API 控制器以 `[HasPermission(頁面, 動作)]` 判權，無權限回 `ApiResult` 403（`ForbiddenResult`）；未登入回 401；管理員短路一律通過。UI 以 `RequirePermission` 元件（0.9.110 起，規則在 `PermissionRules.CanAccessAction`）依動作顯示按鈕，沒有權限時不渲染、或渲染 `Fallback`（0.9.120 起，例如不可點的狀態標籤）；專案項目、分類清單、團隊清單三頁皆有。⚠️ 頁面進入權由 `PermissionRules.CanAccessPage` 判定，通過條件為「管理員 ∨ 裸頁面鍵 ∨ `頁面鍵:view`」（0.9.37 起）——因此只勾「檢視」的唯讀角色**進得去頁面但按不到任何寫入鈕**。
- 角色本頁僅管理員可進入；不輸出任何機密欄位。

## 六、錯誤與邊界

- 角色名稱重複：前置檢查回「角色名稱已存在，無法新增／修改。」
- 修改對象不存在：回「找不到要修改的角色資料。」
- **0.9.93～0.9.94 的缺陷（0.9.95 修正）**：`RoleViewAdapterModel.Clone()` 手寫逐欄複製、漏了 `ConcurrencyStamp`，從畫面修改任何角色都回並行衝突訊息。
- `TabViewJson` 解析失敗：`OtherDependencyData` 以空權限初始化矩陣（不致命）。
- 未設任何權限：該角色無有效權限鍵，成員（非管理員）將無對應頁面／動作。
- 矩陣使用未在目錄中的權限鍵時，雙寫會自動補建 `Permission` 列。
- **並行衝突**（0.9.93 起，樂觀並行）：開啟編輯後若別人先存檔或刪除了同一筆，存檔時回 409「這筆資料在你編輯期間已被其他人修改或刪除。」並帶 `ErrorCode = STALE_VERSION`（0.10.68 起，與名稱重複等其他 409 分開），
  Modal 維持開啟、輸入不會遺失；0.10.68 起跳「別人剛改過這筆資料」，按「載入最新資料」後你改過的欄位保留、其他欄位換成最新的值、兩邊都改的列出，檢查後再存一次（`StaleEditFlow`）。屬使用者情境（LOG-11）：只記 `Information`，不進「系統例外紀錄」。
- **換頁攔截**（0.10.68 起）：編輯視窗有未儲存的變更時，返回鍵等站內換頁先問「放棄變更」、關分頁或重新整理出瀏覽器提示（`UnsavedChangesGuard`）。
  0.9.92 之前這一頁的存檔不看結果，任何失敗都顯示「修改成功」；0.9.93 起失敗會顯示原因並保持 Modal 開啟。

## 七、驗收與測試

- `MyProject.Tests/RbacWriteServiceTests.cs`：`SyncRolePermissionsAsync_ShouldAddAndRemoveToMatchKeys`、`ShouldCreateMissingPermissionRows`。
- `MyProject.Tests/RbacBackfillServiceTests.cs`：建立權限目錄、由 `TabViewJson` 連結角色權限、冪等。
- `MyProject.Tests/PermissionCheckerTests.cs`：管理員全通過、角色具／缺鍵、裸頁面鍵授予全動作、僅 `view` 不含 `edit`、多角色聯集。
- `MyProject.Tests/AuditEventsTests.cs`：`Role.Create`／`Role.Delete` 稽核。
- `MyProject.Tests/RoleViewServiceTests.cs`（0.9.136）：權限對應寫入失敗時新增與修改整筆回復；「預設角色」不可改名且不換版本號、其他欄位照常可改。
- `MyProject.Tests/SoftDeleteUserRoleTests.cs`（0.9.95）：已刪除的角色不再給權限（含 legacy `RoleViewId`）、仍是主要角色時刪除被擋且不改版本號、存檔後複查、預設角色不可刪、永久刪除的明確訊息、從 Clone 出來的模型可以存檔。
- `MyProject.Tests/TwoFactorTests.cs`（0.9.104）：主要或額外角色勾了「需要兩步驟驗證」即必須使用、已刪除的角色不算。
- `MyProject.Tests/AdapterModelCloneTests.cs`（0.9.95）：`Clone()` 複製每個可寫屬性 —— 0.9.93～0.9.94 `RoleViewAdapterModel.Clone()` 漏了版本號，從畫面修改任何角色都被當成並行衝突。
- `AuditHistoryConventionTests.DataPage_ShouldOfferAuditHistoryOnEveryRow`（0.9.173）：兩個分支各一顆「異動歷程」、頁尾一個對話窗、目標類型為 `RoleView`；元件行為見 `Components/AuditHistoryTests`。
- `MyProject.Tests/RoleApiTests.cs`（0.10.4 起，5 支）：角色 Web API 的完整生命週期把矩陣存成權限鍵且每個動作只記一筆稽核、搜尋含矩陣且只有使用者按搜尋時才寫稽核、規則與畫面相同、存檔只採納權限目錄且不覆寫建立時間並要求名稱、非管理員 403。

## 八、相關程式與文件

- `src/MyProject/MyProject.Web.Client/Pages/RoleViewPage.razor`（0.10.4 起 WASM；之前在 `MyProject.Web/Components/Pages/Admins/`）
- `src/MyProject/MyProject.Web.Client/Views/Admins/RoleViewView.razor`（權限矩陣）、`RoleViewView.razor.cs`（矩陣互動；動作欄定義 `PermissionActionItems`）、`RolePermissionMatrix.cs`（0.10.4 起也搬到 Client）
- `src/MyProject/MyProject.Web.Client/Api/RoleApi.cs`、`RoleDtoMapper.cs`（WASM 頁呼叫 API、樹狀 DTO ↔ 畫面模型；Controller 共用同一份對應）；`src/MyProject/MyProject.Web/Controllers/RolesController.cs`；DTO 在 `src/MyProject/MyProject.Dtos/Admins/RoleDtos.cs`
- `src/MyProject/MyProject.Business/Services/DataAccess/RoleViewService.cs`（`AddAsync`、`UpdateAsync`、`DefaultRoleRenameMessage`、回填矩陣 `OtherDependencyData`）
- `src/MyProject/MyProject.Business/Services/Other/RolePermissionService.cs`（`SetPermissionInput`、`GetPermissionInput`）
- `src/MyProject/MyProject.Business/Services/Other/RbacWriteService.cs`（`SyncRolePermissionsAsync`、`EnsurePermissionsAsync`）
- `src/MyProject/MyProject.Business/Services/Other/PermissionChecker.cs`（判定）、`RbacBackfillService.cs`（權限目錄）
- `src/MyProject/MyProject.Web/Filters/HasPermissionAttribute.cs`（API 403）
- `src/MyProject/MyProject.Share/Helpers/PermissionKeys.cs`（`PermissionActions`／`PermissionKey`）
- RBAC 資料表：`RoleView`、`Permission`、`RolePermissionMap`、`UserRole`（`src/MyProject/MyProject.AccessDatas/Models/`）
- 交叉連結：[使用者管理](使用者管理-prd.md)、[登入與帳號流程](登入與帳號流程-prd.md)、[紀錄分類與團隊權控](紀錄分類與團隊權控-prd.md)
- 安全機制：[認證授權與權限機制](../security/認證授權與權限機制.md)
