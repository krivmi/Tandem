<#
.SYNOPSIS
    Removes Tandem (installed by setup.exe for the current user).

.DESCRIPTION
    Started from Settings > Apps > Installed apps. Removes the program folder, the Start menu
    shortcut and the uninstall entry. Settings, pins and logs (%LOCALAPPDATA%\Tandem) are kept
    unless you choose to remove them too.
#>
param([switch]$Quiet, [switch]$RemoveData, [string]$InstallDirFromCopy)

$ErrorActionPreference = 'Stop'
$UninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Tandem'
$StartMenuLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'Tandem.lnk'
$InstallDir = $PSScriptRoot
$DataDir = Join-Path $env:LOCALAPPDATA 'Tandem'

# The script lives in the folder it deletes: run a copy from the temp folder instead.
if (-not $env:TANDEM_UNINSTALL_COPY) {
    $copy = Join-Path $env:TEMP "tandem-uninstall-$PID.ps1"
    Copy-Item $PSCommandPath $copy -Force
    $env:TANDEM_UNINSTALL_COPY = '1'
    # Windows PowerShell joins arguments without quoting them: quote paths (user names can have spaces).
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$copy`"", '-InstallDirFromCopy', "`"$InstallDir`"")
    if ($Quiet) { $arguments += '-Quiet' }
    if ($RemoveData) { $arguments += '-RemoveData' }
    $process = Start-Process powershell.exe -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
    exit $process.ExitCode
}
$InstallDir = $InstallDirFromCopy
if (-not $InstallDir) { $InstallDir = (Get-ItemProperty $UninstallKey -ErrorAction SilentlyContinue).InstallLocation }

Add-Type -AssemblyName PresentationFramework
function Ask([string]$text, [string]$buttons = 'YesNo', [string]$icon = 'Question') {
    if ($Quiet) { return 'Yes' }
    [System.Windows.MessageBox]::Show($text, 'Uninstall Tandem', $buttons, $icon).ToString()
}

try {
    if ((Ask 'Remove Tandem from this PC?') -ne 'Yes') { exit 2 }
    while (Get-Process -Name Tandem -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -like "$InstallDir\*" }) {
        if ($Quiet) { throw 'Tandem is running. Close it and try again.' }
        if ((Ask 'Tandem is running. Close it, then press OK to continue.' 'OKCancel' 'Warning') -ne 'OK') { exit 2 }
    }
    if (-not $Quiet -and -not $RemoveData -and (Test-Path $DataDir)) {
        $RemoveData = (Ask "Also remove your Tandem settings, pinned folders and logs?`n($DataDir)") -eq 'Yes'
    }

    Remove-Item $StartMenuLink -Force -ErrorAction SilentlyContinue
    Remove-Item $UninstallKey -Recurse -Force -ErrorAction SilentlyContinue
    if ($InstallDir -and (Test-Path (Join-Path $InstallDir 'Tandem.exe'))) { Remove-Item $InstallDir -Recurse -Force }
    if ($RemoveData) { Remove-Item $DataDir -Recurse -Force -ErrorAction SilentlyContinue }

    if (-not $Quiet) { [void][System.Windows.MessageBox]::Show('Tandem has been removed.', 'Uninstall Tandem', 'OK', 'Information') }
    else { Write-Host "Removed Tandem from $InstallDir" }
    exit 0
}
catch {
    if (-not $Quiet) { [void][System.Windows.MessageBox]::Show("Uninstall failed: $($_.Exception.Message)", 'Uninstall Tandem', 'OK', 'Error') }
    else { Write-Host "Uninstall failed: $($_.Exception.Message)" }
    exit 1
}
finally {
    if ($env:TANDEM_UNINSTALL_COPY) { Remove-Item $PSCommandPath -Force -ErrorAction SilentlyContinue }
}
