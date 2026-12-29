@echo off
rem Convenience wrapper: runs the Core-only harness when the full project cannot compile.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0test-core-isolated.ps1" %*
exit /b %ERRORLEVEL%
