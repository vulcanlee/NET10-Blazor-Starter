# 系統備份與還原 PRD

- 文件版本：1.13
- 文件狀態：已實作
- 現行系統版本：0.10.52
- 首次實作版本：0.9.99
- 最後核對日期：2026/12/09

## 一、目標與範圍

讓系統每天自動產生一份**可以還原**的完整備份，管理員可隨時立即備份、下載做異地保存；還原由部署人員停站後以腳本執行。

- **範圍**：備份內容與格式（zip＋manifest）、排程作業 `SystemBackup`、依份數自動刪除、管理頁 `/backups`（立即備份、清單、下載、刪除）、下載端點、還原腳本 `scripts/Restore-Backup.ps1`、備份目錄的啟動驗證，以及 0.10.41 起系統巡檢週報與月報的備份可還原驗證（`BackupVerifier`）。
- 0.10.52 起另含：升級前快照（`PreMigrationBackup`）、異地複製（`BackupSettings:OffsiteCopyPath`）、備份後的輕量驗證（`BackupVerifier.CheckArchiveAsync`）。
- **非範圍**：線上還原（網站執行中替換資料庫檔不安全）；備份加密（階段 2 第二版處理）；備份到雲端（0.10.52 起可複製到另一顆磁碟或網路共用資料夾，見 §四「異地複製」）；日誌檔與網站程式本身；稽核防竄改金鑰 `AuditKeyPath`（0.9.175 起，刻意不備份，見 §五）；`DownloadPath`／`UploadPath`（腳手架不寫入要長期保存的檔案，附件一律放 `ProjectFilePath`）。各項不備份的理由見[備份與還原操作手冊](../operations/備份與還原操作手冊.md) §1。

使用者決定（2026/10/04）：備份資料庫、專案附件、例外堆疊檔、Token 原始檔與金鑰環（0.9.131 起另含稽核詳細內容檔），預設不含 AI 對話內容；不加密；新增 `BackupPath`、管理員可下載；每天 02:00、保留 7 份。

## 二、使用者與入口

| 路由 | 選單 | 所需權限 | 主要使用者 |
|------|------|----------|-----------|
| `/backups` | 系統管理 → 系統設定與維運 → 系統備份（`Menu.json` id=37）| 僅管理員（WASM 頁 `Permissions.IsAdmin`＋API `[AdminOnly]`；權限鍵 `角色_系統備份` 不進角色矩陣）| 系統管理員 |
| `api/v1/backups`（0.10.6 起）| — | `[AdminOnly]`（JWT Bearer）| 系統管理員 |
| `GET api/v1/downloads/{票證}`（0.10.6 起下載備份）| — | 匿名，以一次性票證當憑證；兌換時再確認仍是管理員 | 系統管理員 |

## 三、畫面與欄位

- 工具列：立即備份（確認後放進排程框架的佇列，與排程共用作業鎖；執行中按鈕停用、每 5 秒自動更新）、重新整理。
- 摘要：下次自動備份、上次執行（結果、時間、訊息）、保留份數。
- 表格（新到舊）：檔名、建立時間、大小、系統版本、觸發（排程／補跑／手動）、內容（各資料夾檔案數、打包時已消失的檔案數）；每列「下載」「刪除」（危險確認）。

**WebAssembly（0.10.6 起，WASM 遷移 M7）**：頁面改在瀏覽器執行（`MyProject.Web.Client/Pages/BackupPage.razor`、`Views/Admins/BackupView.*`；Server 版已刪除），畫面與訊息和之前相同；開頁以 `Permissions.IsAdmin` 判斷。資料經只限管理員的 `BackupsController`（`api/v1/backups`：`GET` 清單與作業狀態、`POST run`〔放進排程佇列；執行中 409〕、`DELETE {檔名}`、`POST {檔名}/ticket`）。
**下載改用一次性票證**（與專案附件相同）：`POST {檔名}/ticket` 回 60 秒內有效、只能用一次的網址，畫面以暫時的 `<a download>` 讓瀏覽器原生下載 `GET api/v1/downloads/{票證}`（不經 WASM 記憶體）；0.10.10 起雙站台（前端與 API 不同來源）時瀏覽器會忽略 `download` 屬性，改由 `browser-files.js` 以 `fetch` 取回、在瀏覽器記憶體組成 blob 網址存檔（不經 WASM 記憶體；檔案先整個下載完才存檔），失敗時畫面顯示伺服器的訊息、留在原頁——⚠️ 大型備份會佔用同樣大小的瀏覽器記憶體、看不到瀏覽器的下載進度。兌換時重新檢查帳號、工作階段版本、強制改密碼／兩步驟驗證、**仍是管理員**，檔名經 `BackupStore.TryResolveFullPath`；任何一關不過都回同一個 404。⚠️ **不能續傳**：下載中斷要回頁面重新點（Server 版的 Cookie 下載可以續傳；遷移計畫已拍板一次性票證）。舊的 `BackupController`（`GET api/backups/{檔名}/download`，只收 Cookie）已刪除。

## 四、內部系統運作

- **備份**（`Web/Backup/SystemBackupService`）：
  1. 清掉上一次中斷留下的 `.work/` 與 `*.partial`（呼叫端持有作業鎖）。
  2. 估算大小（資料庫＋`-wal`＋各資料夾，×2）並檢查備份目錄的可用空間。
  3. 資料庫以 `VACUUM INTO` 寫到 `.work/<guid>/BackendDB.db`：不經連線池、不設逾時、唯讀連線；WAL 模式下取得一致快照且不擋寫入。
  4. `PRAGMA quick_check` 不是 ok 就不產出備份；讀最後一筆 migration 與數量、計算 SHA-256。
  5. 依序打包 `db/BackendDB.db`、`files/ProjectFile`、`files/Exception`、`files/TokenUsage`、`files/AuditContent`（`AuditContentPath`，0.9.131 起）、`files/Keys`（`IncludeAiCallLogs` 時加 `files/AiCallLog`；0.9.143 起 `IncludeAiAgentConversations` 時加 `files/AiAgentConversation`）、最後 `manifest.json`，寫到 `*.zip.partial`。
     ⚠️ **刻意不打包 `AuditKeyPath`**（稽核防竄改金鑰 `audit-hmac.key` 與檢查點，0.9.175 起）。
     先資料庫、後檔案；來源檔打不開（被刪或被獨佔）只計數，不中止；檔與檔之間檢查取消。
  6. **重讀驗證**（0.10.52 起，`BackupVerifier.CheckArchiveAsync`）：`*.partial` 重新打開，確認有說明檔與資料庫、每個項目的 CRC32 正確、各資料夾檔數與 manifest 相同（不解出資料庫）；不通過就不產出備份（壞檔不進清單，也不會觸發輪替把舊的好備份刪掉）。
  7. 原子改名成 `backup-yyyyMMdd-HHmmss[-n].zip`；`finally` 刪掉暫存與 partial。
- **作業** `SystemBackupJob`（`0 2 * * *`）：成功後（有設定異地複製時先複製）寫 `Backup.Create`（detail 含 `offsite=ok/failed/off`），再依 `KeepCount` 刪舊備份（寫 `Backup.AutoPurge`）；失敗回 `Failure` 且**不刪舊備份**；取消時記為中斷。
- **異地複製**（0.10.52 起，`Web/Backup/OffsiteBackupCopier`）：`BackupSettings:OffsiteCopyPath` 有填時，備份成功後把檔案複製到該位置（另一顆磁碟或 `\\server\share`）：先寫 `*.partial`、比對 SHA-256 相同才改成正式檔名，之後依 `KeepCount` 輪替異地的舊檔（只認備份檔名格式，不動其他檔案）。複製失敗時作業回 `Failure`（訊息「…但異地複製失敗：…本機備份已保留。」，不含路徑），讓排程失敗通知寄出；本機備份照常保留與輪替。只能在設定檔改（不開放系統參數頁：把備份導到任意位置等於把資料送出去）。啟動驗證（`BackupSettingsValidator`）：完整路徑、不與任何資料目錄（含 `BackupPath`）重疊、不在網站目錄底下。巡檢：`BKP-OFFSITE` 黃燈（最新一份不在異地或大小不同），最新一份已在異地時 `BKP-SAMEVOL` 不亮。
- **升級前快照**（0.10.52 起，`Business/Startup/PreMigrationBackup`，由 `DatabaseInitializer` 在拿到 migration 鎖之後呼叫）：既有資料庫有待執行的 migration 時，先以 `VACUUM INTO` 複製到**資料庫旁的** `pre-migration/BackendDB-<最後一個已套用的 migration>-<yyyyMMdd-HHmmss>.db`，`quick_check` 通過才套用 migration；只留最新 3 份。全新資料庫、沒有待執行的 migration 都不做。快照或檢查失敗 → 不套用 migration、網站啟動失敗（訊息說明怎麼處理）。刻意不放 `BackupPath`：資料暴露程度與正式資料庫相同，也不進備份清單與輪替。快照與 quick_check 的程式與系統備份共用 `Business/Helpers/SqliteSnapshot`。
- **清單** `BackupStore`：只認根目錄下符合檔名規則的 zip；排序以「時間戳＋同秒序號」比較；下載與刪除都先經檔名與根目錄檢查。清單只存在檔案系統（放資料庫的話還原時會倒回去）。
- **manifest.json**：`formatVersion`、`createdAtUtc`、`systemVersion`、`lastMigration`、`migrationCount`、`databaseEntry`、`databaseSha256`、`folders[]`（zip 資料夾 → `ExternalFileSystem` 設定鍵名與檔案數）、`missingFiles`、`missingFileCount`、`trigger`。
- **還原腳本**：確認網站已停（獨佔開啟資料庫）→ 解壓並核對格式版本與雜湊 → 備份版本比部署的新時中止（`-Force` 略過）→ 現有資料庫與 `-wal`、`-shm` 改名保留 → 刪鎖檔 → 放入資料庫 → 各資料夾換成備份內容（舊的改名保留）、金鑰合併不覆蓋 → 印出回復步驟。還原腳本不碰 `AuditKeyPath`；還原後第一次「稽核紀錄完整性檢查」會回報一次「資料庫被倒回」，屬預期（見[稽核紀錄 PRD §九](稽核紀錄-prd.md)）。腳本不寫死專案名稱（`New-StarterProject.ps1` 會文字替換）。
- **備份可還原驗證**（0.10.41 起，`Web/Backup/BackupVerifier`，singleton）：系統巡檢週報、月報產生時（`SystemReportCollector`）拿**最新的一份**備份做還原腳本會做的事，證明真的還原得回來：
  1. 壓縮檔打得開、`manifest.json` 讀得到、格式版本認得（比這個版本新就失敗）。
  2. 每個項目都解壓縮一遍，算出的 CRC32 要和壓縮檔記錄的相同；各資料夾的檔案數要和 manifest 相同。
  3. 資料庫解到 `{BackupPath}/.work/verify-<guid>/`：SHA-256 要和 manifest 相同、`PRAGMA integrity_check` 是 ok、`__EFMigrationsHistory` 的最後一筆與筆數和 manifest 相同。
  結果分三種：`Passed`（可以還原）、`Failed`（備份有問題）、`Unverifiable`（這次沒辦法驗證：可用空間不到資料庫大小 ×1.1、備份檔在驗證前被清理、讀取時 IO 錯誤）。**不碰正在用的資料庫、不改備份檔**，暫存目錄做完就刪（被強制結束時由下一次備份清掉 `.work/`）；結果只有數字與固定用語、不含路徑。系統巡檢報告的規則 `BKP-VERIFY`：`Failed` 紅燈「最新的備份無法還原」，`Unverifiable` 黃燈「這次沒有完成備份可還原驗證」；驗證明細在報告的「備份可還原驗證」一節，見[系統巡檢報告 PRD](系統巡檢報告-prd.md)。日誌 `Backup verification finished. FileName=…, Outcome=…, Failed=…, ElapsedMs=…`（Information）。
- **設定**：`ExternalFileSystem:BackupPath`（啟動驗證：完整路徑、不與其他 11 個目錄重疊〔0.9.175 起含 `AuditKeyPath`〕、不在網站目錄底下）、`BackupSettings { KeepCount = 7, IncludeAiCallLogs = false, IncludeAiAgentConversations = false, OffsiteCopyPath = "" }`（前三項在系統參數「備份」分類；`IncludeAiAgentConversations` 0.9.143 起，「備份 Agent 對話」；`OffsiteCopyPath` 0.10.52 起，只能在設定檔改）。
- **Agent 對話不備份時**：還原後資料表 `AiAgentConversation` 的列還在（在資料庫裡），「我的對話」清單照常列出，但點開會提示「這段對話無法接續」，使用者刪除即可。0.9.161 起定時巡檢報告的內容檔也放在 `{AiAgentConversationPath}\AdminPatrol`、跟著同一個開關；不備份時還原後巡檢報告清單照常列出，內容檔不見。0.10.39 起系統巡檢報告的內容檔（`.json`）放在同一個目錄、規則相同：不備份時還原後打開報告會提示「找不到這份報告的內容檔」，可在「系統巡檢報告」頁重新產生那一天；容量快照在資料庫裡，一律跟著資料庫備份。

## 五、權限與安全

- 管理頁與下載都只限管理員；0.10.6 起申請票證時 `[AdminOnly]`（依存取 Token 從資料庫載入目前使用者），兌換時再從資料庫確認一次（之前是 Cookie 下載端點每次查資料庫）。
- ⚠️ 備份不加密且含金鑰環，拿到的人可以解開兩步驟驗證密鑰、偽造待驗票證與記住裝置 Token（0.10.7 以前還能偽造登入 Cookie）；文件要求備份目錄權限只給應用程式集區身分與管理員、下載後妥善保管並做異地保存。
- ⚠️ **稽核防竄改金鑰不進備份**（0.9.175 起）：金鑰和資料庫放在同一份備份裡，拿到備份的人就能改稽核紀錄再重算簽章，防竄改就失效。代價是金鑰要另外離線保存一份、換主機時一起帶過去；遺失時系統會自動產生新金鑰照常寫入，但之前的紀錄只能顯示「金鑰不同」、無法驗證內容。`AuditKeyPath` 的啟動驗證另外擋下它與任何會被備份的目錄、`BackupPath` 重疊。
- 稽核：`Backup.Create`、`Backup.AutoPurge`、`Backup.Download`（0.10.6 起兌換票證時記一筆；之前續傳的後續區段不重複記）、`Backup.Delete`；立即備份另記 `Job.Trigger`。0.10.6 起由伺服器（`BackupsController`、`DownloadsController`）寫，內容同 Server 版。

## 六、錯誤與邊界

- 可用空間不足、快照完整性檢查失敗、寫完後重讀驗證沒有通過（0.10.52 起）→ 作業回 Failure，訊息說明原因，不產出備份、不刪舊備份。
- 異地複製失敗（網路位置離線、沒有權限、空間不足、雜湊不同；0.10.52 起）→ 作業回 Failure，本機備份保留並照常輪替；異地不會留下 `*.partial`（失敗時刪掉）。
- 升級前快照失敗（0.10.52 起）→ 不套用 migration、網站啟動失敗；排除原因（目錄權限、磁碟空間、資料庫損毀）後重新啟動。大型資料庫的快照會拉長啟動時間，IIS 的啟動時限見備份與還原操作手冊。
- 備份途中網站關閉 → 中斷；暫存在 `finally` 清掉，被強制結束時由下一次備份清。
- 打包時檔案被刪除或被獨佔 → 只計數並列在 manifest。
- 03:00 的清理作業若與仍在執行的備份重疊，被刪掉的檔案會記為已消失；建議 IIS 回收時間避開 02:00。
- 從備份還原資料庫後，稽核雜湊鏈會比上次檢查時舊 → 每日的完整性檢查回報一次「資料庫被倒回」並通知管理員，下一次就恢復正常（一次性事件）。
- 備份作業開始時會清掉 `.work/`：週報、月報的驗證若剛好和備份重疊，驗證會因暫存檔不見而失敗或無法驗證，所以週報產生時間預設 08:00、避開 02:00 的備份（系統參數說明也提醒）。
- 衍生專案重新產生過 migration，不能用腳手架（或其他專案）的備份還原；金鑰環是明文（未設定 `ProtectKeysWith…`，Windows 也不會自動以 DPAPI 加密），換主機或換應用程式集區身分還原都讀得到；代價是備份 zip 外流等於金鑰外流（備份未加密，保護方式已定為「權限＋備份加密」，備份加密尚未實作）。

## 七、驗收與測試

- `SystemBackupTests`：寫入中的 WAL 資料庫快照通過 quick_check 且資料完整、manifest 正確、資料夾內容（含子目錄）、AI 對話預設不含／開啟才含、打不開的檔案只計數、取消與失敗不留殘檔、空間不足先失敗、上次殘檔被清掉、檔名與根目錄檢查、份數刪除（同秒序號）、作業失敗不刪舊備份、備份目錄位置驗證（11 個目錄雙向〔0.9.175 起含 `AuditKeyPath`〕、大小寫、前綴相近、網站目錄）、備份不含稽核金鑰（0.9.175 起）。0.10.6 起續傳稽核的測試與 `BackupDownloadTests`（Cookie 下載端點）已刪除。
- `MaintenanceApiTests`（0.10.6 起）：清單新到舊、含 manifest 與作業狀態、時間不帶時差；立即備份放進佇列並寫稽核；刪除稽核一筆、已不存在 404；票證下載只能用一次、兌換時才寫稽核；不再是管理員、工作階段已換、檔案已刪時兌換被拒；票證與刪除只認備份目錄裡的備份檔；舊的 Cookie 下載端點已不存在；非管理員 403。實機 `scripts/e2e/m07-ops.mjs` M7-P2（立即備份→清單自動出現→票證下載 zip、第二次 404、舊網址 404）。
- `SystemBackupTests` 的備份可還原驗證（0.10.41 起，`Verify_*`）：正常備份通過六項檢查且不留暫存檔、壓縮資料損毀回 `Failed`、manifest 的資料庫雜湊或檔案數被改過回 `Failed`、不是壓縮檔回 `Failed`、空間不夠或備份檔消失回 `Unverifiable`。
- 0.10.52 起：`SystemBackupTests` 的 `ArchiveCorruptedAfterWriting_ShouldNotBecomeABackup`（重讀驗證）、`Job_WithOffsiteCopy_*`（雜湊相同、只輪替備份檔）、`Job_WhenOffsiteCopyFails_*`（作業失敗、本機保留、訊息不含路徑）、`OffsiteCopyPath_*`（位置驗證）；`PreMigrationBackupTests`（快照內容、檔名、只留 3 份）、`PreMigrationBackupMigrationTests`（退回前一版 migration 後啟動會先快照、只做一次；衍生專案刪除本檔）、`DatabaseInitializerTests`（全新資料庫與沒有待執行 migration 時不快照）。
- 守門同步：`ScheduledJobWiringTests`、`AdminOnlyPermissionTests`、`MenuPermissionConsistencyTests`、`MenuIconTests`、`SystemParameterTests`、`PageHelpCatalogTests`、`DocumentationConventionTests`。

## 八、相關程式與文件

- `src/MyProject/MyProject.Web/Backup/`（`SystemBackupService`、`BackupStore`、`BackupManifest`、`BackupVerifier`〔0.10.41〕、`OffsiteBackupCopier`〔0.10.52〕）、`Configuration/Validation/BackupSettingsValidator.cs`〔0.10.52〕、`MyProject.Business/Startup/PreMigrationBackup.cs` 與 `Helpers/SqliteSnapshot.cs`〔0.10.52〕、`Scheduling/Jobs/SystemBackupJob.cs`、`Controllers/BackupsController.cs`、`Controllers/DownloadsController.cs`、`Downloads/DownloadTicketService.cs`（0.10.6 起；舊的 `BackupController.cs` 已刪除）、`Configuration/BackupSettings.cs`
- `src/MyProject/MyProject.Web.Client/Views/Admins/BackupView.razor(.cs)`（0.10.6 起 WASM）、`Api/MaintenanceApi.cs`（`BackupApi`）、`Datas/Help/backups.md`
- `scripts/Restore-Backup.ps1`；操作：[備份與還原操作手冊](../operations/備份與還原操作手冊.md)；規則：[開發慣例與限制速查](../architecture/開發慣例與限制速查.md)「系統備份」
