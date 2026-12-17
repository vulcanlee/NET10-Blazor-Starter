# 系統健康監控 PRD

- 文件版本：1.22
- 文件狀態：已實作
- 現行系統版本：0.10.76
- 首次實作版本：既有腳手架核心功能
- 最後核對日期：2026/12/17

## 一、目標與範圍

提供維運人員一個人工巡檢頁面（`/system-health`），以紅黃綠燈號與健康百分比快速判斷網站、API、資料庫、日誌、身分驗證、檔案系統、CPU、記憶體、磁碟空間、安全設定、LLM API、快取服務、AI 計費表、寄信服務、日誌管線與排程作業是否正常，並附主機資源明細（磁碟機、網路介面）、最近 24 小時 WARN 以上日誌、寄信測試與站內通知測試；另提供部署平台使用的機器可讀探針端點。

- 範圍：`/system-health` 巡檢頁、20 項健康檢查、主機資源明細（0.10.54 起）、加權計分與燈號、最近 24 小時 WARN 以上日誌、寄信測試（0.9.59 起）、站內通知測試（0.9.122 起）、`/health/live` 與 `/health/ready` 探針。
- 非範圍：健康狀態的告警通知／歷史趨勢、外部監控整合、自動修復（例外告警信屬「日誌與例外處理」LOG-12，不在本頁）。機制細節不重寫，見 [系統健康監控（機制）](../features/系統健康監控.md)。

## 二、使用者與入口

| 路由 | 選單 | 所需權限 | 主要使用者 |
| --- | --- | --- | --- |
| `/system-health` | 系統管理 → 監控與診斷 → 系統健康監控（0.9.22 起上選單） | 已登入且為管理員（`IsAdmin`） | 系統管理員／維運 |
| `api/v1/system-health`（0.10.6 起） | 非選單（WASM 頁面用的 API） | `[AdminOnly]` | 系統管理員 |
| `/health/live` | 非選單（探針） | 無（匿名） | 部署平台存活探針 |
| `/health/ready` | 非選單（探針） | 無（匿名） | 部署平台就緒探針 |

## 三、畫面與欄位

- **WebAssembly（0.10.6 起，WASM 遷移 M7）**：頁面改在瀏覽器執行（`MyProject.Web.Client/Pages/SystemHealthPage.razor` 只放路由，畫面在 `Views/Admins/SystemHealthView.*`；Server 版已刪除），畫面與訊息和之前相同。每個動作一個只限管理員的端點：`GET api/v1/system-health`（報告＋寄信測試區設定；⚠️ 每次呼叫都跑全部檢查，含會產生費用的 LLM API）、`GET warn-logs`（最近 24 小時，以伺服器時間計；讀取失敗仍回 200、原因在 `EmptyText`）、`POST test-email`、`POST test-notification`；稽核仍由 `EmailTestService`／`NotificationTestService` 寫。
  與 Server 版不同：讀取中顯示骨架（0.10.60 起，`LoadingPlaceholders`），讀不到報告時改顯示「讀取系統健康狀態失敗，請稍後重新整理頁面。」並跳錯誤通知（Server 版整頁進錯誤畫面）；發送測試通知後這一頁的鈴鐺立即重讀（`ClientNotificationSignal`），其他已開的分頁與其他管理員最慢 60 秒（WASM 鈴鐺輪詢；說明文字仍寫「即時更新」）。0.10.7 起有通知推播串流，其他分頁與其他管理員通常幾秒內收到，推播關閉或斷線時才退回 60 秒輪詢。
- 頂欄頁名旁的「操作說明」按鈕（0.9.66 起；0.10.9 起為 `ClientPageHelpDialog`）；內容為 `Datas/Help/system-health.md`，於 `Datas/HelpTopics.json` 登記 `/system-health`。
- 摘要區：整體燈號（綠／黃／紅）、健康百分比（`Score%`）、狀態文字（正常／警示／異常）、最後檢查時間。
- 檢查項目卡片（逐項）：名稱、類別、權重、狀態文字、燈號、佐證（Evidence）；異常時另顯示失敗訊息（FailureMessage）。
- 報告只在頁面初始化時產生一次；要重新檢查請重新整理頁面（每次都會重跑 20 項，含會產生費用的 LLM API；CPU 與網路流量讀的是背景取樣的平均；作業系統事件快取 60 秒、HTTPS 憑證快取 1 小時〔連不上的 5 分鐘〕）。系統管理助理（0.9.155 起）的唯讀工具 `get_system_health` 與定時巡檢（0.9.161～0.10.38，每天一次）也呼叫同一個 `GetReportAsync`，同樣會做一次 AI 探測並登入 SMTP，所以「系統健康檢測」的 Token 紀錄不只來自開頁。
- **不花錢模式**（0.10.39 起，給[系統巡檢報告](系統巡檢報告-prd.md)）：`ISystemHealthService.GetPassiveItemsAsync` 略過 LLM API 探測（會計費）與寄信服務的 SMTP 登入，其餘 18 項照常檢查（唯一的對外連線是「HTTPS 憑證」連自己網站設定的網址，0.10.56 起）；AI 與寄信的狀況由報告改從實際的 AI 呼叫與寄信紀錄判斷。磁碟空間雖在清單裡，但報告不把它轉成發現（容量由報告的 `CAP-VOLUME` 負責）。項目的佐證（Evidence）含路徑與設定值，**不可以**複製進報告內容（報告只取類別與狀態）。
- 20 項檢查與權重（總計 195）：網站/應用程式(10)、API(10)、資料庫(25)、日誌(15)、身分驗證(15)、檔案系統(10)、CPU(5)、記憶體(5)、磁碟空間(10)〔0.10.54 起，取代主機資源(5)〕、作業系統事件(10)、網站重啟(5)、執行環境版本(5)、HTTPS 憑證(10)〔以上四項 0.10.56 起〕、安全設定(10)、LLM API(10)、快取服務(10)、AI 計費表(5)、寄信服務(10，0.9.59 起)、日誌管線(10，0.9.79 起，見 [日誌與例外處理 PRD](日誌與例外處理-prd.md) LOG-22)、排程作業(5，0.9.96 起)。
  分數是「得分／總權重」，總權重由項目自行加總而非固定 100，因此新增項目會等比稀釋既有項目的佔比。
  權重由 `MyProject.Tests/SystemHealthTests.CheckWeights_ShouldSumTo195` 守住。
- **寄信服務**：`EmailSettings:Provider` 為 `None`（未啟用）或 `Pickup`（開發用）時黃燈；`Smtp` 時實際連線＋加密＋登入（上限 5 秒、不寄信），成功綠燈、失敗紅燈。佐證只顯示主機、埠號、加密方式，帳號與寄件者只顯示「已設定／未設定」，不顯示密碼。
- **寄信測試區**（0.9.59 起）：收件者輸入框（預填目前登入者的 Email）＋「寄出測試信」按鈕；Provider 為 `None` 時輸入框與按鈕停用並提示如何啟用（請系統維護人員在設定檔開啟，鍵名放括號）。目前的寄送方式寫成中文為主（0.10.73 起，`SystemHealthController.ToEmailProviderText`）：「未啟用（None）」「存成檔案、不寄出（Pickup，開發用）」「正式寄信（Smtp）」。最近 24 小時日誌的等級標籤寫中文（`LogLevelRankHelper.ToTagText`）。同步寄送，結果以綠／紅訊息顯示（失敗只顯示例外型別名稱，細節看日誌）。
- **站內通知測試區**（0.9.122 起）：「發送測試通知」按鈕，發一則「測試通知」給全體管理員（不寄信、不設 SourceKey 可重複測），連結回 `/system-health`；結果以綠／紅訊息顯示收件人數。
- ⚠️ **LLM API 這項每次載入頁面都會真的呼叫一次 API**，會產生費用並記入「Token 用量」
  （作業名稱「系統健康檢測」，約 27 token／NT$0.005 一次）與「AI 對話紀錄」（0.9.72 起），頁面載入也會因此多等 1～3 秒。
  逾時固定 30 秒，刻意不沿用 `AiSettings.TimeoutSeconds`（預設 600 秒）。AI 未設定時不發請求、該項黃燈。
- **日誌管線**（0.9.79 起）：佐證列出本次啟動以來的例外佇列長度／丟棄數、寫入失敗、告警信失敗、NLog 內部錯誤與日誌磁碟可用空間；燈號規則見 [系統健康監控（機制）§4](../features/系統健康監控.md)。
- 主機資源明細（0.10.54 起，檢查項目卡片下方）：「磁碟機」表（磁碟、用途、總容量、已用、已用 %、可用、可用 %、評分；先列評分的磁碟，再列其他本機硬碟、標「不評分」）與「網路介面」表（名稱、連線速度、平均接收、平均傳送；只顯示、不評分，表格上方註明平均區間）。0.10.56 起前面多「作業系統與網站程序」兩欄式表格（作業系統、主機名稱、主機已開機、等待重新開機的更新、.NET／ASP.NET Core 執行環境與建置時版本、執行帳號、IIS 應用程式集區、網站程序啟動時間、網站程序記憶體、執行緒／Handle、認可記憶體或 Swap；需要注意的值前面亮黃燈），最後多「最近 7 天的作業系統事件」表（時間、分類〔燈號〕、來源、事件編號、訊息摘要，最多 30 筆；讀不到時顯示原因）。
- 日誌區（0.9.111 起）：標題「最近 24 小時警告以上日誌」，下方顯示查詢區間與筆數；以表格列出 WARN／ERROR／FATAL（時間、等級、記錄器、訊息、追蹤碼），新到舊、每頁 10 筆，展開列為深色等寬原文；無資料時顯示服務的原因（例如「指定條件下查無日誌紀錄。」），達 10,000 筆上限時黃色提示「僅顯示最新 10000 筆，完整內容請到「日誌檢視」查詢。」。0.9.110 以前為「最後 100 筆日誌紀錄」（今日檔尾端純文字）。

## 四、內部系統運作

1. `SystemHealthView.OnInitializedAsync`（0.10.6 起在 WASM）：以 `Permissions.IsAdmin` 判斷；非管理員設定 `roleMessage` 並中止，不呼叫 API（`Permission.Denied` 稽核由伺服器在 `shell/page-view` 寫；0.10.8 以前 Server 版先 `AuthenticationStateHelper.Check` 再 `CheckIsAdmin`，自己寫稽核）。
2. `ISystemHealthService.GetReportAsync`（`SystemHealthService`）依序執行 20 項檢查，各回傳 `SystemHealthItem`（狀態 Healthy/Degraded/Unhealthy）：
   - 應用程式：環境、`SystemVersion`（未設定→Degraded）、啟動時間與運作時長。
   - API：Controller action 數量（0→Unhealthy）、Swagger 依環境／設定。
   - 資料庫：`Database.CanConnectAsync`（false→Unhealthy）、待套用 migration 數（>0→Degraded）。
   - 日誌：目錄可寫入與今日檔案讀取筆數（不可寫→Unhealthy；可寫但無內容→Degraded）。
   - 身分驗證：JWT 是否為預設驗證機制（0.10.8 起不再有登入 Cookie 的 scheme；之前檢查 Cookie 與 JWT scheme 是否註冊）、JWT 設定完整度、Production 是否仍用開發用 key。
   - 檔案系統：`ExternalFileSystem` 的 13 個目錄（資料庫、下載、上傳、專案附件、例外堆疊、Token 用量、AI 對話紀錄、Agent 對話、稽核內容、Data Protection 金鑰、備份、稽核防竄改金鑰 `AuditKey`、資料根目錄 `DataRoot`）都存在且可寫入（0.9.165 起；之前只查前 4 個；`AuditKey` 0.9.175 起；`DataRoot`〔`DataRootPath`，系統備份的範圍〕0.10.58 起，之前 12 個）。
   - CPU（0.10.54 起）：讀 `HostResourceSampler` 的近 5 分鐘平均（每 5 秒取樣）；≥85%→Degraded、≥95%→Unhealthy；取樣不滿 1 分鐘或讀不到→Healthy。
   - 記憶體（0.10.54 起）：整機可用實體記憶體比例（Windows `GlobalMemoryStatusEx`、Linux `/proc/meminfo`）；<15%→Degraded、<5%→Unhealthy；讀不到→Healthy。
   - 磁碟空間（0.10.54 起）：程式目錄、13 個資料目錄（0.10.58 起含資料根目錄）與日誌目錄所在磁碟（`VolumeResolver`），門檻沿用 `SystemReportSettings` 的容量紅燈（→Unhealthy）／橙燈（→Degraded）；評分磁碟讀不到→Unhealthy；取最差的一顆。
   - 作業系統事件（0.10.56 起）：`OsEventReader` 讀 Windows 事件記錄 7 天內挑過的來源與編號，`OsEventRules` 依 `HostRunLog` 的程序 ID、`APP_POOL_ID`、網站目錄判斷是不是本網站；24 小時內有嚴重事件（本網站程序當掉、網站啟動失敗、硬碟／檔案系統錯誤）→Unhealthy，其他（含 24 小時～7 天的嚴重事件）→Degraded；非 Windows 或讀不到→Healthy。
   - 網站重啟（0.10.56 起）：`HostRunRecorder` 的執行紀錄，24 小時內有非正常結束或啟動 ≥ 4 次→Degraded；讀不到→Healthy。
   - 執行環境版本（0.10.56 起）：`Environment.Version` 比建置時 SDK 內含的版本舊→Degraded。
   - HTTPS 憑證（0.10.56 起）：`CertificateProbe` 讀設定的 https 網址與開頁網址的伺服器憑證，剩 ≤ 30 天→Degraded，剩 ≤ 7 天、過期或無效→Unhealthy；沒有網址或連不上→Healthy。
   - 安全設定：Production 是否開啟 Swagger 或回傳例外細節（風險→Degraded）。
   - LLM API：`IAiHealthProbe` 送一句 `hello`（30 秒上限）；未設定→Degraded，失敗→Unhealthy。
   - 快取服務：寫一筆 sentinel 再讀回比對（5 秒上限）；Provider 無法解析或拋例外→Unhealthy，讀回不符→Degraded。
   - AI 計費表：AI 未啟用→Healthy；匯率 ≤ 0 或使用中的任一模型（預設模型、有填的快速模型 `AiSettings:FastModel`〔0.10.22 起〕、系統參數「AI 模型」指定的模型）查無價格（沿用 `AiUsageCostCalculator.Resolve`）→Degraded。
   - 寄信服務：依 Provider 判斷；Smtp 走 `IEmailHealthProbe`（連線＋TLS＋登入，5 秒上限，永不拋例外）。
   - 日誌管線：讀 `LoggingPipelineMonitor` 快照、例外佇列長度與 `NLog:BasePath` 所在磁碟，由純函式 `EvaluateLoggingPipeline` 判定（佇列滿或磁碟 < 200 MB→Unhealthy；任何丟棄／寫入或告警失敗／NLog 內部錯誤、佇列達八成、磁碟 < 1 GB→Degraded）。
   - 排程作業（0.9.96 起）：讀 `ScheduledJobOverviewService` 的總覽，由 `EvaluateScheduledJobs` 判定（啟用中的作業最近一次執行失敗→Unhealthy；排程總開關關閉、作業逾期未執行、排程設定有誤→Degraded；讀取失敗→Unhealthy）。
3. 計分（`SystemHealthScoreCalculator`）：以權重加權，Healthy 計滿分、Degraded 計半、Unhealthy 計 0；`Score = round(earned/totalWeight*100)`。
4. 燈號門檻：`Score >= 90` 綠、`>= 70` 黃、其餘紅；狀態文字同門檻映射正常／警示／異常。
5. 日誌區：報告取得後，頁面另呼叫 `ILogQueryService.QueryAsync`（`StartTime = now − 24h`、`MinimumLevel = Warn`、`Take = LogQueryRequest.MaxTake`），結果反轉為新到舊。與報告分開，讀取失敗只影響本區。「日誌」檢查項目仍以 `IHealthLogReader.ReadLatestLines(100)` 判斷目錄可寫與今日檔狀態。
5.1 寄信測試：`EmailTestService.SendAsync` 驗證收件者格式後以 `IEmailSender` 同步寄出（不走背景佇列），並寫稽核 `Email.Test`（detail 只有 provider 與成敗／例外型別，**不含收件者**）。
5.2 站內通知測試：`NotificationTestService.SendAsync` 經 `INotificationSender` 發給 `NotificationTarget.AllAdmins()`（分類 `NotificationCategories.Test`），寫稽核 `Notification.Test`（detail 收件人數）；沒有管理員或發送失敗回失敗訊息。
6. 探針：`/health/live` 對應 tag `live`（`self` 檢查恆 Healthy）；`/health/ready` 對應 tag `ready`（`DatabaseHealthCheck` 檢查資料庫連線）。

## 五、權限與安全

- 巡檢頁為管理員專屬：非管理員顯示「你沒有權限存取此頁面」（共用的 `AccessDeniedNotice`：說明這一頁只開放給系統管理員，並有「回首頁」）並記錄警告與 `Permission.Denied` 稽核，不揭露任何檢查內容。
- 0.9.22 起列入側邊選單（`Menu.json` id 65，權限鍵 `角色_系統健康監控`，與整支系統管理同為管理員專屬、不上架角色矩陣）。
  在此之前刻意不列選單、需自行輸入網址；改列選單只改變管理員的「可發現性」，權限判定仍是頁面內的管理員檢查（WASM 頁 `Permissions.IsAdmin`＋API `[AdminOnly]`；0.10.8 以前是 `CheckIsAdmin()`），非管理員看不到選單項、直接輸入網址也會被擋。
- 需登入且 `IsAdmin` 才可讀取報告；管理員豁免一如全站 RBAC 慣例。
- 佐證訊息對敏感值採遮蔽：JWT Issuer／Audience 僅顯示「已設定／未設定」，SigningKey 僅顯示長度；SMTP 帳號與寄件者僅顯示「已設定／未設定」，密碼不出現。
- 探針端點匿名可存取，僅回傳存活／就緒狀態，不含詳細佐證。

## 六、錯誤與邊界

- 報告載入前顯示骨架；讀不到報告時顯示「讀取系統健康狀態失敗，請稍後重新整理頁面。」。
- 資料庫、LLM API、快取服務、排程作業檢查擲例外時降級為 Unhealthy 並記錄例外型別，不使頁面崩潰；寄信服務由 probe 內部吞例外。其餘早期項目沒有個別防護（見機制文件 §4.1）。
- 最近 24 小時沒有日誌檔或沒有 WARN 以上紀錄時，日誌區顯示服務回傳的原因；讀取擲例外時記錄錯誤並顯示「讀取日誌失敗：…」，不影響上方檢查結果。
- 任一子項降級／異常僅影響其權重計分與整體燈號，其餘項目仍照常呈現。

## 七、驗收與測試

- `MyProject.Tests/SystemHealthTests.cs`：
  - `CalculateScore_AllHealthy_ShouldReturnGreen100`、`CalculateScore_DegradedRange_ShouldReturnYellow`、`CalculateScore_UnhealthyRange_ShouldReturnRed`（計分與燈號門檻）。
  - `GetLight_ItemStatus_ShouldMapTrafficLight`（狀態→燈號映射）。
  - `HealthLogReader_ReadLatestLines_ShouldReturnLast100Lines`、`HealthLogReader_MissingFile_ShouldReturnDegraded`（「日誌」檢查項目的尾端讀取與缺檔降級）。
  - 日誌區的查詢條件由 `LogQueryServiceTests`（等級篩選、跨日檔案合併）守住；`ApiIntegrationTests.SystemHealthPage_WithoutCookieLogin_ShouldNotExposeDetails` 確認匿名存取看不到「最近 24 小時警告以上日誌」。
  - `CheckWeights_ShouldSumTo195`（20 項名稱與權重、總和 195）。
- `MyProject.Tests/HostResourceRulesTests.cs`（0.10.54 起）：CPU／記憶體／磁碟門檻邊界、取樣不足算正常、磁碟依磁碟合併與不評分的本機硬碟、`/proc/stat`／`/proc/meminfo` 解析、取樣器的 5 分鐘視窗與平均。
- `MyProject.Tests/OsEventRulesTests.cs`、`HostSystemRulesTests.cs`、`HostRunRecorderTests.cs`（0.10.56 起）：事件分類只算本網站的程序與集區、嚴重事件 24 小時內才是異常、XPath 組法、在這台 Windows 實際讀事件記錄；憑證 30／7 天與無效、執行環境版本比較、重啟的非正常結束與 4 次門檻、執行紀錄的寫入／關閉／30 天清除。
- `MyProject.Tests/LoggingPipelineHealthTests.cs`：`Evaluate_AllClear_ShouldBeHealthy`、`Evaluate_ClientErrorDropsOnly_ShouldStayHealthy`、`Evaluate_AnyPipelineProblem_ShouldDegrade`、`Evaluate_QueueFullOrDiskAlmostFull_ShouldBeUnhealthy`（日誌管線燈號）。
- `MyProject.Tests/AiHealthProbeTests.cs`：未設定不呼叫、成功記 Token 用量與 AI 對話紀錄、失敗不拋例外且不外洩上游內容。
- `MyProject.Tests/ApiIntegrationTests.cs`：`/health/ready`、`/health/live` 探針回應。
- `MyProject.Tests/EmailHealthProbeTests.cs`：SMTP 連不上時回報失敗、不拋例外、在上限內結束。
- `MyProject.Tests/EmailTestServiceTests.cs`：None 拒絕、收件者無效拒絕、成功稽核不含收件者、失敗回型別名並稽核。
- `MyProject.Tests/OpsDashboardApiTests.cs`（0.10.6 起）：報告含每個檢查項目與寄信設定、警告日誌以伺服器時間描述最近 24 小時且不帶時差、寄信測試寫進 Pickup 並稽核一筆（地址不合法不寫稽核、過長 400）、通知測試發給每位管理員並稽核一筆、非管理員每個端點 403。
- `MyProject.Tests/NotificationTestServiceTests.cs`（0.9.122 起）：發給全體管理員、不寄信、可重複並寫稽核；沒有管理員、發送失敗時回失敗。

## 八、相關程式與文件

- `src/MyProject/MyProject.Web.Client/Views/Admins/SystemHealthView.razor(.cs)`（0.10.6 起 WASM；管理員守門、狀態文字與燈號樣式；之前是 Server 版 `Components/Pages/SystemHealthPage.razor`）、`Api/OpsApi.cs`（`SystemHealthApi`）
- `src/MyProject/MyProject.Web/Controllers/SystemHealthController.cs`（0.10.6 起）
- `src/MyProject/MyProject.Web/Health/SystemHealthService.cs`（`GetReportAsync` 與 20 項檢查、`EvaluateLoggingPipeline`、`EvaluateScheduledJobs`）、`HostResourceSampler.cs`／`HostResourceReader.cs`／`HostResourceRules.cs`（主機資源）、`OsEventReader.cs`／`OsEventRules.cs`／`HostRunRecorder.cs`／`HostSystemRules.cs`／`CertificateProbe.cs`／`HostSystemInfoReader.cs`（0.10.56 起）
- `src/MyProject/MyProject.Web/Ai/AiHealthProbe.cs`、`src/MyProject/MyProject.Web/Diagnostics/LoggingPipelineMonitor.cs`
- `src/MyProject/MyProject.Web/Datas/Help/system-health.md`（頁面操作說明）
- `src/MyProject/MyProject.Web/Health/SystemHealthScoreCalculator.cs`（計分與燈號門檻）
- `src/MyProject/MyProject.Web/Health/SystemHealthModels.cs`（報告與項目模型）
- `src/MyProject/MyProject.Web/Health/HealthLogReader.cs`、`DatabaseHealthCheck.cs`
- `src/MyProject/MyProject.Web/Email/EmailHealthProbe.cs`、`EmailTestService.cs`（寄信服務項與寄信測試）
- `src/MyProject/MyProject.Web/Health/NotificationTestService.cs`（站內通知測試）
- `src/MyProject/MyProject.Web/Extensions/ServiceCollectionExtensions.cs`（`AddConfiguredHealthChecks`，探針 tag `live`/`ready`）
- `src/MyProject/MyProject.Web/Program.cs`（`MapHealthChecks` `/health/live`、`/health/ready`）
- 交叉連結：[系統健康監控（機制）](../features/系統健康監控.md)、[首頁與導覽 PRD](首頁與導覽-prd.md)、[寄信服務 PRD](寄信服務-prd.md)
