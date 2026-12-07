@echo off
setlocal DisableDelayedExpansion
set "TCLIMATE_PREVIEW_DIRECTORY=%~dp0"
powershell.exe -NoLogo -NoProfile -Command "$ErrorActionPreference = 'Stop'; Add-AppxPackage -Register (Join-Path $env:TCLIMATE_PREVIEW_DIRECTORY 'AppxManifest.xml') -ForceApplicationShutdown"
if errorlevel 1 (
    echo.
    echo TCLimate could not be registered. Check Developer Mode and see INSTALL.md.
    pause
    exit /b 1
)
echo TCLimate AC is installed. Press Win+W and open Add widgets.
pause
