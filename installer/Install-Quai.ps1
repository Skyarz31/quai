<#
.SYNOPSIS
  Installs or uninstalls Quai for the current user (no administrator rights).

.DESCRIPTION
  Install:    .\Install-Quai.ps1                 (Quai.exe must sit next to the script, or use -Source <path>)
  Uninstall:  .\Install-Quai.ps1 -Uninstall

  What the installation does (and nothing else):
    1. copies Quai.exe to  %LOCALAPPDATA%\Programs\Quai\
    2. creates a "Quai" shortcut in the user's Start menu
    3. adds an entry in Settings > Apps  (HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\Quai)
  Uninstalling first runs "Quai.exe --cleanup" (removes the startup launch and the folder association if you had enabled them),
  then removes those three items. Settings (%APPDATA%\Quai) are kept unless -RemoveSettings is given.
#>
param(
    [string]$Source = (Join-Path $PSScriptRoot 'Quai.exe'),
    [switch]$Uninstall,
    [switch]$RemoveSettings
)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:LOCALAPPDATA 'Programs\Quai'
$exe = Join-Path $dir 'Quai.exe'
$lnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Quai.lnk'
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Quai'

if ($Uninstall) {
    Get-Process Quai -ErrorAction SilentlyContinue | Stop-Process -Force
    if (Test-Path $exe) { & $exe --cleanup }
    Remove-Item $lnk -Force -ErrorAction SilentlyContinue
    Remove-Item $key -Recurse -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
    if ($RemoveSettings) { Remove-Item (Join-Path $env:APPDATA 'Quai') -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Host 'Quai has been uninstalled.'
    return
}

if (-not (Test-Path $Source)) { throw "Quai.exe not found: $Source" }
Get-Process Quai -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item $Source $exe -Force
Copy-Item $PSCommandPath (Join-Path $dir 'Install-Quai.ps1') -Force

$sh = New-Object -ComObject WScript.Shell
$s = $sh.CreateShortcut($lnk); $s.TargetPath = $exe; $s.WorkingDirectory = $dir; $s.Description = 'Quai, a fast file explorer'; $s.Save()

$ver = (Get-Item $exe).VersionInfo.ProductVersion
New-Item -Path $key -Force | Out-Null
Set-ItemProperty $key DisplayName 'Quai'
Set-ItemProperty $key DisplayVersion $ver
Set-ItemProperty $key Publisher 'Quai'
Set-ItemProperty $key InstallLocation $dir
Set-ItemProperty $key DisplayIcon $exe
Set-ItemProperty $key UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dir\Install-Quai.ps1`" -Uninstall"
Set-ItemProperty $key NoModify 1
Set-ItemProperty $key NoRepair 1
Write-Host "Quai $ver installed in $dir (Start menu: Quai)."
