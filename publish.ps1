$ErrorActionPreference = "Stop"
$env:Path = [System.Environment]::GetEnvironmentVariable("Path", "Machine") + ";" + [System.Environment]::GetEnvironmentVariable("Path", "User")
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
dotnet publish "$root\src\FolderFlix\FolderFlix.csproj" -c Release -r win-x64 --self-contained true -o "$root\dist\FolderFlix"
& "$root\create-shortcut.ps1"
Write-Host "Publicado em $root\dist\FolderFlix"
