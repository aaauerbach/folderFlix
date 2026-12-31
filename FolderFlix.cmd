@echo off
setlocal
cd /d "%~dp0"

if exist "%~dp0dist\FolderFlix\FolderFlix.exe" (
  start "" "%~dp0dist\FolderFlix\FolderFlix.exe"
  exit /b 0
)

if exist "%~dp0FolderFlix.exe" (
  start "" "%~dp0FolderFlix.exe"
  exit /b 0
)

echo Nao encontrei o FolderFlix.exe.
echo No projeto, publique com publish.ps1 e tente de novo.
pause
exit /b 1
