<#
.SYNOPSIS
  Builds the release files of the current version into .\dist :
  Wander.exe (framework-dependent), Wander-autonome.exe (self-contained), SHA256SUMS.txt and release-notes.json.

.DESCRIPTION
  The version comes from src\Wander\Wander.csproj. The notes come from release-notes\<version>\<lang>.md
  (en.md is required; every other file is a translation). release-notes.json is {"en": "...", "fr": "..."},
  the asset the in-app Versions window reads to show the notes in the app language.
  Nothing is uploaded: publish with `gh release create` (see README, "Releasing").
#>
param(
    [string]$Out = (Join-Path $PSScriptRoot '..\dist'),
    [switch]$SkipSelfContained
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$proj = Join-Path $root 'src\Wander\Wander.csproj'
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$notesDir = Join-Path $root "release-notes\$version"
if (-not (Test-Path (Join-Path $notesDir 'en.md'))) { throw "Missing $notesDir\en.md" }

New-Item -ItemType Directory -Force $Out | Out-Null
$Out = Resolve-Path $Out
Remove-Item (Join-Path $Out '*') -Force -Recurse -ErrorAction SilentlyContinue

function Publish([string]$name, [bool]$selfContained) {
    $tmp = Join-Path $Out "tmp-$name"
    $flag = if ($selfContained) { 'true' } else { 'false' }
    # Both publishes share obj\Release\...\win-x64: without a clean, one picks up the other's leftovers and the
    # single-file exe can crash at start (seen once, 0xC0000602 in coreclr).
    dotnet clean $proj -c Release -r win-x64 --nologo -v q | Out-Null
    dotnet publish $proj -c Release -r win-x64 --self-contained $flag -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o $tmp --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "publish failed ($name)" }
    Move-Item (Join-Path $tmp 'Wander.exe') (Join-Path $Out $name)
    Remove-Item $tmp -Recurse -Force
}

Publish 'Wander.exe' $false
if (-not $SkipSelfContained) { Publish 'Wander-autonome.exe' $true }

$notes = [ordered]@{}
foreach ($f in Get-ChildItem $notesDir -Filter '*.md' | Sort-Object { $_.BaseName -ne 'en' }, Name) {
    $notes[$f.BaseName] = (Get-Content $f.FullName -Raw -Encoding UTF8).Trim()
}
[IO.File]::WriteAllText((Join-Path $Out 'release-notes.json'), ($notes | ConvertTo-Json -Depth 3), (New-Object Text.UTF8Encoding($false)))

$sums = Get-ChildItem $Out -Filter '*.exe' | ForEach-Object { '{0} *{1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name }
$sums | Set-Content (Join-Path $Out 'SHA256SUMS.txt') -Encoding ASCII
$installer = Join-Path $root 'installer\Install-Wander.ps1'
if (Test-Path $installer) { Copy-Item $installer $Out }

Write-Host "Version $version built in $Out"
Get-ChildItem $Out | ForEach-Object { '{0,-24} {1,12:N0} bytes' -f $_.Name, $_.Length }
