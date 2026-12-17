# DTO 與模型邊界規範

- 文件版本：2.2
- 文件狀態：已實作
- 現行系統版本：0.10.76
- 首次實作版本：0.1.61
- 最後核對日期：2026/12/17

## 目標
- [x] 明確定義 API、UI、Business、Entity 的資料邊界，避免腳手架日後擴充時直接暴露資料庫 Entity。

## 邊界原則
- [x] Web API request/response 只使用 `MyProject.Dtos`，不可直接接收或回傳 `AccessDatas.Models` Entity。
- [x] Entity 僅作為 EF Core persistence model 使用。
- [x] AdapterModel 給 WASM 頁面與服務層使用，不應與 API DTO 混用。
- [x] Controller 不直接轉換 Entity：在 DTO 與 AdapterModel 之間轉換（見下一點），Entity ↔ AdapterModel 的對應在服務層的 `MyProject.Business/Mappers/`（0.10.23 起以 Mapperly 在編譯時產生，取代 AutoMapper）。
- [x] 0.10.2 起（WASM 遷移 M3）走服務的 Controller 是在 DTO 與 AdapterModel 之間轉換（服務收發 AdapterModel）：對應寫在 `MyProject.Web.Client/Api/` 的 `CategoryDtoMapper`、`TeamDtoMapper`（0.10.3 起再加 `ProjectDtoMapper`，0.10.4 起再加 `UserDtoMapper`、`RoleDtoMapper`，0.10.5 起再加 `ExceptionLogDtoMapper`、`AiCallLogDtoMapper`、`TokenUsageDtoMapper`，0.10.6 起再加 `AnnouncementDtoMapper`，0.10.7 起再加 `AgentDtoMapper`〔同時加入的 `AgentWorkflowDtoMapper` 0.10.22 起已移除〕），WASM 頁面（API 回來的 DTO → 畫面模型）與伺服器的 Controller（請求 DTO → 畫面模型 → 服務）共用同一份，是手寫的對應（不經 Mapperly）。API 的邊界仍然只有 DTO，AdapterModel 不出現在 request／response。

## 新 CRUD 模組待辦
- [ ] 新增 `XxxDto` 作為 response DTO。
- [ ] 新增 `XxxCreateUpdateDto` 作為 create/update request DTO。
- [ ] 新增 `XxxSearchRequestDto` 作為查詢 request DTO。
- [ ] 新增 mapping profile，並補 DTO 欄位驗證 attribute。
- [ ] 新增 integration tests，確認 JSON body 不含不該暴露的 Entity 導覽屬性或內部欄位。

> 0.9.110 起 `scripts/New-CrudModule.ps1` 會一併產生前四項：`XxxDto`、`XxxCreateUpdateDto`（含 `[Required]`／`[StringLength]`）、
> `XxxSearchRequestDto` 與 DTO 對應（0.10.2 起是 `Web.Client/Api/XxxApi.cs` 裡的 `XxxDtoMapper`）；0.10.2 起另產生 API 整合測試 `XxxApiTests`（完整生命週期與稽核、409、匯出、403），與服務層測試 `XxxServiceTests` 並存。

## 驗收標準
- [x] `ProjectController`、`CategoryController`、`TeamController` 目前均使用 DTO 作為 API 邊界（0.10.2 起分類、團隊另有 `CategoryFormOptionsDto`、`TeamNodeDto`、`SetEnabledRequestDto`，`CategoryDto`／`TeamDto` 多了 `IsDeleted`、`DeletedAt`、`DeletedBy`；0.10.3 起專案另有 `ProjectFormOptionsDto`、附件 `ProjectFileDto`（不含伺服器上的存放路徑）、下載票證 `DownloadTicketDto`，`ProjectDto` 多了 `Files`（只有單筆 `GET {id}` 帶）與 `IsDeleted`、`DeletedAt`、`DeletedBy`，`ProjectCreateUpdateDto` 的 `StartDate`／`EndDate` 改成可為 null）；`AuthController` 用 `MyProject.Dtos/Auths/` 的 `LoginRequestDto`、`RefreshTokenRequestDto`、`TokenResponseDto`、`CurrentUserDto`，`GET Auth/me` 回 `SessionInfoDto`（0.10.0 起）。
  `DownloadsController`（0.10.3 起以票證下載附件，0.10.6 起也下載系統備份）與各控制器的匯出成功時回原生檔案，錯誤回 `ApiResult`，不經 DTO（舊的 `BackupController` 0.10.6 起已刪除）。
- [x] 0.10.4 起（WASM 遷移 M5）只限管理員的 `UsersController`、`RolesController`、`AuditLogsController`、`EmailLogsController` 用 `MyProject.Dtos/Admins/`：
  - `UserDtos.cs`：`UserSearchRequestDto`、`UserDto`（`Password` 只用於寫入、讀取一律是空的；清單每列帶 `CanDelete`／`CanCopy`／`CanToggleStatus`／`CanForceLogout`／`CanResetTwoFactor` 與伺服器算好的 `LockedText`；新增時 `CopiedFromAccount`）、`UserFormOptionsDto`／`UserRoleOptionDto`、`UserCopyDraftDto`、`UserSaveResultDto`（0.10.4～0.10.7 是 `SessionRefreshUrl`；0.10.8 起繼承 `SessionRenewalDto`，改到自己時回 `Tokens`）、`EmailLookupRequestDto`。
  - `RoleDtos.cs`：`RoleSearchRequestDto`、`RoleDto`、樹狀的權限矩陣 `RolePermissionDto` → `RolePermissionGroupDto` → `RolePermissionNodeDto`（`Actions`：動作名稱 → 是否勾選）、`RoleFormOptionsDto`。
  - `AuditLogDtos.cs`：`AuditLogSearchRequestDto`、`AuditLogItemDto`（繼承異動歷程的 `AuditHistoryItemDto`，多 `OccurredAtUtc` 與簽章）、`AuditLogDetailDto`、`AuditLogOptionsDto`、`AuditLogPurgeResultDto`、`AuditIntegrityReportDto`／`AuditIntegrityIssueDto`。
  - `EmailLogDtos.cs`：`EmailLogSearchRequestDto`、`EmailLogItemDto`。
- [x] 0.10.5 起（WASM 遷移 M6）日誌與 AI 管理頁的 API（全部 `[AdminOnly]`）：
  - `MyProject.Dtos/Ai/AiStreamDtos.cs`：NDJSON 串流的每一行 `AiStreamFrameDto`（`Kind` 為 `AiStreamFrameKinds` 的 `start`／`delta`／`result`；start 帶 `AiStreamScopeDto`、delta 帶 `Text`、result 帶 `AiResultDto`）、用量 `AiUsageDto`、對話一則 `AiChatMessageDto`（`Role`、`Content`、被停止的回覆標 `Interrupted`）。伺服器的 `AiStreamUpdate`／`AiAnalysisResult` 不出現在 API 邊界，經 `MyProject.Web/Ai/AiStreamFrames.cs` 轉換。
  - `MyProject.Dtos/Ai/AiCallLogDtos.cs`：`AiCallLogSearchRequestDto`、`AiCallLogPageDto`、`AiCallLogContentSearchDto`、`AiCallLogItemDto`、`AiCallLogOptionsDto`、`AiCallLogDetailDto`、`AiCallLogMessageDto`、`AiCallLogTextDto`、`AiCallLogPurgeRequestDto`、`AiCallLogMergedPdfRequestDto`。
  - `MyProject.Dtos/Admins/ExceptionLogDtos.cs`：`ExceptionLogSearchRequestDto`、`ExceptionLogItemDto`、`ExceptionLogDetailDto`、`ExceptionLogStackTraceDto`、`ExceptionLogCopyTextDto`、`ExceptionLogOptionsDto`、`ExceptionAiRequestDto`（`ConversationId`＋例外明細之後的問答；追問上限 `MaxQuestionLength` 2,000 字、回覆上限 `MaxReplyLength` 512K 字）、`ExceptionAiPdfRequestDto`。
  - `MyProject.Dtos/Admins/LogDtos.cs`：`LogSearchRequestDto`（快速區間 `LogQuickRanges`）、`LogEntryDto`、`LogSearchResultDto`、`LogViewerOptionsDto`、`LogAiReportPdfRequestDto`（Markdown、模型名稱、原因有長度上限）、`LogLevelStateDto`、`LogLevelApplyRequestDto`。
  - `MyProject.Dtos/Admins/TokenUsageDtos.cs`：`TokenUsageSearchRequestDto`、`TokenUsagePdfExportRequestDto`、`TokenUsagePurgeRequestDto`、`TokenUsageItemDto`、`TokenUsageTotalsDto`、`TokenUsageGroupRowDto`、`TokenUsageDailyRowDto`、`TokenUsageRangeCardDto`、`TokenUsageQuotaItemDto`、`TokenUsageDashboardDto`、`TokenUsageOptionsDto`、`TokenUsageFieldDto`、`TokenUsageDetailDto`。
  - `MyProject.Dtos/Admins/PromptTemplateDtos.cs`：`PromptTemplateDto`、`PromptTemplateVersionDto`、`PromptTemplateSaveRequestDto`、`PromptTemplateSaveResultDto`、`PromptTemplateActivateRequestDto`。
  - 畫面也要用的 AI 型別 0.10.5 起搬到 `MyProject.Web.Client/Ai/`（命名空間仍是 `MyProject.Web.Ai`）：`AiTokenUsage`（從 `MyProject.Web/Ai/AiModels.cs` 移出，新增 `FromDto`／`ToDto`、`ToDisplayText`）、`AiInterruption`、`AiMarkdownRenderer` 等；伺服器內部才用的型別仍留在 `AiModels.cs`。
- [x] 0.10.6 起（WASM 遷移 M7）維運頁與首頁的 API（除首頁外全部 `[AdminOnly]`）：
  - `MyProject.Dtos/Admins/ScheduledJobDtos.cs`：`ScheduledJobOverviewDto`、`ScheduledJobItemDto`、`ScheduledJobRunDto`、`ScheduledJobEnabledRequestDto`。
  - `MyProject.Dtos/Admins/SystemHealthDtos.cs`：`SystemHealthReportDto`、`SystemHealthItemDto`、`SystemHealthWarnLogsDto`（警告日誌沿用 `LogEntryDto`）、`SystemHealthTestEmailRequestDto`、`SystemHealthTestResultDto`。
  - `MyProject.Dtos/Admins/MaintenanceDtos.cs`：作業狀態 `MaintenanceJobDto`／`MaintenanceJobRunDto`（排程、備份、資料保留共用，伺服器端轉換在 `Controllers/MaintenanceJobMapper.cs`）、備份 `BackupListDto`／`BackupFileDto`／`BackupManifestDto`／`BackupManifestFolderDto`（下載沿用 `DownloadTicketDto`）、資料保留 `DataRetentionOverviewDto`／`DataRetentionRowDto`／`DataRetentionFolderDto`／`CustomPurgeRequestDto`／`CustomPurgeResultDto`、資料庫用量 `DatabaseUsageDto`／`DatabaseTableUsageDto`（只有檔名，不含完整路徑）。
  - `MyProject.Dtos/Admins/SystemParameterDtos.cs`：`SystemParameterOverviewDto`、`SystemParameterItemDto`、`SystemParameterDefinitionDto`、`SystemParameterOverrideDto`、`SystemParameterOrphanDto`、`SystemParameterSectionErrorDto`、`SystemParameterSaveRequestDto`（`Key`、`Value`、`ExpectedStamp`）、`SystemParameterResetRequestDto`；列舉 `SystemParameterKind`、`SystemParameterSource` 從 `MyProject.Web` 搬到這裡（伺服器與畫面共用），格式化介面 `ISystemParameterFormat`（定義與 DTO 都實作，`SystemParameterValueCodec` 0.10.6 起搬到 `MyProject.Web.Client/Configuration/`，命名空間仍是 `MyProject.Web.Configuration.Parameters`）。
  - `MyProject.Dtos/Admins/AnnouncementDtos.cs`：`AnnouncementDto`、`AnnouncementTargetOptionDto`、`AnnouncementListDto`（含伺服器的「現在」）；公告對象種類 `AnnouncementTargetKinds` 搬到 `MyProject.Share/Helpers/`（命名空間仍是 `MyProject.AccessDatas.Models`，畫面與 DTO 都要用）。
  - `MyProject.Dtos/Shell/DashboardDtos.cs`：`DashboardDto`（含 `DashboardQuickLinkDto`、`DashboardWidgetDto`）、`DashboardAccountDto`、`DashboardNotificationsDto`／`DashboardNotificationItemDto`、`DashboardScheduledJobsDto`／`DashboardScheduledJobAttentionDto`。
- [x] 0.10.7 起（WASM 遷移 M8）Agent、系統管理助理與通知推播（工作流程的 DTO 0.10.22 起已移除）：
  - `MyProject.Dtos/Ai/AgentDtos.cs`：`AgentConversationLimits`（訊息 2,000 字、標題 100 字、確認文字「確認」，伺服器與畫面共用）、`AgentPageInfoDto`、`AgentConversationSummaryDto`、`AgentConversationDto`、`AgentTranscriptEntryDto`、`AgentApprovalRequestDto`／`AgentApprovalArgumentDto`、`AgentMessageRequestDto`、`AgentApprovalResponseRequestDto`、`AgentRenameRequestDto`。
  - `MyProject.Dtos/Ai/AgentStreamDtos.cs`：串流的一行 `AgentStreamFrameDto`（`Kind` 見 `AgentStreamFrameKinds`：start、entry、delta、tool、label、approvals、result、ping；結果沿用 `AiResultDto`）、`AgentToolActivityDto`。
  - `MyProject.Dtos/Admins/AdminPatrolReportDtos.cs`：`AdminPatrolReportListDto`、`AdminPatrolReportSummaryDto`、`AdminPatrolReportDetailDto`（0.10.39 起只給「舊版巡檢報告」用）。
  - `MyProject.Dtos/Shell/PushDtos.cs`：通知推播的一行 `PushFrameDto`（`Kind` 見 `PushFrameKinds`：ready、notifications、announcements、ping、renew、reconnect；不帶內容）；`ShellInfoDto` 多 `NotificationPushEnabled`。
  - 畫面也要用的型別搬到 `MyProject.Web.Client/Ai/`（命名空間不變）：`AiToolApprovalRequest`（`MyProject.Web.Ai.Agents`）、`AdminAssistantApproval`（不可復原的動作要輸入「確認」的判斷，伺服器與核准窗共用）。對話檔 `AiAgentConversationContent` 多一個 `TurnKey`（系統管理助理分派到的領域代碼，只加不改，`SchemaVersion` 不變）。
- [x] 0.10.8 起（WASM 遷移 M9）純 Token 登入與帳號自助：
  - `MyProject.Dtos/Auths/WebAuthDtos.cs`：登入頁 `LoginPageSettingsDto`；網頁登入 `WebLoginRequestDto`／`WebLoginResultDto`（`Tokens`，或 `RequiresTwoFactor`＋`TwoFactorTicket`；記住裝置 Token）；第二步 `TwoFactorLoginRequestDto`；Google 兌換 `GoogleExchangeRequestDto`（代碼＋瀏覽器驗證值原值）；忘記／重設密碼 `ForgotPasswordRequestDto`、`ResetPasswordCheckRequestDto`／`ResetPasswordCheckDto`、`ResetPasswordRequestDto`／`ResetPasswordResultDto`；變更密碼 `ChangePasswordStatusDto`、`ChangePasswordRequestDto`；兩步驟驗證設定 `TwoFactorSetupStatusDto`、`TwoFactorSetupStartDto`（QR PNG data URI、金鑰、設定票證）、`TwoFactorEnableRequestDto`、`TwoFactorCodeRequestDto`、`TwoFactorBackupCodesDto`。
  - `SessionRenewalDto`（`Tokens`）：改到自己會換工作階段版本的回應都繼承它，前端拿到就存新 Token。`UserSaveResultDto` 改繼承它，**移除 `SessionRefreshUrl`**（0.10.4～0.10.7 的換發網址）。
  - `ApiErrorCodes` 新增 `NO_PRIMARY_ROLE`（沒有主要角色的帳號用網頁 Token 呼叫）、`TWO_FACTOR_TICKET_INVALID`（待驗票證無效或等待期間帳號變了）。
  - 新分頁取得 Token 與登出沿用 `RefreshTokenRequestDto`、回 `TokenResponseDto`（App 的 `Auth/login` 契約不變）。
- [x] 0.10.39 起系統巡檢報告：
  - `MyProject.Dtos/Admins/SystemReportDtos.cs`：查詢 `SystemReportSearchRequestDto`、清單 `SystemReportListDto`／`SystemReportSummaryDto`、明細 `SystemReportDetailDto`、立即產生 `SystemReportGenerateRequestDto`；
    報告內容 `SystemReportContentDto`（發現 `SystemReportFindingDto`、磁碟 `SystemReportVolumeDto`、資料目錄 `SystemReportFolderDto` 等）同時是內容檔的 JSON 格式（`SchemaVersion`），只放固定用語、數字與站內路由，不放路徑與帳號；唯一的例外（0.10.41 起，使用者 2026/11/20 決定）是週報月報章節 `SystemReportSectionDto` 中「AI 費用」與「帳號與權限清查」兩節的表格列出帳號與姓名，這兩節的 `Highlights` 仍只放數量（通知、信件內文與 AI 說明只用 `Highlights`）。
  - 燈號、頻率等代碼常數（`SystemReportLevels`、`SystemReportFrequencies` 等）放在 `MyProject.Models/Systems/SystemReportModels.cs`，伺服器與畫面共用。
- [x] 之後的增補（只加欄位或型別，既有欄位不改）：
  - `MyProject.Dtos/Admins/SystemHealthDtos.cs`：`SystemHealthReportDto.HostResources`（`SystemHealthHostResourcesDto`：磁碟機 `SystemHealthDriveDto`、網路介面 `SystemHealthNetworkDto`，0.10.54 起；0.10.56 起另有作業系統與網站程序 `SystemInfo`〔`SystemHealthInfoRowDto`〕、最近 7 天的作業系統事件 `OsEvents`〔`SystemHealthOsEventDto`〕）。
  - `ApiErrorCodes.StaleVersion`（`STALE_VERSION`，0.10.68 起）：版本衝突的 409 另帶這個代碼，與名稱重複等其他 409 區分。
  - `MyProject.Dtos/Shell/ShellDtos.cs`（0.10.72 起）：`HelpSectionDto` 多了小節 `Subsections`（`HelpSubsectionDto`），說明搜尋結果 `HelpSearchHitDto`。
  - `DashboardDto` 0.10.73 起拿掉執行環境 `EnvironmentName`（首頁不再顯示）。
- [x] integration tests 已驗證 Project CRUD 成功 response 可用 DTO contract 反序列化。
- [ ] 日後每新增一個 API Controller，都要在 PR checklist 檢查 DTO 邊界。

## 備註風險
- [ ] 目前 UI AdapterModel 與 API DTO 並存，命名與責任邊界需在 code review 中持續守住。