# Tests of App\Steps\windows.ps1 on made-up Windows states. Nothing real changes: every registry path of the handler
# is redirected to a key of its own, which is deleted at the end.
#   powershell -ExecutionPolicy Bypass -File Source\test-handler.ps1
$ErrorActionPreference = 'Stop'
$steps = Join-Path (Split-Path $PSScriptRoot -Parent) 'App\Steps'
$test = 'HKCU:\Software\WindowsFreshStartTest-' + [guid]::NewGuid().ToString('N')
$temp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ('wfs-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))
$env:FRESHSTART_LANG = 'en'; $env:FRESHSTART_ACTION = 'check'; $env:FRESHSTART_BATCH = ''; $env:FRESHSTART_ROOT = $temp.FullName

# The handler without its last part, which reads the request and runs it.
$code = [IO.File]::ReadAllText((Join-Path $steps 'windows.ps1'))
$code = $code.Substring(0, $code.IndexOf('if ($env:FRESHSTART_BATCH) {'))
$code = $code.Replace('$PSScriptRoot', "'$steps'") -replace '(?i)HK(LM|CU):\\', "$test\`$1\"
. ([scriptblock]::Create($code))
if ($code -match '(?i)HK(LM|CU):\\(?!Software\\WindowsFreshStartTest)') { throw 'A registry path was not redirected.' }
function Restart-StartMenu { }
foreach ($rule in 'U13') { foreach ($option in $data.Registry.$rule.PSObject.Properties) { foreach ($item in $option.Value) { $item[0] = $item[0] -replace '^HK(LM|CU):\\', "$test\`$1\" } } }

$script:failed = 0
function Check([string]$name, $actual, $expected) {
    if ("$actual" -ceq "$expected") { "ok    $name" } else { $script:failed++; "FAIL  ${name}: expected [$expected], got [$actual]" }
}
function Step([string]$id, [string]$value) { $script:cache.Clear(); $script:apply = $false; (Run-Step $id $value).Code }
function Apply([string]$id, [string]$value) { $script:cache.Clear(); $script:apply = $true; $result = Run-Step $id $value; $script:apply = $false; $result.Code }
function Program([string]$name, [hashtable]$values) {
    $key = "$test\CU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$name"
    New-Item -Path $key -Force | Out-Null
    foreach ($entry in $values.GetEnumerator()) { New-ItemProperty -LiteralPath $key -Name $entry.Key -Value $entry.Value | Out-Null }
}
# A stand-in for an item of the shell's list of apps.
function App([string]$name, [string]$path, [string]$target) {
    [pscustomobject]@{ Name = $name; Path = $path; Target = $target } | Add-Member -MemberType ScriptMethod -Name ExtendedProperty -Value { param($key) $this.Target } -PassThru
}

try {
    # Values keep their type, and empty is not the same as missing.
    $start = "$test\CU\Software\Microsoft\Windows\CurrentVersion\Start"
    New-Item -Path $start -Force | Out-Null
    Check 'missing value' ($null -eq (Read-Value $start 'VisiblePlaces')) $true
    Check 'VisiblePlaces missing: U30 off' (Step 'U30' 'Откл') 10
    New-ItemProperty -LiteralPath $start -Name 'VisiblePlaces' -Value ([byte[]]@()) -PropertyType Binary | Out-Null
    Check 'empty value keeps its type' (Read-Value $start 'VisiblePlaces').GetType().Name 'Byte[]'

    # Start buttons: empty means all off; one button does not touch the others.
    foreach ($id in 30..38 | ForEach-Object { "U$_" }) { Check "VisiblePlaces empty: $id off / on" ((Step $id 'Откл'), (Step $id 'Вкл')) '10 0' }
    Check 'turning U33 on' (Apply 'U33' 'Вкл') 0
    Check 'turning U30 on' (Apply 'U30' 'Вкл') 0
    Check 'on now' ((30..38 | Where-Object { (Step "U$_" 'Вкл') -eq 10 }) -join ',') '30,33'
    Check 'turning U33 off' (Apply 'U33' 'Откл') 0
    Check 'still on' ((30..38 | Where-Object { (Step "U$_" 'Вкл') -eq 10 }) -join ',') '30'
    Check 'turning U30 off' (Apply 'U30' 'Откл') 0
    Check 'empty again' (Read-Value $start 'VisiblePlaces').Length 0
    New-ItemProperty -LiteralPath $start -Name 'VisiblePlaces' -Value 'text' -Force | Out-Null
    Check 'unreadable VisiblePlaces is an error' (Step 'U30' 'Откл') 1

    # Startup: an entry marked as disabled counts as disabled.
    $run = "$test\CU\Software\Microsoft\Windows\CurrentVersion\Run"; $approved = "$test\CU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
    foreach ($key in $run, $approved) { New-Item -Path $key -Force | Out-Null }
    New-ItemProperty -LiteralPath $run -Name 'MicrosoftEdgeAutoLaunch_1' -Value 'msedge.exe' | Out-Null
    Check 'Edge autostart on' (Step 'S04') 0
    New-ItemProperty -LiteralPath $approved -Name 'MicrosoftEdgeAutoLaunch_1' -Value ([byte[]](3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8)) -PropertyType Binary | Out-Null
    Check 'Edge autostart disabled: already so' (Step 'S04') 10
    New-ItemProperty -LiteralPath $approved -Name 'MicrosoftEdgeAutoLaunch_1' -Value ([byte[]](2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)) -PropertyType Binary -Force | Out-Null
    Check 'S04 turns it off' ((Apply 'S04'), (Step 'S04')) '0 10'
    New-ItemProperty -LiteralPath $approved -Name 'Discord' -Value ([byte[]](3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)) -PropertyType Binary | Out-Null
    Check 'S01 sees a disabled entry' (Startup-Enabled 'Discord') $false

    # Discord rewrites its autostart entry with arguments of its own; that still counts.
    $discord = "$temp\Discord\Update.exe"; New-Item -Path $discord -ItemType File -Force | Out-Null
    $local = $env:LOCALAPPDATA; $env:LOCALAPPDATA = $temp.FullName
    New-ItemProperty -LiteralPath $run -Name 'Discord' -Value ('"' + $discord + '" --processStart Discord.exe --process-start-args "--start-inactive"') | Out-Null
    Check 'S01 disabled in Task Manager' (Step 'S01') 0
    Check 'S01 turned on, then already so' ((Apply 'S01'), (Step 'S01')) '0 10'
    $env:LOCALAPPDATA = $local

    # Default browser: the newer record wins.
    foreach ($type in 'http', 'https') {
        $link = "$test\CU\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\$type"
        New-Item -Path "$link\UserChoice" -Force | Out-Null
        New-ItemProperty -LiteralPath "$link\UserChoice" -Name 'ProgId' -Value 'MSEdgeHTM' | Out-Null
    }
    Program 'Edge' @{ DisplayName = 'Microsoft Edge' }
    Check 'Edge is the default: blocked' (Step 'A42') 14
    foreach ($type in 'http', 'https') {
        $latest = "$test\CU\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\$type\UserChoiceLatest\ProgId"
        New-Item -Path $latest -Force | Out-Null
        New-ItemProperty -LiteralPath $latest -Name 'ProgId' -Value 'ChromeHTML' | Out-Null
    }
    Check 'UserChoiceLatest is Chrome' (Default-ProgId 'https') 'ChromeHTML'
    Check 'A42 can run' (Step 'A42') 0

    # Pins: nothing the wizard installs is offered for unpinning, whatever it is called in Start.
    Program 'Telegram' @{ DisplayName = 'Telegram Desktop'; InstallLocation = 'D:\Apps\Telegram\' }
    Program 'qBittorrent' @{ DisplayName = 'qBittorrent'; DisplayIcon = '"D:\Apps\qBittorrent\qbittorrent.exe",0' }
    Program 'Mine' @{ DisplayName = 'My Own Tool 2.1'; InstallLocation = 'D:\Apps\Mine' }
    Program 'Shared' @{ DisplayName = 'VLC media player'; InstallLocation = $env:ProgramFiles }
    $data.Installers | Add-Member -NotePropertyName 'I99' -NotePropertyValue ([pscustomobject]@{ Name = '^My Own Tool'; Package = 'Me.Tool' })
    $script:cache.Clear(); $programs = @(Catalog-Programs)
    Check 'Telegram kept by its Start name' (From-Catalog (App 'Telegram' 'x' '') $programs) $true
    Check 'qBittorrent kept' (From-Catalog (App 'qBittorrent' 'x' '') $programs) $true
    Check 'renamed shortcut kept by its folder' (From-Catalog (App 'Torrents' 'x' 'D:\Apps\qBittorrent\qbittorrent.exe') $programs) $true
    Check 'own program kept by its folder' (From-Catalog (App 'Tool' 'x' 'D:\Apps\Mine\tool.exe') $programs) $true
    Check 'browser from a list kept' (From-Catalog (App 'Mozilla Firefox' 'x' '') $programs) $true
    Check 'Store app kept by its package' (From-Catalog (App 'Music' 'SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify' '') $programs) $true
    Check 'Edge is offered' (From-Catalog (App 'Microsoft Edge' 'MSEdge' "$programFiles86\Microsoft\Edge\Application\msedge.exe") $programs) $false
    Check 'a shared folder proves nothing' (From-Catalog (App 'Other' 'x' "$env:ProgramFiles\Other\other.exe") $programs) $false

    # Graphics card: Steam's installed entry shows its uninstaller, the setting belongs to steam.exe.
    function Get-CimInstance { 1..2 | ForEach-Object { [pscustomobject]@{ PNPDeviceID = "PCI\$_" } } }
    $games = "$temp\Steam"; $gpu = "$test\CU\Software\Microsoft\DirectX\UserGpuPreferences"
    foreach ($name in 'Steam\steam.exe', 'Steam\uninstall.exe', 'OBS\obs64.exe') { New-Item -Path "$temp\$name" -ItemType File -Force | Out-Null }
    Program 'Steam' @{ DisplayName = 'Steam'; DisplayIcon = "$games\uninstall.exe" }
    Program 'OBS' @{ DisplayName = 'OBS Studio'; DisplayIcon = "$temp\OBS\obs64.exe,0" }
    New-Item -Path $gpu -Force | Out-Null
    New-ItemProperty -LiteralPath $gpu -Name "$games\uninstall.exe" -Value 'GpuPreference=2;' | Out-Null
    Check 'S22: only the uninstaller was set' (Step 'S22') 0
    Check 'S22 set, then already so' ((Apply 'S22'), (Step 'S22')) '0 10'
    Check 'S22 for steam.exe and OBS, not the uninstaller' ((Get-Item -LiteralPath $gpu).GetValueNames() -replace '^.*\\' | Sort-Object) 'obs64.exe steam.exe'
    Remove-Item Function:Get-CimInstance

    # Pins in Start: the whole list is read, changed and handed back. The Start menu itself is played by $startMenu.
    $script:startMenu = @(); $script:startWorks = $true; $script:startKeeps = $true
    function Export-StartLayout($Path) { [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject @{ pinnedList = @($script:startMenu) } -Depth 9)) }
    function Restart-StartMenu {
        $json = Read-Value $pinPolicy 'ConfigureStartPinsJSON'
        if (-not $json) { if (-not $script:startKeeps) { $script:startMenu = $script:startBefore }; return }
        $script:policyJson = $json; $script:startBefore = $script:startMenu
        if ($script:startWorks -and (Read-Value $pinPolicy 'ConfigureStartPins') -eq 1) { $script:startMenu = @(($json | ConvertFrom-Json).pinnedList) }
    }
    $env:ProgramData = "$temp\ProgramData"; $env:APPDATA = "$temp\AppData"
    $common = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs"; $own = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs"
    function Link([string]$file, [string]$target, [string]$arguments = '') {
        New-Item -Path (Split-Path $file) -ItemType Directory -Force | Out-Null
        $link = (New-Object -ComObject WScript.Shell).CreateShortcut($file); $link.TargetPath = $target; $link.Arguments = $arguments; $link.Save()
    }
    Link "$common\Steam\Steam.lnk" "$temp\Steam\steam.exe"; Link "$own\Steam\Steam.lnk" "$temp\Steam\steam.exe"
    Link "$common\Steam\Uninstall Steam.lnk" "$temp\Steam\uninstall.exe"
    Link "$common\OBS\OBS.lnk" "$temp\OBS\obs64.exe"                      # called differently from "OBS Studio"
    Link "$common\Startup\RustDesk Tray.lnk" "$temp\OBS\obs64.exe"
    Link "$own\Old Tool.lnk" "$env:SystemRoot\notepad.exe"
    Program 'RustDesk' @{ DisplayName = 'RustDesk' }
    $verbs = { @([pscustomobject]@{ Name = 'Unpin from Start' }) }
    $script:apps = @(
        (App 'Paint' 'Microsoft.Paint_8wekyb3d8bbwe!App' ''), (App 'Notepad' 'Microsoft.WindowsNotepad_8wekyb3d8bbwe!App' '')
        (App 'Steam' "$temp\Steam\steam.exe" "$temp\Steam\steam.exe"), (App 'Old Tool' 'x' "$env:SystemRoot\notepad.exe")
    )
    foreach ($app in $script:apps) { $app | Add-Member -MemberType ScriptMethod -Name Verbs -Value { @() } }
    function Apps-Folder { $script:apps }
    function Links { ($script:startMenu | ForEach-Object { if ($_.desktopAppLink) { Split-Path $_.desktopAppLink -Leaf } else { $_.packagedAppId } }) -join ',' }
    $paint = [pscustomobject]@{ packagedAppId = 'Microsoft.Paint_8wekyb3d8bbwe!App' }; $gone = [pscustomobject]@{ packagedAppId = 'Gone_8wekyb3d8bbwe!App' }
    $tool = [pscustomobject]@{ desktopAppLink = '%APPDATA%\Microsoft\Windows\Start Menu\Programs\Old Tool.lnk' }
    $script:startMenu = @($paint, $tool, $gone)
    Check 'U39: nothing ticked' (Step 'U39' '{}') 11
    Check 'U39: ticked but not installed' (Step 'U39' '{"I06":"","I01":"Brave"}') 11
    Check 'U39: pins to add' (Step 'U39' '{"I10":"","I15":""}') 0
    Check 'U39: names them' (Run-Step 'U39' '{"I10":"","I15":""}').Output 'Pin: Steam, OBS.'
    Check 'U39: pinned' (Apply 'U39' '{"I10":"","I15":""}') 13
    Check 'U39: other pins and their order stay' (Links) 'Microsoft.Paint_8wekyb3d8bbwe!App,Old Tool.lnk,Gone_8wekyb3d8bbwe!App,Steam.lnk,OBS.lnk'
    Check 'U39: already so' (Step 'U39' '{"I10":"","I15":""}') 10
    Check 'the policy is gone' ((Test-Path -LiteralPath $pinPolicy), ($script:policyJson -match '"applyOnce":true')) 'False True'
    $script:startMenu = @([pscustomobject]@{ desktopAppLink = '%APPDATA%\Microsoft\Windows\Start Menu\Programs\Steam\Steam.lnk' })
    Check 'U39: the other shortcut of the same program counts' (Step 'U39' '{"I10":""}') 10
    Check 'U39: a program without a shortcut is reported' (Step 'U39' '{"F10":""}') 14
    $script:startMenu = @($paint, $tool, $gone)
    Check 'U07: extra and missing' (Run-Step 'U07' '').Output 'Pin: Notepad. Unpin: Old Tool.'
    Check 'U07: tidied' ((Apply 'U07'), (Links)) '13 Microsoft.Paint_8wekyb3d8bbwe!App,Gone_8wekyb3d8bbwe!App,Microsoft.WindowsNotepad_8wekyb3d8bbwe!App'
    Check 'U07: already so' (Step 'U07') 10
    $script:startMenu = @($paint, [pscustomobject]@{ folder = 'Games' })
    Check 'a folder in the list: hands off' ((Apply 'U39' '{"I10":""}'), $script:startMenu.Count) '14 2'
    $script:startMenu = @($paint); $script:apps[1] | Add-Member -MemberType ScriptMethod -Name Verbs -Value $verbs -Force
    Check 'a pin missing from the export: hands off' ((Apply 'U39' '{"I10":""}'), $script:startMenu.Count) '14 1'
    $script:apps[1] | Add-Member -MemberType ScriptMethod -Name Verbs -Value { @() } -Force
    New-Item -Path $pinPolicy -Force | Out-Null; New-ItemProperty -LiteralPath $pinPolicy -Name 'ConfigureStartPins' -Value 1 | Out-Null
    Check "an organization's list is not touched" ((Apply 'U39' '{"I10":""}'), (Read-Value $pinPolicy 'ConfigureStartPins')) '1 1'
    Remove-Item -LiteralPath $pinPolicy
    $script:startKeeps = $false
    Check 'the pins go away with the policy: said so' (Apply 'U39' '{"I10":""}') 14
    $script:startWorks = $false
    Check 'Windows ignores the list: said so' ((Apply 'U39' '{"I10":""}'), (Test-Path -LiteralPath $pinPolicy)) '14 False'

    # Edge that cannot be removed is hidden; its shortcut is kept.
    $edgeKey = "$test\CU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Edge"
    New-ItemProperty -LiteralPath $edgeKey -Name 'UninstallString' -Value "`"$env:SystemRoot\System32\whoami.exe`"" | Out-Null
    function Edge-Folders { $common; "$temp\Desktop" }
    Link "$common\Microsoft Edge.lnk" "$env:SystemRoot\notepad.exe"; Link "$temp\Desktop\Microsoft Edge.lnk" "$env:SystemRoot\notepad.exe"
    function Start-Sleep { [Threading.Thread]::Sleep(5) }
    function Stop-Process { }
    $realDate = Get-Command Get-Date -CommandType Cmdlet; $script:clock = 0
    function Get-Date { $script:clock += 20; (& $realDate).AddSeconds($script:clock) }
    Check 'Edge visible' (Edge-Hidden (Installed '^Microsoft Edge$')[0]) $false
    Check 'Edge not removed: Settings can, nothing is hidden' ((Apply 'A42'), (Run-Step 'A42' '').Code, (Test-Path "$common\Microsoft Edge.lnk"), (Read-Value $edgeKey 'SystemComponent')) '12 0 True '
    New-ItemProperty -LiteralPath $edgeKey -Name 'NoRemove' -Value 1 | Out-Null
    Check 'Edge not removed: Settings cannot either' (Apply 'A42') 14
    $script:action = 'hide'
    Check 'Edge hidden when asked' ((Step 'A42'), (Test-Path "$common\Microsoft Edge.lnk"), (Test-Path "$temp\Desktop\Microsoft Edge.lnk"), (Read-Value $edgeKey 'SystemComponent')) '13 False False 1'
    $script:action = 'check'
    Check 'its shortcut is kept' (Test-Path "$temp\Profile\Edge\Microsoft Edge.lnk") $true
    Check 'Edge hidden: already so' (Step 'A42') 10
    Link "$common\Microsoft Edge.lnk" "$env:SystemRoot\notepad.exe"
    Check 'its shortcut is back: to do again' (Step 'A42') 0
    Remove-Item Function:Start-Sleep, Function:Get-Date, Function:Stop-Process

    # Steps that need a newer Windows say so, whichever option is asked for.
    $windows = "$test\LM\SOFTWARE\Microsoft\Windows NT\CurrentVersion"
    New-Item -Path $windows -Force | Out-Null
    function Set-Build([string]$build, [int]$update) {
        New-ItemProperty -LiteralPath $windows -Name 'CurrentBuild' -Value $build -Force | Out-Null
        New-ItemProperty -LiteralPath $windows -Name 'UBR' -Value $update -Force | Out-Null
    }
    Set-Build '19045' 5000
    Check 'Windows 10: Windows 11 steps' ((@('U01', 'U05', 'U11', 'U40') + (30..38 | ForEach-Object { "U$_" }) | ForEach-Object { Step $_ 'Откл' } | Select-Object -Unique) -join ',') 15
    Check 'Windows 10: pins' ((Step 'U07'), (Step 'U39' '{"I10":""}')) '15 15'
    Check 'Windows 10: other steps still work' (Step 'U13' 'Вкл') 10
    Set-Build '26100' 4769
    Check '24H2 without the update' ((Step 'U39' '{"I10":""}'), (Step 'U30' 'Откл')) '15 1'
    Check 'the answer names the update' ((Run-Step 'U39' '{"I10":""}').Output -match 'KB5062660.*26100\.4769') $true
    Set-Build '26100' 4770
    Check '24H2 with the update' ((Step 'U39' '{"I10":""}') -ne 15) $true
    Set-Build '26200' 1
    Check '25H2' ((Step 'U39' '{"I10":""}') -ne 15) $true

    # Lists in Start: all four switches of the recommendations count.
    $advanced = "$test\CU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
    foreach ($rule in 'U11', 'U40') { foreach ($option in $data.Registry.$rule.PSObject.Properties) { foreach ($item in $option.Value) { $item[0] = $item[0] -replace '^HK(LM|CU):\\', "$test\`$1\" } } }
    Check 'U11: on by default' ((Step 'U11' 'Вкл'), (Step 'U11' 'Откл')) '10 0'
    Check 'U11: off' ((Apply 'U11' 'Откл'), (Step 'U11' 'Откл'), (Read-Value $advanced 'Start_RecoPersonalizedSites')) '0 10 0'
    Check 'U40: unknown, then off' ((Step 'U40' 'Вкл'), (Apply 'U40' 'Откл'), (Step 'U40' 'Откл')) '0 0 10'

    # Installers that finish early: wait for the program, then delete the file once it is free.
    $late = [pscustomobject]@{ Name = '^Late Program$' }
    $key = "$test\CU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Late"
    $file = Join-Path $temp.FullName 'installer-test.exe'
    Set-Content -LiteralPath $file -Value 'x'
    $job = Start-Job -ArgumentList $key, $file {
        param($key, $file)
        $lock = [IO.File]::Open($file, 'Open', 'Read', 'None'); 'locked'
        Start-Sleep -Seconds 4; New-Item -Path $key -Force | Out-Null; New-ItemProperty -LiteralPath $key -Name DisplayName -Value 'Late Program' | Out-Null
        Start-Sleep -Seconds 3; $lock.Dispose()
    }
    while (-not (Receive-Job $job -Keep)) { Start-Sleep -Milliseconds 100 }
    $script:cache.Clear()
    Check 'not there yet' ([bool](Find-Program $late '')) $false
    Check 'waited for the program' (Wait-Program $late '' 30) 'Late Program'
    Remove-Installer $file
    Check 'installer deleted once free' (Test-Path -LiteralPath $file) $false
    Remove-Job $job -Force
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Check 'gives up at the limit' ([bool](Wait-Program ([pscustomobject]@{ Name = '^No Such Program$' }) '' 3)) $false
    Check 'limit kept' ($clock.Elapsed.TotalSeconds -lt 8) $true

    # A failed check says what was expected and what was read.
    $data.Registry.U13.'Откл'[0][0] | ForEach-Object { New-Item -Path $_ -Force | Out-Null; New-ItemProperty -LiteralPath $_ -Name $data.Registry.U13.'Откл'[0][1] -Value 1 -PropertyType DWord | Out-Null }
    $script:cache.Clear()
    Check 'details' ((Run-Step 'U13' 'Откл').Output -match 'expected “0”, read “1”$') $true
} finally {
    if (Test-Path -LiteralPath $test) { Remove-Item -LiteralPath $test -Recurse -Force }
    Remove-Item -LiteralPath $temp.FullName -Recurse -Force
}
if ($script:failed) { "$script:failed failed"; exit 1 }
'All passed'
