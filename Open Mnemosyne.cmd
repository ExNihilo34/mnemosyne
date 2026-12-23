@echo off
rem Opens Mnemosyne. If it was never built from this folder, that happens first (about a minute, needs the internet once).
cd /d "%~dp0"
if not exist "app\Mnemosyne.exe" powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\build.ps1"
if not exist "app\Mnemosyne.exe" (
  pause
  exit /b 1
)
start "" "app\Mnemosyne.exe" %*
