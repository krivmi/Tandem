@echo off
rem Runs build.ps1 without changing the machine's PowerShell execution policy.
rem Works from any folder. Examples:  build.cmd   build.cmd -Run   build.cmd -Publish
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
exit /b %ERRORLEVEL%
