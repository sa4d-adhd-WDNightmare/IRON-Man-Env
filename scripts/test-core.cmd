@echo off
rem Convenience wrapper: Windows PowerShell 5.1 is the pwsh available on this machine.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0test-core.ps1" %*
exit /b %ERRORLEVEL%
