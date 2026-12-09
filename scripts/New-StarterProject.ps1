param(
    [Parameter(Mandatory = $true)]
    # 每一段都必須是合法的 C# 識別字：擋掉 Acme..Erp、Acme.、Acme.1x 這類建置才會爆的命名空間。
    [ValidatePattern('^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)*$')]
    [string]$ProjectName,

    [Parameter(Mandatory = $true)]
    [string]$DestinationPath,

    # 畫面上的系統名稱（0.10.24 起必填）：啟動頁、首次載入卡片、登入頁、首頁、側邊欄、「關於」、信件、PDF 與安裝成 App 的名稱。
    # 長度上限與「系統參數」頁相同（ScaffoldScriptConventionTests 比對）；擋掉 " \ < > & |（會弄壞 JSON、HTML、C# 字串與說明的表格）、
    # 控制與格式字元、私用區字元（\p{C}）、換行類分隔字元（\p{Zl}\p{Zp}，C# 字串會編譯錯誤）以及頭尾空白。
    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 50)]
    [ValidatePattern('^(?=\S)(?!.*\s$)[^"\\<>&|\p{C}\p{Zl}\p{Zp}]+$')]
    [string]$SystemName,

    # 一句話的系統簡介（選填）：登入頁、啟動頁、首頁與「關於」顯示。沒給時沿用來源的簡介。
    [ValidateLength(1, 200)]
    [ValidatePattern('^(?=\S)(?!.*\s$)[^"\\<>&|\p{C}\p{Zl}\p{Zp}]+$')]
    [string]$SystemDescription,

    [string]$SourceProjectName = "MyProject",

    [string]$UserSecretsId = [guid]::NewGuid().ToString(),

    [switch]$Force,

    # 預設會清掉腳手架自己的開發史（docs/changelog 的紀錄與 docs/reviews 的評估報告，各留 README.md），
    # 那些對衍生專案沒有用處。要原封不動整份複製時加這個開關。
    [switch]$KeepStarterHistory,

    # 預設要求來源是「最新」：工作目錄乾淨（沒有未提交修改或未追蹤檔）、在 origin 的預設分支上、不落後 origin。
    # 否則新專案會帶著半成品或舊版內容出生。確定要從這種狀態複刻時才加這個開關。
    [switch]$AllowUnsyncedSource
)

$ErrorActionPreference = "Stop"

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$destinationFullPath = [System.IO.Path]::GetFullPath($DestinationPath)

# 衍生專案不帶腳手架的 migration 歷史，最後會清空 Migrations 並以 dotnet ef 重建單一 Init。
# 先檢查 dotnet-ef 是否可用，避免複製到一半才失敗、留下半成品。
# dotnet-ef 的主版號要跟專案的 EF Core 一樣新（0.10.14 起，升級 .NET 11 時加上）：版本以 Directory.Packages.props 的 Microsoft.EntityFrameworkCore.Design 為準。
$packagesProps = Join-Path $repoRoot "src\$SourceProjectName\Directory.Packages.props"
if (-not (Test-Path -LiteralPath $packagesProps)) {
    throw "Cannot find $packagesProps. Check -SourceProjectName (the folder under src that holds the solution)."
}
$efPackageMatch = [regex]::Match([System.IO.File]::ReadAllText($packagesProps), 'Include="Microsoft\.EntityFrameworkCore\.Design"\s+Version="(?<major>\d+)\.')
$efMajor = if ($efPackageMatch.Success) { $efPackageMatch.Groups['major'].Value } else { $null }
$efInstallHint = if ($efMajor) { "dotnet tool install --global dotnet-ef --version $efMajor.*" } else { "dotnet tool install --global dotnet-ef" }

$dotnetEfAvailable = $false
try {
    & dotnet ef --version *> $null
    $dotnetEfAvailable = ($LASTEXITCODE -eq 0)
}
catch {
    $dotnetEfAvailable = $false
}

if (-not $dotnetEfAvailable) {
    throw "dotnet-ef is required to create the initial migration. Install it with: $efInstallHint"
}

# 舊版工具（例如 10.x）讀不到 net11.0 的專案，會在複製完、建立 Init migration 時才失敗；比專案新的工具可以用。
$efToolMatch = [regex]::Match(((& dotnet ef --version 2>$null) | Out-String), '(?m)^(?<major>\d+)\.\d+\.\d+')
if ($efMajor -and $efToolMatch.Success -and [int]$efToolMatch.Groups['major'].Value -lt [int]$efMajor) {
    throw "dotnet-ef $($efToolMatch.Value) is older than the project's EF Core $efMajor.x. Update it with: dotnet tool update --global dotnet-ef --version $efMajor.*"
}

# 這些目錄可能出現在任何層級（例如 src/MyProject/MyProject.Web/bin），必須遞迴排除。
# artifacts（發佈輸出，可達上百 MB）、.gstack、PublishProfiles（本機發佈設定）都是開發機上的產物，不屬於範本。
$excludedDirectories = @(".git", "bin", "obj", ".vs", ".playwright-cli", "output", "artifacts", ".gstack", "PublishProfiles")
$excludedFilePatterns = @("*.user", "*.suo")
# 個人的 Claude Code 權限設定；以「上層目錄\檔名」比對，避免誤排除其他同名檔案。
$excludedRelativeFiles = @(".claude\settings.local.json")

# 與 Copy-TreeExcluding 同一組規則，改以 repo 相對路徑判斷；供來源檢查找出「被 git 忽略、卻會被複製」的檔案。
function Test-ExcludedRelativePath {
    param([Parameter(Mandatory = $true)][string]$RelativePath)

    $segments = @($RelativePath -split '[\\/]')
    for ($i = 0; $i -lt $segments.Count - 1; $i++) {
        if ($excludedDirectories -contains $segments[$i]) {
            return $true
        }
    }

    $name = $segments[-1]
    foreach ($pattern in $excludedFilePatterns) {
        if ($name -like $pattern) {
            return $true
        }
    }

    return ($segments.Count -ge 2) -and ($excludedRelativeFiles -contains (Join-Path $segments[-2] $name))
}

function Invoke-SourceGit {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)

    # git 沒裝、不是 repo、沒有網路都只回報失敗，由呼叫端決定要警告還是略過，不讓腳本在這裡中斷。
    try {
        $output = & git -C $repoRoot -c core.quotepath=false @Arguments 2>$null
        $exitCode = $LASTEXITCODE
    }
    catch {
        return [pscustomobject]@{ Success = $false; Lines = @() }
    }

    return [pscustomobject]@{ Success = ($exitCode -eq 0); Lines = @($output | Where-Object { $_ -ne "" }) }
}

function Format-PathList {
    param([Parameter(Mandatory = $true)][string[]]$Lines)

    $listed = @($Lines | Select-Object -First 20 | ForEach-Object { "    $_" })
    if ($Lines.Count -gt 20) {
        $listed += "    ... and $($Lines.Count - 20) more"
    }

    return $listed -join [Environment]::NewLine
}

# 腳本複製的是本機磁碟上的工作目錄，不是 git 的某個版本：未提交的修改、未追蹤檔、
# 落後 origin 的舊內容、開發中的功能分支，都會原樣進入新專案。開跑前先確認來源是最新的。
# 無法判斷時（不是 git repo、沒有 origin、fetch 失敗）只警告：例如從下載的 zip 複刻，本來就沒有 git 可比對。
$sourceProblems = New-Object System.Collections.Generic.List[string]

# git 輸出的中文檔名要以 UTF-8 解讀，否則清單會變亂碼；沒有主控台（輸出被導向）時設定可能失敗，忽略即可。
$previousOutputEncoding = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
}
catch {
}

try {
    $insideWorkTree = Invoke-SourceGit -Arguments @("rev-parse", "--is-inside-work-tree")
    if (-not $insideWorkTree.Success) {
        Write-Warning "The source is not a git repository (or git is not installed), so it cannot be verified as the latest version: $repoRoot"
    }
    else {
        $remotes = Invoke-SourceGit -Arguments @("remote")
        $hasOrigin = $remotes.Success -and ($remotes.Lines -contains "origin")
        if ($hasOrigin) {
            $fetch = Invoke-SourceGit -Arguments @("fetch", "--quiet", "origin")
            if (-not $fetch.Success) {
                Write-Warning "git fetch origin failed; comparing against the last known state of origin instead."
            }
        }
        else {
            Write-Warning "The source has no 'origin' remote; skipping the default-branch and behind-origin checks."
        }

        $status = Invoke-SourceGit -Arguments @("status", "--porcelain")
        if ($status.Success -and $status.Lines.Count -gt 0) {
            $sourceProblems.Add("Uncommitted changes or untracked files ($($status.Lines.Count)):$([Environment]::NewLine)$(Format-PathList -Lines $status.Lines)")
        }

        if ($hasOrigin) {
            $defaultRef = Invoke-SourceGit -Arguments @("symbolic-ref", "--short", "refs/remotes/origin/HEAD")
            $defaultRemoteBranch = if ($defaultRef.Success -and $defaultRef.Lines.Count -gt 0) { $defaultRef.Lines[0] } else { "origin/main" }
            $defaultBranch = $defaultRemoteBranch -replace '^origin/', ''

            $currentBranch = Invoke-SourceGit -Arguments @("branch", "--show-current")
            $currentBranchName = if ($currentBranch.Success -and $currentBranch.Lines.Count -gt 0) { $currentBranch.Lines[0] } else { "(detached HEAD)" }
            if ($currentBranchName -ne $defaultBranch) {
                $sourceProblems.Add("Not on the default branch: on '$currentBranchName', expected '$defaultBranch'.")
            }

            $behind = Invoke-SourceGit -Arguments @("rev-list", "--count", "HEAD..$defaultRemoteBranch")
            if (-not $behind.Success -or $behind.Lines.Count -eq 0) {
                Write-Warning "Could not compare with $defaultRemoteBranch; skipping the behind-origin check."
            }
            elseif ([int]$behind.Lines[0] -gt 0) {
                $sourceProblems.Add("Behind $defaultRemoteBranch by $($behind.Lines[0]) commit(s).")
            }
        }

        # 被 .gitignore 忽略的檔案 git status 看不到，但不在排除清單裡就一樣會被複製；只列出提醒，不中止。
        $ignored = Invoke-SourceGit -Arguments @("ls-files", "--others", "--ignored", "--exclude-standard")
        if ($ignored.Success) {
            $copiedIgnored = @($ignored.Lines | Where-Object { -not (Test-ExcludedRelativePath -RelativePath $_) })
            if ($copiedIgnored.Count -gt 0) {
                Write-Warning "These files are ignored by git but will still be copied into the new project ($($copiedIgnored.Count)); delete them first if they are local leftovers:$([Environment]::NewLine)$(Format-PathList -Lines $copiedIgnored)"
            }
        }
    }
}
finally {
    try {
        [Console]::OutputEncoding = $previousOutputEncoding
    }
    catch {
    }
}

if ($sourceProblems.Count -gt 0) {
    # 明細用警告逐行印出：throw 的訊息在預設錯誤檢視裡會被擠成一行，清單就看不清楚了。
    Write-Warning "The source is not the latest version, so the new project would not get the latest files and docs:"
    $sourceProblems | ForEach-Object { Write-Warning "  - $_" }

    if ($AllowUnsyncedSource) {
        Write-Warning "Continuing because -AllowUnsyncedSource was given."
    }
    else {
        throw "Source is not the latest version (see the warnings above). Switch to the default branch, git pull, and commit or stash local changes; or rerun with -AllowUnsyncedSource to copy the working directory as it is."
    }
}

# 每個衍生專案都要有自己的開發連接埠，否則同一台機器同時開兩個專案會搶埠；
# Google OAuth 的 redirect URI 也是依埠註冊。範圍比照 VS／dotnet new（http 5000–5300、https 7000–7300）。
# 來源埠從來源的 launchSettings.json 讀，不寫死：從衍生專案再衍生時，來源埠已經不是腳手架的 5109／7144，
# 寫死會讓新專案沿用上一代的埠，而且殘留掃描也找不到。
$sourceLaunchSettings = Join-Path $repoRoot "src/$SourceProjectName/$SourceProjectName.Web/Properties/launchSettings.json"
if (-not (Test-Path -LiteralPath $sourceLaunchSettings)) {
    throw "Could not find the source launchSettings.json to read the development ports: $sourceLaunchSettings"
}

$sourceLaunchContent = [System.IO.File]::ReadAllText($sourceLaunchSettings)
$sourceHttpMatch = [regex]::Match($sourceLaunchContent, 'http://localhost:(\d+)')
$sourceHttpsMatch = [regex]::Match($sourceLaunchContent, 'https://localhost:(\d+)')
if (-not $sourceHttpMatch.Success -or -not $sourceHttpsMatch.Success) {
    throw "Could not read http/https localhost ports from applicationUrl in: $sourceLaunchSettings"
}

$sourceHttpPort = [int]$sourceHttpMatch.Groups[1].Value
$sourceHttpsPort = [int]$sourceHttpsMatch.Groups[1].Value

function Get-FreeDevPort {
    param(
        [Parameter(Mandatory = $true)][int]$Minimum,
        [Parameter(Mandatory = $true)][int]$Maximum,
        [Parameter(Mandatory = $true)][int]$Exclude
    )

    for ($attempt = 0; $attempt -lt 50; $attempt++) {
        $candidate = Get-Random -Minimum $Minimum -Maximum ($Maximum + 1)
        if ($candidate -eq $Exclude) {
            continue
        }

        # 用實際試綁判斷：同時涵蓋「已被占用」與 Windows（Hyper-V）保留的排除埠範圍。
        $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, $candidate)
        try {
            $listener.Start()
            return $candidate
        }
        catch {
            continue
        }
        finally {
            $listener.Stop()
        }
    }

    throw "Could not find a free port between $Minimum and $Maximum."
}

$httpPort = Get-FreeDevPort -Minimum 5000 -Maximum 5300 -Exclude $sourceHttpPort
$httpsPort = Get-FreeDevPort -Minimum 7000 -Maximum 7300 -Exclude $sourceHttpsPort

# 畫面上的系統名稱與簡介（0.10.24 起）：從來源的 appsettings.json 讀，不寫死（比照連接埠）——從衍生專案再衍生時，來源已經不是腳手架的名稱。
# ⚠️ 只換下列檔案裡「固定位置」的字樣，不做全檔取代：衍生專案的名稱可能剛好是代號（Acme）或常見詞（管理系統），
# 全檔取代會在下一代把命名空間、文件裡的同樣字詞一起改壞（獨立審查指出）。測試資料與文件裡的舊名稱只是範例，不必換。
# Kind 決定比對的位置；Required 的位置沒換到時結尾會警告（ScaffoldScriptConventionTests 確認這些檔案存在且含名稱）。
$systemNameTargets = @(
    @{ Path = 'src/{0}/{0}.Web/appsettings.json'; Kind = 'AppSettings'; Required = $true }
    @{ Path = 'src/{0}/{0}.Web.Client/wwwroot/manifest.webmanifest'; Kind = 'Manifest'; Required = $true }
    @{ Path = 'src/{0}/{0}.Web.Client/wwwroot/index.html'; Kind = 'LoadingCard'; Required = $true }
    @{ Path = 'src/{0}/{0}.Web.Client/Commons/ClientLoadingScreen.razor'; Kind = 'LoadingScreen'; Required = $true }
    @{ Path = 'src/{0}/{0}.Web/Datas/Help'; Kind = 'Help'; Required = $false }
)

$sourceAppSettings = Join-Path $repoRoot "src/$SourceProjectName/$SourceProjectName.Web/appsettings.json"
if (-not (Test-Path -LiteralPath $sourceAppSettings)) {
    throw "Could not find the source appsettings.json to read the system name: $sourceAppSettings"
}

$sourceAppSettingsContent = [System.IO.File]::ReadAllText($sourceAppSettings)
$sourceSystemName = [regex]::Match($sourceAppSettingsContent, '"SystemName"\s*:\s*"(?<value>[^"]*)"').Groups['value'].Value
$sourceSystemDescription = [regex]::Match($sourceAppSettingsContent, '"SystemDescription"\s*:\s*"(?<value>[^"]*)"').Groups['value'].Value
if ([string]::IsNullOrWhiteSpace($sourceSystemName)) {
    throw "Could not read SystemSettings:SystemInformation:SystemName from: $sourceAppSettings"
}

$replaceSystemDescription = $PSBoundParameters.ContainsKey('SystemDescription') -and -not [string]::IsNullOrWhiteSpace($sourceSystemDescription)
if ($PSBoundParameters.ContainsKey('SystemDescription') -and -not $replaceSystemDescription) {
    Write-Warning "The source has no SystemDescription to replace; set SystemSettings:SystemInformation:SystemDescription in appsettings.json manually."
}

# 先換成佔位字串、其他取代做完再換成新值：新名稱裡若剛好含來源代號，不會被後面的代號取代改到。
# 佔位字串用私用區字元：代號只有英數字與底線（換不到它），名稱的驗證也擋掉 \p{C}（使用者給不出它），腳本裡也不會出現完整字樣。
$systemNameToken = [string][char]0xE000 + [char]0xE001
$systemDescriptionToken = [string][char]0xE000 + [char]0xE002

$systemNameTargetKinds = @{}
foreach ($target in $systemNameTargets) {
    $relative = ($target.Path -f $SourceProjectName).Replace('/', [System.IO.Path]::DirectorySeparatorChar)
    $systemNameTargetKinds[$relative.ToLowerInvariant()] = $target.Kind
}
$systemNameHits = @{}

function Get-SystemNameTargetKind {
    param([Parameter(Mandatory = $true)][string]$FullName)

    $relative = [System.IO.Path]::GetRelativePath($destinationFullPath, $FullName).ToLowerInvariant()
    if ($systemNameTargetKinds.ContainsKey($relative)) {
        return $systemNameTargetKinds[$relative]
    }

    # 操作說明：資料夾底下的每個 .md
    $folder = [System.IO.Path]::GetDirectoryName($relative)
    if ($systemNameTargetKinds.ContainsKey($folder) -and $relative.EndsWith('.md')) {
        return $systemNameTargetKinds[$folder]
    }

    return $null
}

function Set-SystemNameTokens {
    param([Parameter(Mandatory = $true)][string]$Kind, [Parameter(Mandatory = $true)][AllowEmptyString()][string]$Content)

    $name = [regex]::Escape($sourceSystemName)
    $nameToken = '${1}' + $systemNameToken + '${2}'
    switch ($Kind) {
        'AppSettings' {
            $Content = [regex]::Replace($Content, '("SystemName"\s*:\s*")[^"]*(")', $nameToken)
            if ($replaceSystemDescription) {
                $Content = [regex]::Replace($Content, '("SystemDescription"\s*:\s*")[^"]*(")', '${1}' + $systemDescriptionToken + '${2}')
            }
        }
        'Manifest' { $Content = [regex]::Replace($Content, '("(?:name|short_name)"\s*:\s*")' + $name + '(")', $nameToken) }
        'LoadingCard' { $Content = [regex]::Replace($Content, '(<p class="app-loading-title">)' + $name + '(</p>)', $nameToken) }
        'LoadingScreen' { $Content = [regex]::Replace($Content, '(FixedSystemName\s*=\s*")' + $name + '(")', $nameToken) }
        'Help' { $Content = [regex]::Replace($Content, '(\[)' + $name + '(\])', $nameToken) }
    }

    return $Content
}

if ((Test-Path -LiteralPath $destinationFullPath) -and -not $Force) {
    throw "Destination already exists. Use -Force to overwrite: $destinationFullPath"
}

if (Test-Path -LiteralPath $destinationFullPath) {
    Remove-Item -LiteralPath $destinationFullPath -Recurse -Force
}

function Copy-TreeExcluding {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDirectory,
        [Parameter(Mandatory = $true)][string]$TargetDirectory
    )

    if (-not (Test-Path -LiteralPath $TargetDirectory)) {
        New-Item -ItemType Directory -Path $TargetDirectory | Out-Null
    }

    foreach ($item in Get-ChildItem -LiteralPath $SourceDirectory -Force) {
        if ($item.PSIsContainer) {
            if ($excludedDirectories -contains $item.Name) {
                continue
            }

            Copy-TreeExcluding -SourceDirectory $item.FullName -TargetDirectory (Join-Path $TargetDirectory $item.Name)
            continue
        }

        $isExcludedFile = $false
        foreach ($pattern in $excludedFilePatterns) {
            if ($item.Name -like $pattern) {
                $isExcludedFile = $true
                break
            }
        }

        if (-not $isExcludedFile -and ($excludedRelativeFiles -contains (Join-Path $item.Directory.Name $item.Name))) {
            $isExcludedFile = $true
        }

        if ($isExcludedFile) {
            continue
        }

        Copy-Item -LiteralPath $item.FullName -Destination (Join-Path $TargetDirectory $item.Name) -Force
    }
}

Copy-TreeExcluding -SourceDirectory $repoRoot -TargetDirectory $destinationFullPath

# 排除後可能留下空資料夾（例如已移除的 SqlServerMigrations 專案只剩 bin/obj），由深到淺清掉。
Get-ChildItem -LiteralPath $destinationFullPath -Recurse -Directory -Force |
    Sort-Object { $_.FullName.Length } -Descending |
    Where-Object { -not (Get-ChildItem -LiteralPath $_.FullName -Force) } |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }

# .gitignore 的 Extension 就是 ".gitignore"；它的 !src/MyProject/MyProject.Web/Backup/ 例外不換名，
# 衍生專案的 Backup/ 程式碼會被 Backup*/ 忽略而提交不進 git，乾淨 clone 建置失敗。
# .html：前端的入口頁 MyProject.Web.Client/wwwroot/index.html 引用 <專案>.Web.Client.styles.css（0.10.10 起）；
# 靜態站的 web.config 與 wwwroot/appsettings.json 由 .config／.json 涵蓋。
# .mjs：scripts/e2e 的實機腳本（讀 <代號>.auth、預設連開發埠）；.webmanifest：安裝成 App 的名稱（0.10.24 起，ScaffoldScriptConventionTests 守門）。
# .runsettings：覆蓋率量測的組件篩選 [<代號>.*]（0.10.34 起），沒換掉的話衍生專案量不到任何程式。
$textExtensions = @(
    ".cs", ".csproj", ".slnx", ".json", ".md", ".razor", ".css", ".js", ".mjs", ".html",
    ".ps1", ".yml", ".yaml", ".config", ".xml", ".tmpl", ".gitignore", ".props", ".webmanifest", ".runsettings"
)

# 每個衍生專案都必須擁有自己的 UserSecretsId，否則會共用同一份 secrets.json 互相污染。
# 除了 csproj，文件裡的路徑範例也要一起換掉，否則會把開發者導回原腳手架的 secrets 目錄。
$sourceUserSecretsId = "83f6d54f-9f33-4cd9-a626-d4c05c996e5d"

# 衍生專案有自己的版本線：沿用腳手架的 0.9.x 會讓「關於」視窗與文件頭都指向別人的歷史。
# 日期一定要用 InvariantCulture —— 版本格式固定為 Major.Minor.Patch (YYYY/MM/DD)，
# 某些文化的日期分隔符不是 /。
$initialVersion = "1.0.0"
$initialVersionDate = (Get-Date).ToString('yyyy/MM/dd', [System.Globalization.CultureInfo]::InvariantCulture)
$systemVersionPattern = '"SystemVersion"\s*:\s*"[^"]*"'

# 腳本自己也會被複製進新專案。它的 JWT 佔位金鑰取代規則與殘留掃描樣式必須保留字面值，
# 衍生專案日後才能再往下衍生；所以金鑰取代與殘留掃描都要跳過這一份。
$scriptCopyPath = [System.IO.Path]::GetFullPath((Join-Path $destinationFullPath ([System.IO.Path]::GetRelativePath($repoRoot.Path, $PSCommandPath))))

function Test-Utf8Bom {
    param([Parameter(Mandatory = $true)][string]$Path)

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $head = New-Object byte[] 3
        $read = $stream.Read($head, 0, 3)
        return ($read -eq 3 -and $head[0] -eq 0xEF -and $head[1] -eq 0xBB -and $head[2] -eq 0xBF)
    }
    finally {
        $stream.Dispose()
    }
}

function Test-StarterHistoryLink {
    param(
        [Parameter(Mandatory = $true)][string]$FileDirectory,
        [Parameter(Mandatory = $true)][string]$Target,
        [Parameter(Mandatory = $true)][string]$DocsRoot,
        [Parameter(Mandatory = $true)][string[]]$HistoryDirectories
    )

    # 只處理指向被清理目錄、而且真的已經不存在的連結；
    # 其他死連結（若原本就有）不在本次職責範圍，誤改反而難追。
    if ($Target -match '^[A-Za-z][A-Za-z0-9+.-]*:') {
        return $false
    }

    $relativePath = $Target.Split('#')[0]
    if ([string]::IsNullOrWhiteSpace($relativePath)) {
        return $false
    }

    $relativePath = [uri]::UnescapeDataString($relativePath)
    try {
        $full = [System.IO.Path]::GetFullPath((Join-Path $FileDirectory $relativePath))
    }
    catch {
        return $false
    }

    $inHistory = $false
    foreach ($name in $HistoryDirectories) {
        $historyPath = [System.IO.Path]::GetFullPath((Join-Path $DocsRoot $name))
        if ($full -eq $historyPath -or $full.StartsWith($historyPath + [System.IO.Path]::DirectorySeparatorChar)) {
            $inHistory = $true
            break
        }
    }

    if (-not $inHistory) {
        return $false
    }

    return -not (Test-Path -LiteralPath $full)
}

Get-ChildItem -LiteralPath $destinationFullPath -Recurse -File |
    Where-Object { $textExtensions -contains $_.Extension } |
    ForEach-Object {
        # 逐檔保留原本的 BOM 狀態：docs/**/*.md 必須維持 UTF-8 含 BOM，
        # 否則複製出來的專案會直接卡在 scripts/Test-DocsEncoding.ps1。
        # 注意：Set-Content -Encoding utf8 在 PowerShell 7 是「不含 BOM」。
        $hasBom = Test-Utf8Bom -Path $_.FullName
        $content = [System.IO.File]::ReadAllText($_.FullName)
        # 系統名稱與簡介只在固定位置換（見 $systemNameTargets），先換成佔位字串，最後才放新值。
        $systemNameKind = Get-SystemNameTargetKind -FullName $_.FullName
        if ($systemNameKind) {
            $marked = Set-SystemNameTokens -Kind $systemNameKind -Content $content
            if ($marked -ne $content) {
                $systemNameHits[$systemNameKind] = $true
            }
            $content = $marked
        }
        $content = $content.Replace($SourceProjectName, $ProjectName)
        # 全小寫的形式（例如文件裡的範例信箱 myproject.noreply@gmail.com）另外換成新名稱的小寫；String.Replace 區分大小寫。
        $content = $content.Replace($SourceProjectName.ToLowerInvariant(), $ProjectName.ToLowerInvariant())
        $content = $content.Replace($sourceUserSecretsId, $UserSecretsId)
        # launchSettings.json 與文件裡的網址一起換；只換帶 localhost: 的形式，避免誤傷其他數字。
        $content = $content.Replace("localhost:$sourceHttpsPort", "localhost:$httpsPort")
        $content = $content.Replace("localhost:$sourceHttpPort", "localhost:$httpPort")
        # 不只 appsettings.json：文件範例與整合測試資料也一起換，才會和新專案實際出貨的值一致。
        # 換了前綴仍含 ChangeThisJwtSigningKey 標記，JwtSettings.IsPlaceholderSigningKey 一樣認得出來。
        if ($_.FullName -ne $scriptCopyPath) {
            $content = $content.Replace("DevelopmentOnly-ChangeThisJwtSigningKey-AtLeast32Chars", "$ProjectName-ChangeThisJwtSigningKey-AtLeast32Chars")
        }
        if ($_.Name -eq "appsettings.json") {
            # 註：這裡刻意**不**動 BootstrapSettings:SupportPassword。
            # 換成另一個固定佔位值並不會比較安全，只是把弱值換成另一個弱值；
            # 真正的防線是 StartupSafetyValidator —— 本機開發仍可用文件記載的預設帳密登入，
            # Production 則會因為「仍是範本預設密碼」被擋下啟動。
            $content = [regex]::Replace($content, $systemVersionPattern, "`"SystemVersion`": `"$initialVersion ($initialVersionDate)`"")
        }
        if ($_.Extension -eq ".md") {
            # 文件頭的「現行系統版本」跟著新版本線走；「首次實作版本」是功能的歷史，保留原值。
            # ⚠️ 用 [^\r\n]* 而非 .*$：.NET 的 . 會吃掉 CRLF 的 \r，把行尾弄壞。
            $content = [regex]::Replace($content, '(?m)^- 現行系統版本：[^\r\n]*', "- 現行系統版本：$initialVersion")
        }
        $content = $content.Replace($systemNameToken, $SystemName)
        if ($replaceSystemDescription) {
            $content = $content.Replace($systemDescriptionToken, $SystemDescription)
        }
        [System.IO.File]::WriteAllText($_.FullName, $content, (New-Object System.Text.UTF8Encoding($hasBom)))
    }

Get-ChildItem -LiteralPath $destinationFullPath -Recurse -Directory |
    Sort-Object FullName -Descending |
    Where-Object { $_.Name.Contains($SourceProjectName) } |
    ForEach-Object {
        $newName = $_.Name.Replace($SourceProjectName, $ProjectName)
        Rename-Item -LiteralPath $_.FullName -NewName $newName
    }

Get-ChildItem -LiteralPath $destinationFullPath -Recurse -File |
    Where-Object { $_.Name.Contains($SourceProjectName) } |
    ForEach-Object {
        $newName = $_.Name.Replace($SourceProjectName, $ProjectName)
        Rename-Item -LiteralPath $_.FullName -NewName $newName
    }

# csproj 是 UserSecretsId 的權威來源：即使有人改過腳手架的預設值（上面的字串取代因此沒命中），
# 這段 regex 也一定會把新的 Id 寫進去。
$webCsproj = Get-ChildItem -LiteralPath $destinationFullPath -Recurse -File -Filter "$ProjectName.Web.csproj" |
    Select-Object -First 1

if ($webCsproj) {
    $hasBom = Test-Utf8Bom -Path $webCsproj.FullName
    $content = [System.IO.File]::ReadAllText($webCsproj.FullName)
    $content = [regex]::Replace($content, '<UserSecretsId>[^<]*</UserSecretsId>', "<UserSecretsId>$UserSecretsId</UserSecretsId>")
    [System.IO.File]::WriteAllText($webCsproj.FullName, $content, (New-Object System.Text.UTF8Encoding($hasBom)))
    Write-Host "UserSecretsId set to $UserSecretsId in $($webCsproj.Name)"
}
else {
    Write-Warning "Could not locate $ProjectName.Web.csproj; UserSecretsId was not replaced."
}

$webAppSettings = Join-Path $destinationFullPath "src/$ProjectName/$ProjectName.Web/appsettings.json"
if ((Test-Path -LiteralPath $webAppSettings) -and ([System.IO.File]::ReadAllText($webAppSettings).Contains("`"$initialVersion ($initialVersionDate)`""))) {
    Write-Host "SystemVersion reset to $initialVersion ($initialVersionDate) in $ProjectName.Web/appsettings.json"
}
else {
    Write-Warning "Could not locate SystemVersion in $ProjectName.Web/appsettings.json; set SystemSettings:SystemInformation:SystemVersion manually."
}

$missedSystemNameTargets = @($systemNameTargets | Where-Object { $_.Required -and -not $systemNameHits.ContainsKey($_.Kind) } | ForEach-Object { $_.Path -f $ProjectName })
if ($missedSystemNameTargets.Count -eq 0) {
    Write-Host "SystemName set to '$SystemName' (was '$sourceSystemName')$(if ($replaceSystemDescription) { '; SystemDescription replaced' } else { '; SystemDescription kept' })."
}
else {
    Write-Warning "SystemName '$sourceSystemName' was not found in these files; set the system name there manually:$([Environment]::NewLine)$(Format-PathList -Lines $missedSystemNameTargets)"
}

# 清空腳手架的 migration 歷史，改由新專案自己的第一次 migration（Init）起算。
# 名稱用大寫 Init：全小寫類別名會觸發 CS8981，在 TreatWarningsAsErrors 下直接建置失敗。
# 目錄本身保留：AccessDatas.csproj 有 <Folder Include="Migrations\" />。
$projectRoot = Join-Path $destinationFullPath "src/$ProjectName"
$accessDatasCsproj = Join-Path $projectRoot "$ProjectName.AccessDatas/$ProjectName.AccessDatas.csproj"
$webCsprojPath = Join-Path $projectRoot "$ProjectName.Web/$ProjectName.Web.csproj"
$migrationsDirectory = Join-Path $projectRoot "$ProjectName.AccessDatas/Migrations"

if (Test-Path -LiteralPath $migrationsDirectory) {
    Get-ChildItem -LiteralPath $migrationsDirectory -Force | Remove-Item -Recurse -Force
}

# 這些測試寫死了腳手架的舊 migration 名稱（驗證腳手架自己的升級路徑），重建後在新專案必定失效。
# 新增這類測試時請獨立成檔並加進這份清單，否則衍生專案一複刻就有測試失敗（ScaffoldScriptConventionTests 守門）。
$starterMigrationTests = @("AccountRoleUniqueIndexMigrationTests.cs", "AgentPagesDataCleanupMigrationTests.cs", "CategoryTeamUniqueIndexMigrationTests.cs", "PreMigrationBackupMigrationTests.cs", "TeamTreeMigrationTests.cs")
foreach ($testFile in $starterMigrationTests) {
    $starterMigrationTest = Join-Path $projectRoot "$ProjectName.Tests/$testFile"
    if (Test-Path -LiteralPath $starterMigrationTest) {
        Remove-Item -LiteralPath $starterMigrationTest -Force
    }
}

# dotnet ef 取專案中繼資料前需要 project.assets.json，全新複製的專案必須先還原套件。
$solutionFile = Join-Path $projectRoot "$ProjectName.slnx"
& dotnet restore $solutionFile
if ($LASTEXITCODE -ne 0) {
    throw "Failed to restore packages. Fix the error above, then run manually: dotnet restore `"$solutionFile`""
}

$migrationCommand = "dotnet ef migrations add Init --project `"$accessDatasCsproj`" --startup-project `"$webCsprojPath`""
Write-Host "Creating initial migration: $migrationCommand"

# dotnet ef 會執行 Program.cs 到 Build() 為止，途中依設定檔建立所有外部目錄並寫日誌：
# 外部路徑與日誌一律導到暫存目錄，不在開發機的 C:\Data 建目錄（與 New-CrudModule.ps1 相同；
# 新增 ExternalFileSystem 路徑時兩邊都要加，ScriptIsolationConventionTests 守門）。
$isolated = Join-Path ([IO.Path]::GetTempPath()) ("starter-ef-" + [guid]::NewGuid().ToString('N'))
$environment = @{
    ASPNETCORE_ENVIRONMENT                               = 'Development'
    BootstrapSettings__SupportPassword                  = 'support'
    NLog__BasePath                                      = (Join-Path $isolated 'logs')
    SystemSettings__ExternalFileSystem__DatabasePath    = (Join-Path $isolated 'DB')
    SystemSettings__ExternalFileSystem__DownloadPath    = (Join-Path $isolated 'Download')
    SystemSettings__ExternalFileSystem__UploadPath      = (Join-Path $isolated 'Upload')
    SystemSettings__ExternalFileSystem__ProjectFilePath = (Join-Path $isolated 'ProjectFile')
    SystemSettings__ExternalFileSystem__ExceptionPath   = (Join-Path $isolated 'Exception')
    SystemSettings__ExternalFileSystem__TokenUsagePath  = (Join-Path $isolated 'TokenUsage')
    SystemSettings__ExternalFileSystem__AiCallLogPath   = (Join-Path $isolated 'AiCallLog')
    SystemSettings__ExternalFileSystem__AiAgentConversationPath = (Join-Path $isolated 'AiAgentConversation')
    SystemSettings__ExternalFileSystem__AuditContentPath = (Join-Path $isolated 'AuditContent')
    SystemSettings__ExternalFileSystem__DataProtectionKeyPath = (Join-Path $isolated 'Keys')
    SystemSettings__ExternalFileSystem__BackupPath      = (Join-Path $isolated 'Backup')
    SystemSettings__ExternalFileSystem__AuditKeyPath    = (Join-Path $isolated 'AuditKey')
}
$savedEnvironment = @{}
foreach ($key in $environment.Keys) {
    $savedEnvironment[$key] = [Environment]::GetEnvironmentVariable($key)
    [Environment]::SetEnvironmentVariable($key, $environment[$key])
}
try {
    & dotnet ef migrations add Init --project $accessDatasCsproj --startup-project $webCsprojPath
    $migrationExitCode = $LASTEXITCODE
}
finally {
    foreach ($key in $environment.Keys) { [Environment]::SetEnvironmentVariable($key, $savedEnvironment[$key]) }
    Remove-Item -LiteralPath $isolated -Recurse -Force -ErrorAction SilentlyContinue
}

if ($migrationExitCode -ne 0) {
    throw "Failed to create the initial migration. Fix the error above, then run manually: $migrationCommand"
}

Write-Host "Cleared starter migrations and created the initial migration 'Init'."

if ($KeepStarterHistory) {
    Write-Host "Kept the starter's own history docs (-KeepStarterHistory)."
}
else {
    # 只清內容、保留 README.md：docs/operations/維護規範.md 要求每一次異動寫一篇 changelog，
    # 新專案要從自己的第一篇開始，所以目錄與索引骨架必須留著。
    # reviews 是對腳手架某個版本的評估報告（行號、版本、缺口都是腳手架的），留著會被誤當成新專案自己的評估。
    $emptiedDocDirectories = @("changelog", "reviews")
    $historyDirectories = $emptiedDocDirectories

    $docsRoot = Join-Path $destinationFullPath "docs"
    $removedFiles = 0

    foreach ($name in $emptiedDocDirectories) {
        $path = Join-Path $docsRoot $name
        if (Test-Path -LiteralPath $path) {
            Get-ChildItem -LiteralPath $path -Recurse -File |
                Where-Object { $_.Name -ne "README.md" } |
                ForEach-Object {
                    Remove-Item -LiteralPath $_.FullName -Force
                    $removedFiles++
                }
        }
    }

    # 清完之後，索引與內文裡會留下指向已刪檔案的連結。一條通則處理兩種情況：
    # 整行只是一條索引項 -> 刪整行；夾在敘述句裡 -> 降級為純文字，句子仍然讀得通。
    $linkPattern = '\[(?<text>[^\]]*)\]\((?<target>[^)\s]+)\)'
    $removedLines = 0
    $downgradedLinks = 0

    $markdownFiles = @(Get-ChildItem -LiteralPath $docsRoot -Recurse -File -Filter "*.md")
    $rootReadme = Join-Path $destinationFullPath "readme.md"
    if (Test-Path -LiteralPath $rootReadme) {
        $markdownFiles += Get-Item -LiteralPath $rootReadme
    }

    foreach ($file in $markdownFiles) {
        $hasBom = Test-Utf8Bom -Path $file.FullName
        $original = [System.IO.File]::ReadAllText($file.FullName)
        $newline = if ($original.Contains("`r`n")) { "`r`n" } else { "`n" }

        $kept = New-Object System.Collections.Generic.List[string]

        foreach ($line in ($original -split "`r`n|`n")) {
            $links = [regex]::Matches($line, $linkPattern)
            $stale = @($links | Where-Object {
                Test-StarterHistoryLink -FileDirectory $file.Directory.FullName `
                    -Target $_.Groups['target'].Value `
                    -DocsRoot $docsRoot -HistoryDirectories $historyDirectories
            })

            if ($stale.Count -eq 0) {
                $kept.Add($line)
                continue
            }

            $trimmed = $line.TrimStart()
            $isIndexRow = $stale.Count -eq $links.Count -and
                ($trimmed.StartsWith("- ") -or $trimmed.StartsWith("* ") -or $trimmed.StartsWith("|"))

            if ($isIndexRow) {
                $removedLines++
                continue
            }

            $updated = $line
            foreach ($link in $stale) {
                $updated = $updated.Replace($link.Value, $link.Groups['text'].Value)
                $downgradedLinks++
            }

            $kept.Add($updated)
        }

        $result = $kept -join $newline
        if ($result -ne $original) {
            [System.IO.File]::WriteAllText($file.FullName, $result, (New-Object System.Text.UTF8Encoding($hasBom)))
        }
    }

    Write-Host "Pruned $removedFiles starter history doc files (docs/changelog entries and docs/reviews reports)."
    Write-Host "Removed $removedLines stale index lines and downgraded $downgradedLinks stale links. Use -KeepStarterHistory to keep them."
}

# 系統名稱不在這裡掃：它只換固定位置（上面已逐一確認），測試資料與文件裡的舊名稱是範例。
$residualPatterns = @($SourceProjectName, "DevelopmentOnly-ChangeThisJwtSigningKey", $sourceUserSecretsId, "localhost:$sourceHttpPort", "localhost:$sourceHttpsPort")

# 新代號本身含舊代號時（例如 Acme.Sn → Acme.Sn2），換好的地方也會被掃到；
# 先把新代號從該行拿掉，剩下的仍含來源字樣才算殘留（0.10.24 起，否則會印出上千條假警告）。
$newValues = @($ProjectName, $ProjectName.ToLowerInvariant())

$remainingMatches = Get-ChildItem -LiteralPath $destinationFullPath -Recurse -File |
    Where-Object { ($textExtensions -contains $_.Extension) -and ($_.FullName -ne $scriptCopyPath) } |
    Select-String -Pattern $residualPatterns -SimpleMatch |
    Where-Object {
        $rest = $_.Line
        foreach ($value in $newValues) { $rest = $rest.Replace($value, '') }
        @($residualPatterns | Where-Object { $rest.IndexOf($_, [System.StringComparison]::OrdinalIgnoreCase) -ge 0 }).Count -gt 0
    }

if ($remainingMatches) {
    Write-Warning "Scaffold completed, but safety checks found values that still need review:"
    $remainingMatches | ForEach-Object {
        Write-Warning "$($_.Path):$($_.LineNumber): $($_.Line.Trim())"
    }
}

Write-Host "Created starter project at $destinationFullPath"
Write-Host "Dev URLs: https://localhost:$httpsPort / http://localhost:$httpPort (Properties/launchSettings.json)"
Write-Host "Google OAuth redirect URIs to register: https://localhost:$httpsPort/signin-google , http://localhost:$httpPort/signin-google"
Write-Host "Next: see docs/guides/VS Code 開發環境與新專案上手指南.md - section 7 (branding: favicon, brand image; the system name and description are already set) and sections 8.1 / 8.3 for the manual follow-up items."
