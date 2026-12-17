<#
.SYNOPSIS
  Installe ou désinstalle Quai pour l'utilisateur courant (aucun droit administrateur).

.DESCRIPTION
  Installer :    .\Install-Quai.ps1                 (Quai.exe doit être à côté du script, ou -Source <chemin>)
  Désinstaller : .\Install-Quai.ps1 -Uninstall

  Ce que fait l'installation (et rien d'autre) :
    1. copie Quai.exe dans  %LOCALAPPDATA%\Programs\Quai\
    2. crée un raccourci « Quai » dans le menu Démarrer de l'utilisateur
    3. ajoute une entrée dans Paramètres > Applications  (HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\Quai)
  La désinstallation exécute d'abord « Quai.exe --cleanup » (retire le lancement au démarrage et l'association des dossiers si vous les aviez activés),
  puis supprime ces trois éléments. Les réglages (%APPDATA%\Quai) sont conservés sauf avec -RemoveSettings.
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
    Write-Host 'Quai est désinstallé.'
    return
}

if (-not (Test-Path $Source)) { throw "Quai.exe introuvable : $Source" }
Get-Process Quai -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType Directory -Force $dir | Out-Null
Copy-Item $Source $exe -Force
Copy-Item $PSCommandPath (Join-Path $dir 'Install-Quai.ps1') -Force

$sh = New-Object -ComObject WScript.Shell
$s = $sh.CreateShortcut($lnk); $s.TargetPath = $exe; $s.WorkingDirectory = $dir; $s.Description = 'Quai, explorateur de fichiers'; $s.Save()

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
Write-Host "Quai $ver installé dans $dir (menu Démarrer : Quai)."
