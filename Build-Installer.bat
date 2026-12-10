@echo off
setlocal
pushd "%~dp0" || exit /b 1

echo Building the NovaStream Desktop offline MSI...
echo The build may download dependencies and take several minutes.
echo.
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "scripts\Build-Installer.ps1" -Bootstrap %*
set "BUILD_EXIT=%ERRORLEVEL%"

echo.
if "%BUILD_EXIT%"=="0" (
    echo Build complete. Installer files are in "%CD%\artifacts".
) else (
    echo Build failed with exit code %BUILD_EXIT%. See the error above.
)
popd
pause
exit /b %BUILD_EXIT%
