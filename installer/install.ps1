<#
.SYNOPSIS
    Installs Tandem for the current user (no administrator rights needed).

.DESCRIPTION
    Copies Tandem to %LOCALAPPDATA%\Programs\Tandem, adds a Start menu shortcut and registers it
    under Settings > Apps > Installed apps (with an uninstaller). Run by Tandem's setup.exe;
    settings, pins and logs stay in %LOCALAPPDATA%\Tandem and are kept across updates.

.EXAMPLE
    .\install.ps1 -Source .\Tandem.zip            # asks, installs, offers to start Tandem
    .\install.ps1 -Source .\Tandem.zip -Quiet     # no questions, no windows
#>
param(
    [Parameter(Mandatory)][string]$Source,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Tandem'),
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$AppName = 'Tandem'
$UninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Tandem'
$StartMenuLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'Tandem.lnk'

Add-Type -AssemblyName PresentationFramework
function Ask([string]$text, [string]$buttons = 'YesNo', [string]$icon = 'Question') {
    if ($Quiet) { return 'Yes' }
    [System.Windows.MessageBox]::Show($text, "$AppName Setup", $buttons, $icon).ToString()
}
function Tell([string]$text, [string]$icon = 'Information') {
    if ($Quiet) { Write-Host $text } else { [void][System.Windows.MessageBox]::Show($text, "$AppName Setup", 'OK', $icon) }
}

try {
    $Source = (Resolve-Path $Source).Path
    $exe = Join-Path $InstallDir 'Tandem.exe'
    $updating = Test-Path $exe
    $question = if ($updating) { "Update Tandem in`n$InstallDir ?" } else { "Install Tandem for you (no administrator rights needed) in`n$InstallDir ?" }
    if ((Ask $question) -ne 'Yes') { exit 2 }

    # Files in use can't be replaced: Tandem has to be closed first.
    while (Get-Process -Name Tandem -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -like "$InstallDir\*" }) {
        if ($Quiet) { throw 'Tandem is running. Close it and run setup again.' }
        if ((Ask "Tandem is running. Close it, then press OK to continue." 'OKCancel' 'Warning') -ne 'OK') { exit 2 }
    }

    # Unpack next to the target first, then swap, so a failed copy never leaves half an install.
    $staging = "$InstallDir.new"
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
    Expand-Archive -Path $Source -DestinationPath $staging -Force
    if (-not (Test-Path (Join-Path $staging 'Tandem.exe'))) { throw 'The package is damaged: Tandem.exe is missing.' }
    Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $staging -Force
    if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }
    New-Item -ItemType Directory -Force (Split-Path $InstallDir) | Out-Null
    Move-Item $staging $InstallDir

    # Start menu shortcut.
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($StartMenuLink)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $InstallDir
    $link.Description = 'Tandem file manager'
    $link.Save()

    # Settings > Apps > Installed apps.
    $version = (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*$', ''
    $sizeKb = [int]((Get-ChildItem $InstallDir -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
    $uninstall = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\uninstall.ps1`""
    New-Item -Path $UninstallKey -Force | Out-Null
    $values = @{
        DisplayName = 'Tandem'; DisplayVersion = $version; Publisher = 'Tandem'; DisplayIcon = "$exe,0"
        InstallLocation = $InstallDir; UninstallString = $uninstall; QuietUninstallString = "$uninstall -Quiet"
    }
    foreach ($name in $values.Keys) { Set-ItemProperty $UninstallKey -Name $name -Value $values[$name] }
    Set-ItemProperty $UninstallKey -Name EstimatedSize -Value $sizeKb -Type DWord
    Set-ItemProperty $UninstallKey -Name NoModify -Value 1 -Type DWord
    Set-ItemProperty $UninstallKey -Name NoRepair -Value 1 -Type DWord

    if (-not $Quiet -and (Ask "Tandem $version is $(if ($updating) { 'updated' } else { 'installed' }). You'll find it in the Start menu.`n`nOpen Tandem now?") -eq 'Yes') {
        Start-Process $exe
    }
    elseif ($Quiet) { Write-Host "Installed Tandem $version in $InstallDir" }
    exit 0
}
catch {
    Tell "Setup failed: $($_.Exception.Message)" 'Error'
    exit 1
}
