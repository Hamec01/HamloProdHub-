@echo off
setlocal EnableExtensions
cd /d "%~dp0"
set "CSC="
for /f "usebackq delims=" %%V in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath`) do set "CSC=%%V\MSBuild\Current\Bin\Roslyn\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "FW=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
"%CSC%" /nologo /noconfig /optimize+ /codepage:65001 /platform:x64 /target:winexe /win32icon:assets\app.ico /win32manifest:app.manifest /out:HamloHub.exe ^
 /r:"%FW%\System.dll" /r:"%FW%\System.Core.dll" /r:"%FW%\System.Web.Extensions.dll" /r:"%FW%\System.IO.Compression.dll" /r:"%FW%\System.IO.Compression.FileSystem.dll" ^
 /r:"%FW%\System.Xaml.dll" /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\WindowsBase.dll" src\*.cs
exit /b %errorlevel%
