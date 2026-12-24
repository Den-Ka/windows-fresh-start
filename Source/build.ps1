param([string]$Output)
# Builds the app into a ready-to-run folder: the EXE plus the catalog from App (steps, logos, guides).
# The folder's own Profile and Lock Backgrounds are created when missing and never overwritten.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $Output) {
    # Kept as Public inside a larger working folder, the build goes next to it; otherwise into the repository's Build (ignored by git).
    $Output = if ((Split-Path $repo -Leaf) -eq 'Public') { Join-Path (Split-Path $repo -Parent) 'Build' } else { Join-Path $repo 'Build' }
}
New-Item -ItemType Directory -Force -Path $Output | Out-Null

$app = Join-Path $repo 'App'
foreach ($part in 'Steps', 'Assets') {
    $target = Join-Path $Output $part
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    Copy-Item -LiteralPath (Join-Path $app $part) -Destination $target -Recurse
}
Get-ChildItem -LiteralPath $app -Filter '*.txt' -File | Copy-Item -Destination $Output -Force
foreach ($folder in 'Profile', 'Lock Backgrounds') { New-Item -ItemType Directory -Force -Path (Join-Path $Output $folder) | Out-Null }

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$target = Join-Path $Output 'Windows Fresh Start.exe'
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
$icon = Join-Path $PSScriptRoot 'WindowsFreshStart.ico'
# The catalog as shipped, inside the EXE: an update compares the user's files with it to keep the programs they added.
$originals = @('windows.steps.json', 'windows.steps.en.json', 'actions.json' | ForEach-Object { '/resource:{0},{1}' -f (Join-Path $app "Steps\$_"), $_ })
& "$framework\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 "/out:$target" "/win32icon:$icon" "/resource:$icon,WindowsFreshStart.ico" @originals /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:"$framework\WPF\PresentationFramework.dll" /r:"$framework\WPF\PresentationCore.dll" /r:"$framework\WPF\WindowsBase.dll" /r:System.Xaml.dll @sources
if ($LASTEXITCODE -ne 0) { throw "Compiler exited with $LASTEXITCODE" }
$check = Start-Process -FilePath $target -ArgumentList '--validate' -Wait -PassThru
if ($check.ExitCode -ne 0) { throw 'Step catalog validation (--validate) failed.' }
"Built: $target"
