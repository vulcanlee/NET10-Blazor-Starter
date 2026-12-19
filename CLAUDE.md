# CLAUDE.md

Behavioral guidelines to reduce common LLM coding mistakes. Merge with project-specific instructions as needed.

**Tradeoff:** These guidelines bias toward caution over speed. For trivial tasks, use judgment.

## 1. Think Before Coding

**Don't assume. Don't hide confusion. Surface tradeoffs.**

Before implementing:
- State your assumptions explicitly. If uncertain, ask.
- If multiple interpretations exist, present them - don't pick silently.
- If a simpler approach exists, say so. Push back when warranted.
- If something is unclear, stop. Name what's confusing. Ask.

## 2. Simplicity First

**Minimum code that solves the problem. Nothing speculative.**

- No features beyond what was asked.
- No abstractions for single-use code.
- No "flexibility" or "configurability" that wasn't requested.
- No error handling for impossible scenarios.
- If you write 200 lines and it could be 50, rewrite it.

Ask yourself: "Would a senior engineer say this is overcomplicated?" If yes, simplify.

## 3. Surgical Changes

**Touch only what you must. Clean up only your own mess.**

When editing existing code:
- Don't "improve" adjacent code, comments, or formatting.
- Don't refactor things that aren't broken.
- Match existing style, even if you'd do it differently.
- If you notice unrelated dead code, mention it - don't delete it.

When your changes create orphans:
- Remove imports/variables/functions that YOUR changes made unused.
- Don't remove pre-existing dead code unless asked.

The test: Every changed line should trace directly to the user's request.

## 4. Goal-Driven Execution

**Define success criteria. Loop until verified.**

Transform tasks into verifiable goals:
- "Add validation" → "Write tests for invalid inputs, then make them pass"
- "Fix the bug" → "Write a test that reproduces it, then make it pass"
- "Refactor X" → "Ensure tests pass before and after"

For multi-step tasks, state a brief plan:
```
1. [Step] → verify: [check]
2. [Step] → verify: [check]
3. [Step] → verify: [check]
```

Strong success criteria let you loop independently. Weak criteria ("make it work") require constant clarification.

---

**These guidelines are working if:** fewer unnecessary changes in diffs, fewer rewrites due to overcomplication, and clarifying questions come before implementation rather than after mistakes.

* 有建置內容（程式、設定、會隨網站發佈的檔案，例如 `Datas/Help` 的操作說明）才把 appsettings.json 內的版本編號**最後一碼（Patch）加 1**（例：`0.4.0 → 0.4.1`，不進位、不分異動性質），並且在 commit message 中說明版本編號的變更；只改 `docs/` 或根目錄文件不升版。

* 所有文件都要採用 UTF-8 繁體中文編碼，並且不能夠有亂碼存在（`docs/` 下與根目錄的 `.md` 須**含 BOM**）

* 需要 commit 的時候，不能自動去做 commit

### 請求的處理流程（時間與品質的平衡，詳見 `docs/guides/AI協作的時間與品質.html`）

* **品質關卡**（專案沒有 CI）：修改過程只跑相關測試（`dotnet test src/MyProject/MyProject.slnx -c Release --filter "FullyQualifiedName~類別名"`，含相關的守門測試）；**請求做完、回報前跑一次** `pwsh ./scripts/Invoke-QualityGate.ps1`（建置、格式、測試與覆蓋率、覆蓋率門檻、文件編碼、CRUD 產生器錨點、弱點掃描）。沒過時，修正後只重跑失敗與受影響的測試；修正動到其他專案的程式才重跑完整關卡。回報後到 commit 之間沒有再改就不再跑

* **實機回歸**（`scripts/e2e/`）依異動內容決定：改到前端（`MyProject.Web.Client`）、路由、權限或登入、前端呼叫的 API 時，跑 `smoke-routes` 加上 `scripts/e2e/README.md`「回歸要跑哪幾支」對照表的相關腳本（`pwsh ./scripts/Invoke-E2ERegression.ps1 -Scripts …`，每支各用一台全新主機）；只改後端內部、腳本、測試或文件時不跑。全部跑（`-All`）只在使用者要求或套件、SDK 升級時；其他大範圍異動在回報裡建議何時跑。修正後只重跑失敗與受影響的腳本

* **文件**：當次只改三類——守門測試會擋的與隨網站發佈的操作說明（新頁面的說明與手冊章節；改了頁面的按鈕或欄位時，`Datas/Help` 說明第三段與手冊一起改）、本檔與 `AGENTS.md` 的規則、`appsettings.json` 的版本號；其餘（變更紀錄、速查表、索引、各文件的版本欄位、指南）寫一筆到 `docs/changelog/待整理.md`，累積到 5 筆時在回報提醒。使用者說「整理文件」時一次補齊（先驗證、再整理）並刪掉已整理的那幾筆

* **範圍外的問題**：3 分鐘內查得完的照常處理；**5 分鐘還沒結論就停下**，先完成原本的請求，回報時說明已知狀況並問要不要繼續

* **回報附耗時**：每次回報列出各階段的大約時間（理解與修改、相關測試、品質關卡、實機回歸、文件），同時寫進待整理清單那一筆

* **可以延後的工作**（使用者在請求裡說了才延後；延後的項目記在待整理清單那一筆並標「未驗證」）：

  | 工作 | 平常耗時 | 怎麼說 | 延後的風險 |
  |---|---|---|---|
  | 完整品質關卡 | 約 6 分鐘 | 「這次先不要：品質關卡」 | 別處的測試被改壞，要到補做時才知道 |
  | 實機回歸 | 2.5～10 分鐘 | 「這次先不要：實機回歸」 | 真瀏覽器才看得到的問題晚發現 |
  | 操作說明與手冊（當次要改的文件） | 3～5 分鐘 | 隨品質關卡一起延後 | 補做前品質關卡可能不過，網站上的說明暫時跟畫面不一致 |
  | 範圍外問題的調查 | 不一定 | 「這次不要查範圍外的問題，只列出來」 | 問題晚處理 |

  「**快速模式**」＝前三項一起延後。**不能延後**：理解需求與必要的提問、程式能建置、改到那部分的相關測試、版本號、本檔規則。「**補做延後的工作**」（或分開說「全部驗證」「整理文件」）：合併清單裡所有未驗證請求改到的檔案，跑一次品質關卡與相關實機回歸，再整理文件，清單標成已驗證。「全面回歸」＝`-All`；「這次完整做」＝不延後也不累積文件

* **未驗證時的 commit 與 push**：可以 commit，訊息標「（未驗證）」；要 push 時先列出還有哪幾筆未驗證、建議先補做，使用者說「照樣 push」才 push

---

## 專案速查與文件入口（NET10-Blazor-Starter）

動手改本專案前，請先讀 **`docs/architecture/開發慣例與限制速查.md`**（相對 repo 根目錄）—— 集中列出設計慣例、不變量與踩雷點；完整文件索引見 `docs/README.md`。

**更新 AI 模型計費**（OpenAI 調價、新模型、模型 Deprecated、匯率）時，一律依 **`docs/operations/AI模型計費更新指南.md`** 執行：先輸出盤點表給使用者確認，確認後才改 `appsettings.json`。

最關鍵的不變量（違反會改壞功能或留下隱患）：
- 是 **.NET 11**（`net11.0`、SDK 11.0.100；專案名稱沿用 NET10）：Blazor 的新分析器（BL0016／BL0012）、`ValidateAsync`、WASM 瘦身開關與 `.config/dotnet-ef.json` 見速查表 §6.33 第 116～125 點；dotnet-ef 全域工具要 11 版；對話窗只能用預設頁尾（第 124 點）。
- **畫面選項資料一致性**：下拉選項**開窗時重讀**（每個 `OnAddAsync`／`OnEditAsync`／`OnCopyAsync` 的第一個 await 是 `LoadFormOptionsAsync()`——先開窗、窗內顯示骨架再讀，見下一條；存檔失敗後再讀；只有查詢條件的頁面在「重新整理」時重讀），**存檔時伺服器以 `SelectedOptionGuard` 擋下新選的、已不存在或已停用的選項**（400）；`FormOptionsConventionTests` 守門，CRUD 產生器樣板照做。見速查表 §6.33 第 126～129 點。
- **換頁與載入不要整片空白**：畫面權限判定完就 `isAccessChecked = true`（之前不 await），選項與清單平行讀；清單表格第一次讀取用 `LoadingPlaceholders.TableFirstLoad(hasLoaded)` 骨架；對話窗經 `FormLoadGate` 先開窗再讀（窗內 `FormLoading`、讀取中「儲存」停用）；頂端進度條由 `ClientActivity` 計數，新的背景輪詢要包 `ClientActivity.Background()`。`LoadingExperienceConventionTests` 守門，CRUD 樣板照做。見速查表 §6.33 第 167 點。
- **一般 CRUD 清單每一筆都要有「複製」**：凡有「新增」（`Task OnAddAsync`）的檢視，清單操作欄在「修改」後面放 `CrudActionButton Title="複製"`（依新增權限顯示），`OnCopyAsync` 開新增視窗帶入、改完按「儲存」才建立（取消不產生資料）；寫法同 `OnEditAsync`（第一行連線檢查、第一個 await 讀選項、`dirtyTracker.Capture` 放最後），帶入規則集中在 `Commons/RecordCopies`（名稱「原名稱 - 複本」、只帶現在能選的選項、Id 與時間戳記不帶）；`CopyRecordConventionTests` 守門（例外列 `PagesWithoutCopy` 並寫原因），CRUD 產生器樣板照做。見速查表 §6.33 第 173 點。
- 可搜尋的下拉（`EnableSearch`）每個 `SelectOption` 都要有 `Label`（否則打字比不到，`SearchableSelectConventionTests` 守門）；預期會發生的狀況不要靠 `catch (DbUpdateException)`（EF Core 會先記成 Error）；用戶端中斷的請求回 499、不算系統錯誤。見速查表 §6.33 第 130～135 點。
- **首頁不受權限限制**（`PermissionRules.OpenToEveryone`，角色矩陣沒有「首頁」）；清單搜尋框按 Enter 就搜尋；專案標題上限 200 字；帳號只能用英數字與 `- _ . @`（只在新增或改帳號時檢查）。見速查表 §6.33 第 136～140 點。
- **前端錯誤一律經 `js/client-error-reporter.js` 回報**（先存瀏覽器、登入後批次送 `client-reports`；登入前、離線、啟動失敗都接得到）：.NET 端經 `ClientErrorCapture`，catch 到例外要給使用者看時用 `ViewNotification.UnexpectedError`（會回報、附它自己的追蹤碼）；連線中斷、資源載入、CSP 只寫日誌檔（Warning／Information），不要把 Console 整個送；不要加匿名回報端點、不要把版本號寫進前端。管理員可在 `/log-level-setting` 對指定使用者限時開啟**前端診斷記錄**（前端日誌依原等級寫到 `MyProject.Browser.*`，nlog.config 的專屬規則要排在最前面）。日誌等級前後端同一套（PRD §三；純查詢與開關視窗 Debug、併發衝突與寫入查無資料 Warning），`LoggingConventionTests` 依訊息寫法守門，新增同類日誌請沿用既有寫法。見速查表 §6.33 第 152～154 點。
- **系統巡檢報告**（`/system-reports`）的燈號只由程式規則（`SystemReports/SystemReportRules`）判定，AI 只寫說明且說明不進通知與 Email；報告內容不放路徑、設定值、例外內文與帳號（唯一例外：月報的 AI 費用與帳號清查表格列帳號與姓名，重點、通知、信件與 AI 輸入仍只放數量）；日報／週報／月報的時間由系統參數經 `IScheduledJobCronOverride` 提供（不可用 `ScheduledJobSettings:Jobs` 覆寫），移除的作業名稱放 `ScheduledJobSettingsValidator.RetiredJobNames`；報告可下載 PDF（由內容隨需產生）、信件附 PDF，附件一律經 `EmailMessage.Attachments`（與內文一起加密、≤ 8 MB）；週報、月報一律寄出，章節是通用的「重點＋表格」（`SystemReportPeriodicSections`），備份可還原驗證經 `BackupVerifier`（暫存只在備份目錄的 `.work/`）；系統管理助理對話中的巡檢一律經工具 `run_system_report`（只在巡檢回合載入，產生指定區間報告、區間與年份由 `SystemReportAssistantService` 解析），它有兩個明文例外：會存報告卻**不經核准窗**（只此一個，`AdminAssistantAgentTests` 清單守門）、在對話請求裡產生（§6.34 第 7 點的例外），都不要擴大。見速查表 §6.12、§6.34、§6.33 第 155～158 點。
- **已移除、不要加回**（使用者逐項決定的死碼清理）：依對話選推論等級、Agent 對話設定層 `AgentConversationProfile`、沒有版本號的路由 `api/[controller]`、舊端點 `client-errors`、舊版巡檢報告的寫入路徑、死設定 `SystemSettings:ConnectionStrings`；只有測試在用但在保護正式功能的檢查掛鉤刻意保留。見速查表 §6.33 第 159 點與 `docs/migration/測試報告/重複程式碼與死碼清理.md`。
- **伺服器端共用的小元件**：檔案存放經 `RootedFiles`（不可跳出根目錄；路徑大小寫依作業系統 `PathComparison.Current`，不要寫死 `OrdinalIgnoreCase`）、資料保留 `RetentionQueries`、時間換算 `LocalTime`（一律 `TimeProvider`，送 WASM 不帶時差）、Controller 稽核 `ViewAudit`／`ControllerAuditExtensions`（不要再包 try/catch）、日誌排序 `QueryableSorting`、截斷 `TextTruncate`；新程式直接用，不要再各寫一份。見速查表 §6.33 第 160 點。
- **前端共用的小元件**：下載 `SaveDownloadAsync`／票證下載 `DownloadByTicketAsync`、複製 `CopyTextAsync`、日誌頁清除 `DestructiveAction`、排序 `TableSortHelper.ResolveSort`、AI 視窗的 `AiFontScalePicker`／`AiStreaming`／`AiMarkdownRenderer.ToSafeHtmlWithinLimit` 與共用報告樣式 `.ai-markdown`（選擇器寫成 `.ai-markdown.ai-markdown`，維持與頁面 scoped CSS 相同的權重）、忙碌時才輪詢 `BusyAutoRefresh`、編輯視窗存檔的回饋 `FormSaveFeedback`（儲存轉圈、成功直接關窗、清單列淡綠；不要再加回窗內停留；有「確定」的對話窗一律 `ConfirmLoading`，`DialogSaveBusyConventionTests` 守門）；列與工具列按鈕（`CrudActionButton`／`ToolbarIconButton`）經 `ButtonBusyState` 自己防連點、超過 0.3 秒轉圈，頁面不要再各自加 isBusy，處理器要 await 到動作完成；成功、資訊、提醒經 `ViewNotification` 顯示在自製的右下角提示卡 `ToastHost`（畫出來才開始倒數，不要改回 AntDesign 通知或頂端 `MessageService`）；伺服器連不上由 `ServerReachability` 判定（`ApiClient` 回報、連不上時不送出並自動探測，畫面上方的連線狀態列 `ClientOfflineBar` 說明），有編輯窗的頁面開窗方法第一行是 `if (Reachability.BlockIfUnreachable(…)) { return; }`；日誌樣板仍寫在呼叫處；錯誤訊息要說出真正原因：API 回失敗用 `ViewNotification.Error` 直接顯示伺服器的原因（「未預期的錯誤」只給 `UnexpectedError`，5xx 時 `Error` 自動在畫面附追蹤碼）、畫面訊息不放例外類型與 HTTP 狀態碼（`ApiClient.FallbackMessage`）、表單驗證失敗用 `ValidationErrors` 只跳一則、沒有權限的畫面一律 `AccessDeniedNotice`（`ErrorMessageConventionTests`、`AccessDeniedConventionTests` 守門，CRUD 樣板照做）；確認窗分三級，做了就無法復原的動作用 `ConfirmDialog.AskIrreversibleAsync`（永久刪除打那一筆的名稱，清空全部、依日期批次清除與資料保留的清理打「確認」），查詢頁的日期區間經 `DateRangeRules`（`IrreversibleConfirmConventionTests` 守門，CRUD 樣板照做）；有編輯窗的頁面每個視窗放一個 `UnsavedChangesGuard`（`IsDirty` 先判斷視窗開著，有未儲存的變更時站內換頁先問、關分頁出瀏覽器提示），系統強制換頁（登入過期、強制登出、必須先改密碼）前先 `AllowLeave()`，存檔遇到版本衝突（409＋`ApiErrorCodes.StaleVersion`，伺服器用 `VerifyRecordResultFactory.StaleVersion`）一律經 `StaleEditFlow`：窗不關、載入最新資料、你改的欄位保留（`UnsavedChangesConventionTests` 守門，CRUD 樣板照做）；畫面的日期一律 `DisplayFormats`（橫線 ISO、24 小時制，不寫死格式字串）、清單每頁筆數一律 `MagicObjectHelper.PageSize`、按鈕用語（修改、查看、搜尋與查詢依用途）、圖示、空狀態與按鈕順序照《介面視覺設計規範》§10 的用語與格式表（`DisplayConsistencyConventionTests` 守門，CRUD 樣板照做）；技術用語中文為主、原文放全形括號或提示框（日誌等級 `LogLevelRankHelper.ToDisplayText`、排程時間 `CronText`、執行環境與呼叫類型 `PlainTerms`；設定鍵名只在括號裡並請使用者聯絡系統維護人員；`PlainLanguageConventionTests` 守門）；軟刪除成功用 `ViewNotification.Deleted` 給提示卡上的「復原」（`DeleteUndo` 逐筆呼叫還原 API，帶動作的卡停留 15 秒、換頁收起），「刪除選取」經 `BatchDeleteProgress` 顯示「刪除中 n／N」並可停止，兩步驟驗證的備用碼可複製與下載、設定中可取消、必須設定的人頁面上有「先登出」（`RecoveryConventionTests` 守門，CRUD 樣板照做）；清單與查詢頁的條件（關鍵字、篩選、頁碼、排序、「顯示已刪除」）一律經 `ListQueryNavigator`：開頁 `Open()` 讀網址或這次登入記住的、讀取時 `listQuery?.Save(…)` 以 `replace: true` 寫回網址（預設值不寫，不要改存 localStorage），可排序欄位的 `DefaultSortOrder` 用 `initialQuery.SortOrderOf(…, DefaultSort)`，選項非同步讀的下拉加 `@key="(選項, nameof(欄位))"`，查詢頁每個文字篩選框按 Enter 就查詢，「顯示已刪除」時勾選後「還原選取」經 `BatchRestore`（`ListQueryStateConventionTests` 守門，CRUD 樣板照做）。見速查表 §6.33 第 161、170、171、172、174、175、176、177、178、179、180、182 點。
- 本系統**只支援 SQLite**（沒有 SQL Server 軌道）；模型變更要在 `MyProject.AccessDatas/Migrations/` 產生 migration。
- 分層依賴一律向上：Web → Business → AccessDatas；`Share` 不相依其他專案，`Models`/`Dtos` 只相依 `Share`；UI 不直接 `using BackendDBContext`。
  WASM 前端 `MyProject.Web.Client` 只能參考 Dtos／Models／Share；前端是獨立的 WASM 靜態站台（入口 `MyProject.Web.Client/wwwroot/index.html`，沒有 Blazor Server 模式）：畫面一律放 `MyProject.Web.Client`，
  `MyProject.Web` 只剩 API（`ClientSettings:BaseUrl` 留空＝同站台時另提供前端靜態檔；有值＝雙站台）；前端連伺服器的網址一律經 `ApiAddress`（`ApiOnlyHostTests`／`SameSiteHostTests`／`DualSiteHostTests` 守門）；
  刷新 Token 一律經 `IRefreshTokenStore`（落庫、輪替、重用撤銷）；API 的目前使用者由 `ApiActorMiddleware`＋`ICurrentUserLoader` 載入（唯一的載入規則）；
  測試讀原始碼一律經 `SourceTree`。WASM 改寫的計畫與各里程碑測試報告在 `docs/migration/`。見速查表 §1、§6.20、§6.33。
- Web API 一律回傳 `ApiResult<T>`，分頁包 `PagedResult<T>`；`/api/` 底下的回應一律 `Cache-Control: no-store`（`UseSecurityHeaders` 統一補，新端點不必自己設）；UI（WASM）與 API 一律用 JWT Bearer（純 Token 登入，不發登入 Cookie）。受保護 CRUD 另以 `[HasPermission("resource:action")]` + `IPermissionChecker` 做動作級授權（無權限回 403，維持 `ApiResult`；管理員短路）；UI 與 API 共用此單一 RBAC 權威來源。
- Blazor 檢視編輯前 `Clone()`。不需要手動清除 EF 追蹤：資料服務注入 `IDbContextFactory<BackendDBContext>`，每個方法用完即棄。
- 新增頁面權限採**宣告式**：`Menu.json`（每項唯一 `id`）＋ `SidebarMenuService.MenuPermissionMap`（`id→權限鍵`）＋ `MagicObjectHelper` 權限鍵常數；以 id 對應，重排 `Menu.json` 不錯位。只剩一個子項的群組在側邊選單自動攤平；`Menu.json` 不放登出（登出只在右上角使用者選單，`LogoutConfirmationConventionTests` 守門）。清單一列超過 4 顆按鈕時，低頻的收進 `RowMoreActions`（「更多」）。見速查表 §6.33 第 184 點。
- 單一版本來源 `SystemSettings.SystemInformation.SystemVersion`（有建置內容〔程式、設定、會隨網站發佈的檔案，例如 `Datas/Help` 的操作說明〕才 Patch +1，例：`0.4.0 → 0.4.1`；只改 `docs/` 或根目錄文件不升版；格式 `Major.Minor.Patch (YYYY/MM/DD)`）。
- **全站色票的唯一來源是 `src/MyProject/MyProject.Web.Client/wwwroot/theme.css` 的 `:root`**；`--ov-*`（浮層）與
  `--login-*`（登入頁）只是別名層。樣式要寫哪裡的判準是 **DOM 位置**不是元件名稱：AntDesign 渲染在
  `AntContainer` 底下的浮層 → `OverlayStyles.razor`；渲染在頁面內的（Table／Pagination／Input／Tag）→
  `theme.css`。見速查表 §6.9 與 `docs/architecture/介面視覺設計規範.md`。由 `ThemeConventionTests` 守門。
- **用 http 或 https、第一次開都不能失敗**（只支援同站台用 http）：前端建置維持 `WasmEnableExceptionHandling=false`＋`WasmEnableSIMD=true`（Edge 增強安全性關掉 JIT 時也能啟動；建置機要裝 `wasm-tools`，`jitless.mjs` 實機驗證）；自動轉 https 與 HSTS 只由 `Security:RedirectToHttps` 決定（預設 `false`，不要在 `Program.cs` 無條件呼叫）；Material Icons 字型自帶在 `wwwroot/lib/material-icons/`，前端不連外部字型或 CDN（CSP 的 `style-src`／`font-src` 只有 `'self'`）；建置不重用 MSBuild 節點（`src/MyProject/Directory.Build.rsp` 的 `-nodeReuse:false`，路徑大小寫不同時發佈才不會偶發失敗，不要拿掉，也不要改用 `PathMap`）。見速查表 §6.33 第 186 點與 `docs/operations/連線問題排查手冊.md`。
- **前端是 PWA**：Service Worker（`MyProject.Web.Client/wwwroot/service-worker.published.js`）只在安裝時快取前端檔案、絕不快取 API 或資料；
  **新增不在 `/api/` 底下的伺服器端點（Controller 路由、OAuth 回呼、健康檢查等）時要加進 `networkOnlyPaths`**，
  否則同站台時導覽會被回成快取的 index.html（`PwaConventionTests` 守門）；`manifest.webmanifest` 的名稱與顏色是固定值，改 `SystemName` 或 theme.css 主色時一起改（首次載入卡片的系統名稱也是固定值：`index.html` 與 `Commons/ClientLoadingScreen.razor`，一起改）。見速查表 §6.33。
- **每個登入後頁面都有「操作說明」**：新增 `@page` 必須登記 `MyProject.Web/Datas/HelpTopics.json` 並寫
  `Datas/Help/<路由>.md`（UTF-8 含 BOM、固定七段），或列入 `PageHelpCatalogTests.RoutesWithoutHelp`；
  並在 `docs/guides/新手完整操作指南.md` 新增標題含 `` `/路由` `` 的章節（`UserManualCoverageTests` 守門）；
  改了頁面的按鈕／欄位要同步改說明第三段，手冊也要同步。說明窗打開先看「一分鐘看懂」、可搜尋全部說明（只找看得到的頁面，`PageHelpSearch`）；
  每個要填資料的編輯窗（有 `UnsavedChangesGuard`）寫 `<Modal TitleTemplate="@DialogHelpButton.Title(標題, "小節")"`，小節必須是那一頁說明第三段的 `### 小節`
  （`DialogHelpConventionTests` 守門，CRUD 樣板照做）。見速查表 §6.14、§6.33 第 181 點。
- `docs/*.md` 與根目錄 `*.md` 須 UTF-8 **含 BOM**（`scripts/Test-DocsEncoding.ps1` 檢查，已含在 `Invoke-QualityGate.ps1` 內）。
- 本檔（與內容相同的 `AGENTS.md`）只寫**現行**規則，不寫「x.x.x 起」等版本標註與歷史；規則從哪一版開始、以前怎麼做，記在 `docs/changelog/` 與速查表（逐點保留版本號）。新增或修改條目時兩個檔案一起改。
