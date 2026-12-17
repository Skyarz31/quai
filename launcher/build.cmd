@echo off
rem Builds Quai.exe (the launcher) with the C# compiler that ships with Windows: no SDK, no NuGet.
rem Usage: build.cmd <output folder>
set OUT=%~1
if "%OUT%"=="" set OUT=%~dp0..\dist
if not exist "%OUT%" mkdir "%OUT%"
"%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /win32manifest:"%~dp0launcher.manifest" /out:"%OUT%\Quai.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%~dp0Launcher.cs"
