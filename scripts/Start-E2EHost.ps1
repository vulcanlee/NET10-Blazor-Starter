<#
.SYNOPSIS
    以隔離的資料目錄啟動網站，供實機驗證（Playwright）使用（0.10.0 起，WASM 遷移 M1）。

.DESCRIPTION
    所有外部路徑（資料庫、上傳、日誌、金鑰環、備份……共 12 個 ExternalFileSystem 路徑）與 NLog 日誌
    一律導到暫存資料夾，不會寫進開發機的 C:\Data 或正式路徑；每次都是全新的資料庫。
    support 帳號的密碼由 -SupportPassword 指定，沒指定時產生一組隨機的暫時密碼，只印在主控台、不寫入任何檔案。
    另外明寫開啟瀏覽類稽核（AuditLogSettings:RecordBrowsing，0.10.49 起出廠也是開啟），讓情境腳本能檢查開頁稽核；API 限流放寬到每分鐘 1000 次（腳本換頁比人快，0.10.5 起）；信件一律存成 .eml 檔到隔離資料夾，不會真的寄出（0.10.8 起）。

    網站以前景執行（Ctrl+C 結束）；結束後資料夾保留，方便查資料庫與日誌，-Cleanup 則結束時刪除。
    實機驗證腳本在 scripts/e2e/，用法見該資料夾的 README.md。

.PARAMETER SupportPassword
    support 帳號的暫時密碼（只在這次執行有效）。沒給時改用環境變數 E2E_SUPPORT_PASSWORD（0.10.2 起，讓呼叫端不必把密碼放在命令列上），
    兩者都沒有就產生一組。

.PARAMETER Root
    隔離資料夾；預設在系統暫存目錄下新建一個。

.PARAMETER LaunchProfile
    launchSettings.json 的設定檔名稱，預設 https（https://localhost:7144）。

.PARAMETER Port
    只在這個 https 連接埠開站（https://localhost:<Port>，不另開 http），信件裡的網址也跟著換（0.10.75 時加入，不升版）。
    同時跑好幾台主機時用（scripts/Invoke-E2ERegression.ps1 每台給不同的埠）；沒給時照 -LaunchProfile 的網址。

.PARAMETER NoBuild
    以 dotnet run --no-build 啟動，直接用已建置好的組件（0.10.75 時加入，不升版）。同時啟動好幾台時，
    由呼叫端先建置一次，避免好幾個 dotnet run 同時建置同一個專案而互搶檔案。

.PARAMETER Cleanup
    網站結束後刪除隔離資料夾。

.PARAMETER Published
    以 Release 發佈到隔離資料夾的 publish\ 再執行發佈後的網站（0.10.13 起，效能量測用）：同站台的前端是發佈版
    （指紋、Brotli、Service Worker 會快取），API 主機也是 Release 組建。環境仍是 Development（開發憑證、User Secrets），
    網址取自 -LaunchProfile 的 applicationUrl。沒加時照舊以 dotnet run 從原始碼執行。
#>
[CmdletBinding()]
param(
    [string]$SupportPassword,
    [string]$Root,
    [string]$LaunchProfile = 'https',
    [int]$Port,
    [switch]$NoBuild,
    [switch]$Cleanup,
    [switch]$Published
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$webProject = Join-Path $repoRoot 'src/MyProject/MyProject.Web'

if (-not $Root) {
    $Root = Join-Path ([IO.Path]::GetTempPath()) ("myproject-e2e-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
}
New-Item -ItemType Directory -Force -Path $Root | Out-Null

if (-not $SupportPassword -and $env:E2E_SUPPORT_PASSWORD) {
    $SupportPassword = $env:E2E_SUPPORT_PASSWORD
}

if (-not $SupportPassword) {
    # 符合預設密碼原則：大小寫、數字、符號都有，長度足夠。
    $SupportPassword = 'E2e!' + [guid]::NewGuid().ToString('N').Substring(0, 12) + 'Aa9'
}

$publicBaseUrl = if ($Port) { "https://localhost:$Port" } else { 'https://localhost:7144' }

$environment = @{
    ASPNETCORE_ENVIRONMENT                               = 'Development'
    BootstrapSettings__SupportPassword                  = $SupportPassword
    # 開啟瀏覽類稽核（換頁、搜尋、查看；0.10.49 起出廠也是開啟），明寫讓情境腳本驗證開頁稽核不受出廠設定影響（0.10.1 起）。
    AuditLogSettings__RecordBrowsing                    = 'true'
    # 情境腳本換頁比人快得多（煙霧測試一分鐘內整頁載入二十幾個 WASM 頁面，每頁都要換 Token、讀外框），
    # 正式的每人每分鐘 120 次會被打滿（0.10.5 起放寬，只限這個測試主機；被限流時的畫面另有單元測試）。
    RateLimit__ApiRequestsPerMinute                     = '1000'
    # 信件一律存成 .eml 檔到隔離資料夾（0.10.8 起）：開發機的 User Secrets 可能設了真的 SMTP，情境腳本不可以真的寄信出去。
    EmailSettings__Provider                             = 'Pickup'
    EmailSettings__PickupDirectory                      = (Join-Path $Root 'Mails')
    EmailSettings__PublicBaseUrl                        = $publicBaseUrl
    NLog__BasePath                                      = (Join-Path $Root 'logs')
    SystemSettings__ExternalFileSystem__DatabasePath    = (Join-Path $Root 'DB')
    SystemSettings__ExternalFileSystem__DownloadPath    = (Join-Path $Root 'Download')
    SystemSettings__ExternalFileSystem__UploadPath      = (Join-Path $Root 'Upload')
    SystemSettings__ExternalFileSystem__ProjectFilePath = (Join-Path $Root 'ProjectFile')
    SystemSettings__ExternalFileSystem__ExceptionPath   = (Join-Path $Root 'Exception')
    SystemSettings__ExternalFileSystem__TokenUsagePath  = (Join-Path $Root 'TokenUsage')
    SystemSettings__ExternalFileSystem__AiCallLogPath   = (Join-Path $Root 'AiCallLog')
    SystemSettings__ExternalFileSystem__AiAgentConversationPath = (Join-Path $Root 'AiAgentConversation')
    SystemSettings__ExternalFileSystem__AuditContentPath = (Join-Path $Root 'AuditContent')
    SystemSettings__ExternalFileSystem__DataProtectionKeyPath = (Join-Path $Root 'Keys')
    SystemSettings__ExternalFileSystem__BackupPath      = (Join-Path $Root 'Backup')
    SystemSettings__ExternalFileSystem__AuditKeyPath    = (Join-Path $Root 'AuditKey')
    SystemSettings__ExternalFileSystem__DataRootPath    = $Root
}

if ($Port) {
    # Kestrel 的端點設定優先於啟動設定檔（launchSettings.json）帶進來的 ASPNETCORE_URLS，發佈版也適用。
    # 不用 dotnet run -- --urls：實測（.NET 11 SDK）網站仍開在啟動設定檔的 7144。
    $environment['Kestrel__Endpoints__Https__Url'] = $publicBaseUrl
}

$saved = @{}
foreach ($key in $environment.Keys) {
    $saved[$key] = [Environment]::GetEnvironmentVariable($key)
    [Environment]::SetEnvironmentVariable($key, $environment[$key])
}

Write-Host "隔離資料夾：$Root"
Write-Host "資料庫目錄：$($environment.SystemSettings__ExternalFileSystem__DatabasePath)"
Write-Host "support 暫時密碼：$SupportPassword"
Write-Host "啟動網站（$LaunchProfile）…"

try {
    if ($Published) {
        $publishDir = Join-Path $Root 'publish'
        & dotnet publish $webProject -c Release -o $publishDir --nologo -v q
        if ($LASTEXITCODE -ne 0) { throw '發佈失敗' }
        $profile = (Get-Content (Join-Path $webProject 'Properties/launchSettings.json') -Raw | ConvertFrom-Json).profiles.$LaunchProfile
        $env:ASPNETCORE_URLS = $profile.applicationUrl
        Write-Host "執行發佈版：$publishDir（$($env:ASPNETCORE_URLS)）"
        Push-Location $publishDir
        try { & (Join-Path $publishDir 'MyProject.Web.exe') }
        finally { Pop-Location; Remove-Item Env:ASPNETCORE_URLS -ErrorAction SilentlyContinue }
    }
    else {
        $runArgs = @('run', '--project', $webProject, '--launch-profile', $LaunchProfile, '--no-launch-browser')
        if ($NoBuild) { $runArgs += '--no-build' }
        & dotnet @runArgs
    }
}
finally {
    foreach ($key in $saved.Keys) {
        [Environment]::SetEnvironmentVariable($key, $saved[$key])
    }

    if ($Cleanup) {
        Remove-Item -Recurse -Force $Root -ErrorAction SilentlyContinue
    }
}
