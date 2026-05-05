@echo off
echo === ScreenSnap Installer ===
echo.

set TARGET=%LocalAppData%\ScreenSnap

echo [1/4] Creating install directory...
if not exist "%TARGET%" mkdir "%TARGET%"

echo [2/4] Copying files...
copy /Y "%~dp0src\ScreenSnap\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\*" "%TARGET%\" >nul 2>&1

echo [3/4] Creating desktop shortcut...
powershell -Command "$s=(New-Object -COM WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop') + '\ScreenSnap.lnk');$s.TargetPath='%TARGET%\ScreenSnap.exe';$s.Save()"

echo [4/4] Launching ScreenSnap...
start "" "%TARGET%\ScreenSnap.exe"

echo.
echo ScreenSnap installed! Press F12 to capture screenshots.
echo Screenshots saved to: %USERPROFILE%\Pictures\ScreenSnap\
pause
