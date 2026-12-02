@echo off
setlocal
set "PROJECT=%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo .NET Framework C# compiler was not found.
    exit /b 1
)
set "OUTPUT=%PROJECT%dist"
if not "%~1"=="" set "OUTPUT=%~f1"
if not exist "%OUTPUT%" (
    mkdir "%OUTPUT%" || exit /b 1
)
"%CSC%" /nologo /langversion:5 /target:winexe /platform:anycpu /optimize+ /codepage:65001 ^
    /out:"%OUTPUT%\DevLauncher.WinForms.exe" /win32icon:"%PROJECT%assets\tray.ico" ^
    /win32manifest:"%PROJECT%src\app.manifest" ^
    /reference:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Web.Extensions.dll ^
    "%PROJECT%src\*.cs"
if errorlevel 1 exit /b 1
echo Built "%OUTPUT%\DevLauncher.WinForms.exe"
