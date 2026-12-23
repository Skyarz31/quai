@echo off
rem build.cmd <host pack folder> <out exe> [extra cl options]: compiles starter.cpp with the C++ tools of Visual Studio. Exit code 9: they are not installed.
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" exit /b 9
set "VS="
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
if not defined VS exit /b 9
set "PATH=%PATH%;%ProgramFiles(x86)%\Microsoft Visual Studio\Installer"
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 9
if not exist "%~dp2" mkdir "%~dp2"
rem console subsystem on purpose: the .NET SDK checks it, then switches it to a windowed program; no manifest: the SDK adds Wander's
cl /nologo /std:c++17 /utf-8 /O1 /MT /EHsc /GS /guard:cf /W3 /WX /DWIN32_LEAN_AND_MEAN %~3 /I"%~1" "%~dp0starter.cpp" /Fo"%~dp2\" /Fe"%~2" /link /SUBSYSTEM:CONSOLE /MANIFEST:NO /DYNAMICBASE /HIGHENTROPYVA /guard:cf /Brepro "%~1\libnethost.lib"
exit /b %errorlevel%
