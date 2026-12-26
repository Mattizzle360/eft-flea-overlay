@echo off
if not exist "%~dp0TarkovOverlay.exe" (
  echo TarkovOverlay.exe not found. Run build.ps1 first.
  pause
  exit /b 1
)
start "" "%~dp0TarkovOverlay.exe" --show-map
