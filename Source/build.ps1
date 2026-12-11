$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$target = Join-Path (Split-Path $PSScriptRoot -Parent) 'Build\Windows Fresh Start.exe'
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
$icon = Join-Path $PSScriptRoot 'WindowsFreshStart.ico'
& "$framework\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 "/out:$target" "/win32icon:$icon" "/resource:$icon,WindowsFreshStart.ico" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:"$framework\WPF\PresentationFramework.dll" /r:"$framework\WPF\PresentationCore.dll" /r:"$framework\WPF\WindowsBase.dll" /r:System.Xaml.dll @sources
if ($LASTEXITCODE -ne 0) { throw "Compiler exited with $LASTEXITCODE" }
$check = Start-Process -FilePath $target -ArgumentList '--validate' -Wait -PassThru
if ($check.ExitCode -ne 0) { throw 'Step catalog validation (--validate) failed.' }
