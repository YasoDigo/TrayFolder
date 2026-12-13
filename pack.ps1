# Builds Tray Folder into .\publish and packs it twice: TrayFolder-<version>-setup.exe (the installer, needs
# NSIS) and TrayFolder-<version>-win-x64.zip, with SHA256SUMS.txt next to them.
# One exe with .NET inside it, so nothing has to be installed. It is not compressed on purpose: that would
# make every start slower and the sleeping guard process four times bigger; the zip is small anyway.
# Both hold only the program: no settings, no log, no debug symbols.
param([string]$Out = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
$root  = $PSScriptRoot
$stage = Join-Path $root 'publish'

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
dotnet publish "$root\src\TrayFolder\TrayFolder.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $stage -nologo
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

$v   = (Get-Item (Join-Path $stage 'TrayFolder.exe')).VersionInfo.ProductVersion
$tmp = Join-Path ([IO.Path]::GetTempPath()) "TrayFolder-pack-$PID"
$in  = Join-Path $tmp 'Tray Folder'
New-Item -ItemType Directory -Force $in, $Out | Out-Null
Get-ChildItem $stage -File | Where-Object { $_.Extension -ne '.pdb' } | Copy-Item -Destination $in
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $in 'LICENSE.txt')

Get-ChildItem $Out -File | Where-Object { $_.Name -match '^TrayFolder-.*(-win-x64\.zip|-setup\.exe)$' } | Remove-Item -Force      # only the newest ones stay
$zip = Join-Path $Out "TrayFolder-$v-win-x64.zip"
Compress-Archive -Path $in -DestinationPath $zip -Force
Remove-Item $tmp -Recurse -Force
$files = @($zip)

# NSIS: installed, on the PATH, or the copy that Tauri keeps
$nsis = @("${env:ProgramFiles(x86)}\NSIS\makensis.exe", "$env:ProgramFiles\NSIS\makensis.exe", (Get-Command makensis -ErrorAction SilentlyContinue).Source,
          "$env:LOCALAPPDATA\tauri\NSIS\makensis.exe") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if ($nsis) {
    $setup = Join-Path (Resolve-Path $Out) "TrayFolder-$v-setup.exe"
    & $nsis /V2 /INPUTCHARSET UTF8 "/DVERSION=$v" "/DSTAGE=$stage" "/DOUT=$setup" (Join-Path $root 'setup\TrayFolder.nsi')
    if ($LASTEXITCODE -ne 0) { throw 'the installer could not be built' }
    $files += $setup
}
else { Write-Warning 'NSIS not found: only the zip was made (https://nsis.sourceforge.io)' }

$files | ForEach-Object { "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLower())  $(Split-Path $_ -Leaf)" } | Set-Content (Join-Path $Out 'SHA256SUMS.txt') -Encoding ascii
$files | ForEach-Object { "packed $_" }
