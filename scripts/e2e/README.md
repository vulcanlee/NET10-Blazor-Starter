# 實機驗證腳本（scripts/e2e）

0.10.0 起（WASM 遷移 M1）。用真的瀏覽器操作真的網站，結果寫成 JSON 與截圖，供各里程碑的測試報告引用。
不在品質關卡裡（要先啟動網站、約需數分鐘）；改完程式後依下方「回歸要跑哪幾支」挑選執行。

## 準備（一次）

playwright-core 不放進 repo（避免 `node_modules` 被各種掃描讀到），裝在 repo 外的任一資料夾，瀏覽器用本機的 Chrome：

```powershell
mkdir $env:TEMP\pw; cd $env:TEMP\pw; npm init -y; npm install playwright-core
```

需要 Node.js 22.5 以上（用內建的 `node:sqlite` 唯讀查詢隔離資料庫）。

## 執行

**回歸一次跑多支（0.10.75 時加入，不升版）**：`scripts/Invoke-E2ERegression.ps1` 先建置一次，再同時跑多支（預設 3 支），每支各自啟動一台全新主機（不同的 https 連接埠，從 7201 往上找），跑完關掉；結果、日誌、截圖與隔離資料夾都在 `-OutRoot`（預設系統暫存下的 `myproject-e2e-regression-<時間>`），最後列出每支的通過與失敗數，任何一支失敗時結束代碼為 1。

```powershell
pwsh ./scripts/Invoke-E2ERegression.ps1 -Scripts smoke-routes,m02-shell   # 只跑相關的（見下方「回歸要跑哪幾支」）
pwsh ./scripts/Invoke-E2ERegression.ps1 -All                              # 全部（大範圍或高風險的異動）
pwsh ./scripts/Invoke-E2ERegression.ps1 -Scripts m09-auth -Parallel 1 -NoBuild   # 已建置過、一次一支
```

其他參數：`-Parallel` 同時跑幾支（1～8，預設 3；開太多會讓腳本因等待逾時而偶發失敗）、`-BasePort` 連接埠從哪個號碼往上找（預設 7201，不碰開發用的 7144）、`-OutRoot` 結果資料夾。每支的結果在 `-OutRoot` 底下：`<名稱>.log`（腳本輸出）、`<名稱>-host.log`（主機輸出）、`<名稱>-out\`（結果與截圖）、`<名稱>\`（隔離資料夾）。

`PLAYWRIGHT_CORE_DIR` 沒設時用「準備」裝的位置；`E2E_SUPPORT_PASSWORD` 沒設時自動產生一組，只交給子行程。網址、資料庫與輸出資料夾經環境變數只給各自的腳本行程，同時跑也不會互相蓋掉。

要自己一支一支跑（例如 M11、M12 這類要特殊主機的），照下面的步驟：

1. 以隔離資料夾啟動網站（全新資料庫；support 的暫時密碼會印在主控台）：

   ```powershell
   pwsh ./scripts/Start-E2EHost.ps1 -SupportPassword '<暫時密碼>'
   ```

2. 另開一個終端機執行情境：

   ```powershell
   $env:PLAYWRIGHT_CORE_DIR = "$env:TEMP\pw\node_modules\playwright-core"
   $env:E2E_SUPPORT_PASSWORD = '<同一組暫時密碼>'
   $env:E2E_DB_FILE = '<隔離資料夾>\DB\BackendDB.db'
   $env:E2E_OUT_DIR = '<放結果與截圖的資料夾>'
   node ./scripts/e2e/m01-tokens.mjs        # M1 情境＋全部路由煙霧測試
   node ./scripts/e2e/m02-shell.mjs         # M2 情境＋全部路由煙霧測試
   node ./scripts/e2e/m03-views.mjs server  # M3 外觀比對用的固定畫面（改版前後各跑一次，前綴不同）
   node ./scripts/e2e/m03-crud.mjs          # M3 情境＋全部路由煙霧測試（會先佈置 m03-views 的固定資料）
   node ./scripts/e2e/m04-views.mjs server  # M4 外觀比對用的固定畫面（改版前後各跑一次，前綴不同）
   node ./scripts/e2e/m04-projects.mjs      # M4 情境 P1～P18＋全部路由煙霧測試（會先佈置 m04-views 的固定資料）
   node ./scripts/e2e/m05-views.mjs server  # M5 外觀比對用的固定畫面（改版前後各跑一次，前綴不同）
   node ./scripts/e2e/m05-admin.mjs         # M5 情境 A1～A13＋全部路由煙霧測試（會先佈置 m05-views 的固定資料）
   node ./scripts/e2e/m06-views.mjs server  # M6 外觀比對用的固定畫面（改版前後各跑一次，前綴不同）
   node ./scripts/e2e/m06-ai.mjs            # M6 AI 情境 M6-A1～A9（真實模型，需要 AI 設定）
   node ./scripts/e2e/m06-ai.mjs quota      # M6 超過用量上限情境 M6-Q1（主機要另外啟動，見下方）
   node ./scripts/e2e/m06-ops.mjs           # M6 操作情境 M6-O1～O8＋全部路由煙霧測試
   node ./scripts/e2e/m07-views.mjs server  # M7 外觀比對用的固定畫面（改版前後各跑一次，前綴不同）
   node ./scripts/e2e/m07-ops.mjs           # M7 情境 M7-P1～P9＋全部路由煙霧測試（會先佈置 m07-views 的固定資料）
   node ./scripts/e2e/m08-views.mjs server  # M8 外觀比對用的固定畫面（改版前後各跑一次，前綴不同）
   node ./scripts/e2e/m08-agents.mjs        # M8 情境 M8-G6～G9（真實模型，需要 AI 設定）＋全部路由煙霧測試
   node ./scripts/e2e/m08-agents.mjs nopush # M8 關閉推播情境 M8-N1（主機要另外啟動，見下方）
   node ./scripts/e2e/m09-views.mjs server  # M9 外觀比對用的固定畫面（改版前後各跑一次，前綴不同）
   node ./scripts/e2e/m09-auth.mjs          # M9 純 Token 登入情境 M9-T1～T11＋全部路由煙霧測試
   node ./scripts/e2e/m10-no-server.mjs     # M10 沒有 Server 模式 N1～N4＋全部路由煙霧測試
   node ./scripts/e2e/m11-split.mjs         # M11 雙站台情境 S1～S7＋全部路由煙霧測試（前端與 API 分開啟動，見下方）
   node ./scripts/e2e/m11-split.mjs hosted  # M11 同站台版（API 主機直接提供前端）
   node ./scripts/e2e/m12-pwa.mjs           # M12 PWA 與離線 W1～W7＋全部路由煙霧測試（發佈版前端、雙站台，見下方）
   node ./scripts/e2e/walkthrough.mjs       # 最終巡檢：看得到的 Chrome 開遍畫面與主要對話窗並截圖（先設 $env:E2E_HEADED = '1'，見下方）
   node ./scripts/e2e/smoke-routes.mjs      # 只跑全部路由煙霧測試
   node ./scripts/e2e/browser-reports.mjs   # 前端錯誤與事件回報 B1～B8（0.10.36 起；讀隔離資料夾的資料庫與日誌檔）
   node ./scripts/e2e/client-diagnostics.mjs # 前端診斷記錄 D1～D6（0.10.37 起；會建一個一般帳號，讀隔離資料夾的資料庫與日誌檔）
   node ./scripts/e2e/system-reports.mjs    # 系統巡檢報告 R1～R16（0.10.39 起；0.10.77 起 R16 條件保留；0.10.40 起含下載 PDF 與信件附件；0.10.41 起 R10～R12 先備份一次再產生週報與季末月報、檢查立即產生的區間限制；0.10.42 起 R13～R15 在系統管理助理說「幫我巡一下系統」「幫我巡一下 M/D～M/D」與超過 31 天的區間，檢查 Custom／Assistant 報告、沒有核准窗、不寄信不通知、回覆下方的「查看報告」「下載 PDF」，**需要真的 AI 設定**；會產生昨天的日報，讀隔離資料夾的資料庫與 `Mails`）
   ```

| 環境變數 | 說明 |
|---|---|
| `PLAYWRIGHT_CORE_DIR` | playwright-core 套件資料夾（必填） |
| `E2E_SUPPORT_PASSWORD` | support 的暫時密碼（必填） |
| `E2E_DB_FILE` | 隔離資料庫檔案（情境腳本必填；煙霧測試不需要） |
| `E2E_OUT_DIR` | 結果與截圖的輸出資料夾，預設 `./e2e-out` |
| `E2E_BASE_URL` | 網站網址，預設 `https://localhost:7144`；雙站台時是前端靜態站的網址 |
| `E2E_API_URL` | API 主機網址（0.10.10 起）；沒設定＝與 `E2E_BASE_URL` 相同（同站台）。設定時 `common.mjs` 的 `callApi`、`apiJsonAsPageUser`、`pageAccessToken` 把 `/api/` 請求打到這裡（跨來源，實際經過 CORS） |
| `E2E_STATIC_ROOT` | 前端發佈根目錄（`web.config` 所在；0.10.11 起 `m12-pwa.mjs` 必填，W5 改裡面的檔案模擬部署新版） |
| `E2E_CHROME` | Chrome 執行檔，預設 `C:/Program Files/Google/Chrome/Application/chrome.exe` |
| `E2E_HEADED` | 設為 `1` 時顯示瀏覽器視窗 |
| `E2E_LOG_DIR` | 隔離主機的應用程式日誌資料夾；沒設定＝`E2E_DB_FILE` 往上兩層的 `logs\MyProject.Web`（`common.mjs` 的 `allLogText`） |
| `E2E_MAIL_DIR` | 寄出信件的資料夾；沒設定＝`E2E_DB_FILE` 往上兩層的 `Mails`（`system-reports.mjs`） |
| `E2E_EXCEPTION_DIR` | 例外堆疊檔的資料夾；沒設定＝`E2E_DB_FILE` 往上兩層的 `Exception`（`browser-reports.mjs`） |
| `E2E_CRUD_ROUTES` | `crud-generated.mjs` 要實跑的路由（逗號分隔），由 `Test-CrudGenerator.ps1` 設定 |
| `E2E_CPU_THROTTLE` | `ux-tooltips.mjs` 以 CDP 把 CPU 降速的倍數（例如 `4`） |
| `PERF_RUNS`、`PERF_SEED`、`PERF_LABEL` | `perf.mjs` 的量測次數、是否灌大量資料、結果檔名，見下方「檔案」 |

**M6 的 AI 情境（0.10.5 起）**：`m06-ai.mjs` 呼叫真實模型，`Start-E2EHost.ps1` 以 Development 執行，金鑰照常讀 User Secrets（腳本不碰金鑰）；沒有 AI 設定時這些情境會失敗。
`quota` 參數只跑「超過每人每日用量上限」，主機要以極低的上限啟動（同一個終端機先設環境變數再啟動，`Start-E2EHost.ps1` 會傳給網站）：

```powershell
$env:AiQuotaSettings__PerUserDailyTwd = '1'
pwsh ./scripts/Start-E2EHost.ps1 -SupportPassword '<暫時密碼>'
```

跑完記得關掉這個主機、清掉環境變數，再用一般主機跑其他情境。結果分別寫到 `E2E_OUT_DIR` 的 `m06-results.json`、`m06-quota-results.json`、`m06-ops-results.json`。

**M7 的備份檔（0.10.6 起）**：`m07-views.mjs` 在隔離資料夾底下的 `Backup` 目錄（`E2E_DB_FILE` 往上兩層，即 `Start-E2EHost.ps1` 設定的 `BackupPath`）放兩個空的 zip（`backup-20261101-090000.zip`、`backup-20261101-100000-2.zip`），並佈置三則固定公告與一般使用者 `e2e-m7-user`；同一個資料庫可以重跑。`m07-ops.mjs` 的立即備份會真的執行系統備份作業。結果寫到 `m07-results.json`。

**M8 的 Agent 與推播情境（0.10.7 起）**：`m08-agents.mjs` 呼叫真實模型（同 M6，金鑰照常讀 User Secrets），會產生測試專案、以排程觸發一次「系統巡檢日報」（0.10.39 起取代「系統管理助理巡檢」；最多等 10 分鐘），整體要跑好幾分鐘。真實模型常會先回問「請確認是否要修改？」才呼叫寫入工具，腳本遇到時會回答「確認」再等核准窗。
`nopush` 參數只跑「關閉推播仍可輪詢」（M8-N1：另一個瀏覽器的鈴鐺在 75 秒內由輪詢更新），主機要以關閉推播啟動：

```powershell
$env:NotificationSettings__PushEnabled = 'false'
pwsh ./scripts/Start-E2EHost.ps1 -SupportPassword '<暫時密碼>'
```

跑完記得關掉這個主機、清掉環境變數。結果分別寫到 `E2E_OUT_DIR` 的 `m08-results.json`、`m08-nopush-results.json`（一般模式另寫 `smoke-results.json`）。

**M9 的純 Token 登入情境（0.10.8 起）**：`m09-auth.mjs` 會佈置自己的測試帳號（鎖定、忘記密碼、必須改密碼、兩步驟驗證）；兩步驟驗證的驗證碼由腳本以 TOTP 算出，同一個 30 秒時間步只能用一次，所以中間會等下一個時間步（整體要跑好幾分鐘）。忘記密碼情境從隔離資料夾的 `Mails` 讀信件（`E2E_DB_FILE` 往上兩層）。M9-T11 只檢查登入頁的 Google 按鈕（有設定才顯示）：真的 Google 帳號無法自動化，代碼兌換流程由整合測試涵蓋。結果寫到 `m09-results.json` 與 `smoke-results.json`。

**M11 的獨立靜態站台情境（0.10.10 起）**：`m11-split.mjs` 預設以**雙站台**執行——前端是發佈後的靜態站（`dotnet publish src/MyProject/MyProject.Web.Client -c Release -o <資料夾> -p:StaticSiteApiOrigin=<API 主機來源>` 的輸出，`ApiBaseUrl` 與 web.config CSP 的 `connect-src` 由參數填好），要用依 web.config 規則提供檔案的伺服器提供（SPA 回退、`.br`、標頭與 CSP）。⚠️ M11 實機時這台的 IIS Express 連內建範本都讀不了設定檔而無法啟動，改用照 web.config 規則寫的 Node 模擬靜態站 `static-site.mjs`（`node scripts/e2e/static-site.mjs <前端發佈根目錄> 7145`；標頭與 CSP 取自發佈出來的 web.config）；web.config 的 IIS 規則本身靠 `StaticSiteWebConfigTests` 守門，上線前要在真的 IIS 驗證一次（見部署清單）。API 主機以 `Start-E2EHost.ps1` 啟動，啟動前在同一個終端機設 `$env:ClientSettings__BaseUrl = '<前端網址>'`；執行時 `E2E_BASE_URL` 設前端網址、`E2E_API_URL` 設 API 主機網址。情境：S1 登入後 `/api/` 請求全部打到 API 主機、S2 CORS（允許的來源有標頭、其他來源被瀏覽器擋下）、S3 靜態站的 SPA 回退／安全標頭與 CSP／`index.html` 不快取／重設密碼頁不帶 Referer 不快取／`_framework` 以 Brotli 傳送、S4 API 主機的非 API 路徑 404、S5 Google 導向（加參數 `google`，主機要以假的 `GoogleOAuthSettings__Enabled`／`ClientId`／`ClientSecret` 環境變數啟動；瀏覽器在導往 API 主機那一步停下、腳本直接讀 302 的目的地，不會真的連到 Google）、S6 冷啟動下載量與時間（記錄用）、S7 35 個路由沒有 CSP 違規（AntDesign 頁籤的 `ondragover` 是已知且排除）＋煙霧測試。參數 `hosted` 跑同站台版（一般的 `Start-E2EHost.ps1`、不設 `E2E_API_URL`；只跑 S1、S3 的同站台版、S6、S7）。結果寫到 `m11-results.json` 與 `smoke-results.json`；`m09-auth.mjs` 的信件連結 0.10.10 起比對前端網址（`E2E_BASE_URL`），雙站台也能跑。

**M12 的 PWA 與離線情境（0.10.11 起）**：`m12-pwa.mjs` 必須以**發佈版前端**執行（開發用的 `service-worker.js` 不快取；0.10.20 起它會表明身分、默默接手，不會出現新版本提示），照 M11 的雙站台方式準備：前端以 `-p:StaticSiteApiOrigin=<API 主機來源>` 發佈，由 `static-site.mjs` 提供（Service Worker 只在 HTTPS 或 localhost 生效，`http://localhost:<埠>` 可以），API 主機以 `Start-E2EHost.ps1` 啟動並設 `ClientSettings__BaseUrl`；執行時 `E2E_BASE_URL` 設前端網址、`E2E_API_URL` 設 API 主機網址、**`E2E_STATIC_ROOT` 設前端發佈根目錄**（`web.config` 所在；W5 會改裡面的 `service-worker-assets.js` 版本模擬部署新版，跑完要重新發佈）。情境：W1 Service Worker 安裝並接管、快取只有 `offline-cache-<範圍>:<版本>` 且沒有任何 `/api` 回應、W2 可安裝（Chrome 的安裝條件檢查沒有錯誤）與 manifest、W3 離線提示列與「目前離線」訊息與離線重新整理外框仍開得起來且不被登出、側邊選單換頁不卡死、W4 恢復連線（提示列消失、自動重新載入、推播重新連線）、W5 部署新版（新版本提示列、「稍後」收起、按「立即更新」後重新載入一次並換成新版快取）、W6 英文瀏覽器（en-US）的日期仍是全站格式 `yyyy-MM-dd HH:mm`（0.10.69 起；之前檢查 zh-TW 的上午／下午）、W7 瀏覽器有網路但伺服器暫時連不上（攔下送往 API 主機的請求）：顯示連不上的訊息不登出、恢復後 15 秒內自動重新載入；＋35 路由煙霧測試（Service Worker 接管下）。結果寫到 `m12-results.json` 與 `smoke-results.json`。

**http＋IP 與瀏覽器關掉 JIT（0.10.78 起）**：`jitless.mjs` 驗證前端在**非安全內容**（http＋非 loopback 的 IP，跟現場用 `http://192.168.1.10:8095` 開一樣）下，一般模式與 `--js-flags=--jitless --wasm-jitless`（模擬 Edge 的「增強您在網路上的安全性」關掉 JIT）都開得到登入頁、managed 例外被捕捉、重新整理沒有錯誤。必須用**發佈版**：`dotnet publish src/MyProject/MyProject.Web -c Release -o <資料夾>`，在輸出資料夾以 `ASPNETCORE_URLS=http://<本機區網 IP>:<埠>` 啟動 `MyProject.Web.exe`（資料目錄與 `BootstrapSettings__SupportPassword` 照 `Start-E2EHost.ps1` 的隔離資料夾做法以環境變數指定；不必登入，support 密碼隨意）；執行時 `E2E_BASE_URL` 設那個 http 網址（不能是 localhost 或 127.0.0.1，否則瀏覽器視為安全內容），瀏覽器預設 64 位元 Edge（`E2E_CHROME` 可改；⚠️ 不要改成 Chrome：只有 Edge 內建 WASM 直譯器，Chrome 在 `--jitless` 下沒有 WebAssembly，0.10.78 實測）。不走 `Invoke-E2ERegression.ps1`（它的主機是 https://localhost）。

**最終巡檢（0.10.12 起）**：`walkthrough.mjs` 以看得到的 Chrome（`E2E_HEADED=1`）把每個畫面實際開一次並截圖，供人逐張目視檢查：V01～V29 登入後 29 個路由（與 `smoke-routes.mjs` 的登入後路由同一份；每頁等外框與內容出現）、D01～D10 主要對話窗與浮層（分類、團隊、專案、使用者、角色、公告的新增窗、操作說明窗、使用者選單、通知鈴鐺、關於）、T01 按過 AI 對話窗的「產生 PDF 報告並下載」後以分段移動的滑鼠點右上角關閉鈕要關得掉（**會呼叫一次真實模型**，需要 AI 設定）、A01～A05 登入相關頁面（未登入）、A99 登出。記錄頁面錯誤、主控台錯誤、CSP 違規（AntDesign 頁籤的 `ondragover` 為已知、另計）與錯誤列；截圖 `screenshots/walk-*.png`，結果寫到 `walkthrough-results.json`。同站台對 `Start-E2EHost.ps1` 啟動的主機執行；雙站台照 M11／M12 的方式以發佈版前端（`static-site.mjs`）＋API 主機執行。

**實機腳本的慣例（0.10.12 起）**：
- ⚠️ **不要用 `page.waitForFunction`**：第一次判斷不成立、開始輪詢時要在頁面裡 eval，被前端的 CSP（M11 起沒有 `'unsafe-eval'`）擋下而偶發失敗。一律用 `common.mjs` 的 `waitForPredicate(page, predicate, arg, { timeout, polling })`（在 Node 端以 `page.evaluate` 輪詢，用法同 `waitForFunction`）。
- ⚠️ **`m03-crud.mjs` 與 `m04-projects.mjs` 要分開以各自的主機執行**（每支各用一個新啟動的 `Start-E2EHost.ps1`）：同一個資料庫依序跑時，M3 會刪掉 M4 要用的測試團隊。
- `crud-ui.mjs` 的 `confirm` 等「按下的那一個」確認窗關掉（接著跳出的下一個確認窗會變成新的 `.last()`，不可再等 `.last()`）。
- 要打字才能按的確認窗（0.10.67 起永久刪除打那一筆的名稱，清空全部、依日期批次清除與資料保留的清理打「確認」）：`crud-ui.mjs` 的 `confirm`／`confirmIfShown` 會先呼叫 `fillTypedConfirm`，把 `.typed-confirm-input` 填入它的 `data-required` 再按按鈕，既有腳本不用改；要測「沒打字時按鈕停用」時直接操作 `.typed-confirm-input`。
- 換頁攔截與版本衝突（0.10.68 起）：編輯視窗開著而且有未儲存的變更時，站內換頁會跳「尚有未儲存的變更」、`page.goto`／重新整理會觸發瀏覽器的 `beforeunload`（Playwright 預設會取消，換頁就不會發生）。腳本要換頁前先 `closeForm`；`page.close()` 不觸發 `beforeunload`，可以直接關。存檔遇到別人剛改過時不再只跳錯誤通知，而是跳「別人剛改過這筆資料」（「載入最新資料」／「稍後再說」）：`m03-crud.mjs` 的 C3 走「載入最新資料」再存，`m04-projects.mjs` 的 P8 走「稍後再說」。
- 用語與格式（0.10.69 起）：畫面日期一律 `yyyy-MM-dd HH:mm`（紀錄類到秒、日誌到毫秒、只有日期的欄位 `yyyy-MM-dd`），比對日期時照這個格式寫；清單每頁 10 筆；按鈕叫「修改」「查看」（不再有「編輯」「檢視」「詳細」），欄名「追蹤碼」。AntDesign 會在兩個中文字的按鈕中間加空白（畫面上是「儲 存」），用文字找按鈕時以 `/儲\s*存/` 這類正規式比對。
- 刪除後的「復原」與批次刪除的停止（0.10.70 起）：分類、團隊、專案、使用者、角色刪除成功的提示是「已刪除「名稱」」（不再是「刪除成功」），卡上有 `.app-toast-action`「復原」、停留 15 秒、換頁就收起；「刪除選取」執行中按鈕是 `.batch-delete-progress`（「刪除中 n／N」）與 `.batch-delete-stop`（「停止」）。刪除 API 太快時來不及按「停止」，要測停止請用 `page.route` 把 `DELETE` 放慢。
- 清單與查詢頁的條件寫進網址並在這次登入記住（0.10.71 起）：同一個瀏覽器分頁裡，從選單回到清單會套回上次的關鍵字、篩選、頁碼與排序 —— 記憶在 WASM 裡，`page.goto(路由)`（整頁重新載入）會清空，站內換頁（點選單、`Blazor.navigateTo`）則保留 —— 腳本要從乾淨的清單開始時用 `page.goto`；要驗證條件時讀 `new URL(page.url()).searchParams`（鍵見 docs/guides/畫面與欄位字典.md 0.13）。「顯示已刪除」時勾選後是「還原選取（N）」，執行中「還原中 n／N」。
- ⚠️ **右下角的卡片一律用 `crud-ui.mjs` 的常數，不要寫死選擇器**（2026/12/12 起，腳本不隨網站發佈、不升版）：0.10.62 起分兩種——錯誤與需要處理的警告是 AntDesign 通知（`ERROR_NOTICE`，`.ant-notification-notice`，不自動關閉），成功、資訊、提醒是自製提示卡（`.app-toast`，8 秒後消失）；不確定是哪一種時用 `NOTICE`（兩種都比），關閉用 `NOTICE_CLOSE` 或 `closeToasts`，等某段文字用 `waitForToast`（兩種都比）。新增、修改、複製、刪除、還原、永久刪除的輔助函式按下動作前會先 `markOldToasts`（把現有卡片標成舊的），`waitForToast` 只認新跳出的，同一句的舊卡片不會被誤認成這一步的結果；`closeToasts` 每次按第一個關閉鈕、最後把滑鼠移開（停在卡片上會讓倒數暫停）。畫面頂端的 AntDesign 消息條（`.ant-message-notice`）0.10.62 起已不用。要確認「沒有誤報成功」時要用 `NOTICE`，只比 `ERROR_NOTICE` 永遠是 0、檢查形同虛設。
- `m06-ai.mjs` 失敗時截下當下畫面（`<情境>-失敗當下.png`），並在結果記下擋住點擊的元素，方便判斷是程式還是腳本的問題（2026/11/26 第四批整併起（腳本不隨網站發佈、不升版）是 `common.mjs` 的 `createStep(recorder, { failurePage })`，其他腳本要的話一樣傳 `failurePage`）。
- **各腳本共用的小工具放在 `common.mjs`／`crud-ui.mjs`（2026/11/26 第四批整併起（腳本不隨網站發佈、不升版））**：新腳本直接 import，不要再各寫一份；只差數值的（等待毫秒、逾時、輪詢間隔）用參數。行為不同的同名函式刻意各自保留，例如 `m03-views.mjs` 以 Esc 關窗的 `closeModal` 與不加 `.first()` 的 `toolbar`、`m06-ai.mjs` 先避開提示框的 `closeModal`、`m08-agents.mjs` 逾時丟例外的 `waitFor`、`m02-shell.mjs` 以 `dotnet.*.js` 判斷的 `isWasmPage`。
- 截圖或點擊前，滑鼠不要停在頂部右側：使用者選單是懸停就展開（`.user-menu:hover`），會蓋住工具列按鈕。用 `settle`（滑鼠移到左上角）或 `page.mouse.move(1, 1)`。

`Start-E2EHost.ps1` 0.10.8 起**信件一律存成 .eml 檔**到隔離資料夾的 `Mails`（`EmailSettings__Provider=Pickup`、`PickupDirectory`、`PublicBaseUrl=https://localhost:7144`，給了 `-Port` 時是那個埠）：開發機的 User Secrets 可能設了真的 SMTP，情境腳本不可以真的寄信出去。

`Start-E2EHost.ps1` 的 `-Port <n>` 只在 `https://localhost:<n>` 開站（以 `Kestrel__Endpoints__Https__Url` 蓋過啟動設定檔的 7144 與 5109），`-NoBuild` 以 `dotnet run --no-build` 啟動；兩個都是給 `Invoke-E2ERegression.ps1` 同時起好幾台用的（0.10.75 時加入，不升版）。新腳本不要寫死 7144，網址一律讀 `E2E_BASE_URL`（`common.mjs` 的 `baseUrl`）。其他參數：`-Root` 指定隔離資料夾（預設在系統暫存下新建一個）、`-LaunchProfile` 啟動設定檔（預設 `https`）、`-Cleanup` 網站結束後刪除隔離資料夾；`-SupportPassword` 沒給時改用 `E2E_SUPPORT_PASSWORD`，兩者都沒有就產生一組。

`Start-E2EHost.ps1` 0.10.5 起把 API 限流放寬到每分鐘 1000 次（`RateLimit__ApiRequestsPerMinute`）：腳本換頁比人快得多，正式的每人每分鐘 120 次會被打滿。

⚠️ 情境腳本會改隔離資料庫（例如暫時把 support 標成必須改密碼、變更 support 的密碼），只能對 `Start-E2EHost.ps1` 啟動的網站執行，不可指向開發或正式資料庫。

> ⚠️ 0.10.13 起 `Start-E2EHost.ps1` 的主機是 Development，同站台時前端的 CSP 會放寬 localhost 的開發工具（`connect-src` 多了 `http(s)://localhost:*`、`ws(s)://localhost:*`），同站台跑的情境因此**不再**驗證正式 CSP 對 localhost 連線的阻擋；正式 CSP 由雙站台（靜態站 `web.config`）與 `FrontendDevelopmentCspTests` 涵蓋。`-Published` 以 Release 發佈後執行（`perf.mjs` 用），環境同樣是 Development。

## 回歸要跑哪幾支 ⚠️

實機回歸**依異動內容決定**（`CLAUDE.md`「請求的處理流程」）：改到前端（`MyProject.Web.Client`）、路由、權限或登入、前端呼叫的 API 時，跑 `smoke-routes.mjs` 加上下表對應那一列的腳本；只改後端內部、腳本、測試或文件時不跑。每支各用一台全新主機（`Start-E2EHost.ps1` 的隔離資料夾）。修正後重跑只跑失敗的與受修正影響的腳本，不必整輪重來。用 `pwsh ./scripts/Invoke-E2ERegression.ps1 -Scripts <腳本,…>` 跑（見上方「執行」），預設同時跑 3 支。

全部跑（`-All`，約 24 分鐘）只在使用者要求（「全面回歸」）或套件、SDK 升級時；`Commons/` 裡被多頁共用的元件、外框與版面、登入與權限、API 用戶端與連線、資料存取層這類大範圍異動，先跑相關的幾支，並在回報裡建議何時全部跑。挑了哪幾支、為什麼，寫在 `docs/changelog/待整理.md` 那一筆。

「全部」是一般主機就能跑的 20 支：`smoke-routes`、`m01-tokens`、`m02-shell`、`m03-crud`、`m04-projects`、`m05-admin`、`m06-ops`、`m07-ops`、`m09-auth`、`explore-auth`、`explore-edge`、`explore-input`、`explore-lists`、`explore-ops`、`explore-perm`、`ux-data-freshness`、`ux-loading-pages`、`ux-tooltips`、`browser-reports`、`client-diagnostics`（腳本裡依耗時由長到短排，最久的先開始）。不在裡面的：
- 要真的 AI 模型：`m06-ai`、`m08-agents`、`system-reports`（R13）。
- 要特殊的主機配置：`m11-split`、`m12-pwa`、`static-site`、`jitless`（http＋非 loopback IP 的發佈版，見上方說明）。
- 只截圖：`*-views`、`walkthrough`；效能量測：`perf`。
- M10 里程碑驗證 `m10-no-server`（路由已由 `smoke-routes` 涵蓋）；`crud-generated` 由 `Test-CrudGenerator.ps1` 呼叫。

| 改到的地方 | 要跑的腳本 |
|---|---|
| 改到前端、路由、權限或登入、前端呼叫的 API 時必跑 | `smoke-routes.mjs` |
| 外框、選單、頂欄、通知與公告橫幅、操作說明窗、個人資料 | `m02-shell.mjs` |
| 分類、團隊，以及清單的共用寫法（搜尋、排序、分頁、顯示已刪除、匯出） | `m03-crud.mjs`、`explore-lists.mjs` |
| 專案、附件上傳與下載 | `m04-projects.mjs` |
| 使用者、角色、稽核紀錄、寄信紀錄 | `m05-admin.mjs` |
| 日誌檢視與等級、提示詞、系統例外、AI 對話紀錄、Token 用量 | `m06-ops.mjs`（AI 分析本身另跑 `m06-ai.mjs`，需要真實模型） |
| 排程作業、系統備份、資料保留、系統參數、公告、系統健康、資料庫用量 | `m07-ops.mjs`、`explore-ops.mjs` |
| 系統管理助理、通知推播 | `m08-agents.mjs`（需要真實模型） |
| 系統巡檢報告（日報、週報、月報、下載 PDF、信件附件、條件保留） | `system-reports.mjs`（R13～R15 在系統管理助理裡巡檢，需要真實模型） |
| 前端錯誤與事件回報（`client-error-reporter.js`、`client-reports`） | `browser-reports.mjs` |
| 前端診斷記錄（日誌等級設定頁對指定使用者開啟） | `client-diagnostics.mjs` |
| 登入、Token、登出、忘記與重設密碼、兩步驟驗證、變更密碼 | `m01-tokens.mjs`、`m09-auth.mjs`、`explore-auth.mjs` |
| 權限判斷、選單權限 | `explore-perm.mjs` |
| 表單的輸入檢查 | `explore-input.mjs` |
| 首次載入畫面、錯誤頁、找不到頁面 | `ux-loading-pages.mjs` |
| 前端 WASM 建置屬性（`MyProject.Web.Client.csproj` 的 `Wasm*`）、載入卡片、啟動腳本（`app-start.js`、`insecure-context-crypto.js`）、http 開啟相關 | `jitless.mjs`（要 http＋非 loopback IP 的發佈版主機，見上方說明） |
| 下拉選項的讀取時機與一致性 | `ux-data-freshness.mjs` |
| 提示框 | `ux-tooltips.mjs` |
| 雙站台、靜態站設定 | `m11-split.mjs`（前端由 `static-site.mjs` 提供，見上方 M11 的說明） |
| PWA、Service Worker | `m12-pwa.mjs`（要以發佈版前端執行，見上方 M12 的說明） |
| 前端不可走回 Server 模式（沒有 WebSocket、`/_blazor` 請求） | `m10-no-server.mjs`（平常的路由由 `smoke-routes.mjs` 涵蓋，動到主機的前端提供方式時才跑） |
| CRUD 產生器的樣板 | `crud-generated.mjs`（不直接跑：執行 `pwsh ./scripts/Test-CrudGenerator.ps1`，它會實跑產生的頁面） |
| 改版前後的外觀比對 | `m03-views.mjs`～`m09-views.mjs`（只截圖，改版前後各跑一次、前綴不同） |
| 上線前或大改版後逐頁目視 | `walkthrough.mjs`（看得到的 Chrome，T01 會呼叫一次真實模型） |
| 效能（SDK 升級、前端瘦身） | `perf.mjs`（建議以 `Start-E2EHost.ps1 -Published` 的發佈版執行） |

`common.mjs`、`crud-ui.mjs`、`explore-common.mjs` 是給其他腳本 import 的共用工具，不單獨執行。

## 檔案

| 檔案 | 內容 |
|---|---|
| `common.mjs` | 共用：啟動瀏覽器、登入、在頁面內呼叫 API、唯讀查詢資料庫、截圖、記錄結果；0.10.3 起另有 `createScopedUser`（建一個指定權限與團隊的帳號）、`isWasmPage`（判斷目前頁面是不是 WASM）、`apiAsPageUser`（以頁面上那個人的 Token 呼叫 API），原本在 `m03-crud.mjs`；0.10.8 起 Token 從瀏覽器的 storage 讀（`pageTokens`、`pageAccessToken`，快到期先刷新），另有 `apiJsonAsPageUser`（回狀態碼與 JSON）。0.10.10 起有 `apiUrl`（`E2E_API_URL`），`/api/` 開頭的路徑打到 API 主機。⚠️ 不要用 `waitForLoadState('networkidle')`：WASM 頁面一直開著通知推播連線，網路永遠不閒置。0.10.12 起有 `waitForPredicate`，取代 `page.waitForFunction`（後者輪詢時要在頁面裡 eval，被前端的 CSP 擋下）——⚠️ 不要用 `page.waitForFunction`。2026/11/26 第四批整併起（腳本不隨網站發佈、不升版）另有各腳本共用的小工具：`check`、`utcNow`、`createStep`（情境步驟）、`download`、`audits`／`auditCount`（稽核）、`fillLogin`、`settle`、`waitForRows`、`closeModal`（按關閉鈕）、`toolbar`（標籤含有即可）、`allLogText`（隔離主機的應用程式日誌）、`waitForValue`（同步條件輪詢，逾時回 null） |
| `smoke-routes.mjs` | 全部 35 個路由的煙霧測試（登入後 29 個、登入相關 5 個，最後是登出；0.10.8 起移除 `/Auths/RefreshSession`，0.10.22 起移除 Agent 測試台與 Agent 工作流程，0.10.39 起多了系統巡檢報告；登入相關頁面在 WASM，等元素出現才截圖）：每頁開得起來、沒有錯誤列或無權限畫面、沒有頁面錯誤，並截圖；0.10.5 起登入後的頁面被丟回登入頁、或停在「請求過於頻繁」的限流提示，也算失敗 |
| `m01-tokens.mjs` | M1 情境（0.10.8 起改為純 Token 登入）：記住我的 Token 存放（localStorage／sessionStorage、`web` 管道紀錄、不發登入 Cookie）、刷新輪替與重用偵測、登出撤銷整次登入、強制改密碼擋 API、改密碼後這台維持登入而舊 Token 失效、登入 Token 清理排程 |
| `crud-ui.mjs` | 資料維護頁的共用操作：開清單、新增、修改、刪除、還原、永久刪除、確認窗、右下角通知（0.10.2 起）；`copyRecord` 按列上的「複製」、等視窗帶入「原名稱 - 複本」再存（0.10.64 起）；`clickRowAction` 在列上找不到那顆按鈕時改從「更多」選單按（0.10.75 起，例如使用者管理的強制登出）；`fillTypedConfirm` 填好要打字才能按的確認窗（0.10.67 起）；右下角卡片的選擇器常數 `ERROR_NOTICE`、`NOTICE`、`NOTICE_CLOSE`（2026/12/12 起，見上方慣例）；`confirm` 等按下的那一個確認窗關掉（0.10.11 起）；`confirmSave`（儲存後緊接著的「確認團隊設定」按「仍要儲存」，2026/11/26 第四批整併起（腳本不隨網站發佈、不升版）由 `m04-projects.mjs`、`m05-admin.mjs` 移來） |
| `crud-generated.mjs` | CRUD 產生器產生的頁面實跑（`E2E_CRUD_ROUTES` 指定路由）：每頁新增、修改、複製（0.10.64 起）、刪除、顯示已刪除、還原，且沒有未處理的錯誤；由 `scripts/Test-CrudGenerator.ps1` 在暫存 worktree 呼叫 |
| `m03-views.mjs` | M3 外觀比對：佈置固定的分類、團隊、唯讀角色，拍分類頁與團隊頁的 8 個畫面（清單、修改窗、已刪除、部門樹、搜尋、唯讀） |
| `m03-crud.mjs` | M3 情境：分類完整流程、重名、兩個分頁同時修改、匯出、異動歷程、團隊批次刪除、改名同步（改名後會改回「E2E 業務部」，同一個資料庫可以重跑）、資料保留頁「前往」、側邊選單換頁（全部在 WASM；0.10.8 以前是 Server／WASM 切換）、團隊範圍、唯讀角色、沒有權限開頁的稽核 |
| `m04-views.mjs` | M4 外觀比對：沿用 m03-views 的團隊、分類與唯讀角色（唯讀角色另加「專案項目:view」），佈置固定的專案與附件紀錄，拍專案頁的 5 個畫面（清單、修改窗、修改窗附件、已刪除、唯讀） |
| `m04-projects.mjs` | M4 情境 P1～P18：完整流程與多檔上傳、下載內容比對、票證重放（0.10.10 起雙站台時跨來源下載走 fetch＋blob，記下實際的票證網址）、P2b 雙站台下載失敗（票證失效）時顯示伺服器訊息且留在原頁（只在雙站台執行）、修改時移除附件、約 200 MB 的大檔（P4p 0.10.65 起：上傳時對話窗顯示進度、傳完顯示「伺服器處理中」）、超過 1 GB 被擋、副檔名被擋、重名、兩個分頁同時修改、刪除／還原／永久刪除（實體檔移除）、匯出、批次刪除、異動歷程、資料保留頁「前往」、側邊選單換頁（全部在 WASM；0.10.8 以前是 Server／WASM 切換）、沒有未處理錯誤、團隊範圍（看不到也申請不到票證）、唯讀角色、沒有權限開頁的稽核。P5 用 `fsutil` 建 1.1 GB 的暫存檔（只選檔、不上傳） |
| `m05-views.mjs` | M5 外觀比對（0.10.4 起）：沿用 m03-views 的團隊與唯讀角色，佈置固定的使用者（一般、鎖定、兩步驟驗證、已刪除）、角色、稽核紀錄與寄信紀錄，拍使用者、角色、稽核紀錄、寄信紀錄頁的 8 個畫面（使用者清單、修改窗、已刪除、角色清單、修改窗、稽核紀錄、稽核明細、寄信紀錄）。為了不讓截圖露出個資，會把隔離資料庫裡 support 的 Email 改成 `support@e2e.test` |
| `m05-admin.mjs` | M5 情境 A1～A13（0.10.4 起）：使用者完整流程、改別人的角色後對方被登出、停用後對方被登出、解除鎖定、複製使用者（產生密碼、交付窗、稽核記 `copiedFrom`）、匯出使用者 Excel、角色權限矩陣存檔、稽核查詢／明細／完整性驗證／匯出、寄信紀錄篩選、整頁換頁後仍維持登入（全部在 WASM；0.10.8 以前是 Server／WASM 切換）、沒有未處理錯誤、改自己的角色後這台裝置仍維持登入、非管理員直打管理 API 得 403 |
| `m06-views.mjs` | M6 外觀比對（0.10.5 起）：佈置固定的例外、AI 對話紀錄、Token 用量與提示詞版本，另寫一個固定日期（2026-11-01）的日誌檔，拍 9 個畫面（日誌檢視、日誌等級、系統例外、例外明細、AI 對話紀錄、Token 用量、Token 明細、AI 提示詞、提示詞編輯窗）。資料只佈置一次，同一個資料庫可以重跑 |
| `m06-ai.mjs` | M6 AI 情境（0.10.5 起，真實模型）：M6-A1 例外 AI 分析逐字出現、A2 追問、A3 回覆裡的 `javascript:` 連結被中和、A4 匯出 PDF、A5 稽核筆數與內容不含對話、A6 關窗＝取消且 AI 對話紀錄看得到、A7 停止產生保留部分內容並標示已中止、A8 日誌 AI 分析與匯出 PDF、A9 沒有未處理的瀏覽器錯誤；`quota` 參數只跑 M6-Q1 超過用量上限（沒有呼叫模型） |
| `m06-ops.mjs` | M6 操作情境（0.10.5 起，不呼叫 AI）：M6-O1 日誌等級套用與還原、O2 提示詞存新版本與切回內建預設、O3 系統例外排序／匯出同序／刪除、O4 AI 對話紀錄深連結與匯出、O5 Token 用量匯出與明細窗連到 AI 對話紀錄、O6 日誌快速區間與匯出含 BOM、O7 非管理員直打 M6 的 API 得 403、O8 沒有未處理的瀏覽器錯誤；最後跑全部路由的煙霧測試 |
| `m07-views.mjs` | M7 外觀比對（0.10.6 起）：佈置固定的公告、兩個空 zip 備份檔與一般使用者，拍 9 個畫面（排程作業、系統健康、系統備份、資料保留、資料庫用量、系統參數、公告管理、首頁〔管理員〕、首頁〔一般使用者〕）。系統健康、資料庫用量、排程的「下次執行」含即時數值，差異集中在數值處 |
| `m07-ops.mjs` | M7 情境（0.10.6 起）：M7-P1 排程立即執行後狀態自動更新（不重新整理）、P2 立即備份→清單自動出現→以一次性票證下載 zip（第二次 404、舊的 Cookie 下載網址 404）、P3 修改系統名稱立即生效並還原、P4 公告新增後同一個分頁的橫幅立即出現、P5 另一個分頁（一般使用者）切回時看得到、P6 首頁小工具依權限（一般使用者直接呼叫排程小工具的 API 得 403）、P7 系統健康／資料保留／資料庫用量在 WASM 開得起來、P8 非管理員直打 M7 的 13 個 API 得 403、P9 沒有未處理的瀏覽器錯誤；最後跑全部路由的煙霧測試 |
| `m08-views.mjs` | M8 外觀比對（0.10.7 起）：拍 2 個初始畫面（系統管理助理、巡檢報告窗；Agent 測試台與 Agent 工作流程 0.10.22 起已移除）。對話與執行過程含 AI 輸出，不做逐像素比對，改由 `m08-agents.mjs` 的情境驗證 |
| `m08-agents.mjs` | M8 情境（0.10.7 起，真實模型）：0.10.22 起 Agent 測試台與 Agent 工作流程移除，G1～G5 一併拿掉（共用的對話流程由 `AgentConversationApiTests` 守門）；G6 系統管理助理不可復原的動作要輸入「確認」才能核准（這次按拒絕）、G7 排程的「系統巡檢日報」產生報告，`/system-reports?report=` 直接打開、G8 推播：另一個瀏覽器的鈴鐺 2 秒內更新、G9 沒有未處理的瀏覽器錯誤；最後跑全部路由的煙霧測試。`nopush` 參數只跑 M8-N1 |
| `m09-views.mjs` | M9 外觀比對（0.10.8 起）：佈置三個測試帳號（必須改密碼、已啟用兩步驟驗證、要設定兩步驟驗證），拍 10 個畫面（登入、登入失敗、忘記密碼、重設密碼〔無效連結〕、Google 待審、兩步驟驗證、強制改密碼、兩步驟驗證設定、找不到頁面、錯誤頁）。驗證碼圖片與兩步驟驗證設定的 QR 碼每次不同，比對時另外說明。⚠️ 一律等畫面元素出現，不用 `networkidle` |
| `m09-auth.mjs` | M9 情境（0.10.8 起）：M9-T1 登入後瀏覽器只有 Token、沒有登入 Cookie、T2 記住我關掉所有分頁再開仍登入、T3 不記住我時新分頁由已開分頁交接 Token、全部關掉要重新登入、T4 跨分頁登出、T5 連錯 5 次鎖定、T6 兩步驟驗證＋記住這台裝置、T7 強制改密碼直打業務 API 得 403 而 `/me` 可用、T8 忘記密碼信件連結重設、T9 Token 重用偵測（超過寬限期整串撤銷、頁面被登出）、T10 兩個分頁同時刷新不被登出、T11 Google 按鈕（實際登入需人工驗證）；最後跑全部路由的煙霧測試 |
| `m10-no-server.mjs` | M10 情境（0.10.9 起）：N1 35 個路由全程沒有 WebSocket／`_blazor` 請求、N2 整頁請求只回 WASM 外殼（0.10.10 起認得前端的 `index.html`）、N3 `/_blazor/negotiate` 不存在、N4 都以 WebAssembly 執行；最後跑全部路由的煙霧測試 |
| `m11-split.mjs` | M11 情境（0.10.10 起）：S1～S7（雙站台與同站台、CORS、靜態站標頭與快取、API 主機不提供前端、Google 導向、冷啟動下載量、CSP 違規）＋全部路由的煙霧測試；參數 `hosted`、`google`，見上方說明 |
| `static-site.mjs` | 雙站台實機用的靜態站模擬（0.10.10 起）：照前端 web.config 的規則提供發佈輸出（`wwwroot` 實體檔、`.br`、`_framework` 404、SPA 回退、快取、重設密碼頁標頭），安全標頭與 CSP 取自 web.config；0.10.11 起認得 `.webmanifest`；不能取代上線前在真的 IIS 驗證一次 |
| `walkthrough.mjs` | 最終巡檢（0.10.12 起）：V01～V29 登入後路由、D01～D10 主要對話窗與浮層、T01 提示框不擋關閉鈕（真實模型一次）、A01～A05 登入相關頁面、A99 登出；截圖 `walk-*.png`，記錄頁面錯誤、主控台錯誤與 CSP 違規；以 `E2E_HEADED=1` 執行，見上方說明 |
| `ux-loading-pages.mjs` | 首次載入畫面、錯誤頁、找不到頁面（0.10.13 起）：L1 未登入、無快取、CDP 限速（約 4 Mbps）下開登入頁，每 150 毫秒取樣，第一個畫面之後不可有空白、進度條與百分比會前進；L2 已登入限速下重新整理，下載卡片接著登入檢查的版面骨架（0.10.60 起 `.app-shell-skeleton`）、不空白；L2b `/me` 延遲 3 秒時看得到版面骨架（說明文字「正在確認登入狀態…」只給螢幕閱讀器）、之後正常進入、骨架消失；L3 錯誤頁繁中、追蹤碼複製（剪貼簿內容核對）、回上一頁、回首頁；L4 找不到頁面在外框內、頁首「找不到頁面」、回首頁；L5 未登入開錯誤頁、手機尺寸；L6 同站台（Development）連到 localhost 的開發工具沒有 CSP 違規，雙站台（靜態站的正式 CSP）照樣被擋。同站台與雙站台都可跑 |
| `perf.mjs` | 效能量測（0.10.13 起，升級 .NET 11 前後比較用；建議以 `Start-E2EHost.ps1 -Published` 的發佈版執行）：P1 第一次開啟（無快取、擋掉 Service Worker）的時間、傳輸量、請求數；P2 再次開啟；P3 登入後以 `Blazor.navigateTo` 換頁到 API 全部完成的時間（每個畫面）；P4 主要 API 的回應時間（含存檔）；P5 伺服器工作集、瀏覽器 JS heap 與 WebAssembly 記憶體。`PERF_RUNS`（預設 5，取中位數）、`PERF_SEED=1`（灌 2,000 筆專案、300 個分類）、`PERF_LABEL`；結果寫到 `perf-<PERF_LABEL>.json`。0.10.14 的 .NET 10／11 對照見[升級 .NET 11 測試報告](../../docs/migration/測試報告/升級NET11.md) A.7 |
| `ux-data-freshness.mjs` | 畫面選項資料一致性（0.10.15 起）：兩個瀏覽器、兩個帳號（腳本自建管理員 `e2e-fresh-other`，密碼只在記憶體）。F1 別人新增的分類，不重新整理直接開「新增專案」就看得到；F2 選的分類被別人停用，存檔擋下並顯示原因、對話窗不關；F3「重新整理」更新工具列的分類過濾；F4～F7 分類、角色、使用者、公告開窗看得到別人剛新增的團隊；F8 分類名稱、F9 使用者帳號輸入重複時不必按儲存就在欄位下方看到「已存在」；F8b 打完立刻按儲存也會等檢查並擋下；F10 角色被拿掉「新增」權限時（既有機制）沒重新整理的畫面存檔被伺服器擋下、重新整理後按鈕消失（另建受限帳號 `e2e-fresh-limited`）。截圖 `fresh-*.png` |
| `ux-tooltips.mjs` | 提示框滑鼠移開後不殘留（0.10.32 起）：在專案項目頁以真的滑鼠軌跡移動，移開後等 1.5 秒畫面上不可還有提示框。T1 慢速滑入「修改」停住再移開；T2 以 7 種停留時間（60～400 毫秒）掃過每一列的操作欄與工具列按鈕（每輪整頁重新載入）；T3 同樣掃過可排序的標題列（AntDesign 內建的排序提示）；T4 移開後再滑回，按鈕與排序提示照常出現。`E2E_CPU_THROTTLE`（例如 `4`）以 CDP 把 CPU 降速，模擬較慢的電腦。殘留時截圖 `ux-tooltip-*.png` |
| `explore-perm.mjs` | .NET 11 全面實機探索（0.10.16 起）：X1 只有首頁與專案檢視權限的帳號逐一開每個路由（能開的照常、其他顯示沒有權限並寫稽核）；X2 從 Controllers 原始碼列出每一個 API 端點，沒登入呼叫一律 401（允許匿名的除外、429 限流也算擋下）；X3 同一份清單以低權限帳號呼叫，沒有權限的一律 403／404；任何端點都不可以 5xx |
| `explore-lists.mjs` | 全面實機探索：分類、團隊、專案、使用者、角色五個清單各灌 30 筆，逐項試搜尋與清空（0.10.17 起含按 Enter 搜尋）、每個可排序欄位遞增遞減、分頁與每頁筆數、顯示已刪除、匯出 Excel、操作說明 |
| `explore-input.mjs` | 全面實機探索：錯誤輸入 I1～I16（0.10.17 起 I10 標題超過 200 字、I12 帳號格式都回 400，I16 帳號欄位即時提示格式；留空、只有空白、超過長度、emoji 與 HTML 照字面顯示、重名的大小寫與全形空白、搜尋特殊字元、日期與百分比、超長標題、Email 格式、怪帳號、按 Enter、未存檔關窗、開著下拉按 Esc） |
| `explore-edge.mjs` | 全面實機探索：E1 大量資料（2,000 專案、300 分類：清單、搜尋、最後一頁、匯出、下拉篩選）、E2 慢速網路與確認窗連按兩下、E3 離線與恢復、E4 手機尺寸開每個路由（無橫向捲動、無錯誤；0.10.17 起收合時頁首只有一列；0.10.26 起整頁寬度改用 `clientWidth` 比、另查表頭一行與欄位沒被擠窄；0.10.27 起另查操作按鈕與工具列按鈕 28×28 無框、操作欄的按鈕排成一列）、E5 英文語系與東京、UTC 時區的時間顯示、E6（0.10.25 起）1440×900 側邊欄展開開每個路由（整頁無橫向捲軸；清單頁表頭一行、欄位沒被擠成直排、放不下時固定的操作欄有陰影；0.10.27 起同 E4 查按鈕，並在角色管理確認滑鼠移上操作按鈕有淡色底、沒有框線） |
| `explore-ops.mjs` | 全面實機探索：備份與刪除、資料保留的不合法條件、排程停用與立即執行、系統參數的不合法值與版本衝突與還原、測試通知與已讀、寄信測試、逐頁開維運頁 |
| `explore-auth.mjs` | 全面實機探索：改密碼的各種錯誤與成功後舊密碼失效、重設連結用過再開、登出後按上一頁、錯誤訊息不透露帳號是否存在 |
| `explore-common.mjs` | 探索腳本共用：`collectProblems`（頁面錯誤、主控台錯誤、CSP 違規、伺服器 5xx、Blazor 錯誤列）、`insertRows`（依資料表結構補齊必要欄位灌資料）。⚠️ 0.10.16 起 `crud-ui.mjs` 的 `clickToolbar` 依標籤完全相符比對、`confirmIfShown` 等「按下的那一個」確認窗關掉 |
| `m12-pwa.mjs` | M12 情境（0.10.11 起）：W1～W7（Service Worker 接管與快取內容、可安裝、離線提示與訊息與離線重新整理、恢復連線、部署新版提示、英文瀏覽器日期（全站格式）、伺服器暫時連不上自動恢復）＋全部路由的煙霧測試；須以發佈版前端、雙站台執行，`E2E_STATIC_ROOT` 必填，見上方說明 |
| `jitless.mjs` | http＋非 loopback IP 的發佈版啟動測試（0.10.78 起）：一般模式與關閉 JIT（模擬 Edge 增強安全性）都要開到登入頁、managed 例外被捕捉、重新整理沒有錯誤；主機準備見上方說明 |
| `browser-reports.mjs` | 前端錯誤與事件回報（0.10.36 起）：B1 登入前的錯誤先存在瀏覽器、登入後送出、B2 主動回報的追蹤碼與例外紀錄一致、B3 每個 API 回應帶 `X-Trace-Code`、B4 有網路卻連不上伺服器記一筆 Warning、B5 瀏覽器離線記一筆 Information、B6 資源載入失敗 Warning、B7 CSP 擋下 Warning、B8 WASM 啟動失敗先存著、成功登入後送出；讀隔離資料夾的資料庫、日誌檔與 `Exception` |
| `client-diagnostics.mjs` | 前端診斷記錄（0.10.37 起）：D1 管理員在 `/log-level-setting` 對一般帳號開啟（TRACE、15 分鐘）、D2 那位使用者畫面底部出現提示、D3 他換頁後日誌檔出現 `MyProject.Browser.*`、D4 其他人的前端日誌不會送來、D5 按「停止」後不再送來、D6 開啟與關閉各有一筆稽核；會建一個一般帳號 |
| `system-reports.mjs` | 系統巡檢報告（0.10.39 起）：R1 頁面與工具列、R2 立即產生昨天的日報與站內通知、R3 報告內容、R4 `?report=` 直接打開、R5 舊連結 `/admin-assistant?patrolReport=` 轉到 `/system-reports?legacyReport=`、R6 排程作業有「系統巡檢日報」與「容量快照」、R7 稽核、R8 下載 PDF、R9 寄給管理員的信附 PDF、R10 週報（先備份一次）、R11 季末月報、R12 還沒過完的週與月回 400、R13～R15 系統管理助理裡的巡檢（**需要真的 AI 設定**）、R16 條件保留（0.10.77 起：網址帶的種類與燈號套到工具列，換頁再從選單點回來條件還在）；讀隔離資料夾的資料庫與 `Mails` |
| `m02-shell.mjs` | M2 情境：WASM 版個人資料頁與外框（選單、通知、公告、操作說明）、側邊選單換頁（全部在 WASM；0.10.8 以前是 Server／WASM 切換）、斷線不卡死、從 WASM 頁登出、換人登入、強制改密碼導向、換頁的開頁稽核各只記一筆（`Start-E2EHost.ps1` 會開啟瀏覽類稽核） |
