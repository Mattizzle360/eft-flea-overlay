@echo off
start "" /B powershell.exe -STA -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0Launch-Overlay.ps1"
