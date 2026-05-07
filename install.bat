@echo off
setlocal
echo === ScreenSnap Installer ===
echo.

set "TARGET=%LocalAppData%\ScreenSnap"
set "SOURCE=%~dp0src\ScreenSnap\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish"

echo [1/5] Building ScreenSnap (Release)...
pushd "%~dp0"
dotnet publish src\ScreenSnap\ScreenSnap.csproj -c Release
set "BUILD_ERR=%ERRORLEVEL%"
popd
if not "%BUILD_ERR%"=="0" goto :build_failed
if not exist "%SOURCE%\ScreenSnap.exe" goto :missing_artifact

echo [2/5] Stopping any running instance...
taskkill /F /IM ScreenSnap.exe >nul 2>nul

echo [3/5] Creating install directory...
if not exist "%TARGET%" mkdir "%TARGET%"

echo [4/5] Copying files...
copy /Y "%SOURCE%\*" "%TARGET%\"
if errorlevel 1 goto :copy_failed
if not exist "%TARGET%\ScreenSnap.exe" goto :copy_missing

echo [5/5] Creating desktop shortcut and launching...
powershell -NoProfile -Command "$s=(New-Object -COM WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop') + '\ScreenSnap.lnk');$s.TargetPath='%TARGET%\ScreenSnap.exe';$s.Save()"
start "" "%TARGET%\ScreenSnap.exe"

echo.
echo ScreenSnap installed! Press F11 to capture screenshots.
echo Screenshots saved to: %USERPROFILE%\Pictures\ScreenSnap\
pause
endlocal
exit /b 0

:build_failed
echo.
echo ERROR: dotnet publish failed with exit code %BUILD_ERR%. Install the .NET 8 SDK and retry.
pause
endlocal
exit /b 1

:missing_artifact
echo.
echo ERROR: Build did not produce "%SOURCE%\ScreenSnap.exe".
pause
endlocal
exit /b 1

:copy_failed
echo.
echo ERROR: Copy failed.
pause
endlocal
exit /b 1

:copy_missing
echo.
echo ERROR: ScreenSnap.exe missing from "%TARGET%" after copy.
pause
endlocal
exit /b 1
