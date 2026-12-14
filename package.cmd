@echo off
rem Runs package.ps1 without needing to change the PowerShell execution policy (that only applies to this one run).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0package.ps1" %*
