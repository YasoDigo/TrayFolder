# Builds Tray Folder and copies it to ..\TrayFolder-release\Tray Folder (next to this repo), the copy that is
# used day to day (run TrayFolder.exe from there). The installer and the zip for others are put next to that folder.
# The copy keeps its own settings.json and log.txt: on the first release the development settings are
# copied over once, later releases never touch them.
$ErrorActionPreference = 'Stop'
$root    = $PSScriptRoot
$stage   = Join-Path $root 'publish'
$release = Join-Path (Split-Path $root -Parent) 'TrayFolder-release'
$target  = Join-Path $release 'Tray Folder'

$exe = Join-Path $target 'TrayFolder.exe'
$running = Get-Process TrayFolder -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) { throw "Tray Folder is running from $target. Close it (right click a folder > Çıkış) and run this again." }

& (Join-Path $root 'pack.ps1') -Out $release

New-Item -ItemType Directory -Force $target | Out-Null
Get-ChildItem $stage -File | Where-Object { $_.Name -notin 'settings.json', 'log.txt' } | Copy-Item -Destination $target -Force
$settings = Join-Path $target 'settings.json'
$devSettings = Join-Path $root 'build\settings.json'
if (-not (Test-Path $settings) -and (Test-Path $devSettings)) { Copy-Item $devSettings $settings; 'settings copied from the development build (first release)' }
Remove-Item $stage -Recurse -Force

$v = (Get-Item $exe).VersionInfo.ProductVersion
"Tray Folder $v -> $target"
