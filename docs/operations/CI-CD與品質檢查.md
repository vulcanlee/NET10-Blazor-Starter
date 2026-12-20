# CI-CD 與品質檢查

- 文件版本：1.25
- 文件狀態：已實作（本機品質關卡）
- 現行系統版本：0.10.80
- 首次實作版本：0.2.8
- 最後核對日期：2026/12/20

> ⚠️ **腳手架沒有 CI。** 原本的 GitHub Actions 工作流程已於 **2026-09-20** 移除，repo 根目錄沒有 `.github/` 資料夾。
> **沒有任何機制會自動擋下違規**，品質關卡全靠提交前在本機執行 `scripts/Invoke-QualityGate.ps1`（0.9.89 起，見 §1）。

---

## 1. 提交前跑一行品質關卡（0.9.89 起）

```powershell
pwsh ./scripts/Invoke-QualityGate.ps1          # 完整關卡，約 5 分鐘（0.10.34 實測：測試含覆蓋率約 3.5 分鐘、format 約 1 分鐘）
pwsh ./scripts/Invoke-QualityGate.ps1 -Quick   # 略過弱點掃描（不需連網），約少 10 秒
pwsh ./scripts/Test-CrudGenerator.ps1           # 不在關卡裡（數分鐘）：修改 CRUD 產生器或樣板後必跑（0.9.110 起），在暫存 worktree 產生三種模組並跑全部測試
pwsh ./scripts/Invoke-E2ERegression.ps1 -Scripts smoke-routes,…   # 不在關卡裡：實機回歸，每支各用一台全新主機、預設同時 3 支（要跑哪幾支見 scripts/e2e/README.md）
```

從任何目錄執行都可以（腳本以自己的位置找 repo 根目錄）。**全部通過（結束代碼 0）才提交。**
依序執行下列步驟，**遇到第一個失敗就停止**，結尾印出各步驟的結果與耗時，失敗時結束代碼為 1：

| # | 步驟 | 指令 | 擋什麼 |
|---|------|------|--------|
| 1 | Restore | `dotnet restore` | 套件還原失敗（腳本會把 `NUGET_HTTP_TIMEOUT_SECONDS` 設為 180，見 §4）|
| 2 | Build | `dotnet build --configuration Release --no-restore` | 編譯錯誤與**任何警告**（`TreatWarningsAsErrors`）|
| 3 | Format | `dotnet format --verify-no-changes --no-restore` | 格式不符 `.editorconfig`；改跑不帶旗標的 `dotnet format` 會自動修正 |
| 4 | Test | `dotnet test --configuration Release --no-build --collect:"XPlat Code Coverage" --settings src/MyProject/coverage.runsettings` | 約 3,900 個測試（0.10.75），含十多組慣例守門測試；同時蒐集覆蓋率（0.10.34 起），結果放在系統暫存資料夾的 `MyProject-QualityGate-Coverage` |
| 5 | Coverage | `scripts/Test-CoverageThreshold.ps1` | 伺服器端整體的行／分支覆蓋率，與權限、資料範圍、登入與 Token、稽核共 18 個安全關鍵檔案低於門檻（0.10.34 起，只防退步；見[測試指南 §4](../guides/測試指南.md)）|
| 6 | Docs encoding | `scripts/Test-DocsEncoding.ps1` | `docs/**/*.md` 與根目錄 `*.md` 沒有 BOM 或有亂碼（見 §3）|
| 7 | CRUD anchors | `scripts/New-CrudModule.ps1 -CheckAnchors`（一般、`-WithTeams`、`-AdminOnly` 三種，約 1～2 秒）| CRUD 產生器的登記錨點失效：被登記的檔案改了寫法，產生器下次使用時才會「找不到登記位置」（0.9.153 起；0.9.133 起壞了兩週才發現）。只檢查插得進去、不寫檔；產出的模組能否建置與通過測試仍要跑 `Test-CrudGenerator.ps1`。repo 沒有產生器時略過 |
| 8 | Vulnerability | 解析 `dotnet list package --vulnerable` 的輸出 | 不在允許清單中的套件弱點，以及已過時的允許清單（見 §4）。`-Quick` 時略過 |

**為什麼用 Release**：與部署產物一致；而且開發中的網站鎖住的是 Debug 的 `bin`，
用 Release 建置不會跟它搶檔案，網站開著也能跑關卡。

VS Code 使用者可執行 [`.vscode/tasks.json`](../../.vscode/tasks.json) 的 `quality-gate` 任務。
`build`／`test`／`format-check`／`docs-encoding` 四個任務保留給「只想單獨跑某一道」時使用（它們用 Debug 組態）。

### 1.1 選用：push 前自動執行

```powershell
pwsh ./scripts/Install-GitHooks.ps1             # 安裝 pre-push hook：每次 git push 先跑 -Quick 關卡
pwsh ./scripts/Install-GitHooks.ps1 -Uninstall  # 移除
```

- **不會自動安裝**：每次 push 都要等測試跑完，是否接受由你決定。臨時要跳過用 `git push --no-verify`。
- 已經有別的 pre-push hook 時拒絕覆寫（加 `-Force` 才覆寫）；`-Uninstall` 只會刪除本腳本裝的那一個。
- hooks 目錄以 `git rev-parse --git-path hooks` 取得，worktree 與自訂 `core.hooksPath` 都適用。

### 1.2 自建 CI 時

在任何 CI 平台上只要執行同一行指令即可，不用把關卡重寫成 YAML 步驟：
換平台時改的只有「怎麼呼叫這支腳本」。測試細節見 [測試指南](../guides/測試指南.md)。

> 品質關卡用 `--configuration Release`；VS Code 的單項任務則用預設 Debug 組態。兩者都會套用 `TreatWarningsAsErrors`。

---

## 2. 建置設定與品質防線（0.4.32 起）⚠️

品質關卡由四個檔案構成，**新增專案或升級套件時請一律改這裡，不要回頭寫進個別 `.csproj`**：

| 檔案 | 作用 |
|------|------|
| [`.editorconfig`](../../.editorconfig)（repo 根目錄）| 程式碼格式規則，供 `dotnet format` 與 IDE 依循；提交前以 `dotnet format --verify-no-changes` 檢查（§1）。 |
| [`src/MyProject/Directory.Build.props`](../../src/MyProject/Directory.Build.props) | 全方案共用建置屬性：`Nullable`、`ImplicitUsings`、**`TreatWarningsAsErrors`** 與唯一的警告豁免 `WarningsNotAsErrors`。 |
| [`src/MyProject/Directory.Packages.props`](../../src/MyProject/Directory.Packages.props) | Central Package Management：所有套件版本的單一來源。 |
| [`global.json`](../../global.json)（repo 根目錄）| 鎖定 .NET SDK 版本（0.10.14 起 `11.0.100` + `rollForward: latestFeature`；之前是 `10.0.400`）。 |

幾個要點：

- **`TreatWarningsAsErrors` = true**：專案長期維持 0 warning，此設定是為了鎖住這個成果、避免警告悄悄回流。
  需要豁免時請針對**單一規則碼**加 `NoWarn` 並註明原因與解除條件（比照 `Directory.Build.props` 裡 `WarningsNotAsErrors` 的註解寫法），**不要整包關閉**。
  注意它是 MSBuild 屬性，**不只影響編譯** —— NuGet restore 階段的 `NU****` 警告同樣會被升級為 error。
- **全方案唯一的警告豁免：`WarningsNotAsErrors` = `NU1900`**（0.4.47 起）。
  `NU1900` 是「**取不到**弱點資料」（NuGet Audit 連不上 nuget.org 弱點索引，逾時／限流／暫時性網路失敗），
  與「發現弱點」無關；被升級成 error 後，nuget.org 抖一下就會讓還原與建置失敗（當時的建置就因此中斷，見
  [changelog 0.4.47](../changelog/2026-08-27-CI還原NU1900失敗修正.md)）。
  用 `WarningsNotAsErrors` 而非 `NoWarn`，是為了讓警告仍印在 log 上、看得出是否常態性連不到來源。
  **真正代表發現弱點的 `NU1901`~`NU1904` 不在豁免清單，維持 error。**
- **單一檔案的豁免：`OPENAI001`**（0.9.149 起，只在 `MyProject.Web/Ai/AiAgentFactory.cs` 以 `#pragma warning disable` 關閉）。
  OpenAI .NET SDK 2.14 把 Responses API（`GetResponsesClient`、`CreateResponseOptions`）標為評估用，
  而 Agent 功能必須走 Responses（Azure `gpt-6.1-sol` 在 Chat Completions 上不能帶工具，見 [MAF AI 呼叫架構 §3](../architecture/MAF-AI呼叫架構.md)）。
  範圍刻意限縮在建立 agent 的那一個檔案，其他地方用到評估用 API 仍會建置失敗。**解除條件：SDK 拿掉 Responses 的 `[Experimental]` 標記後移除。**
- **各 `.csproj` 不再寫 `Nullable` / `ImplicitUsings` / 套件 `Version`**，只保留自己特有的設定
  （`TargetFramework`、`UserSecretsId`、`IsPackable` 等）。
- **`.editorconfig` 的定位是「描述現有慣例」**，不是引入新風格重新格式化整個 repo。
  因此刻意**不強制** namespace 宣告形式、`this.` 前綴、`var` 用法、檔案 BOM 與 using 排序
  —— 這些在專案中兩種寫法並存，強制會產生大量與需求無關的異動。

這些檔案在本機建置時就會生效；提交前的完整檢查見 §1。

---

## 3. 文件編碼檢查 ⚠️

`scripts/Test-DocsEncoding.ps1` 會**遞迴**掃描 `docs/` 下所有 `.md`，加上 repo 根目錄的 `*.md`（`readme.md`、`CLAUDE.md`、`AGENTS.md`，0.9.89 起），逐檔驗證：

- **必須含 UTF-8 BOM**（檔頭 `EF BB BF`），缺少即失敗。
- **不得含取代字元**（`U+FFFD`），出現代表編碼轉換時已產生亂碼。

> 注意：檔案移入子目錄後，此腳本以 `-Recurse` 涵蓋所有層級。以 PowerShell 建立／另存文件時請使用含 BOM 的 UTF-8（例如 `Set-Content -Encoding utf8BOM`），避免被擋下。編碼規定詳見 [維護規範 §3](維護規範.md)。

它是品質關卡（§1）的第 6 步，也可以單獨執行（從任何目錄都可以）：

```powershell
pwsh ./scripts/Test-DocsEncoding.ps1
```

只會印出失敗的檔案，最後一行是檢查的檔案總數。

---

## 4. 弱點掃描

`dotnet list package --vulnerable --include-transitive` 會列出含已知弱點的直接與遞移相依套件。發現弱點時應升級對應套件版本。

> 現況（0.9.89 起）：已納入本機品質關卡（§1 第 8 步），允許清單是 `scripts/Invoke-QualityGate.ps1` 的 `$allowedAdvisories`。

為降低 NuGet 來源偶發逾時造成的假失敗，品質關卡在開頭把 `NUGET_HTTP_TIMEOUT_SECONDS` 設為 180（你自己設定過就不覆蓋），涵蓋其後全部步驟。

⚠️ **這個指令找到弱點時仍然回傳 0。** 直接執行它等於沒有關卡（0.9.32 之前就是這樣，從來沒有擋下過任何東西）。
0.9.32 起改由 pwsh 解析輸出並比對**允許清單**：

| 情況 | 結果 |
|------|------|
| 出現不在允許清單中的諮詢 | ❌ 失敗 |
| 只出現允許清單中的諮詢 | ✅ 通過 |
| 允許清單中某筆**已不再出現**（上游修好了）| ❌ 失敗，要求你把它從清單與本文件移除 |

最後一列是刻意的：豁免只能是暫時的。清單在 `scripts/Invoke-QualityGate.ps1` 的 `$allowedAdvisories`，
0.9.164 起清單是**空的**：掃描到任何諮詢都會失敗（§4.1 的 SQLite 弱點已隨 EF Core 10.0.14 解決）。
**新增或移除清單項目時，本節與 §4.1 要一起改。**
比對用諮詢代號而非訊息文字 —— dotnet CLI 的輸出會隨執行環境語系改變。

核心邏輯如下（完整版見 `Invoke-QualityGate.ps1` 的 `Invoke-VulnerabilityScan`，它另外在擷取輸出時暫時把 `[Console]::OutputEncoding` 改成 UTF-8，避免繁中 Windows 上的中文訊息變亂碼）：

```powershell
$allowed = @()   # 0.9.164 起是空的
$output = dotnet list src/MyProject/MyProject.slnx package --vulnerable --include-transitive 2>&1 | Out-String
$found = [regex]::Matches($output, 'advisories/(?<id>[A-Za-z0-9-]+)') |
  ForEach-Object { $_.Groups['id'].Value } | Sort-Object -Unique
$unexpected = @($found | Where-Object { $allowed -notcontains $_ })   # 非空 → 失敗
$stale = @($allowed | Where-Object { $found -notcontains $_ })        # 非空 → 失敗（清單過時）
```

> 0.9.59 新增 `MailKit` 4.18.0（寄信服務，只加在 `MyProject.Web`），遞移帶入 `MimeKit` 4.18.0 與
> `BouncyCastle.Cryptography` 2.7.0。加入當下 `--vulnerable --include-transitive` 對這三個套件**沒有任何諮詢**，
> 允許清單不需變動。
> 2026-10-13 起 `MimeKit` 遞移帶入的 `System.Security.Cryptography.Pkcs` 10.0.0 出現弱點諮詢，
> 0.9.126 以直接參考修補版處理，允許清單仍不需變動（見 §4.3）；0.9.164 起 MimeKit 4.18.2 改相依修補版，直接參考已移除。
> 0.10.80 起 `MailKit` 5.1.1 改相依 `MimeKit.Core`，不再帶入 `BouncyCastle.Cryptography` 與較新的 Pkcs；`PDFsharp-MigraDoc` 帶入的舊版 Pkcs 因此露出來，處置見 §4.6。

它與 restore/build 階段的 `NU1903` 稽核警告仍是兩條獨立路徑。

### 4.1 已解決：CVE-2025-6965（0.9.164）

| 項目 | 內容 |
|------|------|
| 套件 | `SQLitePCLRaw.lib.e_sqlite3` 2.1.11（bundled SQLite < 3.50.2；受影響範圍 `<= 2.1.11`） |
| Advisory | [GHSA-2m69-gcr7-jv3q](https://github.com/advisories/GHSA-2m69-gcr7-jv3q) / CVE-2025-6965（High，CVSS 7.2） |
| 引入來源 | 由 `Microsoft.EntityFrameworkCore.Sqlite` **遞移**引入（EF Core Sqlite → Microsoft.Data.Sqlite.Core → SQLitePCLRaw.bundle_e_sqlite3 → lib.e_sqlite3） |
| 當時的處置 | 上游沒有修補版，以 `Directory.Build.props` 的 `NuGetAuditSuppress` 抑制 restore／build 的 `NU1903`，並列入品質關卡的允許清單（兩處缺一不可：`NuGetAuditSuppress` 不影響 `dotnet list package --vulnerable`） |
| 解決 | **升級 EF Core 10.0.5 → 10.0.14**，遞移帶入 `SQLitePCLRaw.*` 2.1.13，不在受影響範圍。`NuGetAuditSuppress` 與允許清單都已移除 |

### 4.2 已解決：GHSA-v5pm-xwqc-g5wc（0.4.32）

| 項目 | 內容 |
|------|------|
| 套件 | `Microsoft.OpenApi` 2.4.1（受影響範圍 `>= 2.0.0-preview.11, <= 2.7.4`，修補版 **2.7.5**）|
| Advisory | [GHSA-v5pm-xwqc-g5wc](https://github.com/advisories/GHSA-v5pm-xwqc-g5wc)（High）—— 循環 schema 參考可導致 OpenAPI 解析中止 |
| 引入來源 | 由 `Swashbuckle.AspNetCore` 10.1.5 → `Swashbuckle.AspNetCore.Swagger` **遞移**引入 |
| 處置 | **升級 `Swashbuckle.AspNetCore` 10.1.5 → 10.2.3**。10.2.1 起其相依改為 `Microsoft.OpenApi >= 2.7.5`，弱點自然消失，**不需要抑制、也不需要 pin 遞移套件** |

> 這是導入 `TreatWarningsAsErrors` 時才浮現的：該弱點以 `NU1903` 警告形式存在，
> 原本不會讓建置失敗，因此在 0.4.31 之前一直沒被注意到。

### 4.3 已解決：GHSA-2fmv-rv2c-59x7、GHSA-846f-f764-76mx（0.9.126）

| 項目 | 內容 |
|------|------|
| 套件 | `System.Security.Cryptography.Pkcs` 10.0.0（受影響範圍 `>= 10.0.0, <= 10.0.12`，修補版 **10.0.13**）|
| Advisory | [GHSA-2fmv-rv2c-59x7](https://github.com/advisories/GHSA-2fmv-rv2c-59x7)（中，CVE-2026-70162）、[GHSA-846f-f764-76mx](https://github.com/advisories/GHSA-846f-f764-76mx)（高，CVE-2026-84008）—— 兩則都是 .NET 阻斷服務（DoS），2026-10-13 發布 |
| 引入來源 | 由 `MailKit` 4.18.0 → `MimeKit` 4.18.0 **遞移**引入（`PDFsharp-MigraDoc` 6.2.4 也相依 8.0.1，但 NuGet 解析到最高的 10.0.0）|
| 症狀 | 還原時出現 `NU1902`／`NU1903`，被 `TreatWarningsAsErrors` 升級成 error，`MyProject.Web` 與參考它的 `MyProject.Tests` 都無法建置（VS 與 `dotnet build` 相同）|
| 為何不升級 MailKit | `MimeKit` 最新版 4.18.1 仍相依 Pkcs 10.0.0，升級沒有效果 |
| 處置 | 於 `Directory.Packages.props` 加 `System.Security.Cryptography.Pkcs` 10.0.13，並由 `MyProject.Web.csproj` **直接參考**覆蓋遞移版本（直接參考會流向 `MyProject.Tests`）。不啟用全域 `CentralPackageTransitivePinningEnabled`，避免影響其他遞移套件；不用抑制，因為已有修補版 |

**已移除（0.9.164）**：`MailKit` 4.18.2 → `MimeKit` 4.18.2 改相依 Pkcs 10.0.13，`Directory.Packages.props` 的 `PackageVersion` 與 `MyProject.Web.csproj` 的 `PackageReference` 都已拿掉。

### 4.4 刻意不升到最新版的套件（0.9.164）

0.9.164 把套件全部升到最新，只有下面兩個例外（`OpenAI` 已於 0.10.55 解除，見表格下方）。原因與升級條件也寫在 `Directory.Packages.props` 的註解；兩者都是**編譯通過、執行才出錯**，只有完整測試抓得到。

0.10.14 升級 .NET 11：ASP.NET Core／EF Core（含 Redis 快取）11.0.0、Swashbuckle.AspNetCore 11.0.1、bunit 2.15.2、NLog.Web.AspNetCore 6.3.0、Microsoft.NET.Test.Sdk 18.12.0；
AntDesign 改用預覽版 `1.6.3-dotnet11.rc3`（唯一替 net11.0 編譯的版本，正式版釋出後換掉）；沒有在用的 `Microsoft.AspNetCore.OpenApi` 移除。
刻意不變的：Agent Framework（`Microsoft.Agents.AI` ×2，0.10.22 起拿掉 Workflows）1.28、`Microsoft.Extensions.AI.OpenAI` 10.11、`OpenAI` 2.14（MAF 已是最新且綁 M.E.AI 10.11；這三個 0.10.55 已一起升級，見下方）、`PDFsharp-MigraDoc`、`ClosedXML`（授權原因）、`MailKit`（新版是主版號升級，另案評估）；`AutoMapper` 0.10.23 起已改為 Mapperly（15 版起改商業授權）。
完整理由見 [升級 .NET 11 測試報告 A.1](../migration/測試報告/升級NET11.md)。

| 套件 | 停在 | 不升的原因 | 什麼時候可以升 |
|------|------|------|------|
| `PDFsharp-MigraDoc` | 6.2.4（MIT） | 6.5.0 起授權改為 **AGPL-3.0 或商業授權**，程式必須呼叫 `PdfSharpLicense.SetAgplLicense()` 或載入商業授權碼，否則產生 PDF 時丟 `PdfSharpLicenseException`。AGPL 會要求公開衍生產品的原始碼 | 決定授權方式（購買商業授權，或接受 AGPL）之後 |
| ~~`OpenAI`~~ | ~~2.14.0~~（0.10.55 已解除） | 2.15.0 改了 `ResponsesClient.CreateResponseStreamingAsync` 的簽章；`Microsoft.Extensions.AI.OpenAI` 10.11.0 是對著 2.14 編譯的，執行時丟 `MissingMethodException`（MAF 1.28 也相依 2.14.0） | 已達成：`Microsoft.Extensions.AI.OpenAI` 11.1.0 與 MAF 1.29.0 都相依 2.15.0，0.10.55 四個一起升 |

0.10.55 另把 ASP.NET Core／EF Core（含 Redis 快取）升到 11.0.1、QRCoder 1.9.0、Microsoft.NET.Test.Sdk 18.13.0、coverlet.collector 10.1.1、xunit.runner.visualstudio 4.0.2；
`MailKit` 5.x（主版號升級，只多 IMAP 功能）與 `AntDesign`（還沒有 .NET 11 正式版）維持不變。見[變更紀錄](../changelog/2026-12-10-弱點修補與套件更新.md)。

0.10.80 升 `MailKit` 5.1.1（5.1.1 是安全修正版、4.x 停止維護、不再相依 BouncyCastle；程式只補 `using MailKit;`）、`Markdig` 1.7.1、`QRCoder` 1.10.0，並以直接參考把 SQLite 原生程式庫固定在 3.55.0（EF Core 只要求 `>= 3.53.4`，不直接參考就停在 3.53.4）。
`PDFsharp-MigraDoc` 仍停在 6.2.4：同一次調查了替代品，不需要商業授權又被大量使用的只有 6.2.4 本身與無頭瀏覽器轉 PDF（`Microsoft.Playwright`），使用者決定維持；6.2.4 出現修不了的問題時，備案是 Playwright 把報告 HTML 轉成 PDF。
兩版逐項對照的結果見 [套件升級測試報告](../migration/測試報告/套件升級-SQLite3.55與MailKit5.md)。

### 4.5 已解決：GHSA-jhxf-6qff-p2jg（0.10.55）

| 項目 | 內容 |
|------|------|
| 套件 | `Microsoft.Bcl.Cryptography` 10.0.2（受影響範圍 `>= 10.0.0, <= 10.0.15` 與 `11.0.0`，修補版 **10.0.16／11.0.1**；同一則諮詢也涵蓋 `System.Text.Json`、`System.Formats.Cbor` 與 .NET 執行環境 11.0.0） |
| Advisory | [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg) / CVE-2026-128145（High，CVSS 7.5）—— 特製的 JSON／CBOR 讓驗證耗盡 CPU，不需登入即可造成阻斷服務，2026-12-08 發布 |
| 引入來源 | `Microsoft.AspNetCore.Authentication.JwtBearer` → `Microsoft.IdentityModel.Protocols.OpenIdConnect` 8.19.2 → `Microsoft.IdentityModel.Tokens` **遞移**引入（`MyProject.Web` 與參考它的 `MyProject.Tests`） |
| 為何升主套件不夠 | JwtBearer 11.0.1 仍相依 IdentityModel 8.19.2；IdentityModel 最新 8.25.0 也仍相依 10.0.2 |
| 處置 | `Directory.Packages.props` 加 `Microsoft.Bcl.Cryptography` 11.0.1，由 `MyProject.Web.csproj` **直接參考**覆蓋（同 §4.3 的做法，不啟用全域 `CentralPackageTransitivePinningEnabled`）；同時把 ASP.NET Core／EF Core 升到 11.0.1。部署主機的執行環境也要升到 11.0.1 以上 |
| 移除條件 | IdentityModel 改相依 `>= 10.0.16` 或 `11.0.1` 之後，`PackageVersion` 與 `PackageReference` 一起拿掉 |

### 4.6 已解決：PDFsharp 帶入的 Pkcs 8.0.1（0.10.80）

| 項目 | 內容 |
|------|------|
| 套件 | `System.Security.Cryptography.Pkcs` 8.0.1（同 §4.3 的兩則諮詢 GHSA-2fmv-rv2c-59x7、GHSA-846f-f764-76mx） |
| 引入來源 | `PDFsharp-MigraDoc` 6.2.4 **遞移**引入。以前 `MailKit` 4 → `MimeKit` 4 帶入的較新版本把它蓋過；0.10.80 升 `MailKit` 5.1.1（改相依 `MimeKit.Core`）後露出來 |
| 受影響的專案 | 只有 `MyProject.Tests`。`MyProject.Web` 用的是 ASP.NET Core 共用框架內建的 Pkcs，在 Web 直接參考套件版反而報 `NU1510`（NuGet 會剪掉這個參考） |
| 處置 | `Directory.Packages.props` 加 `System.Security.Cryptography.Pkcs` 11.0.1，由 `MyProject.Tests.csproj` **直接參考**覆蓋 |
| 移除條件 | `PDFsharp-MigraDoc` 改相依 Pkcs `>= 8.0.2`（或不再相依）之後，`PackageVersion` 與 `PackageReference` 一起拿掉 |

---

## 5. 延伸閱讀

- [測試指南](../guides/測試指南.md) — 測試類別、本機執行與覆蓋率。
- [維護規範](維護規範.md) — 版本 bump、文件同步與 commit 前檢查清單。
- [正式部署與安全檢查清單](正式部署與安全檢查清單.md) — 上線前必查項目。
