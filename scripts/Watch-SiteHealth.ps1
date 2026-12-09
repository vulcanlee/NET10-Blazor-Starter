<#
.SYNOPSIS
    外部看門狗：探測一或多個站台的 /health/ready 與 HTTPS 憑證到期日，出事時不經網站、直接用 SMTP 寄信。

.DESCRIPTION
    網站內的健康檢查、巡檢與告警信都跑在網站程序裡，集區崩潰、主機關機或網路中斷時一起停擺。
    這支腳本由 Windows 工作排程器每 5 分鐘執行一次，補上「網站之外的眼睛」。

    判斷：
      - 停機：連不上、逾時、憑證無效，或 /health/ready 回 503（資料庫連不上、日誌寫不進去）。
      - 警告：/health/ready 回 200 但狀態是 Degraded（排程停擺、資料磁碟剩不到 1 GB）。
      - 連續 failuresBeforeAlert 次（預設 2）不正常才寄信，避免偶發抖動；狀態改變時才寄
        （停機、警告、恢復），長時間停機每 repeatHours 小時（預設 24）再提醒一次。
      - HTTPS 站台的憑證剩 certWarningDays 天（預設 14）以內，每天提醒一次。

    設定檔為 JSON（範例見 scripts/watchdog.example.json），可列多個站台：客戶主機只列自己，
    維護者自己的電腦可列所有可上網的站台。SMTP 密碼不放設定檔：用 -SaveCredential 存成
    DPAPI 加密的憑證檔，只有「建立它的帳號、在同一台機器上」解得開——所以要用執行排程的帳號來建立。

    相容 Windows PowerShell 5.1（客戶主機不一定有 pwsh）。寄信用 System.Net.Mail，
    只支援 587 STARTTLS（enableSsl=true）或不加密，不支援 465 連線即加密。

    每次寄信與錯誤都記在狀態檔旁的 watchdog.log；有錯誤（設定錯、寄信失敗）時結束碼為 1，
    工作排程器的「上次執行結果」看得到。詳細步驟見 docs/operations/外部看門狗操作手冊.md。

.EXAMPLE
    .\Watch-SiteHealth.ps1 -ConfigPath C:\Data\MyProject\Watchdog\watchdog.json -SaveCredential

.EXAMPLE
    .\Watch-SiteHealth.ps1 -ConfigPath C:\Data\MyProject\Watchdog\watchdog.json -TestMail

.EXAMPLE
    .\Watch-SiteHealth.ps1 -ConfigPath C:\Data\MyProject\Watchdog\watchdog.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ConfigPath,

    # 輸入 SMTP 帳號密碼，存成 DPAPI 加密的憑證檔（smtp.credentialPath）後結束。
    [switch]$SaveCredential,

    # 寄一封測試信給所有收件人後結束。
    [switch]$TestMail
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 預設可能不含 TLS 1.2。
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor [System.Net.SecurityProtocolType]::Tls12

$script:LogPath = $null
$script:HadError = $false

function Write-WatchdogLog([string]$Message) {
    $line = '{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $Message
    Write-Host $line
    if ($script:LogPath) {
        try {
            Add-Content -LiteralPath $script:LogPath -Value $line -Encoding UTF8
        } catch {
            Write-Warning "寫不進看門狗日誌 $($script:LogPath)：$($_.Exception.Message)"
        }
    }
}

function Get-Setting($Object, [string]$Name, $Default) {
    if ($null -ne $Object -and $Object.PSObject.Properties[$Name] -and $null -ne $Object.$Name -and "$($Object.$Name)" -ne '') {
        return $Object.$Name
    }
    return $Default
}

function Read-WatchdogConfig([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        throw "找不到設定檔：$Path"
    }

    $config = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
    $sites = @(Get-Setting $config 'sites' @())
    $recipients = @(Get-Setting $config 'recipients' @())
    if ($sites.Count -eq 0) { throw '設定檔的 sites 至少要有一個站台。' }
    if ($recipients.Count -eq 0) { throw '設定檔的 recipients 至少要有一個收件人。' }
    foreach ($site in $sites) {
        $url = [string](Get-Setting $site 'url' '')
        if (-not ($url -match '^https?://')) { throw "站台網址要以 http:// 或 https:// 開頭：$url" }
    }

    $smtp = Get-Setting $config 'smtp' $null
    if ($null -eq $smtp) { throw '設定檔缺少 smtp 區段。' }
    $pickup = [string](Get-Setting $smtp 'pickupDirectory' '')
    if ($pickup -eq '' -and [string](Get-Setting $smtp 'host' '') -eq '') { throw 'smtp.host 不可空白（測試時可改用 smtp.pickupDirectory）。' }
    if ([string](Get-Setting $smtp 'from' '') -eq '') { throw 'smtp.from 不可空白。' }

    $statePath = [string](Get-Setting $config 'statePath' '')
    if ($statePath -eq '') { throw '設定檔缺少 statePath（狀態檔路徑）。' }

    return [pscustomobject]@{
        Sites               = $sites
        Recipients          = $recipients
        Smtp                = $smtp
        StatePath           = $statePath
        TimeoutSeconds      = [int](Get-Setting $config 'timeoutSeconds' 15)
        FailuresBeforeAlert = [int](Get-Setting $config 'failuresBeforeAlert' 2)
        RepeatHours         = [double](Get-Setting $config 'repeatHours' 24)
    }
}

function Send-WatchdogMail($Config, [string]$Subject, [string]$Body) {
    $smtp = $Config.Smtp
    $message = New-Object System.Net.Mail.MailMessage
    try {
        $message.From = New-Object System.Net.Mail.MailAddress([string]$smtp.from, [string](Get-Setting $smtp 'fromName' '系統看門狗'), [System.Text.Encoding]::UTF8)
        foreach ($recipient in $Config.Recipients) { $message.To.Add([string]$recipient) }
        $message.Subject = $Subject
        $message.SubjectEncoding = [System.Text.Encoding]::UTF8
        $message.Body = $Body
        $message.BodyEncoding = [System.Text.Encoding]::UTF8

        $client = New-Object System.Net.Mail.SmtpClient
        try {
            $pickup = [string](Get-Setting $smtp 'pickupDirectory' '')
            if ($pickup -ne '') {
                # 測試用：信件寫成 .eml 檔，不真的寄出。
                New-Item -ItemType Directory -Path $pickup -Force | Out-Null
                $client.DeliveryMethod = [System.Net.Mail.SmtpDeliveryMethod]::SpecifiedPickupDirectory
                $client.PickupDirectoryLocation = $pickup
            } else {
                $client.Host = [string]$smtp.host
                $client.Port = [int](Get-Setting $smtp 'port' 587)
                $client.EnableSsl = [bool](Get-Setting $smtp 'enableSsl' $true)
                $client.Timeout = 30000
                $credentialPath = [string](Get-Setting $smtp 'credentialPath' '')
                if ($credentialPath -ne '') {
                    if (-not (Test-Path -LiteralPath $credentialPath)) {
                        throw "找不到 SMTP 憑證檔：$credentialPath（請用執行排程的帳號跑 -SaveCredential）"
                    }
                    $credential = Import-Clixml -LiteralPath $credentialPath
                    $client.Credentials = $credential.GetNetworkCredential()
                }
            }
            $client.Send($message)
        } finally {
            $client.Dispose()
        }
    } finally {
        $message.Dispose()
    }
}

function ConvertFrom-ReadyBody([string]$Body) {
    # 0.10.51 起回 JSON：{"status":"Healthy","checks":{"database":"Healthy",...}}；更早的版本只回純文字狀態。
    $result = [pscustomobject]@{ Status = ''; Checks = '' }
    if ([string]::IsNullOrWhiteSpace($Body)) { return $result }
    try {
        $json = $Body | ConvertFrom-Json
        $result.Status = [string]$json.status
        if ($json.checks) {
            $result.Checks = ($json.checks.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join '、'
        }
    } catch {
        $result.Status = $Body.Trim()
    }
    return $result
}

function Invoke-ReadyProbe([string]$BaseUrl, [int]$TimeoutSeconds) {
    $url = $BaseUrl.TrimEnd('/') + '/health/ready'
    $statusCode = 0
    $body = ''
    $errorText = ''
    try {
        $request = [System.Net.HttpWebRequest]::Create($url)
        $request.Method = 'GET'
        $request.Timeout = $TimeoutSeconds * 1000
        $request.ReadWriteTimeout = $TimeoutSeconds * 1000
        $request.AllowAutoRedirect = $false
        $request.UserAgent = 'MyProject-Watchdog'
        $response = $request.GetResponse()
    } catch [System.Net.WebException] {
        $response = $_.Exception.Response
        if ($null -eq $response) { $errorText = $_.Exception.Message }
    } catch {
        $response = $null
        $errorText = $_.Exception.Message
    }

    if ($null -ne $response) {
        try {
            $statusCode = [int]$response.StatusCode
            $reader = New-Object System.IO.StreamReader($response.GetResponseStream(), [System.Text.Encoding]::UTF8)
            try { $body = $reader.ReadToEnd() } finally { $reader.Dispose() }
        } catch {
            # 回應讀到一半斷線：算連不上，不要讓整支腳本中止（其他站台還要巡）。
            $statusCode = 0
            $errorText = $_.Exception.Message
        } finally {
            $response.Close()
        }
    }

    $parsed = ConvertFrom-ReadyBody $body
    $state = 'Down'
    $detail = ''
    if ($statusCode -eq 200 -and $parsed.Status -eq 'Healthy') {
        $state = 'Up'
    } elseif ($statusCode -eq 200 -and $parsed.Status -eq 'Degraded') {
        $state = 'Warning'
        $detail = '網站可以服務，但有項目需要處理。'
    } elseif ($statusCode -eq 0) {
        $detail = "連不上站台：$errorText"
    } else {
        $detail = "HTTP $statusCode，狀態：$($parsed.Status)"
    }

    return [pscustomobject]@{ State = $state; Detail = $detail; Checks = $parsed.Checks; StatusCode = $statusCode }
}

function Get-CertificateExpiry([string]$BaseUrl, [int]$TimeoutSeconds) {
    $uri = [Uri]$BaseUrl
    if ($uri.Scheme -ne 'https') { return $null }

    $tcp = New-Object System.Net.Sockets.TcpClient
    try {
        $connect = $tcp.BeginConnect($uri.Host, $uri.Port, $null, $null)
        if (-not $connect.AsyncWaitHandle.WaitOne($TimeoutSeconds * 1000)) { return $null }
        $tcp.EndConnect($connect)
        # 只讀到期日，不判斷有效性（憑證無效時探測本身就會判停機）。
        $callback = [System.Net.Security.RemoteCertificateValidationCallback] { param($s, $c, $ch, $e) $true }
        $ssl = New-Object System.Net.Security.SslStream($tcp.GetStream(), $false, $callback)
        try {
            $ssl.ReadTimeout = $TimeoutSeconds * 1000
            $ssl.WriteTimeout = $TimeoutSeconds * 1000
            $ssl.AuthenticateAsClient($uri.Host)
            $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($ssl.RemoteCertificate)
            return $certificate.NotAfter
        } finally {
            $ssl.Dispose()
        }
    } catch {
        return $null
    } finally {
        $tcp.Close()
    }
}

function ConvertTo-UtcTime($Value) {
    if ($null -eq $Value -or "$Value" -eq '') { return $null }
    # pwsh 的 ConvertFrom-Json 會把 ISO 時間字串轉成 DateTime，Windows PowerShell 5.1 不會。
    if ($Value -is [DateTime]) { return $Value.ToUniversalTime() }
    return [DateTime]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
}

function Read-WatchdogState([string]$Path) {
    $state = @{}
    if (Test-Path -LiteralPath $Path) {
        $json = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($property in $json.PSObject.Properties) {
            $state[$property.Name] = @{
                failures         = [int](Get-Setting $property.Value 'failures' 0)
                alertedState     = [string](Get-Setting $property.Value 'alertedState' 'Up')
                lastAlertUtc     = ConvertTo-UtcTime (Get-Setting $property.Value 'lastAlertUtc' $null)
                certNotifiedDate = [string](Get-Setting $property.Value 'certNotifiedDate' '')
            }
        }
    }
    return $state
}

function Save-WatchdogState([string]$Path, [hashtable]$State) {
    $output = [ordered]@{}
    foreach ($key in ($State.Keys | Sort-Object)) {
        $item = $State[$key]
        $lastAlert = $null
        if ($item.lastAlertUtc) { $lastAlert = $item.lastAlertUtc.ToString('o') }
        $output[$key] = [ordered]@{
            failures         = $item.failures
            alertedState     = $item.alertedState
            lastAlertUtc     = $lastAlert
            certNotifiedDate = $item.certNotifiedDate
        }
    }
    $temp = "$Path.tmp"
    $output | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $temp -Encoding UTF8
    Move-Item -LiteralPath $temp -Destination $Path -Force
}

function New-MailBody([string]$SiteName, [string]$Url, [string]$Headline, [string[]]$Lines) {
    $body = @(
        $Headline,
        '',
        "站台：$SiteName",
        "網址：$Url",
        ('時間：{0:yyyy-MM-dd HH:mm:ss}' -f (Get-Date))
    ) + $Lines + @(
        '',
        "這封信由外部看門狗（主機 $env:COMPUTERNAME）直接寄出，不經過網站。",
        '處理方式見 docs/operations/外部看門狗操作手冊.md。'
    )
    return ($body -join "`r`n")
}

# ---- 主流程 ----
try {
    $config = Read-WatchdogConfig $ConfigPath
} catch {
    Write-Host "看門狗設定錯誤：$($_.Exception.Message)" -ForegroundColor Red
    exit 1
}

$stateDirectory = Split-Path -Parent ([IO.Path]::GetFullPath($config.StatePath))
New-Item -ItemType Directory -Path $stateDirectory -Force | Out-Null
$script:LogPath = Join-Path $stateDirectory 'watchdog.log'

if ($SaveCredential) {
    $credentialPath = [string](Get-Setting $config.Smtp 'credentialPath' '')
    if ($credentialPath -eq '') {
        Write-Host '設定檔的 smtp.credentialPath 是空的，不知道要存到哪裡。' -ForegroundColor Red
        exit 1
    }
    New-Item -ItemType Directory -Path (Split-Path -Parent ([IO.Path]::GetFullPath($credentialPath))) -Force | Out-Null
    Get-Credential -Message '輸入 SMTP 帳號與密碼（只有目前這個 Windows 帳號、在這台機器上解得開）' |
        Export-Clixml -LiteralPath $credentialPath
    Write-WatchdogLog "已儲存 SMTP 憑證檔（帳號 $env:USERDOMAIN\$env:USERNAME）：$credentialPath"
    exit 0
}

if ($TestMail) {
    try {
        Send-WatchdogMail $config '[看門狗] 測試信' (New-MailBody '（測試）' '-' '這是外部看門狗的測試信，收到代表寄信設定正確。' @())
        Write-WatchdogLog "測試信已寄出，收件人：$($config.Recipients -join ', ')"
        exit 0
    } catch {
        Write-WatchdogLog "測試信寄送失敗：$($_.Exception.Message)"
        exit 1
    }
}

try {
    $state = Read-WatchdogState $config.StatePath
} catch {
    Write-WatchdogLog "狀態檔讀取失敗，重新開始：$($_.Exception.Message)"
    $state = @{}
}

$nowUtc = (Get-Date).ToUniversalTime()
$today = (Get-Date).ToString('yyyy-MM-dd')

foreach ($site in $config.Sites) {
    $url = ([string]$site.url).TrimEnd('/')
    $name = [string](Get-Setting $site 'name' $url)
    if (-not $state.ContainsKey($url)) {
        $state[$url] = @{ failures = 0; alertedState = 'Up'; lastAlertUtc = $null; certNotifiedDate = '' }
    }
    $item = $state[$url]

    $probe = Invoke-ReadyProbe $url $config.TimeoutSeconds
    $stateText = @{ Up = '正常'; Warning = '警告'; Down = '停機' }[$probe.State]
    $lines = @('', "狀態：$stateText")
    if ($probe.Detail) { $lines += "說明：$($probe.Detail)" }
    if ($probe.Checks) { $lines += "各項檢查：$($probe.Checks)" }

    try {
        if ($probe.State -eq 'Up') {
            if ($item.alertedState -ne 'Up') {
                Send-WatchdogMail $config "[看門狗] 恢復：$name" (New-MailBody $name $url '站台已恢復正常。' $lines)
                Write-WatchdogLog "已寄恢復通知：$name"
                $item.alertedState = 'Up'
                $item.lastAlertUtc = $nowUtc
            }
            $item.failures = 0
        } else {
            $item.failures = $item.failures + 1
            $repeatDue = $item.lastAlertUtc -and ($nowUtc - $item.lastAlertUtc).TotalHours -ge $config.RepeatHours
            if ($item.failures -ge $config.FailuresBeforeAlert -and ($item.alertedState -ne $probe.State -or $repeatDue)) {
                if ($probe.State -eq 'Down') {
                    $label = '停機'
                    $headline = '站台無法服務，請盡快處理。'
                } else {
                    $label = '警告'
                    $headline = '站台仍可服務，但健康檢查有項目不正常（排程停擺或資料磁碟空間不足），請到「系統健康」頁查看。'
                }
                Send-WatchdogMail $config "[看門狗] ${label}：$name" (New-MailBody $name $url $headline $lines)
                Write-WatchdogLog "已寄${label}通知：$name（連續 $($item.failures) 次）"
                $item.alertedState = $probe.State
                $item.lastAlertUtc = $nowUtc
            }
        }

        $warningDays = [int](Get-Setting $site 'certWarningDays' 14)
        $notAfter = Get-CertificateExpiry $url $config.TimeoutSeconds
        if ($null -ne $notAfter -and $item.certNotifiedDate -ne $today) {
            $daysLeft = [Math]::Floor(($notAfter.ToUniversalTime() - $nowUtc).TotalDays)
            if ($daysLeft -le $warningDays) {
                $certLines = @('', ('憑證到期：{0:yyyy-MM-dd HH:mm}（剩 {1} 天）' -f $notAfter, $daysLeft))
                Send-WatchdogMail $config "[看門狗] 憑證將到期：$name（剩 $daysLeft 天）" (New-MailBody $name $url 'HTTPS 憑證即將到期，過期後全站無法連線，請盡快更新。' $certLines)
                Write-WatchdogLog "已寄憑證到期提醒：$name（剩 $daysLeft 天）"
                $item.certNotifiedDate = $today
            }
        }
    } catch {
        # 寄信失敗：不更新已通知狀態，下次執行再試。
        $script:HadError = $true
        Write-WatchdogLog "寄信失敗（$name）：$($_.Exception.Message)"
    }
}

try {
    Save-WatchdogState $config.StatePath $state
} catch {
    $script:HadError = $true
    Write-WatchdogLog "狀態檔寫入失敗：$($_.Exception.Message)"
}

if ($script:HadError) { exit 1 }
exit 0
