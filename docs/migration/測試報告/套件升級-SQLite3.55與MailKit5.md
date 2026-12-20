# 測試報告：套件升級（SQLite 3.55.0、MailKit 5.1.1、Markdig 1.7.1、QRCoder 1.10.0）

- 範圍：SQLite 原生程式庫固定在 3.55.0（原本經 EF Core 遞移帶入 3.53.4）；MailKit 4.18.2 → 5.1.1、Markdig 1.6.0 → 1.7.1、QRCoder 1.9.0 → 1.10.0；連帶的弱點修補（System.Security.Cryptography.Pkcs）
- 版本：0.10.79 → 0.10.80
- 測試日期：2026/12/20
- 分支：`chore/package-upgrade-sqlite355`
- 比較方式：以 `git worktree` 把升級前的 main（`f7fccf6e`）放在暫存資料夾當**基準**，改好的倉庫是**新版**；兩邊在同一台電腦、同樣條件下各跑一遍，有失敗的就比較兩邊，分清楚是原本就有還是升級造成的

## 摘要

| 項目 | 結果 |
|---|---|
| 使用者決定（2026/12/20） | 升 SQLite、MailKit（一起升到 5.1.1）、Markdig、QRCoder；PDFsharp-MigraDoc 維持 6.2.4；寄信用本機假 SMTP 伺服器（smtp4dev）驗證；本機 dotnet-ef 一起更新；做最完整的測試並確認效能沒有變差 |
| 建置 | 0 警告、0 錯誤。MailKit 5 只需在 `SmtpEmailSender.cs` 補 `using MailKit;`（`Send`／`SendAsync` 改成擴充方法）；MailKit 5 不再帶入較新的 Pkcs，PDFsharp 遞移帶入的有弱點的 8.0.1 因此露出來，改由 `MyProject.Tests` 直接參考修補版（A.1） |
| 弱點掃描 | 八個專案都沒有弱點（含遞移相依）；BouncyCastle 已不在相依中 |
| 品質關卡 | 兩邊都通過，各 3,914 個測試全部通過（A.2） |
| 實機回歸 | `-All` 20 支、515 項檢查：兩邊都 0 失敗；真實 AI 的 3 支（system-reports、m06-ai、m08-agents）兩邊都通過；特殊主機（jitless、雙站台 m11-split、同站台 m11-split hosted、m12-pwa）兩邊結果相同（A.3） |
| SQLite | 執行時確認是 3.55.0（`2026-12-07 14:18:39 c63252be…`）；舊資料庫由新版開啟、舊版備份由新版還原、新版資料庫退回舊版開啟，完整性檢查都是 ok、開站後 smoke-routes 都通過（A.4） |
| MailKit | 9 種寄信情境的結果與「要不要重試」判定兩版相同；經 SMTP 實際寄出的信件，標頭、MIME 結構、編碼、文字內容兩版相同；TLS（465 SslOnConnect、587 StartTls）兩版都成功。唯一行為差異：沒有網域的位址（例如 `admin`）新版會拒絕，網站在存檔時就已經擋下這種位址，不受影響（A.5） |
| Markdig、QRCoder | 26 份操作說明的 HTML 兩版完全相同；全部 410 份文件中只有速查表一份不同，是 Markdig 1.7.1 修正成符合 CommonMark 規範。QR 碼 300 組的模組矩陣與解碼後的像素完全相同（A.6） |
| 效能 | 整站（發佈版）兩版各 5 輪、API 重量兩版各 3 次 × 300 次、套件單獨量測兩版各 3 次：**沒有任何一項慢 10% 以上**；QRCoder 快一倍，SQLite 部分查詢與 Markdig 略快，發佈輸出少 4.4 MB（A.7） |
| 發現的既有問題（不是升級造成） | m12-pwa 的 W6（英文瀏覽器的日期格式）兩版都失敗：專案清單第一列只有日期欄（`2026-12-31`），腳本要找「日期＋時間」，是腳本的檢查對象跟畫面不符，記到待整理清單 |
| 限制 | 這台電腦沒有 Docker 與 WSL，Linux 版原生檔 `libe_sqlite3.so` 只比對雜湊，沒有實際執行 |

---

## A.1 套件調查與決定

| 套件 | 0.10.79 | 0.10.80 | 理由 |
|---|---|---|---|
| SQLite（原生程式庫） | 3.53.4（遞移） | 3.55.0 | 官網與 NuGet 都在 2026/12/07 發布。EF Core 11.0.1 → SQLitePCLRaw.bundle_e_sqlite3 3.0.5 只相依「SQLite >= 3.53.4」，NuGet 取最低符合版本，所以由 `MyProject.AccessDatas.csproj` 直接參考；移除條件寫在 `Directory.Packages.props` |
| MailKit | 4.18.2 | 5.1.1 | 5.1.1 是安全修正版、4.x 已停止維護、5 版改相依 MimeKit.Core 而不再相依 BouncyCastle（0.10.55 曾刻意不升，這次升） |
| Markdig | 1.6.0 | 1.7.1 | 只有修正與效能改進 |
| QRCoder | 1.9.0 | 1.10.0 | 含 Reed–Solomon 糾錯碼不完整的修正 |
| System.Security.Cryptography.Pkcs | 由 MimeKit 4 帶入的較新版蓋過 | 11.0.1（`MyProject.Tests` 直接參考） | PDFsharp-MigraDoc 6.2.4 相依 Pkcs 8.0.1（GHSA-846f-f764-76mx、GHSA-2fmv-rv2c-59x7）。`MyProject.Web` 不受影響：ASP.NET Core 共用框架內建 Pkcs，在 Web 參考反而報 NU1510 |
| PDFsharp-MigraDoc | 6.2.4 | 不變 | 6.5 起改為 AGPL 或商業授權 |
| AntDesign | 1.6.3-dotnet11.rc3 | 不變 | 沒有更新的 .NET 11 版 |
| Microsoft.Bcl.Cryptography 覆蓋 | 11.0.1 | 不變 | IdentityModel 最新 8.25.0 仍相依有弱點的 10.0.2 |
| 其餘 24 個套件、SDK 11.0.101、執行環境 11.0.1 | — | 不變 | 已是最新 |
| 本機 dotnet-ef 全域工具 | 11.0.0 | 11.0.1 | 只改這台電腦；`dotnet ef migrations list` 列得出全部 46 個 migration |

解析結果（`dotnet list package --include-transitive`）：AccessDatas、Business、Web、Tests 都是 SQLite 3.55.0；Web 與 Tests 是 MailKit 5.1.1、MimeKit.Core 5.1.1、Markdig 1.7.1、QRCoder 1.10.0；Web.Client 是 Markdig 1.7.1；Tests 是 Pkcs 11.0.1。

---

## A.2 品質關卡

`pwsh ./scripts/Invoke-QualityGate.ps1`：

| | 基準 | 新版 |
|---|---|---|
| 結果 | 通過 | 通過 |
| 測試 | 3,914 個全部通過 | 3,914 個全部通過 |
| 總耗時 | 406 秒（建置 78.7、格式 88.7、測試 216.7、弱點 14.1） | 351 秒（建置 52.8、格式 72.3、測試 204.9、弱點 14.9） |

耗時只供參考：兩邊是先後執行，第二次有建置快取。

---

## A.3 實機回歸

| 項目 | 基準 | 新版 |
|---|---|---|
| `Invoke-E2ERegression.ps1 -All`（20 支） | 515 項、0 失敗、23 分 22 秒 | 515 項、0 失敗、23 分 30 秒 |
| 真實 AI：system-reports | 16 項通過（2:02） | 16 項通過（2:04） |
| 真實 AI：m06-ai | 9 項通過（1:34） | 9 項通過（1:38） |
| 真實 AI：m08-agents | 39 項通過（3:05） | 39 項通過（3:04） |
| jitless（http＋區網 IP 的發佈版，Edge 一般與關掉 JIT） | 兩種模式都開到登入頁、例外接得到、重新整理正常 | 同左 |
| m11-split（雙站台：發佈版前端＋`static-site.mjs`＋API 主機） | 6 項＋煙霧 35 項通過 | 6 項＋煙霧 35 項通過 |
| m11-split hosted（同站台） | 39 項通過 | 39 項通過 |
| m12-pwa（雙站台） | 7 項中 6 項通過、W6 失敗 | 7 項中 6 項通過、W6 失敗（同基準） |

W6 兩邊失敗的內容一樣：英文瀏覽器下專案清單第一列是「E2E 專案丙 2026-12-31 已完成 …」，只有日期欄，腳本要找「yyyy-MM-dd HH:mm」所以判定失敗。日期本身是全站的 ISO 格式、沒有上午／下午或 AM／PM，畫面行為正確；是腳本檢查的欄位跟目前畫面不符，不是升級造成的。

---

## A.4 SQLite 3.55.0

### 原生檔與執行時版本

| 項目 | 3.53.4（基準） | 3.55.0（新版） |
|---|---|---|
| `e_sqlite3.dll`（win-x64）雜湊前 16 碼 | `6ad8e149f8ce3ed3` | `5b003f2bda18edbf` |
| `libe_sqlite3.so`（linux-x64）雜湊前 16 碼 | `eddcd4aa561d5b8f` | `e8eaf212bd44a19d` |
| `sqlite_source_id()` | `2026-07-24 19:02:57 bf7c7f30…` | `2026-12-07 14:18:39 c63252be…` |

Web 與 Tests 的建置輸出、發佈輸出裡的 `e_sqlite3.dll` 都是 3.55.0 那一份。編譯選項只差三項：編譯器版本（msvc-1951 → 1952）、`MAX_MMAP_SIZE`（0x7fff0000 → 0x1000000000，`DEFAULT_MMAP_SIZE=0`，沒有用到 mmap，不受影響）、新增 `MAX_SCHEMA=10000000`；其餘 50 項相同。

### 資料庫

| 情境 | 做法 | 結果 |
|---|---|---|
| 新版建立全新資料庫 | 跑全部 migration、設 WAL | 46 個 migration、0 待套用；`integrity_check`、`quick_check`、`foreign_key_check` 都是 ok；EF 讀寫 33 個實體都正常 |
| B5 舊資料庫 → 新版 | 基準版效能量測留下的資料庫（2,000 筆專案、300 個分類、跑過瀏覽與寫入）的副本：兩版工具都做完整性檢查，新版主機開啟後跑 smoke-routes、m03-crud、m04-projects，再檢查一次 | 開啟前後都是 ok（35 張表）；smoke-routes 通過；m03-crud 的 C1、C2 與 m04-projects 的 P1～P7（新增、修改、停用、刪除、還原、永久刪除、重名、附件限制）通過，之後的步驟逾時（見下方說明） |
| B6 舊版備份 → 新版還原 | 基準主機以 `/api/v1/backups/run` 產生備份，新版 `scripts/Restore-Backup.ps1` 還原到全新資料夾，完整性檢查後開站跑 smoke-routes | 備份成功（166 KB）；還原結束代碼 0；完整性檢查 ok；新版主機開站、smoke-routes 通過 |
| B7 新版資料庫 → 退回舊版 | 新版效能量測留下的資料庫副本，基準版工具讀寫、基準主機跑 smoke-routes、m03-crud，再檢查一次 | 3.53.4 開啟前後都是 ok；EF 讀寫 33 個實體正常；smoke-routes 通過；m03-crud 的 C1、C2 通過，之後的步驟逾時（同 B5） |
| 同時讀寫 | 4 個連線寫、4 個連線讀（WAL、與網站相同的連線字串），各 5 輪 × 3 次 | 「資料庫忙碌」錯誤兩版都是 0 次；總時間相同（2,432 毫秒） |

B5、B7 的逾時兩個方向都一樣：演練用的是效能量測的資料庫（多了 300 個分類與 2,000 筆專案），m03-crud、m04-projects 要找的「E2E 軟體」「E2E 專案乙」不在清單第一頁，等不到那一列的「修改」按鈕。這兩支腳本預設在全新的資料庫上跑（`-All` 回歸兩版都通過），跟 SQLite 版本無關；逾時之前的寫入流程在舊資料庫上都成功。

---

## A.5 MailKit 5.1.1

### 寄信情境與重試判定（直接呼叫 `SmtpEmailSender` 與 `EmailFailureClassifier`）

| 情境 | 結果（兩版相同） | 要不要重試 |
|---|---|---|
| 正確帳密 | 寄出 | — |
| 密碼錯 | `AuthenticationException` | 不重試 |
| 伺服器沒開 | `SocketException` | 重試 |
| 伺服器不回應 | `TimeoutException` | 重試 |
| 打招呼回 421 | `SmtpCommandException` | 重試 |
| 收件者回 550 | `SmtpCommandException` | 不重試 |
| 收件者回 451 | `SmtpCommandException` | 重試 |
| 伺服器回亂碼 | `SmtpProtocolException` | 重試 |
| 收件者沒有網域（`admin`） | 舊版寄出、**新版 `ParseException`** | 新版不重試 |

故障伺服器由暫存資料夾的 Node 程式模擬；正確與密碼錯的情境用 smtp4dev 3.15.0（要求登入、只接受指定帳密）。

沒有網域的位址：網站的使用者資料、寄信設定、測試信都先經 `MailAddress.TryCreate` 檢查，`admin` 這種位址在存檔時就被擋下，進不到 MailKit。另外比對了 20 個特殊位址（含中文網域、引號、IP 網域等），凡是通過 .NET 檢查的新版都能解析；唯一另一個差異是 punycode 網域的 `.Address` 屬性舊版會轉成 Unicode、新版保留 ASCII，網站沒有讀這個屬性。

### 網站實際經 SMTP 寄信（smtp4dev）

兩版網站都改成經 SMTP（帶帳號密碼）寄到 smtp4dev：

| 步驟 | 基準 | 新版 |
|---|---|---|
| S1 系統健康的「寄信服務」（真的連線＋登入） | 綠燈（39 毫秒） | 綠燈（45 毫秒） |
| S2 寄測試信（同步寄出） | 收到 | 收到 |
| S3 產生日報並寄給管理員（經寄信佇列、附 PDF） | 收到，佇列狀態 Sent、1 次 | 收到，佇列狀態 Sent、1 次 |

取回原始信件逐項比對：標頭順序、寄件者、收件者、主旨、MIME 結構（`multipart/mixed` → `multipart/alternative` 的 text／html ＋ PDF 附件）、傳輸編碼與字元集都相同；文字與 HTML 內容把報告編號與時間換成固定值後完全相同。PDF 附件大小差 1 KB，取出文字比對，差異是報告內容本身（系統版本號、執行當下的日誌與例外資料夾大小），PDFsharp 兩邊都是 6.2.4。

### TLS

MailKit 5.1.1 對公開 SMTP 主機**只連線、不登入、不寄信**：smtp.gmail.com 465（SslOnConnect）、587（StartTls）與 smtp.office365.com 587（StartTls），兩版都成功，都是 TLS 1.3、`TLS_AES_256_GCM_SHA384`。

---

## A.6 Markdig 1.7.1 與 QRCoder 1.10.0

### Markdig

用網站實際的兩個轉換器（操作說明 `HelpMarkdownRenderer`、AI 報告 `AiMarkdownRenderer`）把 26 份操作說明與全部 `docs/` 文件（共 410 份）各轉一次，820 份輸出中只有 2 份不同，都是 `docs/architecture/開發慣例與限制速查.md`：

- 原因：「117. 」的清單項目下面，有幾行 `- ` 只縮排 4 格。這個清單項目的內容從第 5 欄開始，縮排 4 格不夠，依 CommonMark 規範是前一段落的延續（lazy continuation），不是子清單。
- 參考實作 commonmark.js 與 markdown-it 的結果都和 Markdig 1.7.1 相同；1.6.0 不符合規範，還把子項黏在一起。所以這是修正，不是退步。
- 速查表原文的縮排本來就不足，在 GitHub 上也會照新版的方式顯示；修正縮排記到待整理清單。

### QRCoder

兩步驟驗證的 QR 碼（`QrCodeImage`：PngByteQRCode、ECC Q、每模組 6 像素）以 300 組 otpauth 網址比對：

- 模組矩陣 300 組完全相同（版本 v8～v13 都有涵蓋）。
- PNG 解碼後逐像素比對 300 組完全相同。
- PNG 檔案總大小 342,057 → 355,203 位元組（+3.8%），格式同為 414 像素、1 位元灰階，差在 PNG 壓縮。

---

## A.7 效能

### 整站（發佈版）

量法：`scripts/e2e/perf.mjs`，`Start-E2EHost.ps1 -Published`，`PERF_SEED=1`（2,000 筆專案、300 個分類）、`PERF_RUNS=7`（每項 7 次取中位數）；依基準、新版交替各跑 5 輪，表中是 5 輪的平均。

| 項目 | 基準 | 新版 | 差異 |
|---|---|---|---|
| 第一次開啟（無快取） | 1,658 毫秒 | 1,687 毫秒 | +1.8% |
| 第一次開啟的傳輸量 | 7,054 KB | 7,055 KB | +0.0% |
| 第一次開啟的請求數 | 99 個 | 99 個 | 0 |
| 再次開啟（有快取） | 1,458 毫秒 | 1,459 毫秒 | +0.0% |
| 伺服器記憶體 | 361 MB | 362 MB | +0.3% |
| 瀏覽器 WebAssembly 記憶體 | 286 MB | 286 MB | 0 |

| 畫面（前端換頁到 API 全部完成，毫秒） | 基準 | 新版 | 差異 |
|---|---|---|---|
| `/App` | 118 | 129 | +9.2% |
| `/Profile` | 75 | 75 | -0.8% |
| `/projects` | 591 | 616 | +4.2% |
| `/categories` | 380 | 378 | -0.7% |
| `/teams` | 122 | 125 | +3.0% |
| `/myusers` | 168 | 173 | +2.7% |
| `/roleviews` | 156 | 159 | +1.4% |
| `/audit-logs` | 299 | 305 | +2.1% |
| `/email-logs` | 140 | 132 | -6.0% |
| `/logs` | 215 | 219 | +2.1% |
| `/log-level-setting` | 81 | 85 | +4.9% |
| `/system-exceptions` | 157 | 156 | -0.8% |
| `/ai-call-logs` | 182 | 196 | +7.6% |
| `/token-usage` | 196 | 205 | +4.6% |
| `/prompt-templates` | 92 | 93 | +0.2% |
| `/system-health` | 1,311 | 1,381 | +5.4% |
| `/database-usage` | 188 | 188 | -0.2% |
| `/scheduled-jobs` | 174 | 165 | -5.0% |
| `/backups` | 90 | 88 | -2.2% |
| `/data-retention` | 287 | 273 | -5.0% |
| `/system-parameters` | 490 | 494 | +0.9% |
| `/announcements` | 86 | 92 | +6.5% |
| `/admin-assistant` | 57 | 57 | 0 |
| `/system-reports` | 128 | 127 | -0.8% |

換頁沒有任何一項慢 10% 以上（第一次只跑 2 輪時，`/App`、`/log-level-setting`、`/system-parameters` 曾超過 10%，加到 5 輪後回到 10% 以內，是機器波動）。

`perf.mjs` 的主要 API 只有 5～20 毫秒、以整數毫秒計時，5 輪裡有 7 支差 1～2 毫秒就超過 10%。依計畫單獨重量：同一份資料庫，發佈版主機依舊、新交替各 3 次，每支 API 暖身 20 次後連打 300 次（存檔 100 次），瀏覽器內以小數毫秒計時：

| API | 基準（中位數） | 新版（中位數） | 差異 |
|---|---|---|---|
| 分類查詢（關鍵字） | 9.37 毫秒 | 9.13 毫秒 | -2.5% |
| 專案查詢 | 10.62 毫秒 | 10.33 毫秒 | -2.7% |
| 專案查詢（每頁 200） | 15.83 毫秒 | 15.22 毫秒 | -3.9% |
| 專案查詢（第 50 頁） | 11.28 毫秒 | 10.90 毫秒 | -3.4% |
| 使用者查詢 | 5.63 毫秒 | 5.43 毫秒 | -3.6% |
| 稽核紀錄查詢 | 5.33 毫秒 | 5.03 毫秒 | -5.6% |
| 目前使用者 | 4.23 毫秒 | 4.27 毫秒 | +0.8% |
| 首頁儀表板 | 4.03 毫秒 | 4.40 毫秒 | +9.1%（0.37 毫秒） |
| 分類新增 | 13.53 毫秒 | 13.55 毫秒 | +0.1% |
| 分類修改 | 14.10 毫秒 | 14.02 毫秒 | -0.6% |

重量後沒有任何一支慢 10% 以上，原本標出的差異是整數毫秒的量測誤差。

### 套件單獨量測

同一份程式分別帶舊、新套件，Release 建置，依舊、新交替各執行 3 次，表中是所有輪次的中位數。

| 項目 | 基準 | 新版 | 差異 |
|---|---|---|---|
| SQLite 交易內寫入 10 萬筆 | 491 毫秒 | 503 毫秒 | +2.4% |
| SQLite 建立索引（含部分索引） | 206 毫秒 | 212 毫秒 | +2.9% |
| SQLite 主鍵查詢 2 萬次 | 106 毫秒 | 106 毫秒 | 0 |
| SQLite 索引查詢 2,000 次 | 231 毫秒 | 227 毫秒 | -1.7% |
| SQLite 部分索引查詢 200 次 | 177 毫秒 | 176 毫秒 | -0.6% |
| SQLite LIKE 全表掃描 20 次 | 594 毫秒 | 583 毫秒 | -1.9% |
| SQLite JOIN 彙總 20 次 | 2,473 毫秒 | 2,375 毫秒 | -4.0% |
| SQLite JSON 函式 10 次 | 785 毫秒 | 737 毫秒 | -6.1% |
| SQLite 無索引排序分頁 30 次 | 2,961 毫秒 | 2,766 毫秒 | -6.6% |
| SQLite 交易內逐筆更新 2 萬筆 | 195 毫秒 | 169 毫秒 | -13.3% |
| SQLite 逐筆自動提交寫入 1,000 筆 | 2,058 毫秒 | 2,066 毫秒 | +0.4% |
| SQLite `integrity_check` | 214 毫秒 | 217 毫秒 | +1.4% |
| SQLite `quick_check` | 49 毫秒 | 49 毫秒 | 0 |
| SQLite 備份 API | 188 毫秒 | 194 毫秒 | +3.2% |
| SQLite 同時讀寫（4 寫 4 讀） | 2,432 毫秒 | 2,432 毫秒 | 0（忙碌錯誤都是 0 次） |
| Markdig 操作說明轉換（全部 ×10） | 1,055 毫秒 | 962 毫秒 | -8.8% |
| Markdig AI 報告轉換（全部 ×10） | 829 毫秒 | 818 毫秒 | -1.3% |
| QRCoder 產生 300 組 | 314 毫秒 | 157 毫秒 | -50.0% |
| MailKit 寄 20 封（各自連線＋登入、附 1 MB） | 21,348 毫秒 | 21,529 毫秒 | +0.8% |

### 發佈輸出

| 項目 | 基準 | 新版 |
|---|---|---|
| 發佈資料夾 | 185.2 MB、1,004 個檔案 | 180.8 MB、1,001 個檔案（少了 `BouncyCastle.Cryptography.dll` 5.2 MB） |
| 前端 `.wasm` | 15,500,153 位元組 | 15,503,737 位元組（Markdig +3 KB） |
| 前端 `.wasm.br`（實際下載） | 4,236,181 位元組 | 4,236,977 位元組（+0.8 KB） |

---

## 限制

- 這台電腦沒有 Docker 與 WSL，Linux 版原生檔 `libe_sqlite3.so` 只確認是 3.55.0 套件裡的那一份（雜湊），沒有在 Linux 實際執行。
- TLS 只對公開主機連線與交握，沒有用真實帳號登入寄信（不送出任何帳號或個人資料）。
