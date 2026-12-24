[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Codes: 0 ready, 10 already done, 11 not applicable, 12 needs the user (output: target, then directions),
# 13 applied and verified, 14 blocked (output: reason), 15 needs a newer Windows (output: which one), 20 restart pending.
# Anything else is an error.
class StepResult {
    [int]$Code
    [string]$Output
    [string]$Error
}

$script:action = $env:FRESHSTART_ACTION
$script:apply = $false
$script:cache = @{}
$data = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'actions.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$programFiles86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')

function Result([int]$code, [string]$output = '') { [StepResult]@{ Code = $code; Output = $output } }
function Guide([string]$target, [string]$text) { Result 12 ($target + "`n" + $text) }
function Blocked([string]$reason) { Result 14 $reason }
# Messages follow the app's interface language (FRESHSTART_LANG is set by the app).
function T([string]$ru, [string]$en) { if ($env:FRESHSTART_LANG -eq 'en') { $en } else { $ru } }

function Cached([string]$key, [scriptblock]$load) {
    if (-not $script:cache.ContainsKey($key)) { $script:cache[$key] = @(& $load) }
    return $script:cache[$key]
}

function Uninstall-Entries {
    Cached 'arp' {
        Get-ItemProperty @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*') -ErrorAction SilentlyContinue |
            Where-Object { $_.DisplayName }
    }
}
function Installed([string]$pattern) { @(Uninstall-Entries | Where-Object { $_.DisplayName -match $pattern }) }
function Packages([string]$name) { @(Cached 'appx' { Get-AppxPackage } | Where-Object { $_.Name -eq $name }) }

function Read-Value([string]$path, [string]$name) {
    $item = Get-ItemProperty -LiteralPath $path -Name $name -ErrorAction SilentlyContinue
    if ($null -eq $item) { return $null }
    $value = $item.$name
    # PowerShell unrolls lists on return: byte[] would come out as Object[] and an empty one as "no value".
    # The comma hands the list over whole, so the caller can tell empty from missing.
    if ($value -is [array]) { return , $value }
    return $value
}

function Write-Value([string]$path, [string]$name, $value) {
    if (-not (Test-Path -LiteralPath $path)) { New-Item -Path $path -Force | Out-Null }
    $type = if ($value -is [string]) { 'String' } elseif ($value -is [byte[]]) { 'Binary' } else { 'DWord' }
    New-ItemProperty -LiteralPath $path -Name $name -Value $value -PropertyType $type -Force | Out-Null
}

# "Requires" in actions.json: the oldest Windows a step works on, as build.update. Returns the answer for an older one.
function Windows-Build {
    $key = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    $build = Read-Value $key 'CurrentBuild'
    if ($build) { return [version]"$build.$([int](Read-Value $key 'UBR'))" }
}
function Too-Old([string]$id) {
    $needs = $data.Requires.$id
    $here = Windows-Build
    if (-not $needs -or -not $here -or $here -ge [version]$needs.Build) { return }
    Result 15 ((T 'Для этого пункта нужна {0} или новее, а здесь сборка {1}. Обновите Windows: «Параметры» → «Центр обновления Windows».' 'This step needs {0} or newer, and this PC has build {1}. Update Windows in Settings → Windows Update.') -f $needs.Name, $here)
}

function On-Off([bool]$on) { if ($on) { T 'Вкл.' 'On' } else { T 'Откл.' 'Off' } }

function Show-Value($value) {
    if ($null -eq $value) { return (T 'нет значения' 'no value') }
    if ($value -is [array] -and $value.Length -eq 0) { return (T 'пусто' 'empty') }
    if ($value -is [byte[]]) { return [BitConverter]::ToString($value) }
    return ($value -join ', ')
}

# "Not as asked yet", with what was expected and what Windows has. The app writes it to the log, and shows it
# when a step ran but the check after it still sees the old state. While applying there is nothing to report yet.
function Differs([string]$what, $expected, $actual) {
    if ($script:apply) { return (Result 0) }
    return (Result 0 ((T '{0}: ожидалось «{1}», прочитано «{2}»' '{0}: expected “{1}”, read “{2}”') -f $what, (Show-Value $expected), (Show-Value $actual)))
}

# A rule entry is [key, name, value] or [key, name, value, value Windows assumes while the entry is absent].
# A null value means "no value at all": policies are switched back to the Windows default by deleting them.
function Rule-Matches($item) {
    $current = Read-Value $item[0] $item[1]
    if ($null -eq $current -and $item.Count -gt 3) { $current = $item[3] }
    if ($null -eq $item[2]) { return $null -eq $current }
    return $current -eq $item[2]
}

# Whether an LSA secret exists: 1 yes, 0 no, -1 cannot tell (no admin rights). The value is wiped right away, never kept.
function Lsa-Secret-State([string]$name) {
    if (-not ('WindowsFreshStart.Lsa' -as [type])) {
        Add-Type -Namespace WindowsFreshStart -Name Lsa -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct UNICODE_STRING { public ushort Length; public ushort MaximumLength; public IntPtr Buffer; }
[StructLayout(LayoutKind.Sequential)] public struct OBJECT_ATTRIBUTES { public int Length; public IntPtr RootDirectory; public IntPtr ObjectName; public uint Attributes; public IntPtr SecurityDescriptor; public IntPtr SecurityQualityOfService; }
[DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr system, ref OBJECT_ATTRIBUTES attributes, uint access, out IntPtr policy);
[DllImport("advapi32.dll")] static extern uint LsaRetrievePrivateData(IntPtr policy, ref UNICODE_STRING key, out IntPtr data);
[DllImport("advapi32.dll")] static extern uint LsaFreeMemory(IntPtr buffer);
[DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr policy);
public static int State(string name)
{
    var attributes = new OBJECT_ATTRIBUTES();
    attributes.Length = Marshal.SizeOf(attributes);
    IntPtr policy;
    if (LsaOpenPolicy(IntPtr.Zero, ref attributes, 0x4, out policy) != 0) return -1;
    var key = new UNICODE_STRING();
    key.Buffer = Marshal.StringToHGlobalUni(name);
    key.Length = (ushort)(name.Length * 2);
    key.MaximumLength = (ushort)(key.Length + 2);
    try
    {
        IntPtr data;
        uint status = LsaRetrievePrivateData(policy, ref key, out data);
        if (status == 0xC0000034) return 0;
        if (status != 0) return -1;
        if (data == IntPtr.Zero) return 0;
        var secret = (UNICODE_STRING)Marshal.PtrToStructure(data, typeof(UNICODE_STRING));
        if (secret.Buffer != IntPtr.Zero) for (int i = 0; i < secret.MaximumLength; i++) Marshal.WriteByte(secret.Buffer, i, 0);
        LsaFreeMemory(data);
        return secret.Length > 0 ? 1 : 0;
    }
    finally { Marshal.FreeHGlobal(key.Buffer); LsaClose(policy); }
}
'@
    }
    try { return [WindowsFreshStart.Lsa]::State($name) } catch { return -1 }
}

function Registry-Rule($items) {
    $pending = @($items | Where-Object { -not (Rule-Matches $_) })
    if ($pending.Count -eq 0) { return (Result 10) }
    if ($script:apply) {
        foreach ($item in $pending) {
            if ($null -eq $item[2]) { Remove-ItemProperty -LiteralPath $item[0] -Name $item[1] -ErrorAction SilentlyContinue }
            else { Write-Value $item[0] $item[1] $item[2] }
        }
        return (Result 0)
    }
    return (Result 0 (($pending | ForEach-Object { (Differs ($_[0] + '\' + $_[1]) $_[2] (Read-Value $_[0] $_[1])).Output }) -join "`n"))
}

# The program that opens a link type now. Current Windows 11 records a new choice in UserChoiceLatest\ProgId and may
# leave the old one in UserChoice, so the newer record goes first. AppDefaults.cs reads them in the same order.
function Default-ProgId([string]$type) {
    $base = "HKCU:\Software\Microsoft\Windows\Shell\Associations\UrlAssociations\$type"
    foreach ($key in "$base\UserChoiceLatest\ProgId", "$base\UserChoice") {
        $id = Read-Value $key 'ProgId'
        if ($id) { return $id }
    }
    return $null
}

# Ids of the folders Start can show next to the power button (HKCU\...\Start\VisiblePlaces).
$StartFolders = @{
    'U30' = 0x86,0x08,0x73,0x52,0xAA,0x51,0x43,0x42,0x9F,0x7B,0x27,0x76,0x58,0x46,0x59,0xD4   # Settings
    'U31' = 0xBC,0x24,0x8A,0x14,0x0C,0xD6,0x89,0x42,0xA0,0x80,0x6E,0xD9,0xBB,0xA2,0x48,0x82   # File Explorer
    'U32' = 0xCE,0xD5,0x34,0x2D,0x5A,0xFA,0x43,0x45,0x82,0xF2,0x22,0xE6,0xEA,0xF7,0x77,0x3C   # Documents
    'U33' = 0x2F,0xB3,0x67,0xE3,0xDE,0x89,0x55,0x43,0xBF,0xCE,0x61,0xF3,0x7B,0x18,0xA9,0x37   # Downloads
    'U34' = 0x20,0x06,0x0B,0xB0,0x51,0x7F,0x32,0x4C,0xAA,0x1E,0x34,0xCC,0x54,0x7F,0x73,0x15   # Music
    'U35' = 0xA0,0x07,0x3F,0x38,0x0A,0xE8,0x80,0x4C,0xB0,0x5A,0x86,0xDB,0x84,0x5D,0xBC,0x4D   # Pictures
    'U36' = 0xC5,0xA5,0xB3,0x42,0x86,0x7D,0xF4,0x42,0x80,0xA4,0x93,0xFA,0xCA,0x7A,0x88,0xB5   # Videos
    'U37' = 0x44,0x81,0x75,0xFE,0x0D,0x08,0xAE,0x42,0x8B,0xDA,0x34,0xED,0x97,0xB6,0x63,0x94   # Network
    'U38' = 0x4A,0xB0,0xBD,0x74,0x4A,0xF9,0x68,0x4F,0x8B,0xD6,0x43,0x98,0x07,0x1D,0xA8,0xBC   # Personal folder
}

# Start reads its settings when it starts; Windows restarts its process right away.
function Restart-StartMenu { Get-Process StartMenuExperienceHost -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue }

function Expand([string]$path) { [Environment]::ExpandEnvironmentVariables($path) }

function Get-Winget {
    $path = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\winget.exe'
    if (Test-Path -LiteralPath $path) { return $path }
    $command = Get-Command winget.exe -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    if ($script:apply) {
        try {
            Add-AppxPackage -RegisterByFamilyName -MainPackage 'Microsoft.DesktopAppInstaller_8wekyb3d8bbwe'
            if (Test-Path -LiteralPath $path) { return $path }
        } catch { }
    }
    return $null
}

# Runs a script as the signed-in user without elevation (a one-off scheduled task), for installers and shell
# verbs that refuse to work from an administrator process. Returns the exit code and the script's output.
function Invoke-AsUser([string]$script, [int]$seconds = 900) {
    $user = (Get-CimInstance Win32_ComputerSystem).UserName
    if (-not $user) { throw (T 'Не найден пользователь, вошедший в Windows.' 'No user is signed in to Windows.') }
    $folder = Join-Path $env:FRESHSTART_ROOT 'Profile\Temp'
    New-Item -Path $folder -ItemType Directory -Force | Out-Null
    $name = 'WindowsFreshStart-' + [guid]::NewGuid().ToString('N')
    $log = Join-Path $folder ($name + '.log')
    Set-Content -LiteralPath $log -Value '' -Encoding UTF8
    & "$env:SystemRoot\System32\icacls.exe" $log /grant "${user}:(M)" | Out-Null
    $quotedLog = $log.Replace("'", "''")
    $wrapper = "`$ProgressPreference = 'SilentlyContinue'`n`$output = & {`n$script`n} *>&1`n`$code = `$LASTEXITCODE`n" +
        "`$output | Out-File -LiteralPath '$quotedLog' -Encoding utf8`nexit `$code"
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($wrapper))
    $action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" `
        -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand $encoded"
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Seconds $seconds)
    try {
        Register-ScheduledTask -TaskName $name -Action $action -Principal $principal -Settings $settings -Force | Out-Null
        Start-ScheduledTask -TaskName $name
        $deadline = (Get-Date).AddSeconds($seconds + 30)
        do {
            Start-Sleep -Milliseconds 700
            $task = Get-ScheduledTask -TaskName $name
            $info = Get-ScheduledTaskInfo -TaskName $name
            # 267009 running, 267011 not started yet, 267045 queued
        } while ((Get-Date) -lt $deadline -and ($task.State -in 'Running', 'Queued' -or $info.LastTaskResult -in 267009, 267011, 267045))
        if ($task.State -eq 'Running') { Stop-ScheduledTask -TaskName $name; throw (T 'Действие от имени пользователя не завершилось вовремя.' 'The action run as the signed-in user did not finish in time.') }
        $code = [BitConverter]::ToInt32([BitConverter]::GetBytes([uint32]$info.LastTaskResult), 0)
        $output = @(Get-Content -LiteralPath $log -Encoding UTF8 -ErrorAction SilentlyContinue)
        return [pscustomobject]@{ Code = $code; Output = $output }
    } finally {
        Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $log -Force -ErrorAction SilentlyContinue
    }
}

function Quote([string]$text) { "'" + $text.Replace("'", "''") + "'" }

function Invoke-Winget([string[]]$arguments, [switch]$AsUser) {
    $winget = Get-Winget
    if (-not $winget) { throw (T 'WinGet недоступен. Обновите «Установщик приложений» в Microsoft Store.' 'WinGet is unavailable. Update “App Installer” in Microsoft Store.') }
    if ($AsUser) {
        # User-scope packages (for example portable ones) refuse an administrator context.
        $run = Invoke-AsUser ('& "$env:LOCALAPPDATA\Microsoft\WindowsApps\winget.exe" ' + (($arguments | ForEach-Object { Quote $_ }) -join ' '))
        $output = $run.Output; $code = $run.Code
    } else {
        $output = & $winget @arguments 2>&1
        $code = $LASTEXITCODE
    }
    # 0x8A150061 already installed, 0x8A15002B no newer version
    if ($code -in @(0, -1978335135, -1978335189)) { return 0 }
    # 0x8A150109 / 1641 / 3010 restart needed
    if ($code -in @(-1978334967, 1641, 3010)) { return 20 }
    $details = (@($output | ForEach-Object { "$_".Trim() } | Where-Object { $_ -and $_ -notmatch '^[\s\-\\|/█▒]+$' }) | Select-Object -Last 3) -join ' '
    throw ((T "WinGet вернул код 0x{0:X8}. {1}" "WinGet returned code 0x{0:X8}. {1}") -f $code, $details)
}

function Find-Program($program, [string]$folder) {
    $entry = Installed $program.Name | Select-Object -First 1
    if ($entry) { return $(if ($entry.DisplayIcon) { $entry.DisplayIcon } else { $entry.DisplayName }) }
    if ($program.Appx -and (Packages $program.Appx).Count) { return $program.Appx }
    if ($program.Child -and $folder) {
        $file = Join-Path $folder $program.Child
        if (Test-Path -LiteralPath $file -PathType Leaf) { return $file }
    }
    foreach ($path in @($program.Paths)) {
        if ($path -and (Test-Path -LiteralPath (Expand $path) -PathType Leaf)) { return (Expand $path) }
    }
    if ($program.Command) {
        $command = Get-Command $program.Command -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($command) { return $command.Source }
    }
    return $null
}

# The program file an installed entry shows as its icon. Some entries (Steam) show their uninstaller instead: that is not the program.
$uninstallerName = '(?i)unins|uninstall|setup|installer'
function Icon-Program($entry) {
    $icon = "$($entry.DisplayIcon)".Split(',')[0].Trim('"', ' ')
    if ($icon -like '*.exe' -and (Test-Path -LiteralPath $icon -PathType Leaf) -and (Split-Path $icon -Leaf) -notmatch $uninstallerName) { return $icon }
}

# The EXE of an installed entry: its icon, otherwise what the catalog knows about this program.
function Entry-Program($entry) {
    $file = Icon-Program $entry
    if ($file) { return $file }
    $program = Catalog-Programs | Where-Object { $_.Name -and $entry.DisplayName -match $_.Name } | Select-Object -First 1
    if (-not $program) { return }
    $file = (Locate-Program $program).Launch
    if ($file -like '*.lnk') { $file = (New-Object -ComObject WScript.Shell).CreateShortcut($file).TargetPath }
    if ($file -like '*.exe' -and (Test-Path -LiteralPath $file -PathType Leaf) -and (Split-Path $file -Leaf) -notmatch $uninstallerName) { return $file }
}

# Where an installed program lives and what starts it: a file, a Start-menu shortcut or a Store app ID.
function Locate-Program($program) {
    $folder = ''; $launch = ''
    $package = if ($program.Appx) { Packages $program.Appx | Select-Object -First 1 }
    if ($package) {
        $folder = $package.InstallLocation
        try {
            $app = @((Get-AppxPackageManifest $package).Package.Applications.Application)[0]
            if ($app.Id) { $launch = 'shell:AppsFolder\' + $package.PackageFamilyName + '!' + $app.Id }
        } catch { }
    }
    $entry = if ($program.Name) { Installed $program.Name | Select-Object -First 1 }
    if ($entry -and -not $folder) {
        $icon = "$($entry.DisplayIcon)".Split(',')[0].Trim('"', ' ')
        if ($entry.InstallLocation -and (Test-Path -LiteralPath "$($entry.InstallLocation)".Trim('"'))) { $folder = "$($entry.InstallLocation)".Trim('"') }
        elseif ($icon -and (Test-Path -LiteralPath $icon -PathType Leaf)) { $folder = Split-Path $icon }
        $launch = "$(Icon-Program $entry)"
    }
    if (-not $folder) {
        $file = @($program.Paths | Where-Object { $_ } | ForEach-Object { Expand $_ } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf }) | Select-Object -First 1
        if (-not $file -and $program.Command) { $file = (Get-Command $program.Command -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source }
        if ($file) { $folder = Split-Path $file; $launch = $file }
    }
    if ($folder -and -not $launch -and $program.Child -and (Test-Path -LiteralPath (Join-Path $folder $program.Child))) { $launch = Join-Path $folder $program.Child }
    if (-not $launch -and $program.Name) {
        # Start-menu shortcut named like the program
        $pattern = $program.Name
        $launch = @(Get-ChildItem -LiteralPath "$env:ProgramData\Microsoft\Windows\Start Menu\Programs", "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter *.lnk -ErrorAction SilentlyContinue |
            Where-Object { $_.BaseName -match $pattern -and $_.BaseName -notmatch '(?i)uninstall|удал' } | Select-Object -First 1 -ExpandProperty FullName)
    }
    if ($launch -like '*.lnk' -and -not $package) {
        # The shortcut's target is a better "where is it" than an installer's InstallLocation.
        try {
            $target = (New-Object -ComObject WScript.Shell).CreateShortcut($launch).TargetPath
            if ($target -and (Test-Path -LiteralPath $target -PathType Leaf)) { $folder = Split-Path $target }
        } catch { }
    }
    [ordered]@{ Folder = "$folder"; Launch = "$launch" }
}

# Some installers hand the work over to another process and exit early (Discord does), so the program shows up later.
# Looks again every two seconds until it is there, but no longer than the limit.
function Wait-Program($program, [string]$folder, [int]$seconds = 120) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ($true) {
        foreach ($list in 'arp', 'appx') { $script:cache.Remove($list) }
        $found = Find-Program $program $folder
        if ($found -or (Get-Date) -ge $deadline) { return $found }
        Start-Sleep -Seconds 2
    }
}

# The installer file stays locked while anything started from it still runs. What cannot be deleted even after a minute
# goes to the log, and the app deletes it at its next start.
function Remove-Installer([string]$file, [int]$tries = 30) {
    for ($try = 1; Test-Path -LiteralPath $file; $try++) {
        try { Remove-Item -LiteralPath $file -Force -ErrorAction Stop; return }
        catch {
            if ($try -ge $tries) { [Console]::Error.WriteLine((T 'Временный установщик пока не удалён: ' 'The temporary installer is not deleted yet: ') + $_.Exception.Message); return }
        }
        Start-Sleep -Seconds 2
    }
}

function Install-Program($program, [string]$folder) {
    $found = Find-Program $program $folder
    if ($found) { return (Result 10 $found) }
    $automatic = $program.Download -or $program.Release -or $program.Page -or (($program.Package -or $program.Store) -and (Get-Winget))
    if (-not $automatic) {
        return (Guide $program.Url (T 'Откройте официальную страницу и установите программу.' 'Open the official page and install the program.'))
    }
    if (-not $script:apply) { return (Differs (T "Программа в списке установленных ($($program.Name))" "Program in the installed list ($($program.Name))") (T 'есть' 'present') (T 'нет' 'missing')) }

    if ($program.Download -or $program.Release -or $program.Page) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $download = $program.Download
        if ($program.Page) {
            # Versioned file name: take the current link from the official download page.
            $html = (Invoke-WebRequest -UseBasicParsing -Uri $program.Page -TimeoutSec 60).Content
            $match = [regex]::Match($html, $program.Link)
            if (-not $match.Success) { throw (T "На странице $($program.Page) не найдена ссылка на установщик." "No installer link found on $($program.Page).") }
            $download = $match.Value
        }
        if ($program.Release) {
            # Newest GitHub release of the project, asset picked by name.
            $release = Invoke-RestMethod -UseBasicParsing -Uri "https://api.github.com/repos/$($program.Release)/releases/latest" -Headers @{ 'User-Agent' = 'WindowsFreshStart' } -TimeoutSec 60
            $asset = @($release.assets | Where-Object { $_.name -match $program.Asset }) | Select-Object -First 1
            if (-not $asset) { throw (T "В последнем выпуске $($release.tag_name) нет установщика для Windows x64." "The latest release $($release.tag_name) has no Windows x64 installer.") }
            $download = $asset.browser_download_url
        }
        $extension = if ($program.Extension) { $program.Extension } else { [IO.Path]::GetExtension(([uri]$download).AbsolutePath) }
        $temp = New-Item -Path (Join-Path $env:FRESHSTART_ROOT 'Profile\Temp') -ItemType Directory -Force
        $file = Join-Path $temp.FullName ('installer-' + [guid]::NewGuid().ToString('N') + $extension)
        try {
            Invoke-WebRequest -UseBasicParsing -Uri $download -OutFile $file -TimeoutSec 300
            $signature = Get-AuthenticodeSignature -LiteralPath $file
            # Signer is a pattern for the certificate subject, e.g. 'CN=Discord Inc'.
            if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch $program.Signer) {
                throw (T 'Подпись установщика не прошла проверку. Установка отменена.' 'The installer signature did not pass the check. Installation cancelled.')
            }
            $process = if ($extension -eq '.msi') {
                Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList ('/i "' + $file + '" /qn /norestart') -Wait -PassThru
            } else {
                $arguments = if ($program.Arguments) { $program.Arguments } else { '' }
                if ($arguments) { Start-Process -FilePath $file -ArgumentList $arguments -Wait -PassThru } else { Start-Process -FilePath $file -Wait -PassThru }
            }
            if ($process.ExitCode -in @(1641, 3010)) { return (Result 20) }
            if ($process.ExitCode -ne 0) { throw (T "Установщик завершился с кодом $($process.ExitCode)." "The installer exited with code $($process.ExitCode).") }
            Wait-Program $program $folder | Out-Null
        } finally { Remove-Installer $file }
        return (Result 0)
    }

    $arguments = if ($program.Store) { @('install', '--id', $program.Store, '--source', 'msstore') }
        else { @('install', '--id', $program.Package, '--exact', '--source', 'winget') }
    $arguments += @('--silent', '--accept-source-agreements', '--accept-package-agreements', '--disable-interactivity')
    if ($program.Override) { $arguments += @('--override', $program.Override) }
    if ($program.Scope -eq 'user') {
        $code = Invoke-Winget ($arguments + @('--scope', 'user')) -AsUser
        if ($code -eq 0) { Wait-Program $program $folder | Out-Null }
        return (Result $code)
    }
    if ($program.Child -and $folder -and [IO.Path]::IsPathRooted($folder) -and $folder -notmatch '["\x00-\x1f]' -and
        (Test-Path -LiteralPath ([IO.Path]::GetPathRoot($folder)))) {
        $arguments += @('--location', $folder.TrimEnd('\'))
    }
    $code = Invoke-Winget $arguments
    if ($code -eq 0) { Wait-Program $program $folder | Out-Null }
    return (Result $code)
}

function Split-Command([string]$command) {
    $command = $command.Trim()
    if ($command.StartsWith('"')) {
        $end = $command.IndexOf('"', 1)
        return @($command.Substring(1, $end - 1), $command.Substring($end + 1).Trim())
    }
    $index = $command.ToLowerInvariant().IndexOf('.exe')
    if ($index -lt 0) { return @($command, '') }
    return @($command.Substring(0, $index + 4), $command.Substring($index + 4).Trim())
}

function Uninstall-Entry($entry, [string]$extra = '') {
    if ($entry.WindowsInstaller -eq 1 -or "$($entry.UninstallString)" -match 'msiexec') {
        $code = $entry.PSChildName
        $process = Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList "/x $code /qn /norestart" -Wait -PassThru
    } else {
        $command = if ($entry.QuietUninstallString) { $entry.QuietUninstallString } else { $entry.UninstallString }
        if (-not $command) { throw (T "Нет команды удаления для $($entry.DisplayName)." "No uninstall command for $($entry.DisplayName).") }
        $parts = Split-Command (Expand $command)
        $arguments = ($parts[1] + ' ' + $extra).Trim()
        $process = if ($arguments) { Start-Process -FilePath $parts[0] -ArgumentList $arguments -Wait -PassThru }
            else { Start-Process -FilePath $parts[0] -Wait -PassThru }
    }
    if ($process.ExitCode -in @(1641, 3010)) { return 20 }
    return $process.ExitCode
}

function Lockscreen-Path {
    try {
        $type = [Windows.System.UserProfile.LockScreen, Windows.System.UserProfile, ContentType = WindowsRuntime]
        $uri = $type::OriginalImageFile
        if ($uri -and $uri.IsFile -and -not $uri.IsUnc) { return $uri.LocalPath }
    } catch { }
    return ''
}

function Lockscreen-Thumbnail {
    try {
        Add-Type -AssemblyName System.Runtime.WindowsRuntime, System.Drawing
        $type = [Windows.System.UserProfile.LockScreen, Windows.System.UserProfile, ContentType = WindowsRuntime]
        $stream = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($type::GetImageStream())
        try {
            $source = [Drawing.Image]::FromStream($stream)
            try {
                $ratio = [Math]::Min(1.0, 650.0 / [Math]::Max($source.Width, $source.Height))
                $preview = [Drawing.Bitmap]::new($source, [int]($ratio * $source.Width), [int]($ratio * $source.Height))
                $buffer = [IO.MemoryStream]::new()
                try {
                    $preview.Save($buffer, [Drawing.Imaging.ImageFormat]::Jpeg)
                    return ('jpeg:' + [Convert]::ToBase64String($buffer.ToArray()))
                } finally { $preview.Dispose(); $buffer.Dispose() }
            } finally { $source.Dispose() }
        } finally { $stream.Dispose() }
    } catch { }
    return ''
}

function Await($operation, [type]$type) {
    $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.IsGenericMethodDefinition -and $_.GetParameters().Length -eq 1 -and
        $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    } | Select-Object -First 1
    $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation))
    return $task.GetAwaiter().GetResult()
}

function Set-Lockscreen([string]$path) {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $files = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
    $file = Await ($files::GetFileFromPathAsync($path)) $files
    try {
        $lock = [Windows.System.UserProfile.LockScreen, Windows.System.UserProfile, ContentType = WindowsRuntime]
        $asAction = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq 'AsTask' -and -not $_.IsGenericMethod -and $_.GetParameters().Length -eq 1 -and
            $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction'
        } | Select-Object -First 1
        $asAction.Invoke($null, @($lock::SetImageFileAsync($file))).GetAwaiter().GetResult()
        return $true
    } catch { }
    try {
        $settings = [Windows.System.UserProfile.UserProfilePersonalizationSettings, Windows.System.UserProfile, ContentType = WindowsRuntime]
        if ($settings::IsSupported() -and (Await ($settings::Current.TrySetLockScreenImageAsync($file)) ([bool]))) { return $true }
    } catch { }
    # Last resort: the documented personalization CSP values. Windows shows them as an organisation setting.
    $csp = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP'
    Write-Value $csp 'LockScreenImagePath' $path
    Write-Value $csp 'LockScreenImageUrl' $path
    Write-Value $csp 'LockScreenImageStatus' 1
    return $true
}

function Startup-Entries {
    $sources = @(
        @{ Run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'; Approved = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' },
        @{ Run = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; Approved = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' },
        @{ Run = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; Approved = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32' }
    )
    foreach ($source in $sources) {
        $key = Get-Item -LiteralPath $source.Run -ErrorAction SilentlyContinue
        if (-not $key) { continue }
        foreach ($name in $key.GetValueNames()) {
            if ($name -notmatch $data.Startup.Disable) { continue }
            $state = Read-Value $source.Approved $name
            [pscustomobject]@{ Name = $name; Approved = $source.Approved; Enabled = -not ($state -is [byte[]] -and $state.Length -gt 0 -and ($state[0] -band 1)) }
        }
    }
    $tasks = 'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData'
    foreach ($package in @(Get-ChildItem -LiteralPath $tasks -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -match $data.Startup.Packages })) {
        foreach ($task in @(Get-ChildItem -LiteralPath $package.PSPath -ErrorAction SilentlyContinue)) {
            $state = Read-Value $task.PSPath 'State'
            if ($null -eq $state) { continue }
            [pscustomobject]@{ Name = $task.PSChildName; Task = $task.PSPath; Enabled = $state -eq 2 -or $state -eq 4 }
        }
    }
}

function Startup-Enabled([string]$name) {
    $state = Read-Value 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run' $name
    return -not ($state -is [byte[]] -and $state.Length -gt 0 -and ($state[0] -band 1))
}

function Apps-Folder {
    $shell = New-Object -ComObject Shell.Application
    @($shell.NameSpace('shell:::{4234d49b-0245-4df3-b780-3893943456e1}').Items())
}

function Verb($item, [string]$pattern) {
    @($item.Verbs()) | Where-Object { $_.Name.Replace('&', '') -match $pattern } | Select-Object -First 1
}

# Every program the wizard can install, options of the lists and programs added by the user included.
function Catalog-Programs {
    foreach ($entry in $data.Installers.PSObject.Properties) {
        if ($entry.Value.Options) { $entry.Value.Options.PSObject.Properties | ForEach-Object { $_.Value } } else { $entry.Value }
    }
    # The graphics driver step (I23) picks its program by the hardware.
    foreach ($name in '^NVIDIA App', 'Intel.*(Driver.*Support Assistant|DSA)', '^AMD Software') { [pscustomobject]@{ Name = $name } }
}

# Folders that belong to one installed program. Shared ones (Program Files, AppData, Windows...) say nothing about whose file it is.
function Program-Folders($program) {
    if (-not $program.Name) { return }
    $shared = @($env:ProgramFiles, $programFiles86, $env:ProgramData, $env:LOCALAPPDATA, "$env:LOCALAPPDATA\Programs", $env:APPDATA, $env:USERPROFILE) |
        Where-Object { $_ } | ForEach-Object { $_.TrimEnd('\') }
    $folders = foreach ($entry in @(Installed $program.Name)) {
        "$($entry.InstallLocation)".Trim('"', ' ')
        $icon = "$($entry.DisplayIcon)".Split(',')[0].Trim('"', ' ')
        if ($icon -match '^[a-z]:\\.+\\') { [IO.Path]::GetDirectoryName($icon) }
    }
    @($folders | Where-Object { $_ -match '^[a-z]:\\.' } | ForEach-Object { $_.TrimEnd('\') } |
        Where-Object { $_ -notin $shared -and -not "$_\".StartsWith("$env:SystemRoot\", [StringComparison]::OrdinalIgnoreCase) } | Select-Object -Unique)
}

# Whether a Start entry is one of these programs. Its name there may differ from the installed list ("Telegram" and
# "Telegram Desktop"), so besides the names this compares the Store package and the file the entry starts.
function From-Catalog($item, $programs) {
    $target = "$($item.ExtendedProperty('System.Link.TargetParsingPath'))"
    foreach ($program in $programs) {
        if ($program.StartName -and $item.Name -match $program.StartName) { return $true }
        if ($program.Name -and $item.Name -match $program.Name) { return $true }
        if ($program.Appx -and "$($item.Path)" -like ($program.Appx + '_*!*')) { return $true }
        if (-not $target) { continue }
        if (@($program.Paths | Where-Object { $_ -and (Expand $_) -eq $target }).Count) { return $true }
        foreach ($folder in Program-Folders $program) {
            if ($target.StartsWith("$folder\", [StringComparison]::OrdinalIgnoreCase)) { return $true }
        }
    }
    return $false
}

# ── Pins in Start ──
# Windows has no command that adds one pin, but it can export the whole list and take a whole list back (the policy
# ConfigureStartPins, Windows 11 24H2 and newer). So the list is read, changed and handed back. The policy is there only
# for those seconds: afterwards the pins belong to the user again.
$pinPolicy = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Explorer'

function Read-StartPins([int]$seconds = 20) {
    $folder = Join-Path $env:FRESHSTART_ROOT 'Profile\Temp'
    New-Item -Path $folder -ItemType Directory -Force | Out-Null
    $file = Join-Path $folder ('start-pins-' + [guid]::NewGuid().ToString('N') + '.json')
    $clock = [Diagnostics.Stopwatch]::StartNew(); $started = $false
    try {
        while ($true) {
            # The export asks the running Start menu, which needs a moment after a restart.
            try {
                Export-StartLayout -Path $file -ErrorAction Stop
                $list = ([IO.File]::ReadAllText($file) | ConvertFrom-Json).pinnedList
                return , @($list | Where-Object { $_ })
            } catch { $reason = $_.Exception.Message }
            if ($clock.Elapsed.TotalSeconds -ge $seconds) { throw ((T 'Windows не отдала список закреплённого в «Пуске»: ' 'Windows did not give the list of Start pins: ') + $reason) }
            if (-not $started -and $clock.Elapsed.TotalSeconds -ge 8) {
                $started = $true
                Start-Process explorer.exe 'shell:AppsFolder\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy!App'
            }
            Start-Sleep -Milliseconds 500
        }
    } finally { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
}

function Pin-Key($pin) {
    $property = @($pin.PSObject.Properties)[0]
    if ($property.Name -eq 'secondaryTile') { return 'secondaryTile:' + $property.Value.tileId }
    return ($property.Name + ':' + (Expand "$($property.Value)")).ToLowerInvariant()
}

# Hands a whole list to Start and returns the list Start has afterwards.
function Write-StartPins($pins, $before) {
    foreach ($name in 'ConfigureStartPins', 'ConfigureStartPinsJSON') {
        if ($null -ne (Read-Value $pinPolicy $name)) { throw (T 'Закреплениями в «Пуске» управляет организация.' 'Start pins are managed by your organization.') }
    }
    # The previous list stays next to the app, in case the user wants it back.
    $saved = Join-Path $env:FRESHSTART_ROOT 'Profile\Start pins'
    New-Item -Path $saved -ItemType Directory -Force | Out-Null
    ConvertTo-Json -InputObject ([ordered]@{ pinnedList = @($before) }) -Depth 9 | Set-Content -LiteralPath (Join-Path $saved ((Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.json')) -Encoding UTF8
    # Start skips a list it has already taken once; the stamp makes every list new.
    $json = ConvertTo-Json -InputObject ([ordered]@{ applyOnce = $true; stamp = [guid]::NewGuid().ToString('N'); pinnedList = @($pins) }) -Depth 9 -Compress
    $wanted = (@($pins | ForEach-Object { Pin-Key $_ }) | Sort-Object) -join '|'
    $had = Test-Path -LiteralPath $pinPolicy
    try {
        Write-Value $pinPolicy 'ConfigureStartPinsJSON' $json
        Write-Value $pinPolicy 'ConfigureStartPins' 1
        Restart-StartMenu
        $clock = [Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep -Milliseconds 700
            $now = Read-StartPins 30
        } while (((@($now | ForEach-Object { Pin-Key $_ }) | Sort-Object) -join '|') -ne $wanted -and $clock.Elapsed.TotalSeconds -lt 15)
    } finally {
        foreach ($name in 'ConfigureStartPins', 'ConfigureStartPinsJSON') { Remove-ItemProperty -LiteralPath $pinPolicy -Name $name -ErrorAction SilentlyContinue }
        if (-not $had) { Remove-Item -LiteralPath $pinPolicy -ErrorAction SilentlyContinue }
    }
    # Only what is left without the policy, after Start has read its own list again, counts as done.
    Restart-StartMenu
    Start-Sleep -Milliseconds 700
    $now = Read-StartPins 30
    $kept = @($now | ForEach-Object { Pin-Key $_ }); $old = @($before | ForEach-Object { Pin-Key $_ })
    $items = Apps-Folder
    $lost = @($pins | Where-Object { (Pin-Key $_) -in $old -and (Pin-Key $_) -notin $kept } | ForEach-Object { Pin-App $_ $items } | Where-Object { $_ })
    if ($lost.Count) { throw ((T 'Из «Пуска» пропали закрепления: {0}. Прежний список сохранён в папке {1}' 'Some pins are gone from Start: {0}. The previous list is saved in {1}') -f (($lost | ForEach-Object Name) -join ', '), $saved) }
    return , @($now)
}

# Why the list must not be handed back, or nothing. Handing back a list with gaps would lose the user's pins.
function Pin-Problem($pins, $items) {
    $odd = @($pins | Where-Object { @($_.PSObject.Properties)[0].Name -notin 'packagedAppId', 'desktopAppId', 'desktopAppLink', 'secondaryTile' })
    # Every app Windows calls pinned must be in the list.
    $apps = @($pins | ForEach-Object { Pin-App $_ $items })
    $lost = @($items | Where-Object { Verb $_ '^(Открепить от меню|Открепить от начального|Unpin from Start)' } | Where-Object {
        $target = "$($_.ExtendedProperty('System.Link.TargetParsingPath'))"
        $_.Name -notin $apps.Name -and -not ($target -and $target -in @($apps | ForEach-Object { "$($_.ExtendedProperty('System.Link.TargetParsingPath'))" }))
    })
    if ($odd.Count -or $lost.Count) {
        return (T 'В «Пуске» есть папки или закрепления, которые Windows не отдаёт списком. Чтобы не потерять их, закрепления оставлены как есть.' 'Start has folders or pins that Windows does not export. To keep them, the pins were left as they are.')
    }
}

# Shortcuts in the Start menu that start something: no uninstallers, help files or autostart entries.
function Start-Links {
    Cached 'links' {
        $shell = New-Object -ComObject WScript.Shell
        Get-ChildItem -LiteralPath "$env:ProgramData\Microsoft\Windows\Start Menu\Programs", "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter *.lnk -ErrorAction SilentlyContinue |
            Where-Object { $_.BaseName -notmatch '(?i)uninstall|удал|деинстал' -and $_.FullName -notlike '*\Programs\Startup\*' } | ForEach-Object {
                $link = $shell.CreateShortcut($_.FullName)
                if ($link.TargetPath -notmatch '(?i)\.(chm|hlp|txt|html?|pdf|url)$') { [pscustomobject]@{ File = $_.FullName; Name = $_.BaseName; Target = $link.TargetPath; Arguments = $link.Arguments } }
            }
    }
}

# The pin of an installed program as Start writes it, or nothing when the program is not in the Start menu.
function Program-Pin($program) {
    $package = if ($program.Appx) { Packages $program.Appx | Select-Object -First 1 }
    if ($package) {
        $app = @((Get-AppxPackageManifest $package).Package.Applications.Application)[0]
        if ($app.Id) { return [pscustomobject]@{ packagedAppId = $package.PackageFamilyName + '!' + $app.Id } }
    }
    $links = @(Start-Links | Sort-Object { $_.Name.Length })
    $found = $null
    foreach ($name in @($program.StartName, $program.Name) | Where-Object { $_ }) {
        if (-not $found) { $found = $links | Where-Object { $_.Name -match $name } | Select-Object -First 1 }
    }
    if (-not $found -and $program.Name) {
        # Called differently in Start: recognised by the file it starts, then by the program's folder.
        $file = Installed $program.Name | ForEach-Object { Icon-Program $_ } | Select-Object -First 1
        if ($file) { $found = $links | Where-Object { $_.Target -eq $file } | Select-Object -First 1 }
        foreach ($folder in Program-Folders $program) {
            if (-not $found) { $found = $links | Where-Object { $_.Target.StartsWith("$folder\", [StringComparison]::OrdinalIgnoreCase) -and (Split-Path $_.Target -Leaf) -notmatch $uninstallerName } | Select-Object -First 1 }
        }
    }
    if ($found) { return [pscustomobject]@{ desktopAppLink = $found.File.Replace($env:ProgramData, '%ALLUSERSPROFILE%').Replace($env:APPDATA, '%APPDATA%') } }
}

# The same program may have two shortcuts (for all users and for this one), so what they start counts too.
function Is-Pinned($pin, $pins) {
    $key = Pin-Key $pin
    if (@($pins | Where-Object { (Pin-Key $_) -eq $key }).Count) { return $true }
    if (-not $pin.desktopAppLink) { return $false }
    $links = Start-Links
    $own = $links | Where-Object { $_.File -eq (Expand $pin.desktopAppLink) } | Select-Object -First 1
    if (-not $own -or -not $own.Target) { return $false }
    foreach ($other in @($pins | Where-Object { $_.desktopAppLink })) {
        $path = Expand $other.desktopAppLink
        if (@($links | Where-Object { $_.File -eq $path -and $_.Target -eq $own.Target -and $_.Arguments -eq $own.Arguments }).Count) { return $true }
    }
    return $false
}

# What a pin stands for: its name in Start, app ID and file. Nothing when the app is gone (Start does not show such a pin).
function Pin-App($pin, $items) {
    $id = if ($pin.packagedAppId) { $pin.packagedAppId } else { $pin.desktopAppId }
    if ($id) { return ($items | Where-Object { $_.Path -eq $id } | Select-Object -First 1) }
    if (-not $pin.desktopAppLink) { return }
    $file = Expand $pin.desktopAppLink
    if (-not (Test-Path -LiteralPath $file)) { return }
    $target = (New-Object -ComObject WScript.Shell).CreateShortcut($file).TargetPath
    $name = (New-Object -ComObject Shell.Application).NameSpace((Split-Path $file)).ParseName((Split-Path $file -Leaf)).Name   # as Start shows it, translated
    [pscustomobject]@{ Name = ($name -replace '\.lnk$'); Path = ''; Target = $target } |
        Add-Member -MemberType ScriptMethod -Name ExtendedProperty -Value { param($key) $this.Target } -PassThru
}

# Extra: pinned, but neither a standard app nor from the catalog. Missing: standard apps that are not pinned.
function Pin-State($pins, $items) {
    $programs = @(Catalog-Programs)
    $names = @(); $extra = @(); $keep = @()
    foreach ($pin in $pins) {
        $app = Pin-App $pin $items
        if ($app) { $names += $app.Name }
        if ($app -and $app.Name -notmatch $data.Pins.Keep -and -not (From-Catalog $app $programs)) { $extra += $app.Name } else { $keep += $pin }
    }
    $missing = @(); $add = @()
    foreach ($pattern in $data.Pins.Want) {
        if (@($names | Where-Object { $_ -match "^($pattern)$" }).Count) { continue }
        $present = $items | Where-Object { $_.Name -match "^($pattern)$" -and $_.Path -match '^[^\\]+_[a-z0-9]{13}!' } | Select-Object -First 1
        if ($present) { $missing += $present.Name; $add += [pscustomobject]@{ packagedAppId = $present.Path } }
    }
    [pscustomobject]@{ Extra = $extra; Missing = $missing; Pins = @($keep) + @($add) }
}

function Pin-Summary($extra, $missing) {
    (@(
        if (@($missing).Count) { (T 'Закрепить: ' 'Pin: ') + (@($missing) -join ', ') + '.' }
        if (@($extra).Count) { (T 'Открепить: ' 'Unpin: ') + (@($extra) -join ', ') + '.' }
    ) -join ' ')
}

# ── Microsoft Edge that Windows does not let go ──
function Edge-Folders {
    [Environment]::GetFolderPath('CommonPrograms'); [Environment]::GetFolderPath('Programs'); [Environment]::GetFolderPath('CommonDesktopDirectory'); [Environment]::GetFolderPath('Desktop')
    "$env:APPDATA\Microsoft\Internet Explorer\Quick Launch"; "$env:APPDATA\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"
}

function Edge-Shortcuts { @(Edge-Folders | Where-Object { $_ } | ForEach-Object { Join-Path $_ 'Microsoft Edge.lnk' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -Unique) }

function Edge-Hidden($edge) { return ($edge.SystemComponent -eq 1 -and @(Edge-Shortcuts).Count -eq 0) }

# Takes Edge out of sight: no shortcuts, not in "Installed apps". Its files stay, and the shortcuts are kept in Profile\Edge.
function Hide-Edge($edge) {
    $kept = Join-Path $env:FRESHSTART_ROOT 'Profile\Edge'
    New-Item -Path $kept -ItemType Directory -Force | Out-Null
    $item = Apps-Folder | Where-Object { $_.Name -eq 'Microsoft Edge' } | Select-Object -First 1
    $verb = if ($item) { Verb $item '^(Открепить от панели задач|Unpin from taskbar)' }
    if ($verb) { try { $verb.DoIt() } catch { } }
    foreach ($file in @(Edge-Shortcuts)) {
        Copy-Item -LiteralPath $file -Destination (Join-Path $kept 'Microsoft Edge.lnk') -Force
        Remove-Item -LiteralPath $file -Force
    }
    Write-Value $edge.PSPath 'SystemComponent' 1
}

# "Settings" of an installer: after installation, folders from the step's fields are written into the program's
# JSON settings files. Without "Property" the file holds just the path as a JSON string, otherwise { Property: path }.
# Example: Unity Hub keeps the editor folder in secondaryInstallPath.json and the projects folder in projectDir.json.
# The value is the wizard's fields as a JSON object. Returns $true when every file already matches.
# Settings files in INI form ("[Section]" and "Key=Value" lines), as qBittorrent keeps them.
function Ini-Get([string]$file, [string]$section, [string]$key) {
    if (-not (Test-Path -LiteralPath $file)) { return $null }
    $inside = $false
    foreach ($line in [IO.File]::ReadAllLines($file)) {
        if ($line -match '^\s*\[(.+)\]\s*$') { $inside = $Matches[1] -eq $section; continue }
        if ($inside -and $line.StartsWith("$key=")) { return $line.Substring($key.Length + 1) }
    }
    return $null
}

function Ini-Set([string]$file, [string]$section, [string]$key, [string]$value) {
    $lines = New-Object System.Collections.Generic.List[string]
    if (Test-Path -LiteralPath $file) { $lines.AddRange([string[]][IO.File]::ReadAllLines($file)) }
    $start = -1; $end = $lines.Count
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^\s*\[(.+)\]\s*$') {
            if ($start -ge 0) { $end = $i; break }
            if ($Matches[1] -eq $section) { $start = $i }
        }
    }
    if ($start -lt 0) {
        if ($lines.Count -and $lines[$lines.Count - 1].Trim()) { $lines.Add('') }
        $lines.Add("[$section]"); $lines.Add("$key=$value")
    } else {
        $found = $false
        for ($i = $start + 1; $i -lt $end; $i++) { if ($lines[$i].StartsWith("$key=")) { $lines[$i] = "$key=$value"; $found = $true; break } }
        if (-not $found) {
            $at = $end
            while ($at -gt $start + 1 -and -not $lines[$at - 1].Trim()) { $at-- }
            $lines.Insert($at, "$key=$value")
        }
    }
    [IO.File]::WriteAllLines($file, $lines.ToArray(), (New-Object Text.UTF8Encoding($false)))
}

function Program-Settings(
$program, [string]$value, [bool]$write) {
    $fields = $null
    try { $fields = $value | ConvertFrom-Json } catch { }
    $same = $true
    foreach ($setting in @($program.Settings)) {
        $path = if ($fields) { "$($fields.($setting.Field))".Trim().TrimEnd('\') } else { '' }
        if (-not $path) { continue }
        $path = Expand $path
        $file = Expand $setting.File
        $current = ''
        if ($setting.Section) { $current = "$(Ini-Get $file $setting.Section $setting.Key)".Replace('/', '\') }
        else {
            try {
                $json = Get-Content -LiteralPath $file -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json
                $current = if ($setting.Property) { [string]$json.($setting.Property) } else { [string]$json }
            } catch { }
        }
        if ($current.TrimEnd('\') -eq $path -and (Test-Path -LiteralPath $path -PathType Container)) { continue }
        $same = $false
        if (-not $write) { continue }
        if (-not [IO.Path]::IsPathRooted($path) -or -not (Test-Path -LiteralPath ([IO.Path]::GetPathRoot($path)))) { throw (T "Папка «$path» недоступна: такого диска нет." "Folder “$path” is unavailable: there is no such drive.") }
        New-Item -Path $path -ItemType Directory -Force | Out-Null
        New-Item -Path (Split-Path $file) -ItemType Directory -Force | Out-Null
        if ($setting.Section) {
            # The program rewrites its settings file when it closes, so it must not be running now.
            if ($setting.Process -and (Get-Process -Name $setting.Process -ErrorAction SilentlyContinue)) {
                throw (T "Закройте $($setting.Process), чтобы мастер мог сохранить папку загрузок, и примените снова." "Close $($setting.Process) so the app can save the download folder, then apply again.")
            }
            Ini-Set $file $setting.Section $setting.Key $path.Replace('\', '/')
            continue
        }
        $text = if ($setting.Property) { ConvertTo-Json -Compress -InputObject ([ordered]@{ $setting.Property = $path }) } else { ConvertTo-Json -InputObject $path }
        [IO.File]::WriteAllText($file, $text, (New-Object Text.UTF8Encoding($false)))
    }
    return $same
}

function Invoke-Step([string]$id, [string]$value) {
    if ($script:action -eq 'locate') {
        # For the right-click menu of an installed program: { Folder, Launch }.
        $program = if ($data.Installers.$id.Options) {
            $data.Installers.$id.Options.PSObject.Properties[$value].Value
        } elseif ($id -eq 'I23') {
            if ($value -match 'NVIDIA') { [pscustomobject]@{ Name = '^NVIDIA App' } }
            elseif ($value -match 'Intel') { [pscustomobject]@{ Name = 'Intel.*(Driver.*Support Assistant|DSA)' } }
            elseif ($value -match 'AMD|Radeon') { [pscustomobject]@{ Name = '^AMD Software' } }
        } else { $data.Installers.$id }
        if (-not $program) { return (Result 11) }
        $place = Locate-Program $program
        if (-not $place.Folder -and -not $place.Launch) { return (Result 11) }
        return (Result 0 (ConvertTo-Json -InputObject $place -Compress))
    }
    # Steps that may not concern this PC at all (Recall) look at the version themselves, further down.
    if ($id -ne 'P16') {
        $old = Too-Old $id
        if ($old) { return $old }
    }
    if ($data.Installers.$id.Settings) {
        # Install as usual; once the program is there, its settings get the folders from the step's fields.
        $program = $data.Installers.$id
        $result = Install-Program $program ''
        if ($result.Code -eq 10) {
            if (Program-Settings $program $value $script:apply) { return $result }
            return (Differs (T 'Папки программы' 'Program folders') (T 'как в полях пункта' 'as in the step''s fields') (T 'другие' 'different'))
        }
        if ($result.Code -eq 0 -and $script:apply) { Program-Settings $program $value $true | Out-Null }
        return $result
    }
    if ($id -eq 'F10' -and $script:action -eq 'disable-rdp') {
        if ($env:SESSIONNAME -notmatch '^Console$') { return (Blocked (T 'Отключать входящий RDP можно только за самим компьютером, не из удалённого сеанса.' 'Incoming RDP can be turned off only at the computer itself, not from a remote session.')) }
        if (@(Installed '^RustDesk').Count -eq 0) { return (Blocked (T 'RustDesk не установлен, поэтому RDP оставлен включённым.' 'RustDesk is not installed, so RDP was left on.')) }
        $key = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
        if ((Read-Value $key 'fDenyTSConnections') -eq 1) { return (Result 10) }
        Write-Value $key 'fDenyTSConnections' 1
        return (Result 13)
    }

    $rule = $data.Registry.$id
    if ($rule -is [pscustomobject]) {
        # Rules per dropdown option: { "Тёмная": [...], "Светлая": [...] }
        $rule = $rule.PSObject.Properties[$value].Value
        if ($null -eq $rule) { throw (T 'Выберите вариант из списка.' 'Choose an option from the list.') }
    }
    $names = $data.Appx.$id
    $feature = $data.Features.$id

    switch ($id) {
        'U22' {
            # The same policy may be set for the whole computer; then it wins and the per-user switch changes nothing.
            $machine = Read-Value 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer' 'NoStartMenuMorePrograms'
            if ($null -ne $machine) {
                if (($machine -ne 0) -eq ($value -eq 'Откл')) { return (Result 10) }
                return (Blocked (T 'Этот список задан политикой для всего компьютера, поэтому изменить его для пользователя нельзя.' 'This list is set by a policy for the whole computer, so it cannot be changed for one user.'))
            }
            $result = Registry-Rule $rule
            if ($script:apply -and $result.Code -eq 0) { Restart-StartMenu }
            return $result
        }
        { $_ -in $StartFolders.Keys } {
            # The folders next to the power button: VisiblePlaces lists them as 16-byte ids, in any order.
            $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Start'
            # An empty value means every button is off. No value at all is a new account: Windows 11 shows none of them then,
            # and does not create the value by itself.
            $places = Read-Value $key 'VisiblePlaces'
            if ($null -eq $places) { $places = [byte[]]@() }
            if ($places -isnot [byte[]]) { throw (T 'Не удалось прочитать список кнопок рядом с кнопкой питания (VisiblePlaces).' 'Could not read the list of buttons next to the power button (VisiblePlaces).') }
            $wanted = $value -eq 'Вкл'
            $ids = @(for ($i = 0; $i + 16 -le $places.Length; $i += 16) { [BitConverter]::ToString($places, $i, 16) })
            $mine = [BitConverter]::ToString([byte[]]$StartFolders[$id])
            if (($ids -contains $mine) -eq $wanted) { return (Result 10) }
            if (-not $script:apply) { return (Differs (T 'Кнопка рядом с кнопкой питания' 'Button next to the power button') (On-Off $wanted) (On-Off (-not $wanted))) }
            $ids = @($ids | Where-Object { $_ -ne $mine })
            if ($wanted) { $ids += $mine }
            $bytes = [byte[]]@($ids | ForEach-Object { $_ -split '-' | ForEach-Object { [Convert]::ToByte($_, 16) } })
            Write-Value $key 'VisiblePlaces' $bytes
            Restart-StartMenu
            return (Result 0)
        }
        'U05' {
            $result = Registry-Rule $rule
            if ($script:apply) { try { Write-Value 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' 'TaskbarDa' ([int]($value -eq 'Вкл')) } catch { } }
            return $result
        }
        'U06' {
            $result = Registry-Rule $rule
            if ($script:apply) {
                try {
                    $store = Apps-Folder | Where-Object { $_.Name -eq 'Microsoft Store' } | Select-Object -First 1
                    $verb = if ($store) { Verb $store '(Открепить от панели|Unpin from taskbar)' }
                    if ($verb) { $verb.DoIt() }
                } catch { }
            }
            return $result
        }
        { $_ -in @('S05', 'S06') } {
            if (@(Installed '^Microsoft Edge$').Count -eq 0) { return (Result 11) }
            return (Registry-Rule $rule)
        }
        'A07' {
            # Without the Game Bar, Windows still opens ms-gamingoverlay: when a game starts (game capture),
            # and on the controller's Xbox button. With nothing to open it, it asks to look in the Store. Turn those off too.
            $flags = Registry-Rule @(@('HKCU:\System\GameConfigStore', 'GameDVR_Enabled', 0, 1),
                @('HKCU:\Software\Microsoft\Windows\CurrentVersion\GameDVR', 'AppCaptureEnabled', 0, 1),
                @('HKCU:\Software\Microsoft\GameBar', 'UseNexusForGameBarEnabled', 0, 1))
            $present = @($names | ForEach-Object { Packages $_ } | Where-Object { -not $_.NonRemovable })
            if ($present.Count -eq 0) { return $flags }
        }
        'S27' {
            if ((Packages 'Microsoft.XboxGamingOverlay').Count -eq 0) { return (Result 11) }
            $on = [int]($value -eq 'Вкл')
            return (Registry-Rule @(@('HKCU:\System\GameConfigStore', 'GameDVR_Enabled', $on),
                @('HKCU:\Software\Microsoft\Windows\CurrentVersion\GameDVR', 'HistoricalCaptureEnabled', $on)))
        }
        'P16' {
            $recall = Get-WindowsOptionalFeature -Online -FeatureName 'Recall' -ErrorAction SilentlyContinue
            if (-not $recall) { return (Result 11) }
            $old = Too-Old $id
            if ($old) { return $old }
            return (Registry-Rule $rule)
        }
        'D19' {
            # Tabs exist only in the Store version of Notepad.
            if ((Packages 'Microsoft.WindowsNotepad').Count -eq 0) { return (Result 11) }
        }
    }
    if ($null -ne $rule) { return (Registry-Rule $rule) }

    if ($names) {
        $found = @($names | ForEach-Object { Packages $_ })
        $packages = @($found | Where-Object { -not $_.NonRemovable })
        $classic = if ($id -eq 'A13') { @(Installed '^Microsoft Teams|^Teams Machine-Wide Installer') } else { @() }
        if ($packages.Count -eq 0 -and $classic.Count -eq 0) {
            if ($found.Count) { return (Blocked (T 'Windows помечает этот пакет как системный и не разрешает его удалить.' 'Windows marks this package as part of the system and does not allow removing it.')) }
            return (Result 11)
        }
        if (-not $script:apply) { return (Result 0) }
        foreach ($package in $packages) {
            try { Remove-AppxPackage -Package $package.PackageFullName }
            catch { if ($names.Count -eq 1) { throw } }
        }
        foreach ($entry in $classic) { Uninstall-Entry $entry | Out-Null }
        $script:cache.Clear()
        $left = @($names | ForEach-Object { Packages $_ } | Where-Object { -not $_.NonRemovable })
        if ($left.Count) { throw ((T 'Не удалось удалить: ' 'Could not remove: ') + (($left | ForEach-Object Name) -join ', ')) }
        return (Result 13)
    }

    if ($feature) {
        if ($feature.Capability) {
            $matched = @(Cached 'capabilities' { Get-WindowsCapability -Online } | Where-Object { $_.Name -like $feature.Capability -and $_.State -eq 'Installed' })
            if (-not $matched) { return (Result 11) }
            if (-not $script:apply) { return (Result 0) }
            $restart = $false
            foreach ($item in $matched) { if ((Remove-WindowsCapability -Online -Name $item.Name).RestartNeeded) { $restart = $true } }
            if ($restart) { return (Result 20) }
            return (Result 13)
        }
        $item = Cached "feature:$($feature.Feature)" { Get-WindowsOptionalFeature -Online -FeatureName $feature.Feature -ErrorAction SilentlyContinue }
        $item = @($item) | Select-Object -First 1
        if (-not $item -or $item.State -eq 'Disabled') { return (Result 11) }
        if ($item.State -eq 'DisablePending') { return (Result 20) }
        if (-not $script:apply) { return (Result 0) }
        if ((Disable-WindowsOptionalFeature -Online -FeatureName $feature.Feature -NoRestart).RestartNeeded) { return (Result 20) }
        return (Result 13)
    }

    # A step with a list of programs (browser, archiver...): each option of the list has its own installer under "Options".
    if ($data.Installers.$id.Options) {
        $program = $data.Installers.$id.Options.PSObject.Properties[$value]
        if (-not $program) { throw (T 'Выберите программу из списка.' 'Choose a program from the list.') }
        return (Install-Program $program.Value '')
    }
    $program = $data.Installers.$id
    if ($program) { return (Install-Program $program $value) }

    switch ($id) {
        'I23' {
            if ($value -match 'NVIDIA') {
                return (Install-Program ([pscustomobject]@{
                    Name = '^NVIDIA App'; Url = 'https://www.nvidia.com/en-us/software/nvidia-app/'; Signer = 'NVIDIA Corporation'
                    Download = 'https://us.download.nvidia.com/nvapp/client/11.0.9.585/x64/NVIDIA_app_v11.0.9.585_x64.exe'
                    Arguments = '-s'
                }) '')
            }
            if ($value -match 'Intel') {
                return (Install-Program ([pscustomobject]@{ Name = 'Intel.*(Driver.*Support Assistant|DSA)'; Package = 'Intel.IntelDriverAndSupportAssistant'; Url = 'https://www.intel.com/content/www/us/en/support/detect.html' }) '')
            }
            if ($value -match 'AMD|Radeon') {
                if (@(Installed '^AMD Software').Count) { return (Result 10) }
                return (Guide 'https://www.amd.com/en/support/download/drivers.html' (T 'AMD не публикует установщик, который можно поставить без браузера. Скачайте «AMD Software: Adrenalin Edition» на официальной странице.' 'AMD does not publish an installer that works without a browser. Download “AMD Software: Adrenalin Edition” from the official page.'))
            }
            return (Result 11)
        }
        'D21' {
            # Display language of Windows: one of the language packs installed on this PC.
            $installed = @(try { foreach ($language in (Get-InstalledLanguage)) { if ("$($language.LanguagePacks)" -match 'LpCab|LXP') { "$($language.LanguageId)" } } } catch { })
            if (-not $installed) { $installed = @((Get-CimInstance Win32_OperatingSystem).MUILanguages) }
            $override = Get-WinUILanguageOverride
            # The language Windows shows to this user now (the PowerShell host may report another one).
            Add-Type -Namespace WindowsFreshStart -Name UiLanguage -MemberDefinition '[DllImport("kernel32.dll")] public static extern ushort GetUserDefaultUILanguage();'
            $shown = [Globalization.CultureInfo]::GetCultureInfo([int][WindowsFreshStart.UiLanguage]::GetUserDefaultUILanguage()).Name
            if ($script:action -eq 'options') {
                $choices = foreach ($tag in $installed) {
                    $culture = [Globalization.CultureInfo]::GetCultureInfo($tag)
                    $name = $culture.TextInfo.ToTitleCase($culture.NativeName)
                    [pscustomobject]@{ Id = $tag; Name = $name; Current = $tag -eq $shown }
                }
                return (Result 0 (ConvertTo-Json -InputObject @($choices) -Compress))
            }
            if (-not $value) { return (Result 10) }   # nothing picked yet: the list is still loading
            if ($value -notin $installed) { throw (T 'Этого языка нет на компьютере. Сначала установите его в «Параметры» → «Время и язык».' 'This language is not installed. Install it first in Settings → Time & language.') }
            if ($shown -eq $value -and (-not $override -or $override.Name -eq $value)) { return (Result 10) }
            if ($override -and $override.Name -eq $value) { return (Result 20) }   # set, shown after the next sign-in
            if (-not $script:apply) { return (Result 0) }
            Set-WinUILanguageOverride -Language $value
            return (Result 20)
        }
        'D07' {
            $languages = Get-WinUserLanguageList
            if ($script:action -eq 'options') {
                $choices = foreach ($language in $languages) {
                    foreach ($tip in $language.InputMethodTips) {
                        [pscustomobject]@{ Id = $tip; Name = "$($language.LocalizedName) ($tip)"; English = $language.LanguageTag -like 'en-*' }
                    }
                }
                return (Result 0 (ConvertTo-Json -InputObject @($choices) -Compress))
            }
            if ($value -notmatch '^[0-9a-f]{4}:[0-9a-f]{8}$') { throw (T 'Выберите раскладку из списка.' 'Choose a layout from the list.') }
            if ((Get-WinDefaultInputMethodOverride).InputMethodTip -eq $value) { return (Result 10) }
            if ($script:apply) {
                if ($value -notin @($languages | ForEach-Object InputMethodTips)) {
                    if ($value -ne '0409:00000409') { throw (T 'Эта раскладка больше не установлена.' 'This layout is no longer installed.') }
                    $english = $languages | Where-Object LanguageTag -eq 'en-US' | Select-Object -First 1
                    if ($english) { $english.InputMethodTips.Add($value) } else { $languages.Add((New-WinUserLanguageList -Language 'en-US')[0]) }
                    Set-WinUserLanguageList -LanguageList $languages -Force
                }
                Set-WinDefaultInputMethodOverride -InputTip $value
            }
            return (Differs (T 'Раскладка по умолчанию' 'Default layout') $value (Get-WinDefaultInputMethodOverride).InputMethodTip)
        }
        'D08' {
            if ((Get-TimeZone).Id -eq $value) { return (Result 10) }
            $zone = Get-TimeZone -Id $value
            if ($script:apply) { Set-TimeZone -InputObject $zone }
            return (Differs (T 'Часовой пояс' 'Time zone') $value (Get-TimeZone).Id)
        }
        'E15' {
            # The Downloads folder as Windows knows it (Explorer, browsers, "Save as"). Files already there are not moved.
            Add-Type -Namespace WindowsFreshStart -Name KnownFolder -MemberDefinition @'
[DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
[DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHSetKnownFolderPath(ref Guid id, uint flags, IntPtr token, string path);
'@
            $downloads = [Guid]'374DE290-123F-4565-9164-39C4925E467B'
            $path = (Expand "$value").Trim().TrimEnd('\')
            if (-not $path -or -not [IO.Path]::IsPathRooted($path) -or -not (Test-Path -LiteralPath ([IO.Path]::GetPathRoot($path)))) {
                throw (T "Папка «$path» недоступна: такого диска нет." "Folder “$path” is unavailable: there is no such drive.")
            }
            $pointer = [IntPtr]::Zero
            $current = ''
            if ([WindowsFreshStart.KnownFolder]::SHGetKnownFolderPath([ref]$downloads, 0, [IntPtr]::Zero, [ref]$pointer) -eq 0) {
                $current = [Runtime.InteropServices.Marshal]::PtrToStringUni($pointer)
                [Runtime.InteropServices.Marshal]::FreeCoTaskMem($pointer)
            }
            if ($current.TrimEnd('\') -eq $path) { return (Result 10) }
            if (-not $script:apply) { return (Result 0) }
            New-Item -Path $path -ItemType Directory -Force | Out-Null
            $code = [WindowsFreshStart.KnownFolder]::SHSetKnownFolderPath([ref]$downloads, 0, [IntPtr]::Zero, $path)
            if ($code -ne 0) { throw ((T 'Windows не приняла папку «Загрузки» (код 0x{0:X8}).' 'Windows did not accept the Downloads folder (code 0x{0:X8}).') -f $code) }
            return (Result 13)
        }
        'D15' {
            if ($value -notmatch '^[a-zA-Z0-9-]{1,15}$' -or $value -match '^[-0-9]+$|^-|-$') { throw (T 'Имя ПК: латинские буквы, цифры и дефис, до 15 символов.' 'PC name: Latin letters, digits and hyphens, up to 15 characters.') }
            $pending = Read-Value 'HKLM:\SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName' 'ComputerName'
            if ($pending -eq $value -and $env:COMPUTERNAME -ne $value) { return (Result 20) }
            if ($env:COMPUTERNAME -eq $value) { return (Result 10) }
            if ($script:apply) { Rename-Computer -NewName $value -Force -WarningAction SilentlyContinue | Out-Null; return (Result 20) }
            return (Result 0)
        }
        'D10' {
            # Only the Windows switch "Use the Print Screen key to open screen capture": no helper of the wizard's own.
            $keyboard = 'HKCU:\Control Panel\Keyboard'
            $snipping = switch ($value) { 'Копирует все экраны' { 0 } 'Открывает Ножницы' { 1 } default { throw (T "Неизвестный вариант: $value" "Unknown option: $value") } }
            # Earlier versions kept their own Print Screen helper in autostart; applying this step removes it.
            # Those versions were called Windows Setup, hence the old names below.
            $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
            $helper = Read-Value $run 'WindowsSetupScreenCapture'
            if ((Read-Value $keyboard 'PrintScreenKeyForSnippingEnabled') -eq $snipping -and -not $helper) { return (Result 10) }
            if (-not $script:apply) { return (Differs "$keyboard\PrintScreenKeyForSnippingEnabled" $snipping (Read-Value $keyboard 'PrintScreenKeyForSnippingEnabled')) }
            Write-Value $keyboard 'PrintScreenKeyForSnippingEnabled' $snipping
            if ($helper) {
                Remove-ItemProperty -LiteralPath $run -Name 'WindowsSetupScreenCapture' -ErrorAction SilentlyContinue
                Get-CimInstance Win32_Process -Filter "Name LIKE 'ScreenCapture-%.exe'" | Where-Object { $_.CommandLine -like '*--screen-capture*' } |
                    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
                Start-Sleep -Milliseconds 500
                foreach ($folder in (Join-Path $env:LOCALAPPDATA 'WindowsSetup\Capture'), (Join-Path $env:FRESHSTART_ROOT 'Profile\ScreenCapture')) {
                    Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
                }
            }
            return (Result 0)
        }
        'D20' {
            # Sign-in without a PIN is Windows' own automatic sign-in (netplwiz). Only the user may type the password there:
            # the wizard never sees it. It also stops Windows from asking for the PIN after sleep.
            $without = $value -eq 'Без PIN-кода'
            if (-not $without -and $value -ne 'С PIN-кодом') { throw (T 'Выберите, как входить в Windows.' 'Choose how to sign in to Windows.') }
            $winlogon = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'
            $hello = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device'
            $desktop = 'HKCU:\Control Panel\Desktop'
            $autoFlag = (Read-Value $winlogon 'AutoAdminLogon') -eq '1'
            # netplwiz keeps the password as the LSA secret DefaultPassword. Without it (or with the PIN typed there)
            # the flag stays on but Windows falls back to the PIN screen, so the flag alone does not mean "signs in by itself".
            $secret = Lsa-Secret-State 'DefaultPassword'
            $stored = [bool](Read-Value $winlogon 'DefaultPassword') -or $secret -ne 0
            # A Microsoft account signs in by its e-mail (domain MicrosoftAccount). netplwiz writes the short local name instead,
            # which fails and leaves a second tile of the same user on the sign-in screen.
            $email = @(Get-ChildItem 'HKCU:\Software\Microsoft\IdentityCRL\UserExtendedProperties' -ErrorAction SilentlyContinue |
                ForEach-Object PSChildName | Where-Object { $_ -match '@' }) | Select-Object -First 1
            $name = Read-Value $winlogon 'DefaultUserName'
            $nameOk = if ($email) { $name -eq $email -and (Read-Value $winlogon 'DefaultDomainName') -eq 'MicrosoftAccount' } else { [bool]$name }
            $auto = $autoFlag -and $nameOk -and $stored
            $lock = @(& "$env:SystemRoot\System32\powercfg.exe" /qh SCHEME_CURRENT SUB_NONE CONSOLELOCK 2>$null |
                Select-String '0x[0-9a-f]{8}\s*$' | Select-Object -Last 2 | ForEach-Object {
                    [Convert]::ToInt32([regex]::Match([string]$_, '0x([0-9a-f]{8})\s*$', 'IgnoreCase').Groups[1].Value, 16) })
            # CONSOLELOCK is a hidden setting: plain /query leaves it out, /qh shows it.
            # Modern-standby PCs keep "sign in after sleep" in DelayLockInterval instead (-1 = never).
            $wakeFree = if ($lock.Count -eq 2) { ($lock | Where-Object { $_ -ne 0 }).Count -eq 0 } else { (Read-Value $desktop 'DelayLockInterval') -eq -1 }
            $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
            # A PIN (Windows Hello) keeps a key container named after the user in the Passport key store.
            $pin = [bool](@(& "$env:SystemRoot\System32\certutil.exe" -csp 'Microsoft Passport Key Storage Provider' -key -user 2>$null) -match ("^\s*" + [regex]::Escape($sid) + "/"))
            if ($without) {
                if ($auto -and $wakeFree) { return (Result 10) }
                if (-not $script:apply) { return (Result 0) }
                if (-not $wakeFree) {
                    if ($lock.Count -eq 2) {
                        & "$env:SystemRoot\System32\powercfg.exe" /setacvalueindex SCHEME_CURRENT SUB_NONE CONSOLELOCK 0 | Out-Null
                        & "$env:SystemRoot\System32\powercfg.exe" /setdcvalueindex SCHEME_CURRENT SUB_NONE CONSOLELOCK 0 | Out-Null
                        & "$env:SystemRoot\System32\powercfg.exe" /setactive SCHEME_CURRENT | Out-Null
                    } else { Write-Value $desktop 'DelayLockInterval' (-1) }
                }
                if ($auto) { return (Result 13) }
                # Windows 11 hides the netplwiz checkbox while "Windows Hello only" sign-in is on.
                if (Test-Path -LiteralPath $hello) { Write-Value $hello 'DevicePasswordLessBuildVersion' 0 }
                # The app asks for the password itself and checks it before saving (AutoSignIn.cs).
                return (Guide '' (T 'Автовход не настроен: нужен пароль учётной записи. Примените пункт снова и введите пароль в окне мастера. Для учётной записи Microsoft это пароль от неё (для account.microsoft.com), не PIN-код.' 'Automatic sign-in is not set up: it needs the account password. Apply the step again and type the password in the app''s window. For a Microsoft account it is that account''s password (for account.microsoft.com), not the PIN.'))
            }
            if (-not $autoFlag -and -not $wakeFree -and $pin) { return (Result 10) }
            if (-not $script:apply) { return (Result 0) }
            if ($autoFlag) {
                Write-Value $winlogon 'AutoAdminLogon' '0'
                Remove-ItemProperty -LiteralPath $winlogon -Name 'DefaultPassword' -ErrorAction SilentlyContinue
            }
            if ($wakeFree) {
                if ($lock.Count -eq 2) {
                    & "$env:SystemRoot\System32\powercfg.exe" /setacvalueindex SCHEME_CURRENT SUB_NONE CONSOLELOCK 1 | Out-Null
                    & "$env:SystemRoot\System32\powercfg.exe" /setdcvalueindex SCHEME_CURRENT SUB_NONE CONSOLELOCK 1 | Out-Null
                    & "$env:SystemRoot\System32\powercfg.exe" /setactive SCHEME_CURRENT | Out-Null
                } else { Write-Value $desktop 'DelayLockInterval' 0 }
            }
            if ($pin) { return (Result 13) }
            return (Guide 'ms-settings:signinoptions' (T 'Вход снова требует PIN-код или пароль. PIN-код не задан: откройте «Варианты входа» → «PIN-код (Windows Hello)» → «Настроить» и придумайте его.' 'Signing in asks for a PIN or password again. No PIN is set: open Sign-in options → PIN (Windows Hello) → Set up and choose one.'))
        }
        'D16' {
            $recent = @(Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Where-Object {
                $_.CreationTime -and [Management.ManagementDateTimeConverter]::ToDateTime($_.CreationTime) -ge (Get-Date).AddHours(-24)
            })
            if ($recent.Count) { return (Result 10) }
            if (-not $script:apply) { return (Differs (T 'Точка восстановления за последние 24 часа' 'Restore point from the last 24 hours') (T 'есть' 'present') (T 'нет' 'missing')) }
            Enable-ComputerRestore -Drive ($env:SystemDrive + '\') -ErrorAction SilentlyContinue
            Checkpoint-Computer -Description 'Windows Fresh Start' -RestorePointType MODIFY_SETTINGS -WarningAction Stop
            return (Result 0)
        }
        'D18' {
            $windows = "ApplicationID='55c92734-d682-4d71-983e-d6ec3f16059f' AND PartialProductKey IS NOT NULL"
            if (@(Get-CimInstance SoftwareLicensingProduct -Filter "$windows AND LicenseStatus=1").Count) { return (Result 10) }
            if (-not $script:apply) { return (Result 0) }
            $service = Get-CimInstance SoftwareLicensingService
            if ($service.OA3xOriginalProductKey) {
                try { Invoke-CimMethod -InputObject $service -MethodName InstallProductKey -Arguments @{ ProductKey = $service.OA3xOriginalProductKey } | Out-Null } catch { }
            }
            foreach ($product in @(Get-CimInstance SoftwareLicensingProduct -Filter $windows)) {
                try { Invoke-CimMethod -InputObject $product -MethodName Activate | Out-Null } catch { }
            }
            try { Invoke-CimMethod -InputObject $service -MethodName RefreshLicenseStatus | Out-Null } catch { }
            if (@(Get-CimInstance SoftwareLicensingProduct -Filter "$windows AND LicenseStatus=1").Count) { return (Result 13) }
            return (Guide 'ms-settings:activation' (T 'Ключа в прошивке и цифровой лицензии нет. Введите ключ продукта или войдите в учётную запись Microsoft, к которой привязана лицензия.' 'There is no firmware key or digital license. Enter a product key or sign in with the Microsoft account the license is linked to.'))
        }
        'S15' {
            $days = @{ '1 день' = 1; '14 дней' = 14; '30 дней' = 30; '60 дней' = 60; 'Никогда' = 0 }
            if (-not $days.ContainsKey($value)) { throw (T 'Выберите срок хранения файлов в корзине.' 'Choose how long files stay in the Recycle Bin.') }
            $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy'
            if ($value -eq 'Никогда') { return (Registry-Rule @(, @($key, '256', 0))) }
            return (Registry-Rule @(@($key, '01', 1), @($key, '256', $days[$value])))
        }
        'S20' {
            $minutes = $value.Trim() -split '\s+'
            if ($minutes.Count -ne 4 -or @($minutes | Where-Object { $_ -notmatch '^\d{1,4}$' }).Count) { throw (T 'Укажите четыре числа от 0 до 9999.' 'Enter four numbers from 0 to 9999.') }
            # The last two hex lines are the current AC and DC values; the ones above are limits and step.
            $display = @(& "$env:SystemRoot\System32\powercfg.exe" /query SCHEME_CURRENT SUB_VIDEO VIDEOIDLE | Select-String '0x[0-9a-f]{8}\s*$' | Select-Object -Last 2)
            $sleep = @(& "$env:SystemRoot\System32\powercfg.exe" /query SCHEME_CURRENT SUB_SLEEP STANDBYIDLE | Select-String '0x[0-9a-f]{8}\s*$' | Select-Object -Last 2)
            if ($display.Count -ne 2 -or $sleep.Count -ne 2) { throw (T 'Не удалось прочитать таймеры питания.' 'Could not read the power timers.') }
            $actual = @($display[0], $sleep[0], $display[1], $sleep[1]) | ForEach-Object {
                [Convert]::ToInt32([regex]::Match([string]$_, '0x([0-9a-f]{8})\s*$', 'IgnoreCase').Groups[1].Value, 16)
            }
            $desired = @($minutes | ForEach-Object { 60 * [int]$_ })
            if (($actual -join ',') -eq ($desired -join ',')) { return (Result 10) }
            if ($script:apply) {
                $names = @('monitor-timeout-ac', 'standby-timeout-ac', 'monitor-timeout-dc', 'standby-timeout-dc')
                for ($i = 0; $i -lt 4; $i++) {
                    if ($actual[$i] -ne $desired[$i]) { & "$env:SystemRoot\System32\powercfg.exe" /change $names[$i] $minutes[$i] | Out-Null }
                }
            }
            return (Differs (T 'Экран и сон, секунды (от сети, от батареи)' 'Screen and sleep, seconds (mains, battery)') $desired $actual)
        }
        'S26' {
            $pending = @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending',
                'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired') | Where-Object { Test-Path -LiteralPath $_ }
            $rename = (Read-Value 'HKLM:\SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName' 'ComputerName') -ne $env:COMPUTERNAME
            # PendingFileRenameOperations is left behind by drivers and updaters (e.g. printer drivers) and is not a reason to ask.
            if ($pending -or $rename) { return (Result 20) }
            return (Result 10)
        }
        'A42' {
            $edge = Installed '^Microsoft Edge$' | Select-Object -First 1
            if (-not $edge) { return (Result 11) }
            if (Edge-Hidden $edge) { return (Result 10) }
            if ($script:action -eq 'hide') {
                # Only on the user's own click: the app offers it when Edge could not be removed.
                Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
                Hide-Edge $edge
                $script:cache.Clear()
                if (Edge-Hidden (Installed '^Microsoft Edge$' | Select-Object -First 1)) {
                    return (Result 13 (T 'Edge скрыт: ярлыков и строки в «Установленных приложениях» больше нет. Файлы остались, обновление Windows может вернуть ярлыки. Чтобы показать Edge снова, см. «Как пользоваться».' 'Edge is hidden: its shortcuts and its line in “Installed apps” are gone. The files stay, and a Windows update may bring the shortcuts back. To show Edge again, see “How to use”.'))
                }
                return (Blocked (T 'Не удалось убрать ярлыки Edge.' 'Could not remove the Edge shortcuts.'))
            }
            $choices = @((Default-ProgId 'http'), (Default-ProgId 'https'))
            if (@($choices | Where-Object { -not $_ -or $_ -like 'MSEdge*' }).Count) {
                return (Blocked (T 'Edge удаляется, только когда ссылки открывает другой браузер, а сейчас их открывает Edge.' 'Edge can be removed only when another browser opens links, and right now Edge opens them.'))
            }
            if (-not $script:apply) { return (Differs 'Microsoft Edge' (T 'удалён' 'removed') (T 'установлен' 'installed')) }
            Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            $reason = ''
            try { $reason = (T 'код установщика ' 'installer code ') + (Uninstall-Entry $edge '--force-uninstall') } catch { $reason = $_.Exception.Message }
            # The installer may finish in a copy of itself, so give the entry a moment to go.
            $deadline = (Get-Date).AddSeconds(30)
            while ($true) {
                $script:cache.Clear()
                if (@(Installed '^Microsoft Edge$').Count -eq 0) { return (Result 13) }
                if ((Get-Date) -ge $deadline) { break }
                Start-Sleep -Seconds 2
            }
            # Edge's setup.exe looks at who started it and lets Windows Settings through ("Uninstall allowed: Windows caller"),
            # so the same removal often works from Settings. With NoRemove set, Settings has no working button either.
            if ($edge.NoRemove -eq 1) {
                return (Blocked ((T 'Windows не разрешает удалить Edge на этом компьютере: кнопка удаления отключена и в «Параметрах» ({0}).' 'Windows does not allow removing Edge on this PC: the button in Settings is turned off too ({0}).') -f $reason))
            }
            return (Guide 'ms-settings:appsfeatures' ((T 'Установщик Edge не принял запрос от мастера ({0}): он удаляет браузер, когда его просят «Параметры» Windows. Найдите Microsoft Edge в списке, нажмите «⋯» → «Удалить».' 'The Edge uninstaller turned the app down ({0}): it removes the browser when Windows Settings asks. Find Microsoft Edge in the list and press “⋯” → “Uninstall”.') -f $reason))
        }
        'A39' {
            $entry = Installed '^Microsoft OneDrive$' | Select-Object -First 1
            $client = "$env:LOCALAPPDATA\Microsoft\OneDrive\OneDrive.exe"
            if (-not $entry -and -not (Test-Path -LiteralPath $client)) { return (Result 11) }
            $root = @($env:OneDrive, $env:OneDriveConsumer, (Read-Value 'HKCU:\Software\Microsoft\OneDrive' 'UserFolder')) | Where-Object { $_ } | Select-Object -First 1
            if ($root) {
                $shell = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders'
                $moved = @('Desktop', 'Personal', 'My Pictures') | Where-Object {
                    $path = Read-Value $shell $_
                    $path -and (Expand $path).StartsWith($root, [StringComparison]::OrdinalIgnoreCase)
                }
                if ($moved) {
                    return (Guide '' (T 'Рабочий стол, документы или изображения лежат в OneDrive. Выключите их перенос: OneDrive → «Параметры» → «Синхронизация и резервное копирование» → «Управление резервным копированием», затем запустите мастер снова.' 'Your Desktop, Documents or Pictures are in OneDrive. Turn that off: OneDrive → Settings → Sync and back up → Manage back up, then run the app again.'))
                }
            }
            if (-not $script:apply) { return (Differs 'OneDrive' (T 'удалён' 'removed') (T 'установлен' 'installed')) }
            Get-Process OneDrive -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            if ($entry) { Uninstall-Entry $entry | Out-Null }
            else {
                $setup = @("$env:SystemRoot\System32\OneDriveSetup.exe", "$env:SystemRoot\SysWOW64\OneDriveSetup.exe") | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
                if (-not $setup) { throw (T 'Не найден установщик OneDrive для удаления.' 'The OneDrive setup needed for removal was not found.') }
                Start-Process -FilePath $setup -ArgumentList '/uninstall' -Wait | Out-Null
            }
            # The OneDrive installer removes its own files a little after it exits.
            for ($try = 0; $try -lt 15 -and (Test-Path -LiteralPath $client); $try++) { Start-Sleep -Seconds 2 }
            return (Result 0)
        }
        { $_ -in @('S01', 'S03') } {
            $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
            if ($id -eq 'S01') {
                $file = "$env:LOCALAPPDATA\Discord\Update.exe"; $arguments = ' --processStart Discord.exe'; $label = 'Discord'
            } else {
                $path = Read-Value 'HKCU:\Software\Valve\Steam' 'SteamExe'
                $file = if ($path) { $path.Replace('/', '\') } else { "$programFiles86\Steam\steam.exe" }
                $arguments = ' -silent'; $label = 'Steam'
            }
            if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { return (Result 11) }
            $command = '"' + $file + '"' + $arguments
            # Discord adds its own arguments to the entry (--process-start-args "--start-inactive"): that is still its autostart.
            if ("$(Read-Value $run $label) ".StartsWith("$command ", [StringComparison]::OrdinalIgnoreCase) -and (Startup-Enabled $label)) { return (Result 10) }
            if (-not $script:apply) { return (Differs (T "Автозапуск $label" "Autostart of $label") $command ("$(Show-Value (Read-Value $run $label)); " + (On-Off (Startup-Enabled $label)))) }
            if ($script:apply) {
                Write-Value $run $label $command
                $approved = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
                if (-not (Startup-Enabled $label)) { Write-Value $approved $label ([byte[]](2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)) }
            }
            return (Result 0)
        }
        'S04' {
            $entries = @(Startup-Entries)
            if ($entries.Count -eq 0) { return (Result 11) }
            $enabled = @($entries | Where-Object Enabled)
            if ($enabled.Count -eq 0) { return (Result 10) }
            if ($script:apply) {
                $stamp = [BitConverter]::GetBytes([DateTime]::UtcNow.ToFileTimeUtc())
                foreach ($entry in $enabled) {
                    if ($entry.Task) { Set-ItemProperty -LiteralPath $entry.Task -Name State -Value 1 }
                    else { Write-Value $entry.Approved $entry.Name ([byte[]](@(3, 0, 0, 0) + $stamp)) }
                }
            }
            return (Differs (T 'Автозапуск' 'Autostart') (On-Off $false) ((On-Off $true) + " " + (($enabled | ForEach-Object Name) -join ", ")))
        }
        'S22' {
            $adapters = @(Get-CimInstance Win32_VideoController | Where-Object { $_.PNPDeviceID -like 'PCI\*' })
            if ($adapters.Count -lt 2) { return (Result 11) }
            $targets = @(Installed $data.GpuApps | ForEach-Object { Entry-Program $_ } | Select-Object -Unique)
            if ($targets.Count -eq 0) { return (Result 11) }
            $key = 'HKCU:\Software\Microsoft\DirectX\UserGpuPreferences'
            $pending = @($targets | Where-Object { (Read-Value $key $_) -ne 'GpuPreference=2;' })
            if ($pending.Count -eq 0) { return (Result 10) }
            if ($script:apply) {
                foreach ($target in $pending) {
                    Write-Value $key $target 'GpuPreference=2;'
                    # Versions up to 1.2.0 set this for Steam's uninstaller instead of Steam.
                    $wrong = Join-Path (Split-Path $target) 'uninstall.exe'
                    if ((Read-Value $key $wrong) -eq 'GpuPreference=2;') { Remove-ItemProperty -LiteralPath $key -Name $wrong }
                }
            }
            return (Differs $key 'GpuPreference=2;' ((T 'не задано для: ' 'not set for: ') + ($pending -join ', ')))
        }
        'U03' {
            $mode = if ($value -eq 'Скрыть полностью') { 0 } else { 1 }
            return (Registry-Rule @(, @('HKCU:\Software\Microsoft\Windows\CurrentVersion\Search', 'SearchboxTaskbarMode', $mode)))
        }
        'U07' {
            $items = Apps-Folder
            $pins = Read-StartPins
            $state = Pin-State $pins $items
            if (-not $state.Extra.Count -and -not $state.Missing.Count) { return (Result 10) }
            $problem = Pin-Problem $pins $items
            if ($problem) { return (Blocked $problem) }
            if (-not $script:apply) { return (Result 0 (Pin-Summary $state.Extra $state.Missing)) }
            $after = Pin-State (Write-StartPins $state.Pins $pins) $items
            if ($after.Extra.Count -or $after.Missing.Count) { return (Blocked ((T 'Windows не приняла новый список закреплённого. Не получилось: ' 'Windows did not take the new list of pins. Not done: ') + (Pin-Summary $after.Extra $after.Missing))) }
            return (Result 13 (Pin-Summary $state.Extra $state.Missing))
        }
        'U39' {
            # The value names the ticked programs: { "I10": "", "I01": "Google Chrome" }, the text being the chosen option.
            $wanted = @(); $absent = @()
            foreach ($entry in $(if ($value) { ($value | ConvertFrom-Json).PSObject.Properties })) {
                $program = $data.Installers.($entry.Name)
                if ($program.Options) { $program = $program.Options.($entry.Value) }
                if (-not $program -or -not (Find-Program $program '')) { continue }
                $pin = Program-Pin $program
                $label = if ($pin.desktopAppLink) { [IO.Path]::GetFileNameWithoutExtension($pin.desktopAppLink) } else { (("$(if ($program.Name) { $program.Name } else { $program.Appx })" -split '\|')[0] -replace '[\^$\\]').Trim() }
                if ($pin) { $wanted += [pscustomobject]@{ Name = $label; Pin = $pin } } else { $absent += $label }
            }
            if (-not $wanted.Count -and -not $absent.Count) { return (Result 11) }
            $pins = Read-StartPins
            $missing = @($wanted | Where-Object { -not (Is-Pinned $_.Pin $pins) })
            if (-not $missing.Count) {
                if ($absent.Count) { return (Blocked ((T 'Закрепить нечего, в меню «Пуск» нет ярлыка: ' 'Nothing to pin, no shortcut in the Start menu: ') + ($absent -join ', ') + '.')) }
                return (Result 10)
            }
            $problem = Pin-Problem $pins (Apps-Folder)
            if ($problem) { return (Blocked $problem) }
            $names = Pin-Summary @() ($missing | ForEach-Object Name)
            if (-not $script:apply) { return (Result 0 $names) }
            $now = Write-StartPins (@($pins) + @($missing | ForEach-Object Pin)) $pins
            $left = @($missing | Where-Object { -not (Is-Pinned $_.Pin $now) })
            if ($left.Count) { return (Blocked ((T 'Windows не приняла новый список закреплённого. Не закреплены: ' 'Windows did not take the new list of pins. Not pinned: ') + (($left | ForEach-Object Name) -join ', ') + '.')) }
            return (Result 13 $names)
        }
        'U16' {
            $current = Lockscreen-Path
            if ($script:action -eq 'inspect') {
                if ($current -and (Test-Path -LiteralPath $current -PathType Leaf)) { return (Result 0 $current) }
                return (Result 0 (Lockscreen-Thumbnail))
            }
            if (-not $value -or $value -in 'Текущий фон', 'Картинка Windows') { return (Result 10) }
            $folder = Join-Path $env:FRESHSTART_ROOT 'Lock Backgrounds'
            $pictures = @(Get-ChildItem -LiteralPath $folder -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.jpg', '.jpeg', '.png', '.bmp' })
            if ($pictures.Count -eq 0) { return (Result 11) }
            $saved = Join-Path $env:FRESHSTART_ROOT 'Profile\LockScreen'
            $memory = Join-Path $saved 'random.txt'
            if ($value -eq 'Случайно') {
                $previous = if (Test-Path -LiteralPath $memory) { (Get-Content -LiteralPath $memory -Raw).Trim() } else { '' }
                if ($previous -and (Test-Path -LiteralPath $previous) -and $current -eq $previous) { return (Result 10) }
                $picture = $pictures | Get-Random
            } else {
                $picture = $pictures | Where-Object Name -eq $value | Select-Object -First 1
                if (-not $picture) { return (Result 11) }
            }
            $hash = (Get-FileHash -LiteralPath $picture.FullName -Algorithm SHA256).Hash.Substring(0, 20)
            $path = Join-Path $saved ($hash + $picture.Extension)
            if ($value -ne 'Случайно' -and ($current -eq $path -or $current -eq $picture.FullName)) { return (Result 10) }
            if (-not $script:apply) { return (Result 0) }
            New-Item -Path $saved -ItemType Directory -Force | Out-Null
            if (-not (Test-Path -LiteralPath $path)) { Copy-Item -LiteralPath $picture.FullName -Destination $path }
            if (Set-Lockscreen $path) {
                if ($value -eq 'Случайно') { Set-Content -LiteralPath $memory -Value (Lockscreen-Path) -Encoding UTF8 }
                return (Result 13)
            }
            return (Guide 'ms-settings:lockscreen' (T "В разделе «Экран блокировки» выберите «Фото», нажмите «Обзор» и укажите файл:`n$path" "In Lock screen, choose Picture, press Browse and pick the file:`n$path"))
        }
        'U17' {
            $wallpapers = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers'
            $type = Read-Value $wallpapers 'BackgroundType'
            if ($type -notin @(2, 3)) { return (Result 10) }
            if (-not $script:apply) { return (Differs "$wallpapers\BackgroundType" '0, 1' $type) }
            $image = "$env:SystemRoot\Web\Wallpaper\Windows\img0.jpg"
            if (-not (Test-Path -LiteralPath $image)) { $image = @(Get-ChildItem "$env:SystemRoot\Web\Wallpaper" -Recurse -Filter *.jpg | Select-Object -First 1).FullName }
            $spotlight = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\DesktopSpotlight\Settings'
            if (Test-Path -LiteralPath $spotlight) { Write-Value $spotlight 'EnabledState' 0 }
            Write-Value $wallpapers 'BackgroundType' 0
            Add-Type -Namespace WindowsFreshStart -Name Wallpaper -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SystemParametersInfo(int action, int value, string file, int flags);'
            if (-not [WindowsFreshStart.Wallpaper]::SystemParametersInfo(0x14, 0, $image, 3)) { throw (T 'Windows не приняла картинку рабочего стола.' 'Windows did not accept the desktop picture.') }
            return (Result 0)
        }
        'F08' {
            $folder = Join-Path $env:ProgramData 'Microsoft\MapData'
            $size = (@(Get-ChildItem -LiteralPath $folder -Recurse -File -Force -ErrorAction SilentlyContinue) | Measure-Object Length -Sum).Sum
            if ($size -lt 1MB) { return (Result 11) }
            if (-not $script:apply) { return (Differs $folder (T 'пусто' 'empty') ('{0:N0} MB' -f ($size / 1MB))) }
            Write-Value 'HKLM:\SYSTEM\Maps' 'AutoUpdateEnabled' 0
            Stop-Service MapsBroker -Force -ErrorAction SilentlyContinue
            Get-ChildItem -LiteralPath $folder -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
            return (Result 0)
        }
    }
    $instructions = if ($env:FRESHSTART_LANG -eq 'en' -and $data.GuidesEn.$id) { $data.GuidesEn.$id } else { $data.Guides.$id }
    if ($instructions) { return (Guide $instructions[0] $instructions[1]) }
    throw (T "Пункт $id не зарегистрирован в обработчике." "Step $id is not registered in the handler.")
}

function Run-Step([string]$id, [string]$value) {
    try {
        $result = @(Invoke-Step $id $value) | Where-Object { $_ -is [StepResult] } | Select-Object -Last 1
        if (-not $result) { $result = [StepResult]@{ Code = 1; Error = (T 'Обработчик не вернул результат.' 'The handler returned no result.') } }
    } catch {
        $result = [StepResult]@{ Code = 1; Error = $_.Exception.Message }
    }
    return $result
}

if ($env:FRESHSTART_BATCH) {
    $requests = $env:FRESHSTART_BATCH | ConvertFrom-Json
    $results = foreach ($request in $requests.PSObject.Properties) {
        if ($script:action -eq 'current') {
            # Which option is set in Windows right now: the one whose check says "already done".
            # The request carries the options, one per line; the answer is the option, or code 11 when none matches.
            $result = [StepResult]@{ Code = 11 }
            foreach ($option in ([string]$request.Value -split "`n")) {
                if ((Run-Step $request.Name $option).Code -eq 10) { $result = [StepResult]@{ Code = 0; Output = $option }; break }
            }
        } else { $result = Run-Step $request.Name ([string]$request.Value) }
        [ordered]@{ Id = $request.Name; Code = $result.Code; Output = "$($result.Output)"; Error = "$($result.Error)" }
    }
    [Console]::WriteLine((ConvertTo-Json -InputObject @($results) -Compress -Depth 3))
    exit 0
}

$script:apply = $script:action -eq 'apply'
$result = Run-Step $env:FRESHSTART_STEP $env:FRESHSTART_VALUE
if ($result.Output) { [Console]::WriteLine($result.Output) }
if ($result.Error) { [Console]::Error.WriteLine($result.Error) }
exit $result.Code
