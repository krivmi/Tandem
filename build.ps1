<#
.SYNOPSIS
    Builds, tests, runs or publishes Tandem.

.EXAMPLE
    .\build.ps1             # debug build + tests
    .\build.ps1 -Run        # debug build, then start the app
    .\build.ps1 -Publish    # NativeAOT release build into publish\win-x64
    .\build.ps1 -Smoke      # publish, then drive the real app through tools\smoke-test.ps1
#>
param(
    [switch]$Run,
    [switch]$Publish,
    [switch]$Smoke,
    [switch]$Package,
    [ValidateSet('x64', 'arm64')][string]$Arch = 'x64'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# NativeAOT's linker lookup calls vswhere.exe by name; make sure it can be found.
$vsInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if ((Test-Path $vsInstaller) -and ($env:Path -notlike "*$vsInstaller*")) { $env:Path += ";$vsInstaller" }

function Invoke-Step([string]$Name, [scriptblock]$Body) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Body
    if ($LASTEXITCODE -ne 0) { throw "$Name failed (exit code $LASTEXITCODE)" }
}

if ($Package) {
    # A separate publish folder, so a Tandem running from publish\win-x64 can't block it.
    $out = "publish\package-$Arch"
    Invoke-Step 'Publish (NativeAOT)' { dotnet publish src\Tandem.App -c Release -r "win-$Arch" -o $out -nologo }
    & powershell -NoProfile -ExecutionPolicy Bypass -File installer\build-installer.ps1 -PublishDir $out -Arch $Arch
    if ($LASTEXITCODE -ne 0) { throw "Packaging failed" }
    return
}

if ($Publish -or $Smoke) {
    # The smoke test gets its own copy: a Tandem you have open from publish\win-x64 would lock the files.
    $out = if ($Smoke) { "publish\smoke-$Arch" } else { "publish\win-$Arch" }
    Invoke-Step 'Publish (NativeAOT)' { dotnet publish src\Tandem.App -c Release -r "win-$Arch" -o $out -nologo }
    Write-Host "Done: $out\Tandem.exe" -ForegroundColor Green
    if ($Smoke) {
        Write-Host "==> Smoke test (takes over keyboard and mouse for ~15 s)" -ForegroundColor Cyan
        & powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke-test.ps1 -Exe "$out\Tandem.exe"
        if ($LASTEXITCODE -ne 0) { throw "Smoke test failed" }
    }
    return
}

Invoke-Step 'Build' { dotnet build Tandem.slnx -nologo -v q }
Invoke-Step 'Test' { dotnet test tests\Tandem.Tests --no-build -nologo -v q }

if ($Run) {
    $exe = Get-ChildItem "src\Tandem.App\bin\$Arch\Debug" -Recurse -Filter Tandem.exe | Select-Object -First 1
    Start-Process $exe.FullName
}
