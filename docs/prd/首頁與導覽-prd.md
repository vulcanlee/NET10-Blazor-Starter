# 首頁與導覽 PRD

- 文件版本：1.36
- 文件狀態：已實作
- 現行系統版本：0.10.76
- 首次實作版本：既有腳手架核心功能（「關於」對話窗為 0.4.24 新增）
- 最後核對日期：2026/12/17

## 一、目標與範圍

提供系統的兩個進入點與整體導覽骨架：未登入者的品牌啟動畫面（`/`）、登入後的系統介紹首頁（`/App`），以及依權限過濾的側邊功能選單。

- 範圍：啟動頁／介紹頁兩個路由、側邊選單（`Menu.json`）之載入、宣告式權限過濾、收合／展開與圖示呈現，以及右上角使用者選單（含「關於」系統資訊對話窗）與頂欄的「操作說明」按鈕（0.9.66 起；0.9.67 對齊 ReviewSkills.AI）。
- 非範圍：各業務頁面（專案、使用者、角色、分類、團隊）之內容；登入／登出流程本身；權限鍵的授予（屬角色管理）。動作級授權與團隊資料權控見「紀錄分類與團隊權控 PRD」。

## 二、使用者與入口

| 路由 | 選單 | 所需權限 | 主要使用者 |
| --- | --- | --- | --- |
| `/` | 非選單（啟動頁） | 無（`ClientEmptyLayout`，任何人） | 尚未完成驗證者 |
| `/App` | 選單 id=1「首頁」 | 0.10.17 起不受權限限制（`PermissionRules.OpenToEveryone`，每個登入的人都能開；之前為頁面鍵「首頁」、管理員豁免） | 已登入使用者 |
| 側邊選單 | — | 各項目依 `MenuPermissionMap` 對應之權限鍵過濾 | 已登入使用者 |

## 三、畫面與欄位

- 啟動頁（`/` → `SplashPage.razor` → `SplashView`，0.10.8 起在 WebAssembly）：品牌圖示（`wwwroot/images/brand-logo.png`，於圓角容器內以 `object-fit: cover` 滿版呈現）、標題（取自 `SystemSettings:SystemInformation:SystemName`）、說明文字（0.9.2 起取自 `SystemSettings:SystemInformation:SystemDescription`，先前為寫死字串）與「系統載入中」狀態列；採 `ClientEmptyLayout`，不含側邊選單。驗證通過即導向 `/App`，未登入則導向 `/Auths/Login`（0.9.39 起；帳號停用等其他失敗仍導向 `/Auths/Logout`）。此頁與 `Error`、`NotFound`、登入相關頁是全系統僅有的匿名頁面（其餘頁面一律需登入：0.10.8 起由 WASM 外框在登入檢查通過前不渲染、未登入帶 `returnUrl` 回登入頁，見 §六；0.9.41～0.10.7 是在 HTTP 層導去登入頁，見 [開發慣例與限制速查 §5.1](../architecture/開發慣例與限制速查.md)）。
- 首頁（`/App` → `HomeAuthed.razor` → `HomeWelcomeView`，**0.9.9 起**；0.9.106 起改為儀表板；0.10.6 起在 WebAssembly 執行，頁面與檢視在 `MyProject.Web.Client`，快速入口與小工具由 `GET api/v1/dashboard` 依權限決定）：登入後的第一個畫面，套用主版面與側邊選單；0.10.17 起每個登入的人都能開（不受權限限制）。三個區塊由上而下：

  | 區塊 | 內容 | 來源 |
  | --- | --- | --- |
  | 歡迎列 | 品牌圖片（72px）、系統名稱、系統說明、「系統版本 …」（0.10.73 起拿掉 `Welcome` 標籤與執行環境，可用性報告 S3；`DashboardDto` 不再帶 `EnvironmentName`） | `wwwroot/images/brand-logo.png` ＋ `ISystemIdentity` |
  | 快速入口 | 專案項目／分類清單／團隊清單，**依使用者權限過濾**，全數無權限時整區不顯示 | 伺服器的 `DashboardQuickLinks`（`MyProject.Web/Dashboard/DashboardWidgets.cs`）經 `GET api/v1/dashboard` 依 `PermissionRules.CanAccessPage` 過濾 |
  | 儀表板 | 依權限過濾的小工具卡片（我的通知、我的帳號、排程作業〔管理員〕），各自有錯誤邊界 | `DashboardWidgetCatalog.VisibleTo`（0.10.6 起在伺服器的 `DashboardController`）＋ `DashboardGrid`，見 [首頁儀表板 PRD](首頁儀表板-prd.md) |

  0.9.105 之前另有六張寫死的「系統能力」卡片與底部「系統資訊」區塊，0.9.106 移除（版本與環境移到歡迎列）。

  > ⚠️ 快速入口與小工具的圖示必須是 **classic Material Icons** 名稱。用 Material Symbols 專有名稱會渲染失敗 ——
  > 除了破圖方塊，也可能被拆成數個子字的圖示（`shield_person` 會畫出「盾」與「人」兩個圖示並撐破容器），
  > 側邊欄是靠 `ClientMenuItem.IconKind`（`ClientNavMenu.GetMaterialIconKind`）把 `shield_person` 映射成 `security` 才正常。本頁直接用 `security`。

  > 專案清單維持在 `/projects`（`ProjectPage.razor` → `ProjectViewView`）。0.9.9 之前 `/App` 與 `/projects` 渲染同一個檢視，使用者登入後第一眼看到的是資料表格；改版後兩個路由各司其職。
- 側邊選單（`ClientNavMenu.razor` + `ClientSidebarMenuNode`）：
  - 左上品牌文字取自 `SystemSettings:SystemInformation:SystemName`（**0.9.13 起**；先前是硬編的 `MyProject.Web`）。
    過長時以刪節號收尾，完整名稱放在 `title` 屬性。副標「管理後台功能清單」仍為設計文案，刻意不參數化。
    品牌文字左側原有的裝飾圖示（`dashboard_customize`）**0.9.19 起已移除** ——
    它純裝飾卻長得像按鈕，展開時緊貼漢堡鈕造成誤導；現在左上只有漢堡鈕與品牌文字。
  - 依 `Menu.json` 階層渲染，支援展開與「收合」兩種型態（收合時以圖示 flyout 呈現）。
  - 初始狀態（0.9.112 起）：寬螢幕第一次開啟為展開，之後沿用該瀏覽器上次的選擇（`wwwroot/js/nav-state.js`，localStorage `app.sidebarCollapsed`）；
    寬度 ≤ 640px 一律從收合開始，且不寫入偏好。`ClientMainLayout` 在登入檢查完成、版面渲染前讀取，不會先閃另一種狀態；讀不到（腳本未載入、隱私模式）時為展開。
    手機寬度（≤ 640px）收合時（0.10.17 起）品牌文字隱藏、選單鈕浮在頁首列左側，頁首只剩一列（之前品牌文字被擠成直排、佔約 220px 高；`ClientMainLayout.razor.css` 的 `.page.sidebar-collapsed`）；展開時照舊是整片選單，桌機不受影響。
    目前頁面所屬的群組在選單第一次渲染後（`ClientNavMenu.OnAfterRender`）才套用 `OpenKeys` 展開 —— 0.9.113 修正：之前在同一次渲染設定，AntDesign 的 SubMenu 尚未註冊，一開始就展開時群組不會自動打開。
  - 每項含 `name`、`icon`（Material 圖示）、`url` 或子選單 `subMenu`。

  > ⚠️ **圖示大小只能從 `MaterialIcon` 的 `Size` 參數改**：該元件輸出行內的
  > `style="font-size:…"`，CSS 的 `font-size` 一律被壓過（實際都是 24px）。
  > 0.9.16 已把 `NavMenu.razor.css`／`MainLayout.razor.css` 與兩個按鈕元件裡
  > 那些無效的 `font-size` 清掉，**不要再往那裡加**（0.10.9 起對應的是 `ClientNavMenu.razor.css`／`ClientMainLayout.razor.css`）。
  >
  > 0.9.15 起另有**光學尺寸補正**（`MyProject.Web.Client/Layout/MaterialIconOpticalSize.cs`）：
  > 各字面的墨跡在同一個 em 方框內佔的高度不同，字級一樣不代表看起來一樣大。
  > 以 100px 字級實測，`home` 只有 72、`work` 80、`admin_panel_settings` 84，
  > 所以「首頁」的房子補到 27px 才與鄰居視覺齊平。
  > 要新增補正請先量墨跡高度，不要憑感覺調，也不要把矮的字面一律放大 ——
  > `storage`（68）更矮但視覺密度夠，補了反而突兀。
  - 無任何可用項目時顯示「目前沒有可用的選單」。
  - 現有結構（`Menu.json`，由上而下，0.9.21 起為三層）：首頁、專案管理（專案項目）、資料定義（分類清單／團隊清單）、
    系統管理〔帳號與權限（使用者管理／角色管理／稽核紀錄）、監控與診斷（系統健康監控／日誌檢視／日誌等級設定／系統例外紀錄／資料庫用量／寄信紀錄）、
    AI 管理（AI 提示詞／AI 對話紀錄／Token 用量）、系統設定與維運（系統參數／公告管理／排程作業／系統備份／資料保留與清理〔0.9.133 起〕／系統巡檢報告）、管理助理（系統管理助理，0.9.155 起）〕。0.10.75 起沒有「登出」。
    畫面上只剩一個子項的群組會攤平（見 §五），所以管理員實際看到的是「專案項目」與「系統管理 › 系統管理助理」。
    0.9.113 起「系統管理」底下只放子群組、不放單一頁面（之前系統參數、系統備份、公告管理、AI 提示詞直接掛在系統管理下，「統計與分析」也混了 AI 與排程）。
  - 三層結構的收合模式（0.9.21 起）：收合時同樣維持階層 —— 群組型子項渲染成一列可懸停的觸發鈕（圖示 ＋ 名稱 ＋ `chevron_right`），滑過去才往右彈出屬於它自己的第二層 flyout，不把孫節點一次攤平在同一層。群組列會以前綴比對標示目前頁面所屬的群組。
    ⚠️ 該區塊只輸出帶 `url` 的節點，新增群組型節點（無 `url`）時必須確認它有自己的巢狀 flyout，否則整個 flyout 會空白。
    ⚠️ flyout 的顯示條件用 `:has(:focus-visible)`，**不可改回 `:focus-within`** —— 後者會讓滑鼠點完子項後焦點黏住、flyout 收不起來。詳見 [開發慣例與限制速查 §5](../architecture/開發慣例與限制速查.md)。
- 右上角使用者選單（`ClientMainLayout.razor`）：顯示姓名縮寫（0.9.102 起取代人像圖示）、目前使用者名稱與「管理員」標記，展開後含「個人資料」（0.9.102 起）「變更密碼」（0.9.101 起開頁面，對話窗已移除）「關於」「登出」四項（0.9.63 起移除「設定 API 密碼」）。
  姓名與縮寫在 `ClientSession.Changed` 時更新（登入檢查與 Token 刷新後、個人資料存檔後）。
- 頂欄頁名（`ClientMainLayout.ResolvePageTitle`）：先找選單；不在選單的登入後頁面用 `HelpTopics.json` 的頁名（0.9.102 起，之前顯示「系統首頁」）。
- **登出需二次確認**（0.9.29 起）：0.10.75 起登出只在右上角使用者選單（之前側邊欄展開、收合也各有一個，可用性報告 S4 拿掉；`Menu.json` 不可再放登出網址，`LogoutConfirmationConventionTests` 守門），
  按下後先跳確認窗「確認登出／確定要登出嗎？」，選「登出」才真的登出，選「取消」留在原頁。
  行為收斂在 `MyProject.Web.Client/Commons/LogoutConfirm.cs`，由 `MyProject.Tests/LogoutConfirmationConventionTests.cs` 守門。
  ⚠️ 系統的**強制登出**（session 失效、查無使用者、角色遺失…）刻意**不確認** ——
  那是系統行為不是使用者意圖。詳見 [登入與帳號流程 PRD](登入與帳號流程-prd.md)。
  - ⚠️ **版面層級**（0.4.44 修正）：`.top-row` 帶 `z-index` 即建立 stacking context，選單自己的 `z-index: 20` 只在其內部有效，整個頂部列是以 `.top-row` 的數值參與根層級堆疊。該值必須高於 AntDesign 表格的固定欄／sticky 標頭（2–4），否則「關於」「登出」會被有固定「操作」欄的頁面蓋住。詳見 [開發慣例與限制速查 §6.2](../architecture/開發慣例與限制速查.md)。
- **頂欄「操作說明」按鈕**（0.9.66 起，0.9.67 對齊 ReviewSkills.AI；0.10.9 起是 `MyProject.Web.Client/Commons/ClientPageHelpDialog`，內容經 `GET api/v1/shell/help`）：頁名右側一顆 28px 透明圓形 `help_outline` 圖示鈕
  （滑鼠提示「這個畫面怎麼用？」），開啟近滿版的「〈頁名〉・操作說明」對話窗 —— 左側說明目錄（一分鐘看懂／全部／一～七，0.10.72 起最上面有「搜尋全部說明」），右側內容。
  - 每次開啟先顯示「一分鐘看懂」（前言：頁名、簡介、提醒框、「一分鐘看懂這一頁」；0.10.72 起，之前每次開啟回到「全部」）；點「全部」顯示前言與全部章節；點單一章節只顯示該章節（篩選，不是捲動），切換時內容捲回頂端。
  - **搜尋全部說明**（0.10.72 起，可用性報告 S5）：`GET api/v1/shell/help/search?q=`（1～50 字），**只找此人看得到的頁面**（與相關頁面同一套判斷）；結果「頁名 › 章節 › 小節」＋命中處前後文，最多 30 筆。點結果在窗內看那一段；別頁的說明上方有「前往這一頁」與「回到本頁說明」。
  - **編輯窗的說明鈕**（0.10.72 起）：要填資料的編輯窗（分類、團隊、專案、使用者〔新增／修改、複製〕、角色、公告、AI 提示詞、系統參數，以及 CRUD 產生器產生的頁面）標題後面有 `help_outline` 小圖示（「這個視窗怎麼填？」），打開這一頁說明第三段裡那個視窗的小節，說明窗疊在編輯窗上，關掉回到編輯窗、輸入還在。
  - 「六、相關頁面」以卡片呈現，點名稱會先關窗再導頁；**使用者無權進入的頁面不顯示**。
  - **字體大小**（0.9.121 起）：標題列右側「字體 小／中／大」，內文與左側目錄（字級與寬度）一起縮放（0.9.124 起內文約 14／16／20px，預設「中」；0.9.121～0.9.123 為 13／14／17px）。
    選擇記在這個瀏覽器（localStorage `app.helpFontSize`），所有頁面的說明窗共用；換電腦、換瀏覽器或讀不到時回到「中」。
  - 目前路由沒有登記說明時不顯示按鈕；切換頁面時對話窗自動關閉（0.10.72 起只看路徑，清單把條件寫回網址不關）。窄視窗（≤640px）頁名與按鈕整組隱藏（與 ReviewSkills.AI 一致）；若開著窗縮小視窗，對話窗改為滿版、章節導覽改為橫向一排。
  - 涵蓋登入後的 26 個頁面（23 個選單頁＋`/ChangePassword`、`/Profile`、`/TwoFactorSetup`；0.9.66 起始時為 14 個）；內容與規則見 [開發慣例與限制速查 §6.14](../architecture/開發慣例與限制速查.md)。
- 「關於」對話窗（`ClientMainLayout.razor` 之 `about-modal`）：以 AntDesign `Modal`（寬 520、無 Footer）呈現六列唯讀系統資訊。

  | 項目 | 來源 |
  | --- | --- |
  | 系統名稱 | `SystemSettings.SystemInformation.SystemName` |
  | 系統描述 | `SystemSettings.SystemInformation.SystemDescription` |
  | 系統版本 | `SystemSettings.SystemInformation.SystemVersion`（唯一版本來源） |
  | 執行環境（0.10.73 起只給系統管理員看） | `IWebHostEnvironment.EnvironmentName`，經 `PlainTerms.Environment` 寫成「正式環境（Production）」 |
  | 啟動時間 | `SystemStartupState.StartedAt`（`DisplayFormats.DateTimeSeconds`，`yyyy-MM-dd HH:mm:ss`） |
  | 已運作時間 | `DateTimeOffset.Now - StartedAt`，經 `PlainTerms.Duration` 寫成「3 天 4 小時 5 分」（0.10.73 前是 `dd.hh:mm:ss`） |

## 四、內部系統運作

1. `SidebarMenuService.LoadAuthorizedMenuItemsAsync` 讀取選單並過濾：
   - `ReadMenuItemsFromDisk` 由 `MagicObjectHelper.Menu結構定義`（`Datas/Menu.json`）反序列化，經 `ICacheService` 快取（key `sidebar:menu:raw`）。
   - `ApplyPermissionStructure` 依每項唯一 `id` 從 `MenuPermissionMap`（id→權限鍵）填入 `PermissionName`；找不到對應時退回以 `Name` 為權限名。
   - `FilterAuthorizedMenuItems` 遞迴過濾：項目自身權限（`Name` 或 `PermissionName` 任一）通過，或其子項尚有可見項目時保留。
2. 權限判定唯一來源為 `PermissionRules.CanAccessPage(user, name)`（0.10.9 起；之前經 `AuthenticationStateHelper.CheckAccessPage`）：比對 `CurrentUser.RoleList`（由 `IPermissionChecker.GetEffectivePermissionKeysAsync` 供給的 RBAC 有效權限鍵集合）；管理員短路一律通過，`PermissionRules.OpenToEveryone` 裡的頁面（0.10.17 起，目前只有「首頁」）也一律通過。
3. `Menu.json` 以 `id` 對應權限鍵，重排選單順序不會錯位（已移除舊「位置索引三處同步」耦合）。
4. 頁面操作說明：`PageHelpService` 讀 `Datas/HelpTopics.json` 與 `Datas/Help/*.md`（經 `ICacheService` 快取），以**精確比對**（非頂欄標題的前綴比對）找出目前路由的說明；
   `PageHelpMarkdownParser` 以行首 `## ` 切章節，`HelpMarkdownRenderer`（`DisableHtml` ＋ `UsePipeTables`）轉 HTML。
   相關頁面由 `ShellController` 以同一份已授權選單（`LoadAuthorizedMenuItemsAsync`）過濾，與側邊欄同源。
5. 「關於」對話窗由 `ClientMainLayout.OnAboutClick` 於**點擊當下**組出資料列：系統名稱、描述、版本、執行環境與啟動時間取自 `GET api/v1/shell/info`（伺服器端的 `SystemSettings`、`IWebHostEnvironment` 與 Singleton `SystemStartupState`）。已運作時間必須在開啟當下計算並存成欄位，否則畫面不會自動刷新而顯示過期值。

## 五、權限與安全

- 頁面權限採宣告式三件組：`Menu.json`（每項唯一 `id`）＋ `SidebarMenuService.MenuPermissionMap`（id→權限鍵）＋ `MagicObjectHelper` 權限鍵常數。
- **只剩一個子項的群組直接攤平**（0.10.75 起，可用性報告 S4）：`SidebarMenuService.FilterAuthorizedMenuItems` 依這個人看得到的子項判斷，只剩一個時以子項取代群組（「專案管理 › 專案項目」→「專案項目」、「管理助理 › 系統管理助理」→ 直接在「系統管理」底下）；`Menu.json` 與權限鍵不變，群組加了第二頁就自然回來（`ShellApiIntegrationTests.Menu_ShouldFlattenGroupsWithOneVisibleItem_AndHaveNoLogout`）。
- 「登出」0.10.75 起不在 `Menu.json`、`MenuPermissionMap` 與角色矩陣（`RolePermissionService`）；`角色_登出` 常數移除，既有角色存著的「登出」鍵留著無妨（同 0.10.17 的「首頁」）。
- id→權限鍵對應（節錄）：1→`角色_首頁`「首頁」（0.10.17 起不在角色矩陣裡，選單一律顯示，見 `PermissionRules.OpenToEveryone`）、2→`角色_專案管理`「專案管理功能」、21→`角色_專案項目`「專案項目」、3→`角色_系統管理`「系統管理功能」（管理員專屬，不在矩陣）、34→`角色_帳號與權限`「帳號與權限」（同左）、6→`角色_監控與診斷`「監控與診斷功能」（同左）、7→`角色_AI管理`「AI 管理功能」（同左）、8→`角色_系統設定與維運`「系統設定與維運功能」（同左）、65→`角色_系統健康監控`「系統健康監控」（同左）、61→`角色_日誌檢視`「日誌檢視」（同左）、63→`角色_日誌等級設定`「日誌等級設定」（同左）、33→`角色_系統例外紀錄`「系統例外紀錄」（同左）、62→`角色_資料庫用量`「資料庫用量」（同左）、69→`角色_寄信紀錄`「寄信紀錄」（同左）、64→`角色_Token用量`「Token 用量」（同左）、31→`角色_使用者管理`「使用者管理」（同左）、32→`角色_角色管理`「角色管理」（同左）、35→`角色_稽核紀錄`「稽核紀錄」（同左）、39→`角色_AI提示詞`「AI 提示詞」（同左）、66→`角色_AI對話紀錄`「AI 對話紀錄」（同左）、36→`角色_系統參數`「系統參數」（同左）、38→`角色_公告管理`「公告管理」（同左）、67→`角色_排程作業`「排程作業」（同左）、37→`角色_系統備份`「系統備份」（同左）、68→`角色_資料保留與清理`「資料保留與清理」（同左）、70→`角色_系統巡檢報告`「系統巡檢報告」（同左）、10→`角色_管理助理`「管理助理功能」（同左）、101→`角色_系統管理助理`「系統管理助理」（同左）、5→`角色_資料定義`「資料定義管理功能」、51→`角色_分類清單`「分類清單」、52→`角色_團隊清單`「團隊清單」（0.10.75 起沒有 4→「登出」）（9／91／92 的「AI 助理」群組 0.10.22 起已移除）。
- **例外：系統管理整支（3、其下五個子群組 34／6／7／8／10 與所有頁面）的權限鍵都是管理員專屬**。
  這些鍵刻意未列入 `RolePermissionService.GetRoleListPermissionAllName()`，因此不會種出 `Permission` 資料列、
  角色矩陣不顯示、任何角色都無法被授予，只有 `PermissionRules.CanAccessPage` 的管理員短路能通過
  （`MyUserView`／`RoleViewView` 另以管理員檢查守門：0.10.4 起是 WASM 頁的 `PagePermissions.IsAdmin`，API 為 `[AdminOnly]`）。由 `AdminOnlyPermissionTests` 守住，**請勿補上**。
  詳見 [日誌檢視 PRD](日誌檢視-prd.md)、[使用者管理 PRD](使用者管理-prd.md)、[角色管理 PRD](角色管理-prd.md)。
- 「AI 助理」群組（9／91／92：Agent 測試台、Agent 工作流程）0.10.22 起已移除，選單與角色矩陣都沒有了；舊版功能可從 git 標籤 `AI助理-0.10.21` 取回。
- 選單過濾僅隱藏無權項目，並非授權邊界；實際資料存取由 API 端 `[HasPermission]` 與團隊權控把關（見「紀錄分類與團隊權控 PRD」）。
- 管理員（`IsAdmin`）於 `PermissionRules.CanAccessPage` 短路，選單全可見（WASM 頁以 `Permissions.CanAccessPage`／`Permissions.IsAdmin` 判斷，API 以 `[HasPermission]`／`[AdminOnly]` 把關）。
- 「操作說明」按鈕不另做權限判斷：能進入該頁的人就看得到該頁說明；說明內的「相關頁面」依已授權選單過濾（管理員短路自然成立）。說明內容是隨原始碼進版控的可信檔案，仍以 `DisableHtml()` 防止夾帶 raw HTML。
- 右上角使用者選單與「關於」對話窗不做權限過濾：任何已登入者皆可開啟；內容僅為系統識別資訊，不含連線字串、金鑰或其他機敏設定。

## 六、錯誤與邊界

- 找不到／無法解析 `Menu.json`：記錄警告或錯誤並回傳空清單，選單顯示「目前沒有可用的選單」，不致中斷頁面。
- 未登入者進入 `/App` 等受保護頁：0.10.8 起（WASM 遷移 M9）頁面不在 HTTP 層擋（頁面一律不標 `[Authorize]`），整頁請求只拿到空的 WASM 外殼（0.10.10 起是靜態的 `index.html`），`ClientMainLayout` 在登入檢查（Token 與 `/me`）通過前不渲染內容，沒有 Token 就帶 `returnUrl`（經 `ReturnUrlGuard`）回 `/Auths/Login`。帳號停用、工作階段失效者刷新被拒而回登入頁，沒有主要角色者（`NO_PRIMARY_ROLE`）登出，需改密碼或設定兩步驟驗證者整頁導向 `/ChangePassword`／`/TwoFactorSetup`。0.9.41～0.10.7 是 HTTP 層 `[Authorize]` 以 Cookie 導去登入頁。
- 使用者無任一項目權限：選單為空，僅顯示提示文字。

## 七、驗收與測試

- `MyProject.Tests/MenuIconTests.cs::MenuJson_AllIcons_ShouldBeNonEmptyAndAllowed`：`Menu.json` 每項圖示非空且屬允許集合。
- `MyProject.Tests/MenuPermissionConsistencyTests.cs::MenuJsonIds_ShouldExactlyMatch_MenuPermissionMapKeys`：`Menu.json` 的 id 集合與 `MenuPermissionMap` 的 key 完全相等。
- `MyProject.Tests/MenuPermissionConsistencyTests.cs::Views_CheckAccessPageKey_ShouldMatch_MenuPermissionMap`：`ViewToMenuId` 已登錄 `HomeWelcomeView.razor.cs` → 選單 id 1，驗證它檢查的權限鍵確為 `角色_首頁`。
- 手動驗收：以不同角色登入，確認選單僅顯示具權限之項目；管理員可見全部；重排 `Menu.json` 順序不影響權限對應。
- 手動驗收（首頁）：登入後落在 `/App`，可見品牌圖、系統名稱、系統說明、版本（須與 `appsettings.json` 的 `SystemVersion` 一致）、快速入口與儀表板（一般使用者兩張卡片、管理員三張，圖示皆為單一圖示）。儀表板的測試見 [首頁儀表板 PRD](首頁儀表板-prd.md)。
- 手動驗收（權限）：0.10.17 起首頁不受權限限制（`PermissionRules.OpenToEveryone`，角色矩陣沒有「首頁」），任何登入的角色都看得到首頁與側邊欄的「首頁」（0.10.16 以前未授予「首頁」會顯示「你沒有權限存取此頁面」）；以**未授予分類／團隊清單**的角色登入，快速入口只剩「專案項目」。
- 手動驗收（RWD）：視窗縮至 400px 寬，歡迎列改直向、儀表板卡片改單欄、快速入口滿版，頁面不出現水平捲軸。
- 手動驗收（關於）：點右上角使用者名稱 →「關於」，對話窗顯示六列資訊（一般使用者五列，沒有執行環境），系統版本須與 `appsettings.json` 之 `SystemVersion` 一致；關閉後再次開啟，「已運作時間」應有增加。
- `MyProject.Tests/PageHelpCatalogTests.cs`：每個 `@page` 都登記說明或明列排除理由、索引與檔案雙向一致、七段章節、頁名＝索引＝選單、「一分鐘看懂」六標籤、第三段四欄表頭、常見問題（≥3 題且以「還是解決不了怎麼辦？」結尾）、相關頁可解析、UTF-8 BOM、csproj 複製規則；`PageHelpParsingTests.cs`、`HelpMarkdownRendererTests.cs` 覆蓋解析、比對、權限過濾與管線；`PageHelpFontSizesTests.cs`（0.9.121 起）覆蓋字體大小的存值往返、讀不到或無效回「中」、選項依小／中／大排列。
- 手動驗收（操作說明）：在各頁按頁名旁的「?」，滑鼠提示「這個畫面怎麼用？」、標題為「〈頁名〉・操作說明」；切換章節（內容捲回頂端）、Esc 關窗；視窗縮至 640px 以下時頁名與按鈕不顯示；以非管理員登入，相關頁面不出現管理頁；開窗後點相關頁卡片會關窗並導頁。 0.10.72 起：開窗先看到「一分鐘看懂」；搜尋「鎖定」，管理員結果有使用者管理、一般使用者沒有；點別頁結果出現「前往這一頁」並可導頁；在分類「新增」窗打字後按標題旁的說明鈕，說明窗疊在上面只顯示「新增／修改分類視窗」，關掉後輸入還在。
- 權限判定來源之測試見 `PermissionCheckerTests.cs`（詳「紀錄分類與團隊權控 PRD」）。

## 八、相關程式與文件

- `src/MyProject/MyProject.Web.Client/Pages/SplashPage.razor`（`/` landing；0.10.8 起 WASM）
- `src/MyProject/MyProject.Web.Client/Pages/HomeAuthed.razor`（`/App` 首頁；0.10.6 起 WASM，之前在 `MyProject.Web/Components/Pages/`）、`Views/Commons/HomeWelcomeView.razor(.cs)`；`MyProject.Web/Controllers/DashboardController.cs`
- `src/MyProject/MyProject.Web.Client/Views/Commons/HomeWelcomeView.razor`／`.razor.cs`／`.razor.css`（歡迎列、快速入口、儀表板；0.10.6 起在 Client）；`MyProject.Web.Client/Views/Dashboard/*`、`Web/Dashboard/*`（小工具）
- `src/MyProject/MyProject.Web.Client/Pages/ProjectPage.razor`（`/projects` 專案清單）
- `src/MyProject/MyProject.Web.Client/Views/Commons/SplashView.razor`
- `src/MyProject/MyProject.Web/Datas/Menu.json`
- `src/MyProject/MyProject.Web/Shell/SidebarMenuService.cs`（`MenuPermissionMap`、`LoadAuthorizedMenuItemsAsync` 載入與過濾；0.10.9 以前在 `Components/Layout/`）
- `src/MyProject/MyProject.Web.Client/Layout/ClientNavMenu.razor`、`ClientSidebarMenuNode.razor`、`ClientMenuItem.cs`（0.10.9 起；Server 版 `NavMenu`／`SidebarMenuNode` 已刪除）
- `src/MyProject/MyProject.Web.Client/Layout/ClientMainLayout.razor`（使用者選單與「關於」對話窗）
- `src/MyProject/MyProject.Web.Client/Layout/ClientMainLayout.razor.cs`（`OnAboutClick`、`ResolvePageTitle`）
- `src/MyProject/MyProject.Web.Client/Commons/ClientPageHelpDialog.razor`／`.razor.cs`／`.razor.css`（操作說明對話窗）；`src/MyProject/MyProject.Web/Shell/PageHelpMarkdownParser.cs`、`HelpMarkdownRenderer.cs`（0.10.9 以前在 `Components/Commons/`）（伺服器端解析與轉 HTML）；`PageHelpSearch.cs`（0.10.72 起，全文搜尋）；`src/MyProject/MyProject.Web.Client/Commons/DialogHelpButton.razor`、`PageHelpLauncher.cs`（0.10.72 起，編輯窗的說明鈕）
- `src/MyProject/MyProject.Web/Shell/PageHelpService.cs`（0.10.9 以前在 `Components/Layout/`）、`src/MyProject/MyProject.Web/Datas/HelpTopics.json`、`Datas/Help/*.md`
- `src/MyProject/MyProject.Web/Health/SystemStartupState.cs`（啟動時間來源）
- `src/MyProject/MyProject.Models/Others/PermissionRules.cs`（`CanAccessPage`；0.10.9 前在 `AuthenticationStateHelper`）
- `src/MyProject/MyProject.Share/Helpers/MagicObjectHelper.cs`（角色權限鍵常數）
- 交叉連結：[紀錄分類與團隊權控 PRD](紀錄分類與團隊權控-prd.md)、[認證授權與權限機制](../security/認證授權與權限機制.md)
