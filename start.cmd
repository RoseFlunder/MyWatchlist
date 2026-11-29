@echo off
rem Double-click to start MyWatchlist locally. Arguments are passed through, e.g.  start.cmd -Lan
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start.ps1" %*
pause
