@echo off
setlocal
echo === ScreenSnap Uninstaller ===
echo.
echo This will remove:
echo   - ScreenSnap from %LocalAppData%\ScreenSnap
echo   - The desktop shortcut
echo   - The auto-start registry entry
echo.
echo Your screenshots in %USERPROFILE%\Pictures\ScreenSnap will be kept.
echo.
echo Press Ctrl+C to cancel, or any key to uninstall...
pause >nul

set "TARGET=%LocalAppData%\ScreenSnap"
set "SHORTCUT=%USERPROFILE%\Desktop\ScreenSnap.lnk"

echo [1/4] Stopping ScreenSnap if running...
taskkill /F /IM ScreenSnap.exe >nul 2>nul

echo [2/4] Removing auto-start registry entry...
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v ScreenSnap /f >nul 2>nul

echo [3/4] Removing desktop shortcut...
if exist "%SHORTCUT%" del /F /Q "%SHORTCUT%"

echo [4/4] Removing install directory...
if exist "%TARGET%" rmdir /S /Q "%TARGET%"
if exist "%TARGET%" goto :rmdir_failed

echo.
echo ScreenSnap uninstalled.
echo.
pause
endlocal
exit /b 0

:rmdir_failed
echo.
echo ERROR: Could not fully remove "%TARGET%". A file may still be locked.
echo Close any open Explorer windows pointing at it and try again.
pause
endlocal
exit /b 1
