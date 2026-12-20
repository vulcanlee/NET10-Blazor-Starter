# NET10-Blazor-Starter

一份基於 **.NET 11**（0.10.14 起；專案名稱沿用 NET10）與 **Blazor WebAssembly（PWA）＋ASP.NET Core Web API** 所建立的企業級應用程式樣板，預先整合 Ant Design Blazor、EF Core、Token（JWT）登入、角色權限、繁體中文本地化、檔案上傳、Swagger 與 NLog，協助開發團隊以最低成本啟動內部管理類系統。

> 0.10.0 起進行 WebAssembly 改寫（[WASM 遷移計畫](docs/migration/WASM遷移計畫.md)）：**0.10.8 起 36 個頁面全部以 WebAssembly 在瀏覽器執行、網頁只用 Token 登入（不發登入 Cookie）**；**0.10.9 起 Server 渲染模式已移除**；**0.10.10 起前端是獨立的靜態站台**（入口 `MyProject.Web.Client/wwwroot/index.html`），可以由 API 主機一併提供（同站台），也可以部署成兩個 IIS 站台（雙站台，`ClientSettings:BaseUrl`），見[正式部署與安全檢查清單](docs/operations/正式部署與安全檢查清單.md)；**0.10.11 起前端是可安裝的 PWA**（Service Worker 只快取前端程式檔、斷線時畫面不卡死並顯示離線提示、部署新版時提示重新整理），WASM 遷移的 12 個里程碑全部完成；**0.10.12 完成最終驗收**（全功能回歸、雙站台、離線、真實模型 AI 與實際開瀏覽器巡檢，見[最終驗收報告](docs/migration/測試報告/最終驗收.md)）。0.10.13 起第一次開啟時顯示載入卡片與下載進度（不再整片空白），錯誤頁與找不到頁面改成繁體中文的卡片。

當前版本資訊定義在 [`src/MyProject/MyProject.Web/appsettings.json`](src/MyProject/MyProject.Web/appsettings.json) 之 `SystemSettings.SystemInformation.SystemVersion` 欄位。

---

## 1. 專案介紹

- **定位**：可立即啟動、預先配置、易於擴充的 Blazor WebAssembly（PWA）＋Web API 樣板：畫面全部在瀏覽器執行，伺服器只提供 Web API。
- **適用情境**：管理後台、內部營運系統、專案追蹤平台。
- **設計理念**：分層清晰、慣例優先、模板可複刻（CRUD 模板可直接套用至新實體）。

---

## 2. 技術棧

| 類別 | 採用方案 | 版本 |
|------|----------|------|
| 框架 | .NET / ASP.NET Core | 11.0（0.10.14 起；0.10.13 以前是 10.0） |
| 前端 | Blazor WebAssembly（0.10.8 起全部頁面；`MyProject.Web.Client`）；0.10.9 起已移除 Blazor Server 互動模式；0.10.10 起是獨立的靜態站台（`wwwroot/index.html`），`MyProject.Web` 只當 API 主機（同站台時順便提供前端檔案）；0.10.11 起是 PWA（Service Worker、manifest、離線與新版本提示列） | — |
| UI 元件庫 | AntDesign Blazor | 1.6.3-dotnet11.rc3（.NET 11 專用的預覽版；正式版釋出後更換） |
| 圖示 | BlazorMaterialIcons（Google Material Icons） | 0.0.1 |
| 資料存取 | Entity Framework Core | 11.0.1 |
| 資料庫 | SQLite（唯一支援；檔案位置由 `appsettings.json` 控制；原生程式庫由 `MyProject.AccessDatas` 直接參考固定版本，0.10.80 起） | 3.55.0 |
| 認證 | JWT Bearer：網頁與 API 都用 Token（0.10.8 起不發登入 Cookie；記住我存 localStorage、未勾存 sessionStorage，刷新 Token 落庫輪替）| — |
| 授權 | 宣告式 RBAC：`Menu.json` id → 權限鍵 → `IPermissionChecker`（動作級 `view/create/edit/delete`）| — |
| 語系 | `RequestLocalization` + `AntDesignLocaleFactory` | 只支援 zh-TW（0.9.136 起）|
| 物件對映 | Mapperly（`Riok.Mapperly`，編譯時產生對應程式；0.10.23 起取代 AutoMapper）| 4.3.1 |
| API 文件 | Swashbuckle Swagger UI | 11.0.1 |
| 日誌 | NLog.Web.AspNetCore | 6.3.0 |
| Markdown 渲染 | Markdig（AI 分析結果，經安全管線後渲染）| 1.7.1 |
| PDF 產生 | PDFsharp + MigraDoc（AI 分析報告，內嵌中文字型；6.5 起改為 AGPL／商業授權，刻意停在 MIT 的 6.2.4）| 6.2.4 |
| AI 呼叫 | Microsoft Agent Framework（`Microsoft.Agents.AI`；0.9.144～0.10.21 另含 `Microsoft.Agents.AI.Workflows`）＋ OpenAI 官方 SDK（Azure OpenAI 也用它，0.9.140 起）| 1.29.0／2.15.0 |
| 寄信 | MailKit（`EmailSettings` 切換 None／Pickup／Smtp，0.9.59；0.10.80 起 5.x，不再帶入 BouncyCastle）| 5.1.1 |
| QR Code | QRCoder（兩步驟驗證的設定 QR，0.9.104）| 1.10.0 |
| Excel 匯出 | ClosedXML（業務頁匯出 .xlsx，0.9.107）| 0.105.1 |
| 排程 | Cronos（排程作業的 cron 運算式，0.9.96）| 0.13.0 |

---

## 3. 系統架構速覽

```
MyProject.Web ──► MyProject.Business ──► MyProject.AccessDatas
       │                  │                       │
       └──► MyProject.Dtos / MyProject.Models / MyProject.Share
```

| 專案 | 角色 |
|------|------|
| `MyProject.Web` | 網站宿主、Web API Controller（含登入相關的 `api/v1/Auth`）、本地化；0.10.8 起頁面全部在 `MyProject.Web.Client`，0.10.10 起只剩 API（沒有任何 Razor 元件與主機頁；`ClientSettings:BaseUrl` 留空時另提供前端的靜態檔）。 |
| `MyProject.Business` | 商業邏輯：Services、物件對應 Mappers（Mapperly）、Helpers（0.10.3 起已沒有 Repository，Web API 與畫面共用 Services）。 |
| `MyProject.AccessDatas` | EF Core `BackendDBContext`、Entity 定義、Migrations。 |
| `MyProject.Models` | 系統設定、AdapterModel、共用領域模型。 |
| `MyProject.Dtos` | API 對外傳輸物件：`ApiResult<T>`、`PagedResult<T>`、各模組 DTO。 |
| `MyProject.Share` | 跨層共用：Helpers、Extensions（無外部相依）。 |

啟動流程詳見 [docs/architecture/架構總覽.md](docs/architecture/架構總覽.md)。

---

## 4. 主要功能

- 使用者帳號 CRUD（含預設開發者帳號自動 Seed）
- 角色管理（`RoleView`）與二維權限樹（對應 `Menu.json`）
- 登入 / 登出（0.10.8 起純 Token：記住我 30 天、未勾時關掉分頁就登出且新分頁自動接續、同一個瀏覽器只有一個身分；4 位數驗證碼、粉梅暖雪 RWD 果凍 UI 與柔和飄雪動畫）
- 忘記密碼：以帳號或 Email 申請、信中連結重設（30 分鐘、單次使用、防帳號列舉、同帳號冷卻），需啟用寄信（0.9.60）；
  0.9.85 起輸入內建帳號 `support` 會明確拒絕、送出後改顯示中性說明，「使用者管理」存檔時檢查 Email 格式
- 專案領域實體 CRUD（可作為新增其他領域模組的樣板）
- 資料定義主資料：分類清單（Category）、團隊清單（Team）管理頁面與 Web API
  （0.4.40 起分類可指定適用團隊、下拉依使用者所屬團隊過濾；0.4.41 起名稱唯一性由資料庫唯一索引保證）
- 紀錄分類/團隊標籤：專案可標記分類與團隊，並支援團隊行級權控（非管理員僅見公開或團隊交集紀錄）；
  使用者的有效團隊＝直接綁定的 `UserTeam` ∪ 其角色的 `DefaultTeamsJson`
- 每筆紀錄可附加多檔案，自動依年月分目錄存放
- PWA 與離線（0.10.11 起）：可安裝成桌面或手機主畫面的 App；Service Worker 只快取前端程式檔（不快取 API 與資料），斷線時畫面底部出現離線提示、離線重新整理不登出、恢復連線自動復原；部署新版時畫面底部提示「系統已更新到新版本」，按「立即更新」才換（需要 HTTPS；開發模式不出現）
- Web API（含 Swagger UI、`ApiResult<T>` 信封、分頁搜尋）
- API 路由一律 `/api/v1/...`（0.10.43 起移除沒有版本號的相容路由 `/api/...`）；`/api/` 底下的回應一律不快取（0.10.74 起）
- Health checks：`/health/live`、`/health/ready`
- 系統健康監控頁：`/system-health`，管理員可查看健康百分比、紅黃綠燈號與最近 24 小時 WARN 以上日誌（0.9.111 起）；0.9.59 起含「寄信服務」檢查與寄信測試，
  0.9.79 起含「日誌管線」自我監控、0.9.96 起含「排程作業」、0.10.54 起含 CPU／記憶體／磁碟空間、0.10.56 起含作業系統事件、網站重啟、執行環境版本與 HTTPS 憑證（現共 20 項）；0.9.122 起可「發送測試通知」給全體管理員
- 寄信服務：`IEmailSender`（同步）與 `IEmailQueue`（背景佇列）兩個入口，`EmailSettings` 切換不寄／寫 `.eml` 檔（開發）／MailKit SMTP；出貨預設不寄信（0.9.59）
- 日誌檢視頁：`/logs`，管理員可依等級／關鍵字／時間區間查詢並匯出（0.4.26）；
  0.9.69 起可全部展開／收合、點列複製單筆、一鍵複製查詢結果，0.9.78 起可依錯誤追蹤碼篩選，
  0.9.111 起有「最近 5 分／15 分／1 小時／今天」快速區間與展開列「查前後 1 分鐘」
- 日誌 AI 分析：日誌檢視頁可把查詢結果送 Azure OpenAI 或 OpenAI 整理，結果以唯讀對話窗呈現，
  可複製或匯出成 PDF 報告；供應商與金鑰在 `appsettings.json` 設定（0.9.4）
- 資料庫用量頁：`/database-usage`，管理員可查看各資料表筆數與估算用量（0.4.28）
- 日誌等級設定頁：`/log-level-setting`，管理員可在執行期調整日誌等級（0.4.29）
- 系統例外紀錄：全專案任何 `logger.LogError(ex, …)` 自動收進 `/system-exceptions`，依簽章聚合並保存堆疊檔（0.9.11）；
  0.9.73 起可點列複製（明細＋完整堆疊）與複製目前查詢結果
- AI 例外分析：例外明細窗按「AI 分析」，產生管理者摘要與技術細節報告，可多輪追問、複製對話或下載 PDF；不保存（0.9.68）
- 日誌與例外處理強化（0.9.77–0.9.79）：
  - 例外不再漏記、記錯與重複（帳號補齊、程序層級與啟動失敗補登、浮層錯誤邊界、查詢關鍵字不落日誌）
  - 8 碼錯誤追蹤碼：錯誤提示、`/Error` 頁、API 回應、日誌檔與例外紀錄共用同一碼
  - 例外 Email 告警（新種類、Critical、暴增；含節流，出貨預設停用）
  - 例外紀錄與稽核紀錄自動保存期限（預設 90／365 天，每日清理；0.9.96 起改由排程作業執行，Token 用量也納入，預設 365 天）
  - 瀏覽器端 JavaScript 錯誤回報、慢操作 Warning（HTTP、資料庫指令、寄信、AI 呼叫）
- 稽核紀錄：登入、使用者／角色／權限異動等事件寫入 `AuditLog`，管理員可於 `/audit-logs` 查詢、匯出與清除；
  清除與清空動作本身也會留下紀錄（0.9.42）；0.9.78 起補齊分類／團隊／專案增刪改、專案附件、登出、Google SSO、
  自行變更密碼、頁面權限拒絕、匯出與自動清理；0.9.117 起每筆記錄來源 IP（清單、明細與 CSV 顯示，關鍵字可搜），0.9.123 起可依來源 IP 篩選；
  0.9.173 起可依目標類型＋目標識別精確查詢，分類、專案、團隊、使用者、角色清單每列有管理員專用的「異動歷程」（那一筆被誰新增、修改、刪除，含修改前後差異）；
  0.9.175 起每筆紀錄以 HMAC 雜湊鏈簽章防竄改，稽核頁可「驗證完整性」，每天 03:30 的排程發現被改、被刪就通知全體管理員（金鑰放 `AuditKeyPath`，刻意不進備份）
- Token 用量與費用：每次 LLM 呼叫記錄 token 與花費（USD／TWD），可依使用者／作業／模型／型別彙總，支援 CSV 與 PDF 匯出（0.9.14、0.9.17）
- AI 對話紀錄：保存每次 AI 呼叫實際送出的 Prompt 與取得的 Response（管理員專屬、預設保留 90 天自動過期），五種檢視、JSON／PDF 匯出，並與 Token 用量以呼叫識別碼互相連結（0.9.72）
- 排程作業：`/scheduled-jobs`，以 cron 排程的背景工作框架（0.9.96 起；現內建 17 個作業：10 個清理作業（含登入 Token 清理，0.10.0）、系統備份、稽核紀錄完整性檢查（0.9.175）、系統巡檢日報與容量快照（0.10.39；取代 0.9.161 的系統管理助理巡檢）、系統巡檢週報與月報（0.10.41）、密碼到期提醒），可看下次執行與上次結果、立即執行、停用；啟動時補跑錯過的時段，IIS 重疊回收也只跑一次（0.9.96）；已刪除的專案、分類、團隊、使用者、角色預設 90 天後自動永久刪除（0.9.97）
- 系統備份：`/backups`，每天 02:00 自動備份資料庫（一致快照）與資料根目錄 `DataRootPath` 底下全部的檔案（附件、例外堆疊檔、Token 原始檔、稽核內容檔、金鑰環、AI 對話紀錄與 Agent 對話內容檔等，0.10.58 起；稽核防竄改金鑰刻意不進備份）成 zip，保留 7 份；管理員可立即備份與下載；停站後以 `scripts/Restore-Backup.ps1` 還原（0.9.99）
- 站內通知與公告：右上角鈴鐺保存通知並即時更新，排程作業失敗會通知管理員與觸發者（同時寄信）；程式以 `INotificationSender` 發通知；管理員在 `/announcements` 對全體或角色／團隊發公告，每頁上方顯示、各自關閉（0.9.100）；
  0.9.125 起鈴鐺每則可刪除、可「清除已讀」，已讀的通知預設 7 天後自動清除（`NotificationSettings:ReadRetentionDays`）
- 密碼原則與登入鎖定：密碼長度、字元種類、不可重複最近幾組、有效天數與鎖定次數／分鐘都在系統參數調整；「下次登入須變更密碼」旗標；管理員可解鎖、鎖定時通知管理員；登入失敗訊息不透露帳號是否存在（0.9.101）
- 個人資料：`/Profile` 看自己的角色、團隊、密碼狀態與最近 20 筆登入紀錄，自己修改姓名；右上角改為姓名縮寫（0.9.102）；0.9.123 起登入紀錄與首頁「上一次登入」顯示來源 IP
- 工作階段失效：改密碼、停用、刪除、改角色或管理員身分、管理員「強制登出」都讓那個人所有已登入的瀏覽器與 API refresh 失效；自己改密碼的這台保持登入；Bearer 只接受 access token（0.9.103）
- 兩步驟驗證：使用者以驗證器 App 掃 QR 開啟（TOTP），10 組備用碼、記住這台裝置、同一組驗證碼只能用一次；角色或系統參數可強制使用；Google 與 Web API 登入也要第二步；管理員可重設（0.9.104）
- 團隊樹：團隊可設定上層團隊，上層看得到所有下屬團隊的資料；團隊清單以樹狀顯示；改名自動更新專案、分類與角色預設團隊；Web API 與畫面套用同一套團隊過濾，非管理員只能指派自己範圍內的團隊（0.9.105）
- 首頁儀表板：首頁改為精簡歡迎列＋快速入口＋小工具區（我的通知、我的帳號、排程作業〔管理員〕）；小工具依權限過濾、各自有錯誤邊界，新增一個只要寫元件並登記一行（0.9.106）
- 通用匯出：專案、分類、團隊、使用者頁「匯出 Excel」，依目前條件與團隊範圍、上限 10000 筆、寫稽核；診斷頁的 CSV 匯出收斂到同一個服務（0.9.107）
- AI 提示詞：管理員在畫面上修改日誌分析與例外分析的提示詞，存成版本、可切回；防注入與 PDF 格式規則固定附加、改不到（0.9.108）
- AI 用量上限：全系統與每人的每日、每月新台幣上限（系統參數），達到時不再送出 AI 呼叫，80%／100% 通知本人或管理員；健康檢測記帳不擋（0.9.109）
- Agent 骨架：Agent 寫在 C#，工具依使用者權限執行、會改資料的工具要使用者核准、執行與被擋都寫稽核；同一次執行的多次模型呼叫以執行編號串起；各 AI 功能可在系統參數「AI 模型」指定模型（0.9.142）；簡單工作可用設定檔的快速模型 `AiSettings:FastModel`（0.10.22）。現行由系統管理助理使用；0.9.142～0.10.21 的範例頁「Agent 測試台」「Agent 工作流程」（選單「AI 助理」）0.10.22 起已移除，可從 git 標籤 `AI助理-0.10.21` 取回
- Agent 對話保存：系統管理助理的對話自動保存在左側「我的對話」，只有本人看得到，可以接續（AI 記得前文、停在核准的重新跳核准窗）、重新命名、刪除；最後一次對話超過保留天數（系統參數，預設 90 天）自動刪除，資料保留頁多一列「Agent 對話」，備份可選擇是否包含（0.9.143）
- 系統管理助理（0.9.155 起）：選單「系統管理 › 系統管理助理」（`/admin-assistant`，只限管理員；`Menu.json` 掛在「管理助理」子群組，0.10.75 起只有一項的群組直接攤平），管理員以對話查詢系統狀態（健康、錯誤、排程、備份、用量、帳號安全），每則訊息先分派給帳號與權限、監控與診斷、AI 管理、系統設定與維運四位專家；要修改時一律先跳核准窗，無法復原的動作要紅字確認；0.9.161 起每天 07:30 由排程作業定時巡檢，報告存在「巡檢報告」，有注意／異常時通知所有管理員並寄信（0.10.39 起由系統巡檢報告取代）；0.10.42 起對話中的巡檢改用系統巡檢報告的規則引擎（工具 `run_system_report`，不經核准窗的明文例外）
- 系統巡檢報告（0.10.39 起）：`/system-reports`（只限管理員），每天一份有紅、橙、黃、綠燈號的日報，涵蓋健康、錯誤、排程、備份、磁碟容量、寄信、AI 與帳號安全；燈號由程式規則判定，每一項寫出不處理會怎樣、怎麼處理、處理完會怎樣，並依每天的容量快照預估磁碟用完日期；AI 只寫說明（不進通知與 Email）；紅燈或橙燈才通知所有管理員。取代系統管理助理的定時巡檢；0.10.40 起報告可下載 PDF，通知信附上 PDF；0.10.41 起另有週報與月報（一律寄給所有管理員），加上趨勢比較、容量成長、備份可還原驗證，月報再加 AI 費用與每季帳號與權限清查；0.10.42 起系統管理助理說「幫我巡一下系統」（可指定區間，最多 31 天）時用同一套規則產生一份指定區間的報告，回覆下方可查看報告、下載 PDF
- CRUD 產生器一行到位：`New-CrudModule.ps1` 直接產生實體、Web API、頁面（軟刪除、並行、稽核、匯出、說明、測試，可選團隊範圍或管理員專屬）並完成所有登記與 migration；`Test-CrudGenerator.ps1` 驗證；畫面依權限顯示按鈕改用可測的 `<RequirePermission>`（0.9.110）；樣板照做下方「操作體驗」的慣例（複製、連線檢查、不可復原確認、刪除後復原、條件保留、編輯窗說明鈕等）
- 清單點狀態標籤切換：團隊、分類、使用者清單的「啟用／停用」標籤可直接點（停用先確認；沒有修改權限或已刪除時不可點；support 與自己不可停用；0.9.120）
- 列表多筆刪除：列表工具列勾選後出現「刪除選取（N）」，先列出要刪的項目再逐筆刪除，刪不掉的列出原因、每筆各記稽核（0.9.132）；0.10.70 起顯示「刪除中 n／N」並可停止，刪除後提示卡上有「復原」；0.10.71 起「顯示已刪除」時可「還原選取」
- 資料保留與清理：`/data-retention`，一頁列出每種會自動刪除的資料的數量、檔案空間、最舊一筆、保留規則與下次會清掉多少，可「立即清理」（0.9.133）；0.9.134 起可「自訂清除」
- AI 停止產生：日誌 AI 分析與 AI 例外分析的對話窗可在回覆途中按「停止產生」，保留已產生的內容（0.9.141）
- 系統參數：`/system-parameters`，管理員在畫面上修改系統名稱、保留天數、監控與告警門檻、流量與忘記密碼限制，存檔即生效、不需重啟，每次修改寫稽核（0.9.98）
- 全站視覺系統：粉梅暖雪色票收斂為 `wwwroot/theme.css` 單一來源，浮層果凍化、深梅側邊欄、共用狀態徽章（0.9.25–0.9.31）
- 操作體驗（0.10.60 起）：換頁先畫框架與骨架、頂端進度條；成功訊息是右下角綠色提示卡；伺服器連不上時畫面上方有連線狀態列，按了不送出並說明原因；
  清單每一筆都能「複製」（開新增視窗帶入，按「儲存」才建立）；按鈕處理中轉圈、防連點；錯誤訊息說出原因與下一步，沒有權限的頁面說明要找誰；
  永久刪除、清空全部這類無法復原的動作要輸入名稱或「確認」；有未儲存的變更時換頁先問，別人剛改過同一筆時載入最新並保留你的修改；
  日期、每頁筆數（10 筆）與按鈕用語全站一致；回到清單時搜尋條件、頁碼與排序還在；管理頁的技術用語改成中文為主、原文為輔；
  使用者管理每列低頻的操作收進「更多」
- API 安全基礎設施：依呼叫端分割的速率限制、安全回應標頭、上傳副檔名白名單（0.4.35）
- 分散式快取：`ICacheService` 統一抽象，透過 `appsettings.json` 在 Memory ↔ Redis 間切換（側邊選單已套用）
- Production 啟動安全檢查：JWT key、預設密碼、Swagger 暴露策略、Redis 連線字串、寄信設定（不可用 Pickup、Smtp 須填齊）
  與 AI 設定（填了金鑰時 `Model`、Azure 的 `Endpoint` 須齊）需明確設定；0.9.86 起錯誤訊息會說明「未設定環境時預設即為 Production（例如 IIS）」，
  並帶出 `PublicBaseUrl` 實際讀到的值
- Sidebar 導覽：JSON 定義、可收合、自動套用使用者角色權限；0.9.112 起寬螢幕預設展開並記住該瀏覽器上次的選擇（窄螢幕從收合開始）；0.10.75 起只剩一個看得到的子項的群組直接攤平，登出只在右上角使用者選單
- 頁面操作說明：每個登入後頁面的頂欄頁名旁都有說明鈕，開啟近滿版的「〈頁名〉・操作說明」窗（固定七段、相關頁面依權限過濾）；
  內容在 `Datas/HelpTopics.json` ＋ `Datas/Help/*.md`，由 `PageHelpCatalogTests` 守門（0.9.66–0.9.67）；0.9.121 起說明窗可切換字體「小／中／大」；
  0.10.72 起說明窗先看「一分鐘看懂」、可搜尋全部說明（只找看得到的頁面），要填資料的編輯窗標題列有說明鈕，直接打開對應的小節
- 右上角使用者選單「關於」對話窗：顯示系統名稱／描述／版本、啟動與已運作時間（0.4.45 起不再顯示 .NET 版本；0.10.73 起執行環境只給系統管理員看，已運作時間寫成「3 天 4 小時 5 分」）
- 語系固定 zh-TW（0.9.136 起移除 en-US），AntDesign 元件以繁中本地化
- 全站請求耗時 / 例外統一寫入 NLog
- 靜態資源外部對應（`/UploadFiles` → 實體下載目錄）：0.10.8 起移除，下載一律走一次性票證

---

## 5. 快速開始

> 需求：Windows 10 / 11、.NET 11 SDK（0.10.14 起；伺服器要裝 ASP.NET Core 11 Hosting Bundle）、IDE（支援 .NET 11 的 Visual Studio 2026 / Rider / VS Code）。

```powershell
# 1. 還原與編譯
cd src/MyProject
dotnet restore
dotnet build

# 2. 第一次跑（會自動建立目錄、套用 Migration、Seed 預設角色與帳號）
dotnet run --project MyProject.Web/MyProject.Web.csproj
```

預設帳號 / 密碼由 `appsettings.json` 之 `BootstrapSettings`（`SupportAccount` / `SupportPassword`）定義，首次啟動會自動建立 `support` 管理員帳號；`MagicObjectHelper.開發者帳號` 則用於後續識別並保護該開發者帳號。

外部目錄與資料庫檔位置由 `appsettings.json` 之 `SystemSettings.ExternalFileSystem` 控制，預設位於 `C:\Data\MyProject\…`（0.10.48 起不放 `C:\Data`：暫存區常被清理，資料、金鑰、備份會被誤刪），啟動時若不存在會自動建立。0.10.59 起只有資料根目錄 `DataRootPath` 寫完整路徑，其他 12 個寫相對於它的路徑（例如 `DB`），正式環境通常只要改 `DataRootPath`。

關於 EF Core Migration 指令請見 [docs/guides/EFCore.md](docs/guides/EFCore.md)。

> **第一次接觸本專案，或要用本腳手架開新系統**，請改讀 [VS Code 開發環境與新專案上手指南](docs/guides/VS%20Code%20開發環境與新專案上手指南.md) —— 涵蓋必備工具、VS Code 啟動與偵錯、User Secrets 機密設定、複製後的完整更名步驟與驗證清單。

---

## 6. 專案結構

```
.
├── readme.md                       ← 本檔（系統入口說明）
├── AGENTS.md / CLAUDE.md           ← LLM 協作行為準則與專案速查入口
├── .editorconfig                   ← 程式碼格式規則（提交前以 dotnet format --verify-no-changes 檢查）
├── global.json                     ← 鎖定 .NET SDK 版本
├── .vscode/                        ← VS Code 啟動／任務（單步任務與 quality-gate 一鍵關卡）／編輯器設定與建議擴充套件
├── docs/                           ← 系統設計與規範文件（依特性分類，見第 9 節）
│   ├── README.md                   ← 文件目錄索引與分類規則
│   ├── architecture/               ← 架構、資料模型、API/DTO 規範、開發慣例速查
│   ├── security/                   ← 認證、授權、密碼與機密金鑰
│   ├── features/                   ← 個別功能機制（腳手架總覽、快取、上傳、健康監控、AI 分析）
│   ├── guides/                     ← 開發/操作教學（VS Code 上手、CRUD、EFCore、測試）
│   ├── operations/                 ← 維護、部署、設定檔、品質檢查（含 CI 參考設計）
│   ├── prd/                        ← 產品需求文件（能力覆蓋矩陣 + 各能力 PRD）
│   └── changelog/                  ← 變更紀錄
├── scripts/                        ← Invoke-QualityGate.ps1 / Install-GitHooks.ps1 / New-StarterProject.ps1 / New-CrudModule.ps1（樣板在 crud-templates/）/ Test-CrudGenerator.ps1 / Restore-Backup.ps1 / Test-DocsEncoding.ps1 / Test-CoverageThreshold.ps1 / Start-E2EHost.ps1 / Invoke-E2ERegression.ps1（實機回歸，同時跑多支）/ e2e/（Playwright 實機腳本）
└── src/MyProject/
    ├── MyProject.slnx              ← 方案檔（新版 .slnx 格式）
    ├── Directory.Build.props       ← 共用建置屬性（Nullable、TreatWarningsAsErrors）
    ├── Directory.Build.rsp         ← MSBuild 參數（不重用建置節點，路徑大小寫不同也能發佈）
    ├── Directory.Packages.props    ← 套件版本單一來源（Central Package Management）
    ├── MyProject.Web/              ← API 主機（0.10.10 起沒有任何 Razor 元件；同站台時一併提供前端的靜態檔）
    │   ├── Shell/                  ← 外框 API 用的選單、操作說明、公告快取類別（0.10.10 起，原本在 Components/）
    │   ├── Hosting/                ← 同站台提供前端（UseFrontend、SPA 回退）與前端的 CSP（0.10.10 起）
    │   ├── Auditing/               ← 寫稽核的共用樣板 ViewAudit（操作者取自目前使用者；0.10.10 起，原本在 Components/Commons）
    │   ├── Downloads/              ← 一次性下載票證（專案附件、系統備份；0.10.3 起）
    │   ├── SystemReports/          ← 系統巡檢報告：規則引擎、容量預估、AI 說明、PDF 與寄送（0.10.39 起）
    │   ├── Controllers/            ← Web API（Project / Category / Team / Auth / Users / Roles / AuditLogs / EmailLogs / ExceptionLogs / Logs / LogLevel / AiCallLogs / TokenUsage / PromptTemplates / ScheduledJobs / SystemHealth / Backups / DataRetention / DatabaseUsage / SystemParameters / Announcements / Dashboard / Downloads / AdminAssistant …）
    │   ├── Extensions/             ← ★ 服務與中介軟體註冊（AddApplicationServices 等）
    │   ├── Configuration/          ← 強型別設定（CacheSettings、RateLimitSettings …）與 StartupSafetyValidator
    │   ├── Auth/                   ← JwtTokenService、RecordAccessScopeProvider、SessionSettings（0.10.8 起取代 CookieSettings）、WebSessionTokens、TwoFactorLoginTickets、GoogleLoginCodes
    │   ├── Ai/                     ← LLM 日誌／例外分析、PDF 報告、用量與計價、AI 串流保護（AiStreamGuard）、Agent（Agents/）；安全 Markdown 渲染 0.10.5 起在 Web.Client/Ai
    │   ├── Backup/                 ← 系統備份（VACUUM INTO 快照＋檔案打包成 zip）
    │   ├── Caching/                ← ICacheService（Memory ↔ Redis）
    │   ├── Dashboard/              ← 首頁儀表板小工具登記
    │   ├── DataRetention/          ← 資料保留與清理總覽
    │   ├── Diagnostics/            ← 例外紀錄管線、日誌查詢、錯誤追蹤碼、告警、保存期限、慢操作、瀏覽器錯誤回報
    │   ├── Email/                  ← 寄信實作（None／Pickup／Smtp）、背景寄信佇列
    │   ├── Export/                 ← 通用匯出（TabularExport、業務頁 Excel）與各管理頁 CSV 欄位定義（稽核、例外、AI 對話紀錄、Token 用量）
    │   ├── Streaming/              ← NDJSON 串流回應（NdjsonResult，0.10.5 起，AI 逐字顯示；0.10.7 起心跳 NdjsonHeartbeat 與通知推播 NotificationPushStream）
    │   ├── Fonts/                  ← PDF 內嵌中文字型（Noto Sans TC）與授權
    │   ├── Health/                 ← 健康檢查與計分
    │   ├── Properties/             ← launchSettings.json、發行設定檔
    │   ├── Scheduling/             ← 排程作業框架與內建作業（Jobs/）
    │   ├── nlog.config
    │   ├── Datas/Menu.json         ← Sidebar 導覽與權限定義
    │   ├── Datas/HelpTopics.json   ← 頁面操作說明索引（路由 → 標題 → 檔名）
    │   ├── Datas/Help/             ← 各頁操作說明內容（*.md，UTF-8 含 BOM）
    │   ├── Filters/                ← ApiValidationFilter、HasPermission、AdminOnly／SignedInUser（0.10.4 起）等
    │   ├── Program.cs              ← 啟動主程式
    │   └── appsettings.json        ← 系統設定（含 SystemVersion）
    ├── MyProject.Web.Client/       ← WASM 前端（0.10.0 起）：Pages／Views（0.10.2 起含分類、團隊，0.10.3 起含專案，0.10.4 起含使用者、角色、稽核紀錄、寄信紀錄，0.10.5 起含日誌檢視、日誌等級、系統例外、AI 對話紀錄、Token 用量、AI 提示詞，0.10.6 起含排程作業、系統健康、系統備份、資料保留、資料庫用量、系統參數、公告管理與首頁，0.10.7 起含系統管理助理，0.10.8 起含變更密碼、兩步驟驗證設定、啟動頁、錯誤頁、找不到頁面與登入相關六頁，0.10.39 起含系統巡檢報告，共 35 頁＝全部頁面；0.10.7 加入的 Agent 測試台、Agent 工作流程 0.10.22 起已移除）／Layout（WASM 版外框，0.10.7 起含通知推播連線 ClientPushConnection；0.10.8 起另有 ClientEmptyLayout、ClientNoFooterLayout）、Ai（伺服器與 WASM 共用的 AI 型別與安全 Markdown 渲染）、Api（CrudApi 與各模組用戶端）、Auth（PagePermissions；0.10.8 起 ClientSession、TokenStore、LoginStorage 等純 Token 工作階段）；Commons/ 放共用元件（0.10.9 起畫面只在這個專案；OverlayStyles、StatusPill、ConfirmDialog、ViewNotification、ToastHost、RequirePermission、AuditHistoryDialog、ServerReachability、FormSaveFeedback、UnsavedChangesGuard、ListQueryState、RowMoreActions …）；0.10.10 起是獨立的靜態站台：wwwroot/ 放入口頁 index.html、theme.css 等全站靜態檔與 appsettings.json（ApiBaseUrl），web.config 是 IIS 靜態站設定；0.10.11 起 wwwroot/ 另有 PWA 的 manifest.webmanifest、service-worker.js（開發用）／service-worker.published.js（發佈用）與 js/pwa.js
    ├── MyProject.Business/
    │   ├── Services/DataAccess/    ← Domain Service（CRUD）
    │   ├── Services/Other/         ← CurrentUserLoader、CurrentUserService 等
    │   └── Mappers/                ← 物件對應（Mapperly，編譯時產生；0.10.23 起取代 AutoMapper）
    ├── MyProject.AccessDatas/
    │   ├── BackendDBContext.cs
    │   ├── Models/                 ← Entity（MyUser、Project、Category、Team…）
    │   └── Migrations/
    ├── MyProject.Models/           ← AdapterModel、Systems
    ├── MyProject.Dtos/             ← API DTO（含 ApiResult/PagedResult）
    ├── MyProject.Share/            ← Helpers、Extensions
    └── MyProject.Tests/            ← xUnit 測試（含慣例守門測試；Components/ 為 bUnit 元件測試）
```

---

## 7. 設定檔說明（`appsettings.json`）

| 區段 | 用途 |
|------|------|
| `AllowedHosts` | 允許的 Host 標頭白名單，預設 `*`。 |
| `Logging` | .NET 預設記錄等級設定（NLog 啟動後會接管實際輸出）。 |
| `Swagger.EnabledInProduction` | 是否在 Production 環境暴露 Swagger UI，預設 `false`。 |
| `Security.ReturnExceptionDetails` | 是否於 `ApiResult.Exception` 回傳例外細節；`null` 時依環境決定。 |
| `Security.RedirectToHttps` | 是否把 http 自動轉到 https 並送 HSTS（0.10.78 起，預設 `false`：http 與 https 各自都能開）；https 憑證確定有效才開啟。 |
| `Cors.AllowedOrigins` | CORS 允許來源白名單（陣列）：前端以外還有別的網站要跨網域呼叫 API 時才填；留空表示不額外開放跨來源。 |
| `ClientSettings.BaseUrl` | 前端的網址（0.10.10 起）：留空＝同站台（API 主機一併提供前端）；前端另外部署成獨立站台時填它的網址（正式環境必須 https），API 主機就只提供 API、CORS 允許它，Google 登入與信中連結導回它。見[正式部署與安全檢查清單](docs/operations/正式部署與安全檢查清單.md)。 |
| `RateLimit.ApiRequestsPerMinute` | 一般 API 每分鐘配額，**每個呼叫端各自計算**，預設 `120`。 |
| `RateLimit.LoginRequestsPerMinute` | 登入端點每分鐘配額，預設 `10`（比一般 API 嚴格）。 |
| `ForwardedHeaders.KnownProxies` / `KnownNetworks` | **預設未寫入 `appsettings.json`**（程式面支援，未設定時採空白預設）。信任的反向代理 IP／網段；走代理時必設，否則來源 IP 會全部變成代理伺服器且 `X-Forwarded-For` 可被偽造。 |
| `CacheSettings.Provider` | 快取 provider，支援 `Memory` 與 `Redis`，預設 `Memory`（見 [分散式快取機制](docs/features/分散式快取機制.md)）。 |
| `CacheSettings.RedisConnection` | `Provider=Redis` 時的 Redis 連線字串；Production 使用 Redis 時必須設定。 |
| `CacheSettings.InstanceName` | Redis 快取鍵前綴，預設 `MyProject:`。 |
| `CacheSettings.DefaultExpirationMinutes` | 快取項目預設存活時間（分鐘），預設 `30`。 |
| `EmailSettings` | 寄信服務（0.9.59 起）：`Provider`（`None` 預設／`Pickup` 開發用／`Smtp`）、`Host`、`Port`、`Security`、`UserName`、`Password`、`FromAddress`、`FromName`、`PickupDirectory`、`PublicBaseUrl`、`TimeoutSeconds`。⚠️ `Password` 一律留空、走 User Secrets 或環境變數；Production 不可用 `Pickup`，用 `Smtp` 時須填 `Host`／`FromAddress`／`PublicBaseUrl`。 |
| `PasswordResetSettings` | 忘記密碼（0.9.60 起）：`TokenLifetimeMinutes`（重設連結效期，預設 30 分）、`RequestCooldownSeconds`（同帳號申請間隔，預設 60 秒）。只在寄信啟用時有作用。 |
| `NLog.BasePath` | NLog 寫入的根目錄；專案會在其下建立 `MyProject.Web` 子目錄並輸出檔案日誌。 |
| `JwtSettings` | Web API JWT 設定：`Issuer`、`Audience`、`SigningKey`、`AccessTokenMinutes`、`RefreshTokenDays`、`ClockSkewMinutes`；Production 啟動時若仍為開發用 `SigningKey` 會中止啟動。 |
| `SessionSettings` | 網頁登入能維持多久（0.10.8 起，取代 `CookieSettings`；舊鍵仍相容、啟動時記警告）：`IdleTimeoutMinutes`（未勾「記住我」多久沒使用要重新登入，預設 480 分，關掉分頁也會登出）、`IdleTimeoutSliding`（預設 `true` 每次使用重新起算；`false` 為從登入起的絕對上限）、`RememberMeDays`（勾了「記住我」整個登入最長幾天，預設 30）、`AccessTokenMinutes`（網頁存取 Token 效期，預設 15 分）、`ValidationIntervalMinutes`（工作階段失效的重新檢查間隔，預設 5 分）。超出範圍啟動失敗。見 [日誌與設定檔說明](docs/operations/日誌與設定檔說明.md)。 |
| `BootstrapSettings` | 預設 `support` 帳號種子設定：`SupportAccount` / `SupportName` / `SupportEmail` / `SupportPassword`（首次啟動建立，重啟時更新密碼）。 |
| `GoogleOAuthSettings` | Google OAuth2 第三方登入：`Enabled`、`ClientId`、`ClientSecret`、`DefaultRoleName`（見 [Google OAuth2 第三方登入](docs/security/Google%20OAuth2%20第三方登入.md)）。 |
| `SystemSettings.SystemInformation.SystemName` | 顯示用系統名稱。 |
| `SystemSettings.SystemInformation.SystemDescription` | 顯示用系統描述。 |
| **`SystemSettings.SystemInformation.SystemVersion`** | **唯一版本來源**，有建置內容的異動必須遞增（見第 8 節）。 |
| `SystemSettings.ExternalFileSystem.DataRootPath` | 資料根目錄（0.10.58 起，預設 `C:\Data\MyProject`）：系統備份打包它底下全部的目錄與檔案（不含 `BackupPath`、`AuditKeyPath`，資料庫改放快照）；不可是磁碟根目錄。0.10.59 起下列 12 個資料目錄可寫相對於它的路徑（出貨值 `DB`、`Download`…；完整路徑照原樣使用）。 |
| `SystemSettings.ExternalFileSystem.DatabasePath` | SQLite 資料庫檔放置目錄。 |
| `SystemSettings.ExternalFileSystem.DownloadPath` | 下載用的實體目錄（0.10.8 起不再掛成 `/UploadFiles` 靜態路徑；下載一律走一次性票證）。 |
| `SystemSettings.ExternalFileSystem.UploadPath` | 通用上傳暫存目錄。 |
| `SystemSettings.ExternalFileSystem.ProjectFilePath` | 專案附件根目錄（再依年/月細分）。 |
| `SystemSettings.ExternalFileSystem.ExceptionPath` | 系統例外紀錄的堆疊追蹤檔放置目錄（0.9.11 起）。 |
| `SystemSettings.ExternalFileSystem.TokenUsagePath` | LLM 原始 usage JSON 放置目錄（0.9.14 起）。 |
| `SystemSettings.ExternalFileSystem.AiCallLogPath` | AI 對話紀錄的內容檔目錄（完整 Prompt／Response，0.9.72 起）。⚠️ 內容含日誌與例外堆疊，**絕不可放在 `DownloadPath` 底下**。 |
| `SystemSettings.ExternalFileSystem.AiAgentConversationPath` | Agent 對話的內容檔目錄（0.9.143 起；現行是系統管理助理的對話與系統巡檢報告的內容檔）。⚠️ 內容含使用者與 AI 的對話、工具查到的業務資料，**絕不可放在 `DownloadPath` 底下**。 |
| `SystemSettings.ExternalFileSystem.AuditContentPath` | 稽核紀錄的詳細內容檔目錄（0.9.131 起）：修改前後差異與完整查詢條件，系統備份會打包、清除時同步刪檔。⚠️ 可能含 Email、姓名與搜尋原文，**絕不可放在 `DownloadPath` 底下**。 |
| `SystemSettings.ExternalFileSystem.BackupPath` | 系統備份 zip 放置目錄（0.9.99 起）。 |
| `SystemSettings.ExternalFileSystem.DataProtectionKeyPath` | ASP.NET Core Data Protection 金鑰環目錄（0.9.39 起）。0.10.8 起以此加密兩步驟驗證的待驗票證、記住裝置 Token、設定票證、Google 登入的暫存 Cookie 與兩步驟驗證金鑰；⚠️ 金鑰換掉記住的裝置要重新驗證、兩步驟驗證金鑰解不開；多機部署須共用此目錄。 |
| `SystemSettings.ExternalFileSystem.AuditKeyPath` | 稽核紀錄防竄改金鑰目錄（0.9.175 起）：`audit-hmac.key`（第一次寫稽核時自動產生）與每天檢查留下的檢查點。⚠️ **刻意不進系統備份**，不可與其他資料目錄重疊、不可在網站目錄底下（啟動時檢查）；請另外離線保存金鑰檔，換主機時一起帶過去。 |
| `SystemSettings.Upload.AllowedExtensions` | **預設未寫入 `appsettings.json`**。允許上傳的副檔名白名單（陣列）；留空採用 `UploadFileTypePolicy` 內建預設（不含 `.html`/`.svg`/`.exe` 等）。 |
| `AiSettings` | 日誌 AI 分析：`Provider`（`AzureOpenAI` / `OpenAI`）、`Endpoint`、`ApiKey`、`Model`、選填的快速模型 `FastModel`（0.10.22 起，給簡單工作用，空白＝用 `Model`）與 `TimeoutSeconds`（預設 600 秒）；其餘欄位刻意不寫進範本、走程式預設，完整預設值表見 [AI 日誌分析 §2.1](docs/features/AI日誌分析.md)。Azure 走 v1 API，`Endpoint` 直接貼入口網站的「Azure OpenAI 端點」、`Model` 填部署名稱；OpenAI 則 `Endpoint` 留空、`Model` 填模型 id。沒有獨立的啟用開關，**有沒有填 `ApiKey` 就是開關**。⚠️ `ApiKey` 在 `appsettings.json` 一律留空，實際值走 User Secrets 或環境變數。 |
| `AiReasoningSettings` | 各 Agent 功能的推論等級（0.9.168 起）：`AdminAssistant`，空白＝沿用 `AiSettings:AgentReasoningEffort`；系統參數頁「AI 模型」分類可改 |
| `AiModelSettings` | 各 AI 功能使用的模型（0.9.142 起）：`LogAnalysis`、`ExceptionAnalysis`、`AdminAssistant`、`AdminAssistantRouter`（系統管理助理與其路由判斷，0.9.155 起；路由空白時用 `AiSettings:FastModel`，那也空白才用 `AdminAssistant`），**空字串＝用 `AiSettings:Model`**（Azure 填部署名稱）；通常在系統參數頁「AI 模型」調整。見 [日誌與設定檔說明 §4.17](docs/operations/日誌與設定檔說明.md)。 |
| `AiQuotaSettings` | AI 用量上限（0.9.109 起）：全系統與每人的每日、每月新台幣上限（`GlobalDailyTwd`、`GlobalMonthlyTwd`、`PerUserDailyTwd`、`PerUserMonthlyTwd`，`0`＝不限制）；通常在系統參數頁「AI 用量」調整。見 [日誌與設定檔說明 §4.16](docs/operations/日誌與設定檔說明.md)。 |
| `AiPricingSettings` | LLM 費率表與匯率（0.9.17 起）。費用是**呼叫當下的快照**，改這裡不會回頭修正既有紀錄；模型找不到費率會記成「未定價」（不是 0）。費率表與模型比對規則見 [日誌與設定檔說明 §4.9](docs/operations/日誌與設定檔說明.md)。 |
| `AiCallLogSettings` | AI 對話紀錄：`Enabled`（預設 `true`）與 `RetentionDays`（預設 90，範圍 1～3650，超出啟動失敗）。停用只代表不再記，舊紀錄照樣過期。見 [日誌與設定檔說明 §4.10](docs/operations/日誌與設定檔說明.md)。 |
| `AiAgentConversationSettings` | Agent 對話（0.9.143 起；現行是系統管理助理的對話）：`RetentionDays`（預設 90，範圍 1～3650，超出啟動失敗），最後一次對話超過天數就連同內容檔刪除；通常在系統參數頁「資料保留」調整。見 [日誌與設定檔說明 §4.10.1](docs/operations/日誌與設定檔說明.md)。 |
| `SystemReportSettings` | 系統巡檢報告（0.10.39 起，取代 `AdminPatrolSettings`）：`DailyTime`（日報產生時間，預設 07:30；不能用 `ScheduledJobSettings:Jobs` 覆寫）、`AiNarrativeEnabled`、容量紅橙黃燈門檻、`DailyRetentionDays`（預設 90，範圍 1～3650，舊版巡檢報告也用它）、`CapacitySnapshotRetentionDays`（預設 730，範圍 30～3650）；全部可在系統參數頁改。見 [日誌與設定檔說明](docs/operations/日誌與設定檔說明.md)。 |
| `LogRetentionSettings` | 自動保存期限（0.9.78 起）：`ExceptionLogDays`（系統例外紀錄，預設 90）、`AuditLogDays`（稽核紀錄，預設 365）、`TokenUsageLogDays`（Token 用量，預設 365，0.9.96 起），範圍 0～36500，`0`＝不自動清理；0.9.174 起另有 `AuditBrowsingLogDays`（瀏覽類稽核，預設 90）；0.9.96 起由排程作業清理（預設每日 03:00）。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `AuditLogSettings` | 稽核記錄範圍（0.9.174 起）：`RecordFieldChanges`（記錄修改前後差異）、`RecordBrowsing`（記錄換頁、搜尋、查看等瀏覽類事件），出廠 `RecordFieldChanges=false`、`RecordBrowsing=true`（0.10.49 起）；登入、權限拒絕、新增、修改、刪除永遠照記；通常在系統參數頁「資料保留」切換。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `SoftDeleteSettings` | 已刪除資料（0.9.97 起）：`PurgeAfterDays`（預設 90，`0`＝不自動永久刪除），專案、分類、團隊、使用者、角色刪除超過天數後永久刪除。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `BackupSettings` | 系統備份（0.9.99 起）：`KeepCount`（保留份數，預設 7）。0.10.58 起備份範圍是 `SystemSettings:ExternalFileSystem:DataRootPath`（資料根目錄）底下全部（含 AI 對話紀錄與 Agent 對話內容檔，不含 `BackupPath`、`AuditKeyPath`），`IncludeAiCallLogs`、`IncludeAiAgentConversations` 已移除。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `EmailDeliverySettings` | 寄信佇列（0.9.167 起）：`MaxRetries`（暫時性失敗重試次數，預設 3）、`RetentionDays`（寄信紀錄保留天數，預設 90，待寄的不刪）。見 [日誌與設定檔說明 §4.3.2.2](docs/operations/日誌與設定檔說明.md) |
| `NotificationSettings` | 站內通知（0.9.100 起）：`RetentionDays`（預設 90）、`ReadRetentionDays`（已讀後保留天數，預設 7，0.9.125 起）。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `PasswordPolicySettings` | 密碼原則（0.9.101 起）：最少字元數、字元種類、不可重複最近幾組、有效天數（`ExpiryDays`，預設 0＝不過期）。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `LoginFailureAlertSettings` | 登入失敗告警（0.9.166 起）：全系統 `WindowMinutes`（預設 10）分鐘內登入失敗達 `Threshold`（預設 20，`0`＝不告警）次就通知全體管理員並寄信，`CooldownMinutes`（預設 60）內不重發。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md) |
| `LockoutSettings` | 登入鎖定（0.9.101 起）：`MaxFailedAttempts`（預設 5）、`LockoutMinutes`（預設 15）。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `TwoFactorSettings` | 兩步驟驗證（0.9.104 起）：`RequireForAdmins`（預設 `false`）、`RememberDeviceDays`（預設 30）。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `ScheduledJobSettings` | 排程作業（0.9.96 起）：`Enabled`（總開關）、`JobRunRetentionDays`（執行紀錄保留天數，預設 90）、`Jobs:{作業}:Cron`（各作業執行時間）。見 [日誌與設定檔說明 §4.11](docs/operations/日誌與設定檔說明.md)。 |
| `ExceptionAlertSettings` | 系統例外 Email 告警（0.9.78 起）：`Recipients`（預設空清單＝停用）、`BurstThreshold`／`BurstWindowMinutes`（暴增門檻，預設 20 次／10 分）、`PerSignatureCooldownMinutes`（預設 60）、`MaxEmailsPerHour`（預設 20）。需寄信已啟用。見 [日誌與設定檔說明 §4.12](docs/operations/日誌與設定檔說明.md)。 |
| `SlowOperationSettings` | 慢操作門檻（0.9.79 起，毫秒，超過記 Warning，`0`＝停用）：`HttpRequestMs`（3000）、`DbCommandMs`（1000）、`ExternalCallMs`（寄信，10000）、`AiCallMs`（60000）。見 [日誌與設定檔說明 §4.13](docs/operations/日誌與設定檔說明.md)。 |
| `ClientErrorReporting` | 瀏覽器端錯誤與事件回報（0.9.79 起；0.10.36 起含登入前、連線中斷、資源載入、CSP）：`Enabled`（預設 `true`）、`MaxPerCircuitPerMinute`（預設 10，範圍 1～1000）。見 [日誌與設定檔說明 §4.14](docs/operations/日誌與設定檔說明.md)。 |

> 本表是摘要。**完整且具權威性的逐鍵說明在 [docs/operations/日誌與設定檔說明.md](docs/operations/日誌與設定檔說明.md) §4**
> —— 新增 `appsettings.json` 區段時請以那份為主、本表為輔（見 [維護規範](docs/operations/維護規範.md) §2）。

---

## 8. 版本管理與維護規範（**重要**）

本專案採用單一版本來源策略。請務必遵守下列規範：

1. **有建置內容就必須 bump 版本**：
   有建置內容（程式、設定、會隨網站發佈的檔案，例如 `Datas/Help` 的操作說明）時，將 `appsettings.json` 之 `SystemSettings.SystemInformation.SystemVersion` 的**最後一碼（Patch）+1**（例：`0.4.0 → 0.4.1`，不進位、不依異動性質區分），並把括號內日期更新為當天；只改 `docs/` 或根目錄文件不升版。

   ```json
   "SystemVersion": "0.4.1 (2026/06/22)"
   ```

   `SystemVersion` 為有建置內容的提交都應 bump 的最小單位。版號顯示格式為 `Major.Minor.Patch (YYYY/MM/DD)`；遞增規則詳見 [docs/operations/維護規範.md](docs/operations/維護規範.md) 第 1.2 節。

2. **影響到既有文件就必須同步更新**：
   只要本次異動會改變既有功能、模組、API、資料表、設定欄位或 UI 行為，必須同步修訂相關文件。對應表詳見 [docs/operations/維護規範.md](docs/operations/維護規範.md)。

3. **檔案編碼**：
   `docs/` 下與根目錄的所有 `.md` 一律使用 **UTF-8 含 BOM**（提交前在本機以 [`scripts/Test-DocsEncoding.ps1`](scripts/Test-DocsEncoding.ps1) 遞迴檢查，缺 BOM 或含亂碼即失敗）；其餘原始碼、設定檔採 UTF-8 即可。提交前需自行確認繁體中文無亂碼。

4. **撰寫文件時請對應實際 codebase**：
   引用程式檔請使用 `相對路徑:行號` 格式，避免假設、推測或外部連結失效。

5. **提交前跑完品質關卡**（專案**沒有 CI**，2026-09-20 已移除 GitHub Actions 工作流程，這是唯一的關卡）：
   一行指令依序跑 restore、Release 建置（0 warning）、format、約 3,900 個測試（同時蒐集覆蓋率）、覆蓋率門檻、文件編碼、CRUD 產生器錨點、弱點掃描共 8 步，遇到失敗就停；
   VS Code 可跑 `.vscode/tasks.json` 的 `quality-gate` 任務。想在每次 push 前自動執行，可選用 `pwsh ./scripts/Install-GitHooks.ps1`。

   ```powershell
   pwsh ./scripts/Invoke-QualityGate.ps1          # -Quick 略過弱點掃描
   ```

   衍生專案若要建立 CI，可依 [CI-CD 與品質檢查](docs/operations/CI-CD與品質檢查.md) 的參考設計建立。

---

## 9. 文件索引

完整分類規則與清單見 [docs/README.md](docs/README.md)；新增文件請先依特性歸入既有子目錄，無適用分類時自動新增英文小寫目錄並同步該索引與本節。

### 架構與設計（architecture）

- [開發慣例與限制速查](docs/architecture/開發慣例與限制速查.md) — **AI/開發者必讀**：分層、SQLite migration、DbContextFactory（0.4.36 起取代追蹤清理）、權限同步等不變量速查。
- [架構總覽](docs/architecture/架構總覽.md) — 8 個專案（0.10.0 起含 WASM 前端 MyProject.Web.Client）分層、依賴方向、啟動流程、DI 註冊清單。
- [MAF AI 呼叫架構](docs/architecture/MAF-AI呼叫架構.md) — 所有 LLM 呼叫經 Microsoft Agent Framework 送出（0.9.140 起）：管線、記帳中介層、技術決定、Agent 骨架、快速模型與選模型順序、對話保存（多 Agent 工作流程 0.10.22 起已移除）。
- [資料模型與資料庫](docs/architecture/資料模型與資料庫.md) — `BackendDBContext`、主要 Entity、關聯與刪除政策。
- [DTO 與模型邊界規範](docs/architecture/DTO%20與模型邊界規範.md) — API / UI / Business / Entity 資料邊界原則與新 CRUD 模組待辦。
- [Web API 設計慣例](docs/architecture/Web%20API%20設計慣例.md) — Controller 樣板、`ApiResult<T>`、`PagedResult<T>`、Search DTO。
- [Web API 端點目錄](docs/architecture/Web%20API%20端點目錄.md) — 全部 controller 的實際路由、授權與回傳型別對照表。
- [對話窗 UI 設計規範](docs/architecture/對話窗%20UI%20設計規範.md) — 表單窗的滿版 2 欄版型與未儲存保護、小型確認窗、通知與消息條的果凍視覺。
- [介面視覺設計規範](docs/architecture/介面視覺設計規範.md) — 常駐介面的分層強度、全站色票單一來源、樣式歸屬判準、側邊欄與表格規格、狀態徽章。
- [API Versioning 策略](docs/architecture/API%20Versioning%20策略.md) — 所有 API 掛在 `/api/v1/...`（0.10.43 起移除沒有版本號的相容路由）、Swagger v1 分組與後續導入策略。

### 認證與安全（security）

- [認證授權與權限機制](docs/security/認證授權與權限機制.md) — 純 Token 登入（0.10.8 起；效期、撤銷、票證、新分頁取得 Token、強制設定閘門）、Claims、RBAC 關聯表與角色／團隊指派、動作級授權、`<RequirePermission>` 與稽核事件。
- [密碼種類與儲存機制](docs/security/密碼種類與儲存機制.md) — 密碼種類盤點、`MyUser.Password` 雜湊、種子密碼與機密金鑰。
- [Google OAuth2 第三方登入](docs/security/Google%20OAuth2%20第三方登入.md) — Google SSO 設定、自動建帳與審核、串接權控（0.9.63 起不支援 API／JWT）。
- [記住我登入原理說明](docs/security/記住我登入原理說明.md) — 記住我（localStorage、30 天）與未勾（sessionStorage、閒置 8 小時）的 Token 原理；0.10.7 以前的 Cookie 做法列在沿革。

### 功能機制（features）

- [腳手架總覽與複刻上手](docs/features/腳手架總覽與複刻上手.md) — ⭐ 新手入口：為什麼需要腳手架、已內建的企業共通功能、vibe coding 提示詞、複刻步驟與後續待辦（0.9.82）；0.9.116 起附章節目錄、25 題 FAQ（含用 Claude Code／Codex 開發的注意事項）與名詞解釋附錄。
- [分散式快取機制](docs/features/分散式快取機制.md) — `ICacheService`、Memory ↔ Redis 切換、選單快取與失效行為。
- [檔案上傳機制](docs/features/檔案上傳機制.md) — 專案附件、年月目錄、刪除同步、1GB 上限與副檔名白名單（0.4.35）。
- [系統健康監控](docs/features/系統健康監控.md) — 健康百分比、紅黃綠燈號、部署探針與最近 24 小時 WARN 以上日誌。
- [AI 日誌分析](docs/features/AI日誌分析.md) — 日誌送 Azure OpenAI／OpenAI 整理、Markdown 安全渲染管線、PDF 報告與內嵌中文字型（0.9.4）。
- [AI 例外分析](docs/features/AI例外分析.md) — 例外明細送 AI 產生分析報告、多輪追問、複製對話與 PDF 下載（0.9.68）。
- [系統管理助理](docs/features/系統管理助理.md) — 管理員以對話查詢與管理系統、分派給四位專家、修改前核准與無法復原動作的紅字確認（0.9.155 起；0.9.161 定時巡檢，0.10.39 起由系統巡檢報告取代；0.10.42 起對話巡檢改用系統巡檢報告的規則）。

### 開發與操作指南（guides）

- [VS Code 開發環境與新專案上手指南](docs/guides/VS%20Code%20開發環境與新專案上手指南.md) — **新手入口**：必備工具、VS Code 啟動與偵錯、User Secrets 機密設定、品牌客製化（網頁圖示／品牌圖片／產品名稱與說明）、複製腳手架的完整更名步驟、驗證清單與疑難排解。
- [建立一個新 CRUD 操作網頁說明](docs/guides/建立一個新%20CRUD%20操作網頁說明.md) — `scripts/New-CrudModule.ps1` 一行產生並登記新模組（0.9.110 起）與產生後的檢查清單
- [腳手架開發指引](docs/guides/腳手架開發指引.md) — **總指引兼技術與參數百科**：16 項技術各自在解決什麼問題與怎麼調、設定檔逐鍵、沒寫在設定檔裡的旋鈕、**權控機制白話導讀（§6）與權限控管技術細節（§7）**、換色與換主題、還缺什麼與還能加什麼、部署維運、AI 協作約束。
- [新手完整操作指南](docs/guides/新手完整操作指南.md) — 使用手冊：寫給使用系統的人，從觀念、登入到每個畫面的欄位與按鈕、FAQ。
- [使用手冊寫作規範](docs/guides/使用手冊寫作規範.md) — 使用手冊的章節結構、樣板與同步規則；複刻的新系統照它改寫手冊。
- [畫面與欄位字典](docs/guides/畫面與欄位字典.md) — 每一個畫面與每一個欄位的意思、用途與陷阱。
- [腳手架新專案啟動流程](docs/guides/腳手架新專案啟動流程.md) — 從本腳手架複製成新系統的改名與設定檢查清單（操作細節見上方上手指南）。
- [EFCore 指令備忘](docs/guides/EFCore.md) — Migration 指令範本。
- [測試指南](docs/guides/測試指南.md) — 測試類別、本機執行、整合測試與覆蓋率。
- `scripts/New-StarterProject.ps1` — 從本腳手架複製新專案並替換 namespace / project 名稱；**整個方案執行一次即可**，`.slnx` 內 8 個專案（0.10.0 起含 `MyProject.Web.Client`）會一起改名；0.9.116 起開跑前會確認腳手架來源是最新的（工作目錄乾淨、在 `main`、不落後 origin），否則中止（`-AllowUnsyncedSource` 可放行）。
- `scripts/New-CrudModule.ps1` — 一行產生新 CRUD 模組（15 個樣板檔，含物件對應〔0.10.23 起〕、操作說明初稿、服務測試與 API 測試，另在使用手冊補一節，對齊現行慣例；0.10.2 起頁面以 WebAssembly 執行、Controller 走服務），並自動完成所有登記與 migration（0.9.110 起）；改了樣板跑 `scripts/Test-CrudGenerator.ps1` 驗證（0.10.2 起含瀏覽器實跑）。

### 維運與部署（operations）

- [維護規範](docs/operations/維護規範.md) — 版本 bump、文件同步、commit 前自我檢查清單。
- [正式部署與安全檢查清單](docs/operations/正式部署與安全檢查清單.md) — 上線前 JWT、預設帳號、Swagger、例外揭露等必查項目；前端同站台與雙站台兩種部署方式（0.10.10 起）。
- [連線問題排查手冊](docs/operations/連線問題排查手冊.md) — 「打不開、連不上」的判斷流程、錯誤訊息對照與檢查指令；系統已處理的第一次開啟問題（0.10.78 起）。
- [日誌與設定檔說明](docs/operations/日誌與設定檔說明.md) — NLog 配置、各層級用法、`appsettings.json` 全表。
- [備份與還原操作手冊](docs/operations/備份與還原操作手冊.md) — 系統備份的範圍與理由、下載、停站後以 `scripts/Restore-Backup.ps1` 還原。
- [Gmail 寄信設定指南](docs/operations/Gmail寄信設定指南.md) — 用 Gmail 帳號寄信：應用程式密碼、`EmailSettings` 逐值設定與疑難排解。
- [AI 模型計費更新指南](docs/operations/AI模型計費更新指南.md) — 依 OpenAI 官方頁面更新 `AiPricingSettings` 的逐步流程（調價、新模型、Deprecated）。
- [CI-CD 與品質檢查](docs/operations/CI-CD與品質檢查.md) — 提交前本機品質關卡（8 步，`Invoke-QualityGate.ps1`）、文件編碼檢查、弱點掃描；並保留已移除之 GitHub Actions 流程作為衍生專案自建 CI 的參考設計。

### 產品需求文件（prd）

- [PRD 主控台（能力覆蓋矩陣）](docs/prd/README.md) — 以產品能力為單位的單一入口：能力→入口→程式來源→狀態。
- 各能力 PRD 一律由上方主控台的**能力覆蓋矩陣**索引，避免此處與 `docs/prd/README.md` 長期不同步。

### 架構遷移（migration）

- [WASM 改寫可行性分析報告](docs/migration/WASM改寫可行性分析報告.md) — Blazor Server → WebAssembly＋獨立 Web API 的可行性結論、現況盤點、37 個路由功能對照、技術決策與風險。
- [WASM 遷移計畫](docs/migration/WASM遷移計畫.md) — 12 個里程碑的範圍、固定流程、實機情境、進度與各里程碑測試報告（0.10.11 起 12 個里程碑全部完成，0.10.12 完成最終驗收）。
- [最終驗收報告](docs/migration/測試報告/最終驗收.md) — 依功能對照表逐項驗證，同站台與雙站台全部實機情境、真實模型 AI、離線與 PWA、看得到的瀏覽器巡檢全部通過；已知限制彙整。

### 變更紀錄（changelog）

- [docs/changelog/](docs/changelog/README.md) — 全部改版紀錄的單一索引（依版本新→舊）。
  此處刻意不重複列舉，避免三處索引長期不同步。

## 10. 參考連結

- AntDesign Blazor — https://antblazor.com/
- BlazorMaterialIcons — https://github.com/dimohy/BlazorMaterialIcons
- Google Material Icons — https://fonts.google.com/icons
- NLog — https://nlog-project.org/
- Mapperly — https://mapperly.riok.app/

---

## 11. 授權與貢獻

本專案為內部樣板，請依團隊約定條款使用。提交異動前請確認已遵守第 8 節「版本管理與維護規範」全部要求。

內含的第三方資產：`src/MyProject/MyProject.Web/Fonts/NotoSansTC-Regular.ttf` 為 Google Noto Sans TC，
以 [SIL Open Font License 1.1](src/MyProject/MyProject.Web/Fonts/OFL.txt) 釋出，明確允許內嵌與重新發行。
字型的來源與產生方式見 [`Fonts/README.md`](src/MyProject/MyProject.Web/Fonts/README.md)。
