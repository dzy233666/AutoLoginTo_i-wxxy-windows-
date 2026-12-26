@echo off
chcp 65001 >nul
setlocal

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Cannot find csc.exe ^(.NET Framework 4.x is required^).
    pause
    exit /b 1
)

"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 ^
    /win32manifest:"%~dp0src\app.manifest" ^
    /win32icon:"%~dp0app.ico" ^
    /resource:"%~dp0assets\avatar.png",WxxyClient.avatar.png ^
    /out:"%~dp0WxxyClient.exe" ^
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    /r:System.Runtime.Serialization.dll /r:System.Security.dll /r:Microsoft.CSharp.dll ^
    /r:System.Design.dll /r:"%~dp0lib\AntdUI.dll" ^
    "%~dp0src\*.cs"

if errorlevel 1 (
    echo.
    echo Build failed.
    pause
    exit /b 1
)

copy /Y "%~dp0lib\AntdUI.dll" "%~dp0AntdUI.dll" >nul

echo.
echo Build OK: %~dp0WxxyClient.exe
exit /b 0
