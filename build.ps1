# Builds Tray Folder into .\build (next to this script).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
dotnet publish "$root\src\TrayFolder\TrayFolder.csproj" -c Release -r win-x64 --self-contained false -o "$root\build" -nologo
