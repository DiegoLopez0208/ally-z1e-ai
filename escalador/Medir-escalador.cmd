@echo off
rem Mide cuanto le cuesta a la GPU cada modo del escalador. Cerrar juegos antes.
"%~dp0z1e-escalador.exe" --medir | more
pause
