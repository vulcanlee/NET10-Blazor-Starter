# 套件升級：SQLite 3.55.0、MailKit 5.1.1、Markdig 1.7.1、QRCoder 1.10.0（0.10.79 → 0.10.80）

- 日期：2026/12/20
- 版本：0.10.79 → 0.10.80
- 起因：使用者請 AI 確認 SQLite 3.55.0 已經有 .NET 用的 NuGet 套件。查證結果：官網與 NuGet 都在 2026/12/07 發布，但本專案經 EF Core 遞移帶入的仍是 3.53.4。使用者要求升級，並檢查其他套件能不能升到最新，再做最完整的測試，確認升級後正常運作、效能沒有變差。

## 使用者決定

- 2026/12/20：SQLite 升到 3.55.0；MailKit 一起升到 5.1.1；Markdig、QRCoder 升到最新；PDFsharp-MigraDoc 維持 6.2.4；寄信驗證用本機的假 SMTP 伺服器（smtp4dev）；本機 dotnet-ef 全域工具一起更新。
- 同一天另外調查 PDF 套件的替代品：要「不需要商業授權」又「使用人數多」。結論是只有 PDFsharp-MigraDoc 6.2.4 本身（MIT，6.2.4 一版就有 814 萬次下載）與無頭瀏覽器轉 PDF（`Microsoft.Playwright` 8,740 萬次、`PuppeteerSharp` 4,670 萬次，MIT，但伺服器要裝瀏覽器）。其他候選都不合適：
  - QuestPDF：年營收 100 萬美元以上要買商業授權。
  - iText：AGPL。
  - SkiaSharp：只能畫圖，沒有排版。
  - PdfSharpCore：舊版移植，已停止更新。
  - FossPDF 與其他新套件：使用人數太少。

  使用者決定**維持 6.2.4**。6.2.4 出現修不了的問題時，備案是 Playwright 把報告 HTML 轉成 PDF。

## 變更

- `src/MyProject/Directory.Packages.props`：
  - MailKit 4.18.2 → 5.1.1、Markdig 1.6.0 → 1.7.1、QRCoder 1.9.0 → 1.10.0。
  - 新增 `SQLite` 3.55.0 與 `System.Security.Cryptography.Pkcs` 11.0.1 兩筆，原因與移除條件寫在註解。
- `MyProject.AccessDatas.csproj` 直接參考 `SQLite`：EF Core 11.0.1 → `SQLitePCLRaw.bundle_e_sqlite3` 3.0.5 只要求 `SQLite >= 3.53.4`，NuGet 取最低符合版本，不直接參考就停在 3.53.4。這個參考會一路帶到 Business、Web、Tests。
- `MyProject.Tests.csproj` 直接參考 `System.Security.Cryptography.Pkcs` 11.0.1：
  - MailKit 5 改相依 `MimeKit.Core`，不再帶入 BouncyCastle，也不再帶入較新版的 Pkcs。
  - 因此 `PDFsharp-MigraDoc` 6.2.4 相依的 8.0.1（GHSA-2fmv-rv2c-59x7、GHSA-846f-f764-76mx）浮上來。
  - `MyProject.Web` 用的是 ASP.NET Core 共用框架內建的 Pkcs，在 Web 直接參考反而報 NU1510，所以加在 Tests。
- `MyProject.Web/Email/SmtpEmailSender.cs`：補 `using MailKit;`。MailKit 5 的 `Send`／`SendAsync` 改成擴充方法。
- 版本：0.10.79 → 0.10.80。
- 文件：
  - 新增 [套件升級測試報告](../migration/測試報告/套件升級-SQLite3.55與MailKit5.md)。
  - 速查表：第 116 點、套件段的弱點覆蓋第三例、新增 SQLite 固定版本說明、刻意不升的 PDF 調查結論。
  - 速查表第 117～187 點的子清單縮排從 4 格補到 5 格。原本只縮排 4 格，依 CommonMark 規範會被當成上一段的延續，不會顯示成子清單；Markdig 1.7.1 與 GitHub 都照規範處理。
  - CI-CD 與品質檢查：§4 開頭、§4.4、新增 §4.6。
  - 腳手架開發指引、寄信服務 PRD、readme 的套件版本。

## 行為差異

- **沒有網域的收件位址**（例如 `admin`）：MailKit 5 會丟 `ParseException`，判定為不重試；4.18.2 會照樣寄出。網站的使用者資料、寄信設定與測試信都先經 `MailAddress.TryCreate` 檢查，這種位址本來就存不進去，所以不受影響。
- punycode 網域的 `MailboxAddress.Address`：4.18.2 轉成 Unicode，5.1.1 保留 ASCII。網站沒有讀這個屬性。
- Markdig 1.7.1 照 CommonMark 處理縮排不足的子清單。26 份操作說明的輸出和 1.6.0 完全相同。
- QRCoder 1.10.0 產生的 QR 碼模組矩陣與像素和 1.9.0 完全相同，只有 PNG 壓縮後的大小略有不同。

## 驗證

完整結果見 [套件升級測試報告](../migration/測試報告/套件升級-SQLite3.55與MailKit5.md)。做法是用 `git worktree` 放一份升級前的 main 當基準，兩邊在同一台電腦逐項對照：

- 品質關卡：兩版都通過，3,914 個測試全部通過；八個專案都沒有弱點。
- 實機回歸 `-All`：兩版各 515 項，0 失敗。
- 真實 AI 的三支（system-reports、m06-ai、m08-agents）、jitless、m11-split（雙站台與 hosted）、m12-pwa：兩版結果相同。
- SQLite：執行時確認是 3.55.0。下面三個方向都做了完整性檢查，結果都是 ok，開站後 smoke-routes 也都通過：
  - 舊資料庫交給新版開啟。
  - 舊版產生的備份用新版還原。
  - 新版資料庫退回舊版開啟。
- MailKit：9 種寄信情境、重試判定、網站經 SMTP 實際寄出的信件（含 PDF 附件），以及 TLS（465、587），兩版都一致。
- 效能：發佈版整站兩版交替各 5 輪，API 兩版各重量 3 次、每次 300 次，套件也單獨量測，**沒有任何一項慢 10% 以上**。另外：
  - QRCoder 快一倍。
  - 發佈輸出少 4.4 MB，少掉的是 BouncyCastle。
- 本機 dotnet-ef 全域工具 11.0.0 → 11.0.1，`dotnet ef migrations list` 可以正常使用。

## 已知問題（兩版都一樣，不是升級造成）

- `scripts/e2e/m12-pwa.mjs` 的 W6 要找「日期＋時間」，但專案清單第一列只有日期欄，所以兩版都判定失敗。畫面上的日期格式其實是對的，要改的是腳本檢查的欄位。
- `m03-crud.mjs`、`m04-projects.mjs` 假設資料庫是全新的。在已經有大量資料的資料庫上跑，腳本自己建的那一列不在清單第一頁，會逾時。

## 退版

- 把 `Directory.Packages.props` 的四個版本改回去，再拿掉 `SQLite` 與 Pkcs 兩筆，以及 AccessDatas 與 Tests 的兩個參考。`SmtpEmailSender.cs` 的 `using MailKit;` 一起拿掉。
- 資料庫不用處理：3.53.4 開啟 3.55.0 建立的資料庫，讀寫都已實測正常。
