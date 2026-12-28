@echo off
rem Doble clic: pide permisos de administrador y abre la medicion guiada.
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0medir.ps1" -Guiado
pause
