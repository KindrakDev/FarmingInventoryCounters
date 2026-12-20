@echo off
rem Builds the release zip and also creates the GitHub release (package.ps1 -Publish), without needing to change the PowerShell execution policy.
rem Needs the GitHub CLI (gh), logged in, and the commits already pushed. The window stays open so the result can be read.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0package.ps1" -Publish %*
pause
