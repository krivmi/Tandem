<#
.SYNOPSIS
    Packs a published Tandem into dist\: a setup.exe (per-user install) and a portable zip.

.DESCRIPTION
    Uses only what Windows ships: Compress-Archive for the zips and IExpress (iexpress.exe) for the
    self-extracting setup.exe, which runs install.ps1. Called by .\build.ps1 -Package.
#>
param(
    [Parameter(Mandatory)][string]$PublishDir,
    [string]$Arch = 'x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$PublishDir = (Resolve-Path (Join-Path $root $PublishDir)).Path
$exe = Join-Path $PublishDir 'Tandem.exe'
if (-not (Test-Path $exe)) { throw "No Tandem.exe in $PublishDir" }
$version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''

$dist = Join-Path $root 'dist'
$staging = Join-Path $root "publish\installer-staging-$Arch"
Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $dist, $staging, "$staging\app", "$staging\portable" | Out-Null

# The program files, without debug symbols.
Write-Host "==> Packing Tandem $version ($Arch)" -ForegroundColor Cyan
Copy-Item "$PublishDir\*" "$staging\app" -Recurse -Exclude '*.pdb'
Compress-Archive -Path "$staging\app\*" -DestinationPath "$staging\Tandem.zip" -CompressionLevel Optimal

# Portable zip: the same files plus a "portable" marker, so settings stay next to Tandem.exe.
Copy-Item "$staging\app\*" "$staging\portable" -Recurse
Set-Content "$staging\portable\portable" 'Tandem keeps its settings in the "data" folder next to Tandem.exe while this file exists.'
$portableZip = Join-Path $dist "Tandem-$version-$Arch-portable.zip"
Remove-Item $portableZip -ErrorAction SilentlyContinue
Compress-Archive -Path "$staging\portable\*" -DestinationPath $portableZip -CompressionLevel Optimal

# setup.exe: IExpress extracts these to a temp folder and runs setup.cmd. It is started as
# .\setup.cmd: with NoDefaultCurrentDirectoryInExePath set, cmd won't look in the current folder.
Copy-Item "$PSScriptRoot\install.ps1", "$PSScriptRoot\uninstall.ps1" $staging
Set-Content "$staging\setup.cmd" '@powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Source "%~dp0Tandem.zip" %*' -Encoding ASCII
$setup = Join-Path $dist "Tandem-$version-$Arch-setup.exe"
Remove-Item $setup -ErrorAction SilentlyContinue
$sed = @"
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=1
HideExtractAnimation=1
UseLongFileName=1
InsideCompressed=0
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=N
InstallPrompt=%InstallPrompt%
DisplayLicense=%DisplayLicense%
FinishMessage=%FinishMessage%
TargetName=%TargetName%
FriendlyName=%FriendlyName%
AppLaunched=%AppLaunched%
PostInstallCmd=%PostInstallCmd%
AdminQuietInstCmd=%AdminQuietInstCmd%
UserQuietInstCmd=%UserQuietInstCmd%
SourceFiles=SourceFiles
[Strings]
InstallPrompt=
DisplayLicense=
FinishMessage=
TargetName=$setup
FriendlyName=Tandem $version Setup
AppLaunched=cmd.exe /c .\setup.cmd
PostInstallCmd=<None>
AdminQuietInstCmd=cmd.exe /c .\setup.cmd -Quiet
UserQuietInstCmd=cmd.exe /c .\setup.cmd -Quiet
FILE0="setup.cmd"
FILE1="install.ps1"
FILE2="uninstall.ps1"
FILE3="Tandem.zip"
[SourceFiles]
SourceFiles0=$staging\
[SourceFiles0]
%FILE0%=
%FILE1%=
%FILE2%=
%FILE3%=
"@
$sedFile = Join-Path $staging 'tandem.sed'
# IExpress only understands Windows line endings (this script may have been checked out with LF).
Set-Content $sedFile ($sed -replace "`r?`n", "`r`n") -Encoding ASCII
$iexpress = Join-Path $env:WINDIR 'System32\iexpress.exe'
# IExpress can't parse a quoted path: pass the short (8.3) form, which has no spaces.
$sedArgument = (New-Object -ComObject Scripting.FileSystemObject).GetFile($sedFile).ShortPath
$process = Start-Process $iexpress -ArgumentList '/N', '/Q', $sedArgument -Wait -PassThru
if ($process.ExitCode -ne 0 -or -not (Test-Path $setup)) { throw "IExpress failed (exit code $($process.ExitCode))" }

Remove-Item $staging -Recurse -Force
Write-Host ("Done:`n  {0}  ({1:N1} MB)`n  {2}  ({3:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB), $portableZip, ((Get-Item $portableZip).Length / 1MB)) -ForegroundColor Green
