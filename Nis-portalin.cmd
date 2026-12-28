@powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\Tide.Cloud\portal.ps1" %*
@if errorlevel 1 pause
