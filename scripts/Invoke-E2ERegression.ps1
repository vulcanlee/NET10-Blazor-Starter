<#
.SYNOPSIS
    實機回歸：同時跑多支 e2e 腳本，每支各用一台全新的隔離主機（0.10.75 時加入，不升版）。

.DESCRIPTION
    先建置一次 MyProject.Web，再依 -Parallel 同時跑：每支腳本各自以 Start-E2EHost.ps1 啟動一台全新主機
    （全新資料庫、不同的 https 連接埠），等健康檢查通過後執行 node ./scripts/e2e/<名稱>.mjs，跑完關掉主機。
    每支腳本的網址、資料庫與輸出資料夾經環境變數只交給它自己的行程，同時跑也不會互相蓋掉。

    結果都在 -OutRoot：<名稱>.log（腳本輸出）、<名稱>-host.log（主機輸出）、<名稱>-out\（結果與截圖）、
    <名稱>\（隔離資料夾，含資料庫、日誌與信件）。最後列出每支的結束代碼、通過與失敗數、耗時；
    有任何一支失敗（結束代碼不是 0、有 FAIL、主機沒起來）時，整體結束代碼為 1。

    要跑哪幾支見 scripts/e2e/README.md 的「回歸要跑哪幾支」；準備（playwright-core）見同一份 README。

.PARAMETER Scripts
    要跑的腳本名稱（scripts/e2e 底下，可省略 .mjs），可用逗號分隔。

.PARAMETER All
    跑「全部」：一般主機就能跑的 20 支（清單見下方 $AllScripts）。大範圍或高風險的異動才用。

.PARAMETER Parallel
    同時跑幾支，預設 3。每支都有一台主機和一個 Chrome，開太多會讓腳本因等待逾時而偶發失敗。

.PARAMETER BasePort
    主機的 https 連接埠從這個號碼往上找沒被佔用的，預設 7201（不碰開發用的 7144）。

.PARAMETER OutRoot
    放結果的資料夾；預設在系統暫存目錄下新建 myproject-e2e-regression-<時間>。

.PARAMETER NoBuild
    不先建置，直接用已建置好的組件。

.EXAMPLE
    pwsh ./scripts/Invoke-E2ERegression.ps1 -Scripts smoke-routes,m02-shell

.EXAMPLE
    pwsh ./scripts/Invoke-E2ERegression.ps1 -All
#>
#Requires -Version 7.4
[CmdletBinding(DefaultParameterSetName = 'Scripts')]
param(
    [Parameter(ParameterSetName = 'Scripts', Mandatory)]
    [string[]]$Scripts,
    [Parameter(ParameterSetName = 'All', Mandatory)]
    [switch]$All,
    [ValidateRange(1, 8)]
    [int]$Parallel = 3,
    [int]$BasePort = 7201,
    [string]$OutRoot,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# 「全部」：一般主機就能跑的腳本，依耗時由長到短排，讓最久的先開始。
# 不在裡面的：m06-ai、m08-agents、system-reports（要真的 AI 模型）；m11-split、m12-pwa、static-site（要特殊的主機配置）；
# *-views、walkthrough（只截圖）；perf（效能量測）；m10-no-server（M10 里程碑驗證，路由已由 smoke-routes 涵蓋）；
# crud-generated（由 Test-CrudGenerator.ps1 呼叫）。
$AllScripts = @(
    'explore-edge', 'm09-auth', 'm04-projects', 'explore-lists', 'm03-crud', 'm02-shell', 'm05-admin',
    'explore-auth', 'm01-tokens', 'm07-ops', 'explore-perm', 'm06-ops', 'ux-tooltips', 'explore-input',
    'smoke-routes', 'ux-loading-pages', 'ux-data-freshness', 'client-diagnostics', 'explore-ops', 'browser-reports'
)

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

# 外層的 @() 不可省：if 的結果只有一個元素時會被拆成單一字串（StrictMode 下沒有 .Count，只跑一支就會失敗）。
$names = @(if ($All) {
        $AllScripts
    }
    else {
        $Scripts | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() -replace '\.mjs$', '' } | Where-Object { $_ }
    })
if ($names.Count -eq 0) { throw '沒有指定要跑的腳本。' }
$missing = @($names | Where-Object { -not (Test-Path (Join-Path $repo "scripts/e2e/$_.mjs")) })
if ($missing.Count -gt 0) { throw "找不到這些腳本（scripts/e2e/<名稱>.mjs）：$($missing -join '、')" }

$playwrightDir = if ($env:PLAYWRIGHT_CORE_DIR) { $env:PLAYWRIGHT_CORE_DIR } else { Join-Path ([IO.Path]::GetTempPath()) 'pw/node_modules/playwright-core' }
if (-not (Test-Path $playwrightDir)) {
    throw "找不到 playwright-core（$playwrightDir）。請依 scripts/e2e/README.md 的「準備」安裝，或設定 PLAYWRIGHT_CORE_DIR。"
}

# support 的暫時密碼只交給子行程，不印出、不寫檔。
$password = if ($env:E2E_SUPPORT_PASSWORD) { $env:E2E_SUPPORT_PASSWORD } else { 'E2e!' + [guid]::NewGuid().ToString('N').Substring(0, 12) + 'Aa9' }

if (-not $OutRoot) {
    $OutRoot = Join-Path ([IO.Path]::GetTempPath()) ('myproject-e2e-regression-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null
$OutRoot = (Resolve-Path $OutRoot).Path

# 每支同時跑的腳本各拿一個沒被佔用的埠，跑完放回去給下一支用。
$busyPorts = @([System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port)
$ports = [System.Collections.Concurrent.ConcurrentQueue[int]]::new()
for ($p = $BasePort; $ports.Count -lt $Parallel; $p++) {
    if ($busyPorts -notcontains $p) { $ports.Enqueue($p) }
}

if (-not $NoBuild) {
    # 只建置一次：好幾個 dotnet run 同時建置同一個專案會互搶 obj／bin 的檔案。
    Write-Host '建置 MyProject.Web…'
    & dotnet build (Join-Path $repo 'src/MyProject/MyProject.Web') --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw '建置失敗。' }
}

Write-Host "同時跑 $Parallel 支，共 $($names.Count) 支；結果在 $OutRoot"
$started = Get-Date

$results = $names | ForEach-Object -ThrottleLimit $Parallel -Parallel {
    $name = $_
    $repo = $using:repo
    $out = $using:OutRoot
    $ports = $using:ports
    $port = 0
    if (-not $ports.TryDequeue([ref]$port)) { throw '沒有可用的連接埠。' }

    $root = Join-Path $out $name
    $hostLog = Join-Path $out "$name-host.log"
    $log = Join-Path $out "$name.log"
    $began = Get-Date
    $hostProcess = $null
    $code = $null
    $note = ''
    Write-Host "開始 $name（https://localhost:$port）"
    try {
        if (Test-Path $root) { Remove-Item -Recurse -Force $root }
        New-Item -ItemType Directory -Force -Path $root | Out-Null

        $hostProcess = Start-Process pwsh -PassThru -NoNewWindow -WorkingDirectory $repo `
            -ArgumentList @('-NoProfile', '-File', (Join-Path $repo 'scripts/Start-E2EHost.ps1'), '-Root', $root, '-Port', $port, '-NoBuild') `
            -Environment @{ E2E_SUPPORT_PASSWORD = $using:password } `
            -RedirectStandardOutput $hostLog -RedirectStandardError "$hostLog.err"
        $null = $hostProcess.Handle

        $up = $false
        $deadline = (Get-Date).AddMinutes(4)
        while (-not $up -and -not $hostProcess.HasExited -and (Get-Date) -lt $deadline) {
            try { $up = (Invoke-WebRequest "https://localhost:$port/health" -SkipCertificateCheck -TimeoutSec 5).StatusCode -eq 200 } catch { }
            if (-not $up) { Start-Sleep -Seconds 2 }
        }

        if (-not $up) {
            $note = "主機沒有起來（見 $name-host.log）"
        }
        else {
            # 只給這個行程的環境變數；外面殘留的 API 網址、日誌與信件位置一律清掉，改由資料庫位置推得。
            $node = Start-Process node -PassThru -NoNewWindow -WorkingDirectory $repo `
                -ArgumentList "./scripts/e2e/$name.mjs" `
                -Environment @{
                    PLAYWRIGHT_CORE_DIR  = $using:playwrightDir
                    E2E_SUPPORT_PASSWORD = $using:password
                    E2E_BASE_URL         = "https://localhost:$port"
                    E2E_DB_FILE          = (Join-Path $root 'DB/BackendDB.db')
                    E2E_OUT_DIR          = (Join-Path $out "$name-out")
                    E2E_API_URL          = $null
                    E2E_LOG_DIR          = $null
                    E2E_MAIL_DIR         = $null
                } `
                -RedirectStandardOutput $log -RedirectStandardError "$log.err"
            # 先取得 Handle，結束後才讀得到 ExitCode。
            $null = $node.Handle
            $node.WaitForExit()
            $code = $node.ExitCode
        }
    }
    catch {
        $note = "執行失敗：$($_.Exception.Message)"
    }
    finally {
        if ($hostProcess -and -not $hostProcess.HasExited) {
            $hostProcess.Kill($true)
            $null = $hostProcess.WaitForExit(15000)
        }
        $ports.Enqueue($port)
    }

    $pass = if (Test-Path $log) { @(Select-String -Path $log -Pattern '^PASS ').Count } else { 0 }
    $fail = if (Test-Path $log) { @(Select-String -Path $log -Pattern '^FAIL ').Count } else { 0 }
    $elapsed = (Get-Date) - $began
    Write-Host ("結束 {0}：通過 {1}、失敗 {2}、{3:m\:ss}{4}" -f $name, $pass, $fail, $elapsed, $(if ($note) { "（$note）" } else { '' }))
    [pscustomobject]@{
        腳本 = $name; 埠 = $port; 結束代碼 = $code; 通過 = $pass; 失敗 = $fail
        耗時 = $elapsed.ToString('m\:ss'); 備註 = $note
        Ok   = ($code -eq 0 -and $fail -eq 0 -and -not $note)
    }
}

$results = @($results | Sort-Object { [array]::IndexOf($names, $_.腳本) })
$results | Format-Table 腳本, 埠, 結束代碼, 通過, 失敗, 耗時, 備註 -AutoSize | Out-Host
$failed = @($results | Where-Object { -not $_.Ok })
Write-Host ("總耗時 {0:h\:mm\:ss}；{1} 支通過、{2} 支失敗。結果在 {3}" -f ((Get-Date) - $started), ($results.Count - $failed.Count), $failed.Count, $OutRoot)
if ($failed.Count -gt 0) {
    Write-Host "失敗：$(($failed | ForEach-Object 腳本) -join '、')"
    exit 1
}
