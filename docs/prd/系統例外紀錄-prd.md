# 系統例外紀錄 PRD

- 文件版本：1.19
- 文件狀態：已實作
- 現行系統版本：0.10.76
- 首次實作版本：0.9.11
- 最後核對日期：2026/12/17

## 一、目標與範圍

記錄系統執行時拋出的例外，讓管理員在使用者回報「系統怪怪的」時，能查出**是哪個使用者、在哪一頁、做了什麼操作、屬於哪個來源**出的錯，並搭配「日誌檢視」一起診斷。

- 範圍：例外的自動捕捉管線、相同例外的合併與次數累加、堆疊全文的檔案存放、管理員專屬的檢視／查詢／刪除／清除／匯出。
- Web API：0.10.5 起（WASM 遷移 M6）本頁改以 WebAssembly 執行，查詢、明細、堆疊、複製、匯出、刪除、清除、清空與 AI 例外分析都有只限管理員的端點（`api/v1/exception-logs`，見 §2.1 與 [Web API 端點目錄](../architecture/Web%20API%20端點目錄.md) 2.7）；之前不提供 Web API。
- 0.9.78 起：Email 告警（`ExceptionAlertSettings`，預設停用）、自動清除（`LogRetentionSettings:ExceptionLogDays`，預設 90 天）、
  錯誤追蹤碼（`LastTraceId`），見 [日誌與例外處理 PRD](日誌與例外處理-prd.md) §6.3。
  告警通知、自動清除、錯誤追蹤碼、瀏覽器端錯誤（0.9.79）等需求（皆已實作）見 [日誌與例外處理 PRD](日誌與例外處理-prd.md) §六。

## 二、使用者與入口

| 路由 | 選單 | 所需權限 | 主要使用者 |
| --- | --- | --- | --- |
| `/system-exceptions` | 系統管理 → 監控與診斷 → id=33「系統例外紀錄」（0.9.113 起） | **管理員專屬**（0.10.5 起 WASM 頁以 `PagePermissions.IsAdmin` 判斷、API 以 `[AdminOnly]` 擋；之前是 `CheckIsAdmin()`；權限鍵不上架角色矩陣） | 系統管理員 |

### 2.1 WebAssembly 與 Web API（0.10.5 起，WASM 遷移 M6）

頁面在瀏覽器執行（`MyProject.Web.Client/Pages/ExceptionLogPage.razor`、`Views/Admins/ExceptionLogView.*`、`ExceptionAiAnalysisModal.*`；Server 版已刪除），畫面、按鈕、對話窗與訊息和之前相同。非管理員開頁顯示共用的 `AccessDeniedNotice`（「你沒有權限存取此頁面」＋只開放給系統管理員的說明與「回首頁」），直接呼叫 API 回 403 並寫 `Permission.Denied`（detail「需要管理員」）。與 Server 版不同、使用者看得到的地方：

- **排序生效**：「最後發生」「次數」依點選方向排序（Server 版把 AntDesign 的方向字串 `Ascending`／`Descending` 拿去比對 `ascend`／`descend`，從未生效），複製、匯出與畫面同一個順序。
- 「複製目前查詢結果」多一次查總筆數的請求（`POST copy-text`，最多 `MaxRows` 筆，含堆疊）；AI 是否可用改在開頁與重新整理時讀（`GET options`）。
- **AI 例外分析改以 NDJSON 串流**（`POST {id}/ai`）：畫面送 `ConversationId` 與**例外明細之後**的問答，第一則例外明細（含堆疊檔）與 system 提示由伺服器依資料庫重組；伺服器檢查 AI 回覆與追問交替、追問 ≤ 2,000 字、單則回覆 ≤ 512K 字、追問輪數 ≤ `MaxFollowUpRounds`。遷移分析報告原寫「對話存伺服器快取」，實作改為畫面送回問答——伺服器無狀態、不怕 IIS 回收，畫面也改不到例外內容與系統提示。稽核 `ExceptionLog.AiAnalyze`／`AiFollowUp` 與之前相同。
- **停止產生**＝中斷請求，伺服器取消 AI 呼叫（計費與「已取消」紀錄不變）；畫面收不到最後結果，用已收到的文字加「已中止」註記收尾，所以那一輪的模型與用量不顯示。直接離開頁面造成的取消，伺服器也會記 AI 分析稽核（Server 版因電路已收掉而不記）。
- **AI 分析 PDF**（`POST {id}/ai/pdf`）由伺服器補上例外明細與堆疊，寫 `ExceptionLog.AiExportPdf`；不受追問輪數上限限制（對話途中調低上限仍可匯出）。
- CSV 欄位定義搬到 `MyProject.Web/Export/ExceptionLogExport.cs`；`ExceptionLogClipboardText` 搬到 Client，命名空間改為 `MyProject.Web.Client.Views.Admins`。

## 三、畫面與欄位

### 3.1 工具列

> **回到這頁時條件還在**（0.10.71 起，可用性報告 S2）：按「查詢」、換頁或排序後，時間區間、來源、帳號、關鍵字、頁碼與排序寫進網址並在這次登入記住（`ListQueryNavigator`），從選單回來是同一份查詢，網址可加書籤或分享；登出或重新登入後清空。文字篩選框按 Enter 就查詢。各頁的鍵見[畫面與欄位字典 0.13](../guides/畫面與欄位字典.md)。

- 篩選：最後發生時間範圍（兩個 `DatePicker`，到秒；0.10.67 起經 `DateRangeRules` 停用顛倒的日期，同一天時間顛倒時按「查詢」提醒、不送出）、來源下拉、使用者帳號、關鍵字（提示文字「關鍵字（類型／訊息／頁面／操作／追蹤碼）」）。
- 動作（`ToolbarIconButton`）：查詢 `search`、重新整理 `refresh`、複製目前查詢結果 `content_copy`（0.9.73，提示文字「複製目前查詢結果（含完整堆疊）」）、匯出 CSV `file_download`（「匯出目前查詢結果（CSV）」）、刪除選取（`BatchDeleteButton`，0.9.132 起，見下）、清除 N 天未再發生 `delete_sweep`（0.10.69 起；之前是 `history`。N 讀 `LogRetentionSettings:ExceptionLogDays`，0.9.78 起；設 0 時退回 90）、清空全部 `delete_forever`。
- 關鍵字比對類型、訊息、頁面、操作，0.9.78 起也可輸入**錯誤追蹤碼**（完全相同才命中）。
- 刪除、清除、清空、匯出 0.9.78 起各寫一筆稽核（`ExceptionLog.Delete`／`Purge`／`ClearAll`／`Export`）。
- **刪除選取**（0.9.132 起）：清單第一欄是勾選框（點勾選框不會觸發點列複製），勾了之後工具列的「刪除選取（N）」逐筆呼叫刪除 API，每筆一列稽核（與單筆刪除相同）。0.10.70 起執行中顯示「刪除中 n／N」與「停止」（`BatchDeleteProgress`），按停止做完當下那一筆就不再繼續。例外紀錄是永久刪除，所以沒有「復原」。
- 確認窗（0.10.67 起分級）：單列刪除與刪除選取是紅色確認（`AskDestructiveAsync`，刪除選取另提醒「相同的例外若再次發生，會重新出現並從 1 次開始計算。」）；清除 N 天未再發生與清空全部是不可復原的確認（`AskIrreversibleAsync`，經 `DestructiveAction`），要打「確認」才能按。
- 匯出的 CSV 為 **UTF-8 含 BOM**（0.9.16 起；先前少了 BOM，Excel 開啟繁中會亂碼），
  位元組由 `MyProject.Web/Export/TextDownloadPayload.Utf8WithBom` 產生（0.10.9 以前在 `Components/Commons/`）。
- **複製目前查詢結果**（0.9.73）：與匯出同範圍（目前條件下的全部、依目前排序，最多 5,000 列，
  兩者在 `ExceptionLogsController` 以同一個 `ToQuery` 查詢），每列內容與點列複製相同、以一行 50 個 `=` 分隔；堆疊以
  `ExceptionLogService.GetStackTracesAsync` 一次查出檔名再逐檔讀取。`ExceptionLogView.OnCopyAllAsync` 先問伺服器筆數，
  超過 **100 列**先以 `ConfirmDialog.AskAsync` 確認（「仍要複製」），確認後才向 `POST api/v1/exception-logs/copy-text` 取全文—— 每列含完整堆疊，比日誌檢視的單行大得多，門檻因此低於其 1,000。
  查無資料時按鈕停用。

### 3.2 表格

伺服器端分頁排序，預設 **最後發生 desc**（使用者回報「剛剛怪怪的」時最需要看剛發生的；次數大的噪音不會永遠佔第一頁）。

**清單只留掃視得到的 6 個欄位**（0.9.12 起；0.9.11 曾有 9 個資料欄、固定寬度合計 1530px，
任何螢幕都會出現水平捲軸，且當時日誌樣板那一欄也叫「操作」，與動作欄同名）：

| 欄位 | 寬 | 說明 |
| --- | --- | --- |
| （勾選） | 50 | 「刪除選取」用（0.9.132 起） |
| 最後發生 | 165 | 可排序，預設 desc（0.10.5 起依點選方向生效）；到秒（`DisplayFormats.DateTimeSeconds`） |
| 次數 | 80 | 可排序（0.10.5 起依點選方向生效）；≥10 橘色、≥100 紅色 |
| 類型 | 150 | 顯示型別最後一節，滑過顯示全名 |
| 訊息 | 145 | `ex.Message`（最多 1000 字元），過長截斷 |
| 頁面 | 150 | 發生當下的路徑 |
| 使用者 | 110 | 首次遇到的帳號 |
| 操作 | 100，固定在右側 | **查看**（`visibility`）＋**刪除**（`delete`），以 `<Space><SpaceItem>` 並排 |

表格 `ScrollX` 950：視窗較窄時表格內部橫向捲動，操作欄固定在右側。

**點列複製**（0.9.73）：`Table.OnRowClick` → 讀該列堆疊 → 以 `ExceptionLogClipboardText.Build` 組出
明細窗的 10 個欄位（**含帳號與 UserId**，與明細窗同一個 `FormatAccount`）＋以
「----- 完整堆疊開始／結束 -----」包住的堆疊，經 `appClipboard.copyText` 寫入剪貼簿，右下角提示
「已複製 1 筆例外紀錄到剪貼簿。」。只複製、不開明細窗；列游標為手指（`.exception-log-row-copyable`）。
操作欄外層 `<div @onclick:stopPropagation="true">` 擋掉冒泡，按「查看」「刪除」不會順便複製。
行尾固定 LF。與 AI 例外分析的 `AiExceptionPromptBuilder` 刻意分開：那邊送外部服務須去識別化，這邊是管理員自己貼給開發人員。

### 3.3 明細窗

點「查看」開啟，顯示清單放不下的全部欄位：完整例外類型、訊息、**來源**、頁面、
**操作（日誌訊息樣板）**、記錄器、使用者與 UserId、累計次數、**首次發生**、最後發生、
**最後追蹤碼**（0.9.78 起，最後一次發生時的錯誤追蹤碼，可到「日誌檢視」以它篩出該次操作的所有日誌），
最後接**完整堆疊**（開窗當下才讀檔；檔案不存在時顯示
「堆疊檔案不存在（可能已被清除，或當初寫檔失敗）。完整日誌請改由「日誌檢視」查詢。」）。時間都到秒。

明細窗上方有「**AI 分析**」按鈕（0.9.68 起）：把明細窗內容（**不含帳號與 UserId**，只給「有／無登入使用者」）
送給 AI 產生分析報告（管理者摘要、根本原因、修正建議、排查步驟、需要確認的問題），在疊在上面的
`.exception-ai-modal` 對話窗內顯示，可多輪追問（上限 `AiSettings:MaxFollowUpRounds`，預設 10；設 0 時視窗寫「目前設定不開放追問；需要時請聯絡系統維護人員調整（AiSettings:MaxFollowUpRounds）。」，0.10.73 起改成白話、鍵名放括號）、
複製整段對話或下載 PDF；AI 視窗不保存報告，關窗即丟棄。堆疊讀取中或 AI 未設定時按鈕停用。
0.9.72 起每一次送出的呼叫（例外明細、堆疊與 AI 回應）另記於管理員專屬的 [AI 對話紀錄](AI對話紀錄-prd.md)，
同一窗的分析與追問共用一個 `ConversationId`，關聯說明為「例外紀錄 #id（類型）」／「例外紀錄 #id，追問第 n 輪」。
細節見 [AI 例外分析](../features/AI例外分析.md)。

⚠️ **明細窗的尺寸與內容樣式都寫在 `MyProject.Web.Client/Commons/OverlayStyles.razor` 的全域 `<style>`**。
AntDesign 的 `Modal` 會把內容渲染到元件 DOM 範圍之外，`ExceptionLogView.razor.css`
的 scoped CSS（連 `::deep`）都打不到。另注意 `.razor` 檔的 `<style>` 裡 `@media` 必須寫成 `@@media`，
否則 Razor 會當成程式碼轉換而編譯失敗。

## 四、內部系統運作

### 4.1 捕捉管線

```
logger.LogError(ex, "Failed to create category. Name={CategoryName}", name)   ← 全專案既有 catch，零修改
   → ExceptionLogProvider（ILoggerProvider）
   → ExceptionContextAccessor（AsyncLocal，讀出來源／頁面／帳號／UserId）
   → Channel（有界 1000，Wait 模式＋TryWrite：滿載即丟棄並計數）
   → ExceptionLogWriter（BackgroundService，單一消費者；關機時清空佇列，上限 5 秒）
   → ExceptionLogService → SQLite ＋ ExceptionStackFileStore → 檔案系統
```

**為什麼掛在 `ILogger` 管線**：全專案 75 個 `catch (Exception ex)` 多數在服務層記完 `LogError` 後就回傳 `VerifyRecordResult`，**例外不再往上拋**。只掛未處理例外（error boundary、API filter）會完全收不到它們，而那正是「系統怪怪的」的主要來源。

**為什麼要背景寫入**：大語言模型主機逾時會在短時間內重複數百次，同步寫 DB 會拖垮正在等待的使用者。logger 只入列即返回；單一消費者也順帶避開並發 upsert 競爭。

**0.9.77 的管線修正**（見 [日誌與例外處理 PRD](日誌與例外處理-prd.md) §6.2）：
- ⚠️ Channel 必須是 `Wait` 模式：`DropWrite` 下 `TryWrite` 永遠回 true，丟棄筆數永遠是 0（LOG-02）。
- 同一個例外實例只收一次（`ConditionalWeakTable`）：請求日誌與框架 ExceptionHandlerMiddleware 各記一次的情況不再變成兩列（LOG-03）。
- 寫入器收到停止訊號後清空佇列，上限 5 秒，逾時剩餘筆數輸出到 InternalLogger（LOG-05）。

### 4.1.1 補登檔（0.9.77）

程序即將結束、背景寫入器來不及寫資料庫的例外 —— 啟動失敗（寫入器要到 `app.Run()` 才啟動）與
`AppDomain.UnhandledException` —— 先由 `CrashMarkerStore` 寫成 `{ExceptionPath}/pending/*.json`，
下次成功啟動時在遷移之後補進本表，然後刪檔（LOG-06）。記錄當下的 `LogCritical` 在抑制旗標下執行，
避免「佇列剛好寫進去＋補登」變成兩列。`CrashMarkerStore` 位於記錄機制之外，**不得注入 `ILogger`**。
「清空全部」會連同 `pending/` 一起刪除；補登檔在啟動時即匯入，平常是空的。

### 4.2 收錄條件

**收**：`logLevel >= Error` 且 `exception != null`。

**不收**：
- `OperationCanceledException`／`TaskCanceledException` —— 使用者取消、正常關機。
- 用戶端中斷的 API 請求（0.10.16 起）：使用者在查詢還沒回來時就換頁、關分頁，`ApiExceptionFilterAttribute` 在 `RequestAborted` 已觸發、且例外是連線中斷造成的（取消、`IOException` 本身〔不含子類別〕、連線重設、`BadHttpRequestException`）時只記 Information、回 499，不進系統例外紀錄；找不到檔案、磁碟錯誤這類 `IOException` 子類別照常記 Error（`ApiClientAbortTests`）。
- 只是連線中斷造成的 `JSDisconnectedException`（本身，或 `AggregateException` 展開後全部都是）—— 使用者關掉分頁（0.9.172 起，`CircuitDisconnect`；0.10.9 起沒有 Blazor Server 連線，實際上不再出現；0.10.10 起 `CircuitDisconnect` 已刪除，這一條不再有特別處理）。
- 本子系統自己的記錄器（`ExceptionLogProvider`／`ExceptionLogWriter`／`ExceptionLogService`／`ExceptionStackFileStore`）。
- `AsyncLocal` 抑制旗標開啟時（寫入器執行期間全程開啟）。
- 同一個例外實例的第二次以後（0.9.77）。

> `LogWarning(ex, …)` 多半是「已處理、降級可用」，收進來只是噪音，故以 Error 為門檻（程式常數）。

### 4.3 情境資訊來源

| 路徑 | 設定位置 | Source |
| --- | --- | --- |
| Blazor 互動 | `ApplicationCircuitHandler.CreateInboundActivityHandler`（0.10.8 以前；0.10.9 起沒有 Server 互動，畫面操作一律經 HTTP／API） | `畫面` |
| HTTP／API | `ApplicationBuilderExtensions.UseHttpRequestLogging`；帳號由 `UseExceptionContextUser` 在 `UseAuthorization` 之後補上（0.9.77 前恆為空） | `/api` 開頭→`WebAPI`，否則`畫面` |
| 系統啟動 | `Program.cs` 的 migrate／seed／RBAC 回填區段；啟動失敗經補登檔補進 | `系統啟動` |
| 背景作業 | `ScheduledJobRunner`（頁面欄位是作業名稱，手動觸發時帶觸發者帳號）、`EmailDispatchWorker`（`EmailDispatch`）、`SystemParameterRefreshWorker`（`SystemParameterRefresh`）| `背景作業` |
| 程序層級 | `ProcessExceptionHooks`：射後不理的 Task（`UnobservedTaskException`）、其他執行緒的未處理例外（0.9.77） | `系統` |
| 瀏覽器 | `BrowserErrorReporter`：JavaScript 錯誤、WASM 元件的未處理例外（錯誤邊界）、錯誤邊界以外的框架例外、頁面以 `UnexpectedError` 顯示的例外、Service Worker 安裝失敗、WASM 啟動失敗（0.9.79 起；0.10.36 起經 `api/v1/shell/client-reports` 批次回報，**登入前發生的也會在登入後送來**，「操作」欄是 `Browser script error before sign-in. Kind={Kind}`；0.10.35 以前只有登入後頁面，經 `client-errors`；0.10.8 以前 Server 頁經 circuit），例外型別 `BrowserScriptException`，堆疊是瀏覽器端的呼叫路徑，後面附背景資訊（瀏覽器端發生時間、前端指紋、伺服器版本、UA、最近 20 筆換頁與 API 呼叫；只有第一次發生時的寫進堆疊檔）；最後追蹤碼是瀏覽器產生、使用者畫面上看到的那個；每位使用者每分鐘最多 10 筆（`ClientErrorReporting:MaxPerCircuitPerMinute`，超過的留在瀏覽器稍後再送） | `瀏覽器` |
| 其他 | 未設定時 | `未知` |

⚠️ 0.10.8 以前 `CreateInboundActivityHandler` 是**全站每一次互動都會經過**的路徑，內部全程 `try/catch`，設定情境失敗絕不影響使用者操作（0.10.9 起 `ApplicationCircuitHandler` 已刪除）。

### 4.4 合併規則

合併鍵＝**例外類型 ＋ 訊息 ＋ 頁面 ＋ 操作**，取 SHA-256 存入 `Signature`（唯一索引）。
相同簽章只累加 `OccurrenceCount` 並更新 `LastOccurredAt`，`FirstOccurredAt` 保持不變。

⚠️ **「操作」必須是日誌訊息的「樣板」**（`{OriginalFormat}`，例如 `Failed to create category. Name={CategoryName}`），
**不是**算好的訊息（`Name=技術文件`）。取錯會讓每個參數值都變成一個新簽章，列數立刻失控 ——
而這個症狀要等正式環境累積一陣子才看得出來。由 `ExceptionSignatureTests` 與 `ExceptionLogProviderTests` 守門。

### 4.5 堆疊檔案

- 路徑：`SystemSettings.ExternalFileSystem.ExceptionPath`（預設 `Exception`，0.10.59 起相對於 `DataRootPath`，即 `C:\Data\MyProject\Exception`）
- 檔名：`{yyyyMM}/{簽章前 16 碼}.txt`（年月目錄，比照專案附件慣例）
- **只在首次建立資料列時寫一次**，重複發生不重寫 → 寫檔成本與發生次數無關
- 寫檔失敗不影響資料列建立（`StackTraceFile` 留 `null`）
- ⚠️ **生命週期集中在 `ExceptionStackFileStore` 一處**：刪單列、清空全部、清除舊紀錄三條路徑都經過它；
  資料列建立失敗時也會把剛寫的檔刪掉，避免孤兒檔

### 4.6 列數上限

`ExceptionLogService.MaxRows = 5000`。達上限後不再新增相異列，改以哨兵簽章 `__OVERFLOW__`
累加一列「其他例外（已達列數上限）」，避免帶參數的例外訊息塞爆資料庫。

## 五、權限與安全

- **管理員專屬**：WASM 頁以 `Permissions.IsAdmin` 判斷、API（`ExceptionLogsController`）以 `[AdminOnly]` 擋（0.10.8 以前是 `CheckIsAdmin()`），`角色_系統例外紀錄` **刻意不列入**
  `RolePermissionService.GetRoleListPermissionAllName()` —— 不種 `Permission` 資料列、角色矩陣不顯示、
  任何角色都無法被授予。由 `AdminOnlyPermissionTests` 守門，**請勿補上**。
- 例外訊息可能含使用者輸入，**刻意不做遮罩**：本頁與「日誌檢視」同級（皆管理員專屬、皆看得到原始內容）。
- 記錄的身分只有 `Account` 與 `UserId`，**不記姓名／Email**，與全站日誌規範一致。
- **AI 分析送往外部 AI 的內容不含 `Account`／`UserId`**（0.9.68 起），由 `AiExceptionPromptBuilderTests` 以哨兵字串守門；
  稽核（`ExceptionLog.AiAnalyze`／`AiFollowUp`／`AiExportPdf`）只記數量、模型、用量與耗時，不記內容。

## 六、錯誤與邊界

- 佇列滿載：丟棄並累加計數（0.9.77 前計數永遠是 0），停止時由 `InternalLogger` 輸出總丟棄數。**寧可漏記，不可拖垮主流程**
  （與 `nlog.config` 的 `AsyncWrapper overflowAction="Discard"` 同一種取捨）。
- 寫入失敗：`RecordAsync` 全程吞例外，且**不得經由 `ILogger` 回報**（會遞迴），改用 `NLog.Common.InternalLogger`。
- 堆疊檔讀不到：UI 友善降級，不拋例外。
- 本頁只收「程式碼有記錄下來的」例外；完整逐行日誌仍由「日誌檢視」取得。

## 七、驗收與測試

| 測試 | 驗什麼 |
| --- | --- |
| `ExceptionSignatureTests` | 合併鍵組成；**樣板與算好的訊息必須產生不同簽章** |
| `ExceptionLogServiceTests` | 合併累加、堆疊只寫一次、刪列同時刪檔、清空、`PurgeAsync`、5000 列上限、`RecordAsync` 絕不拋出、`GetStackTracesAsync` 批次讀堆疊（缺檔與未知 id 回 null） |
| `ExceptionLogProviderTests` | Warning／無例外／取消例外／自身記錄器／抑制旗標皆不收；佇列滿載丟棄不拋例外且計數增加；同一例外實例只收一次（0.9.77） |
| `ExceptionLogWriterTests` | 停止時清空佇列；清空逾時即放棄（0.9.77） |
| `CrashMarkerStoreTests`／`ProcessExceptionHooksTests` | 補登檔讀寫刪、壞檔略過、路徑未設定不拋；程序層級例外的來源、抑制與情境還原（0.9.77） |
| `ApiIntegrationTests` | API 例外帶得出帳號；非 API 頁面例外只記一列（0.9.77） |
| `DataAccessServiceLifetimeTests` | `ExceptionLogService` 注入 `IDbContextFactory` 而非 scoped context |
| `AdminOnlyPermissionTests` | 權限鍵不在角色矩陣 |
| `MenuPermissionConsistencyTests` | `AdminOnlyViews` 含 `ExceptionLogView.razor.cs` |
| `MenuIconTests` | `bug_report` 在允許清單 |
| `LoggingConventionTests` | 管線內四支類別與 `CrashMarkerStore` 列於 ILogger 豁免清單（**刻意不注入，請勿補上**） |
| `ExceptionLogClipboardTextTests` | 點列／批次複製文字：欄位順序、空值「—」、帳號＋UserId、堆疊標記與缺檔說明、LF 行尾、分隔線（0.9.73） |
| `AiExceptionPromptBuilderTests`／`AiExceptionAnalysisServiceTests`／`AiExceptionReportPdfBuilderTests` | AI 例外分析（0.9.68）：送出內容不含帳號、追問上限不發請求、PDF 產生 |

手動驗收（0.9.11 實跑結果）：

- 以 `support` 登入 → 系統管理 →「系統例外紀錄」，圖示正常、頁面可開、無 console 錯誤。
- 人為造成專案附件寫檔失敗 → 出現一列：來源 `畫面`、頁面 `/projects`、
  操作 `Failed to save project files. ProjectId={ProjectId}`、使用者 `support`、次數 1。
- 重複兩次 → 仍一列、次數 3、`FirstOccurredAt` 不變、**堆疊檔修改時間不變**。
- 點「查看」可見完整堆疊（含原始碼行號）；Esc 可關窗；刪除該列 → 檔案一併消失。
- 清單在 1600px 與 1366px 兩種寬度下皆 `scrollWidth === clientWidth`，無水平捲軸（0.9.12）。
- 非管理員 → 顯示「你沒有權限存取此頁面」，選單亦不顯示本頁。
- 全站 11 頁逐頁回歸（因動到 `ApplicationCircuitHandler`）：全部正常、零 console 錯誤。
- 400px 窄螢幕：工具列換行、表格內部可水平捲動、頁面無水平捲軸。

## 八、相關程式與文件

- `src/MyProject/MyProject.AccessDatas/Models/ExceptionLog.cs`、`Migrations/*_AddExceptionLog.cs`
- `src/MyProject/MyProject.Business/Helpers/ExceptionSignature.cs`
- `src/MyProject/MyProject.Business/Services/DataAccess/ExceptionLogService.cs`
- `src/MyProject/MyProject.Business/Services/Other/ExceptionStackFileStore.cs`
- `src/MyProject/MyProject.Models/Systems/ExceptionLogEntry.cs`、`ExceptionLogQuery.cs`
- `src/MyProject/MyProject.Web/Diagnostics/ExceptionContextAccessor.cs`、`ExceptionLogProvider.cs`、`ExceptionLogWriter.cs`、`CrashMarkerStore.cs`、`ProcessExceptionHooks.cs`（後兩者 0.9.77）
- `src/MyProject/MyProject.Web.Client/Pages/ExceptionLogPage.razor`、`Views/Admins/ExceptionLogView.razor`、`ExceptionLogClipboardText.cs`（複製文字，0.9.73；0.10.5 起在 Client）、`Api/ExceptionLogApi.cs`、`Api/ExceptionLogDtoMapper.cs`
- `src/MyProject/MyProject.Web/Controllers/ExceptionLogsController.cs`、`Export/ExceptionLogExport.cs`、`Ai/AiExceptionConversation.cs`（對話檢查，0.10.5 起）、`MyProject.Dtos/Admins/ExceptionLogDtos.cs`
- `src/MyProject/MyProject.Web/Diagnostics/BrowserErrorReporter.cs`、`Controllers/ShellController.cs`（`client-reports`，0.10.36 起；舊端點 `client-errors` 0.10.43 移除；瀏覽器來源；0.10.9 起 Server 互動的情境設定 `ApplicationCircuitHandler` 已刪除）
- `src/MyProject/MyProject.Web.Client/Views/Admins/ExceptionAiAnalysisModal.razor`（0.10.5 起在 Client）、`MyProject.Web/Ai/AiExceptionAnalysisService.cs`（AI 例外分析，0.9.68）
- 交叉連結：[AI 例外分析](../features/AI例外分析.md)、[日誌檢視 PRD](日誌檢視-prd.md)、[開發慣例與限制速查](../architecture/開發慣例與限制速查.md)
