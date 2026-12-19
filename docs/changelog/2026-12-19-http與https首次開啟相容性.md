# 用 http 或 https、第一次開都不會失敗（0.10.77 → 0.10.78）

- 日期：2026/12/19
- 版本：0.10.77 → 0.10.78
- 起因：用本腳手架建立的系統（ClinicalHub）有使用者**第一次用自己電腦的瀏覽器開**部署好的網站就打不開。比對 ClinicalHub 最近 14 天的修改（1.0.20、1.0.26 與連線事件紀錄），本腳手架有同樣的問題，另外找出兩個同類風險。目標：同站台部署時，使用者用 `http://` 或 `https://` 開都能開，不因使用者電腦的環境或有沒有 SSL 憑證而第一次就失敗。

## 原因

| 問題 | 本腳手架在 0.10.77 的狀況 |
|---|---|
| Edge 的「增強您在網路上的安全性」預設套用在**不常去的網站**（第一次開系統的電腦最常遇到），會關掉 JIT，WebAssembly 改用直譯器；.NET 11 預設的 WASM 例外處理（exnref）直譯器不支援，停在「正在載入… 100%」 | 0.10.61 只做到載入卡片顯示原因、請使用者自己關掉安全性（ClinicalHub 1.0.20 那一步），沒有 ClinicalHub 1.0.26 的真正修正 |
| 同一個站台同時有 http 與 https 繫結時，`UseHttpsRedirection` 一律把 http 轉 https、非開發環境一律 `UseHsts` | https 憑證自簽、過期或名稱不符時，用 http 開的人被轉到憑證錯誤頁；HSTS 生效後錯誤頁還不能點「繼續前往」 |
| `index.html` 的 `<head>` 從 `fonts.googleapis.com` 載入 Material Icons | 不能連外網、防火牆又直接丟棄封包時，第一次開頁卡到連線逾時，圖示也不見 |

已經處理過、不必再改的：http（非 localhost）沒有 `crypto.subtle`（0.10.31 `js/insecure-context-crypto.js`）、剪貼簿退回寫法、Service Worker 只在安全內容註冊。ClinicalHub 的 Mac Safari 以 http＋IP 打不開事件原因未確定、沒有改程式，只移植排查方法。

## 使用者決定

- 只支援**同站台**用 http；雙站台的 Production 仍要求 `ClientSettings:BaseUrl` 是 https（不改）。
- 自動轉 https 改由設定控制、**預設不轉**；HSTS 跟同一個開關。
- Material Icons 字型改成自帶，取 Google Fonts 目前最新的 classic 版本，**5 種樣式全部帶**。
- 一併移植連線問題排查手冊、部署清單補 http／https 說明。

## 變更

- **前端建置不要求 WASM 例外處理**（移植 ClinicalHub 1.0.26）：`MyProject.Web.Client.csproj` 加 `WasmEnableExceptionHandling=false`（例外改由 JavaScript 處理，C# `try/catch` 照常運作）、`WasmEnableSIMD=true`（明確保留 SIMD）。使用者不必關閉 Edge 的增強安全性。
  - 載入卡片的 `.app-loading-jitless` 改成「這個瀏覽器無法執行系統程式。請更新至 64 位元最新版 Edge 或 Chrome，再重新整理；仍無法開啟請聯絡系統管理員。」（只剩舊版執行環境或不支援的瀏覽器會看到）；`js/app-start.js` 的監聽保留。
  - 新增 `scripts/e2e/jitless.mjs`：以 http＋非 loopback 的 IP 開發佈版，一般模式與 `--js-flags=--jitless --wasm-jitless`（模擬增強安全性）都要開到登入頁、managed 例外要被捕捉、重新整理沒有錯誤。
- **自動轉 https 與 HSTS 改由設定控制**：`SecuritySettings.RedirectToHttps`（`appsettings.json` 與 `appsettings.Production.json` 都是 `false`）。`false` 時 `Program.cs` 不呼叫 `UseHttpsRedirection`、也不呼叫 `UseHsts`；`true` 時等同 0.10.77 以前非開發環境的行為。
- **Material Icons 字型自帶**：`wwwroot/lib/material-icons/`（Material Icons v145、Outlined v110、Round v109、Sharp v110、Two Tone v113 的 woff2，`material-icons.css`，Apache-2.0 的 `LICENSE.txt`）；`index.html` 改引用本地 CSS（位置不變，仍在 `theme.css` 之後）；CSP（`FrontendContentSecurityPolicy` 與靜態站 `web.config`）的 `style-src`、`font-src` 拿掉 Google 來源，只剩 `'self'`。字型同來源、進 PWA 資產清單，離線也有圖示（以前離線顯示成文字）。
- **測試**：`LoadingAndStatusPageTests` 改為 `LoadingCard_WhenWasmExceptionHandlingIsUnsupported_ShouldExplainHowToGetHelp`，新增 `ClientProject_ShouldNotRequireWasmExceptionHandling`；新增 `HttpsRedirectionSettingTests`（關閉時 http 不轉址、https 不送 HSTS；開啟時 http 307 轉 https、https 帶 HSTS）；`SameSiteHostTests` 的 CSP 斷言改成不含 Google 來源；`ThemeConventionTests` 的樣式表順序改成本地 CSS。
- **文件**：新增[連線問題排查手冊](../operations/連線問題排查手冊.md)（改寫自 ClinicalHub，去掉院內資訊）；[正式部署與安全檢查清單](../operations/正式部署與安全檢查清單.md)新增「http 與 https」一節（`RedirectToHttps`、用 IP 開時的 `AllowedHosts` 與 IIS 繫結、`wasm-tools`、Safari、雙站台仍須 https、驗收方式），Edge 增強安全性與離線圖示改寫；[開發慣例與限制速查](../architecture/開發慣例與限制速查.md)第 168 點更新、新增第 186 點，§6.1 與已知限制表同步；[日誌與設定檔說明](../operations/日誌與設定檔說明.md)、[腳手架開發指引](../guides/腳手架開發指引.md)、[VS Code 指南](../guides/VS%20Code%20開發環境與新專案上手指南.md)、[架構總覽](../architecture/架構總覽.md)、[新手完整操作指南](../guides/新手完整操作指南.md) 13.1、`readme.md`、`.vscode/launch.json` 註解、`scripts/e2e/README.md`、`CLAUDE.md`／`AGENTS.md`。

## 發佈注意

- **建置機**要安裝 `dotnet workload install wasm-tools`（沒裝會建置失敗）；每次建置會重新連結 WASM 執行環境（輸出出現 `Linking with emcc`，第一次較久）。部署主機不需要。
- 要**整份**重新發佈（含 `_framework` 與資產清單），不能只換伺服器的 DLL 或 `index.html`；發佈輸出要有 `wwwroot/lib/material-icons/`。
- 發佈出現「前端檔名指紋對不上」的偶發問題已在 0.10.79 修正（[路徑大小寫不同也能發佈](2026-12-19-路徑大小寫不同也能發佈.md)）。
- 已經依賴「http 自動轉 https」的部署，升級後要在 `appsettings.Production.json` 把 `Security:RedirectToHttps` 設成 `true`（確認憑證有效）。
- JavaScript 例外處理可能增加一點執行成本，實際操作效能請在使用者的電腦評估。

## 退版

沒有資料庫結構或 migration 變更，可以退回 0.10.77：暫停站台、切回 0.10.77 的完整發佈輸出（保留外部資料目錄、資料庫、上傳檔案與金鑰），再啟動驗收；不能只退單一 DLL 或混用兩版前端。退回後會恢復 Edge 增強安全性下開不起來、http 一律轉 https 與外部字型的行為。用 https 部署（有 Service Worker）時，使用者要按「立即更新」或關閉該站全部分頁後重開，才會載入退回版本的前端。

## 驗證

- `pwsh ./scripts/Invoke-QualityGate.ps1` 全部通過：建置 0 警告、格式、3,913 項測試（0 失敗、0 略過）、覆蓋率門檻、文件編碼、CRUD 錨點、弱點掃描。
- **jitless 實測**（發佈版，Production 設定，`http://172.16.0.4:8095`，非 loopback、非安全內容）：
  - 修改**前**的發佈版：一般模式通過；關閉 JIT 模式重現 `This browser/engine doesn't support WASM exception handling`（證明腳本測得到這個問題）。
  - 修改**後**：Edge 一般模式與 `--jitless --wasm-jitless` 都通過（登入頁、managed 例外被捕捉、重新整理無錯誤）。
  - Chrome 沒有 WASM 直譯器，`--jitless` 下 `WebAssembly` 整個不存在（`This browser does not support WebAssembly.`），所以這個模式只能用 Edge 跑，已寫進腳本與 README。
- **http 與 https 同一台主機**（Production、`RedirectToHttps` 預設 `false`，http `:8095`＋https `:8096`，https 用名稱不符的開發憑證）：Edge 與 Chrome 在兩個網址都能登入、換到分類清單，沒有轉址、沒有 HSTS、沒有任何對外請求（含 Google Fonts），圖示由本地的 `Material Icons Outlined` 畫出（`document.fonts` 為 loaded）。https 下主控台的 `An SSL certificate error occurred when fetching the script.` 是 Service Worker 遇到無效憑證時不註冊，屬預期。
- **開關打開**（`Security__RedirectToHttps=true`）：http `/projects` 回 `307`、`Location: https://172.16.0.4:8096/projects`；https 回應帶 `Strict-Transport-Security: max-age=2592000`。
- **實機回歸**：改了前端執行環境的例外處理方式（影響每一個畫面）與外框的圖示字型，屬 CLAUDE.md 的「共用元件、外框與版面、SDK」類大範圍異動，所以跑 `pwsh ./scripts/Invoke-E2ERegression.ps1 -All`：**20 支全部通過**（515 項、0 失敗，23 分 51 秒）。
  - 另依 README 以雙站台單獨跑 `m12-pwa`（字型進 Service Worker 快取、靜態站 `web.config` 的 CSP 改了）：W1～W5、W7 與 35 路由煙霧測試通過（41 項）；**W6 失敗是既有問題**：0.10.75「版面精簡」拿掉專案清單的時間欄（只剩「結束日期」），W6 仍在第一列找 `yyyy-MM-dd HH:mm`，m12-pwa 從 0.10.75 起沒再跑過，與本次修改無關，未在本次處理。
  - 沒跑的：`m06-ai`、`m08-agents`、`system-reports` 要真的 AI 模型；`m11-split`、`static-site` 的 CSP 已由 `m12-pwa` 的雙站台流程與 `StaticSiteWebConfigTests` 涵蓋；`*-views`、`walkthrough` 只截圖；`perf` 是效能量測。
- **發佈時「前端檔名指紋對不上」**：終端機路徑的大小寫跟磁碟上不同（磁碟 `C:\Vulcan\GitHub`、終端機 `C:\Vulcan\Github`）時，品質關卡後直接 `dotnet publish` 會被發佈檢查擋下（「index.html 引用的 `_framework/dotnet.*.js` 不在發佈輸出裡」）。原因：NuGet 還原記下磁碟上的大小寫，同一個 `MyProject.Models` 因此有兩個路徑；本次的建置設定讓前端在發佈時重新連結 WASM 執行環境（.NET 另跑一次巢狀發佈），那一次用另一種大小寫把 `MyProject.Models` 又編譯一次，組件雜湊就和先前發佈的不同。對照（各自先關建置伺服器、跑完品質關卡）：未修改的 0.10.77 在不同大小寫下發佈成功；套用本次修改後，同樣大小寫發佈成功、不同大小寫發佈失敗；失敗後**再發佈一次成功**。發佈會被擋下、不會產出壞的網站，所以只在部署清單註明「再發佈一次或從大小寫正確的路徑執行」，未改發佈流程。**0.10.79 更正**：上述「NuGet 還原記下磁碟上的大小寫」不是真正原因；實際是 MSBuild 常駐工作節點的專案快取不分大小寫，已以關閉節點重用修正，見[路徑大小寫不同也能發佈](2026-12-19-路徑大小寫不同也能發佈.md)。
