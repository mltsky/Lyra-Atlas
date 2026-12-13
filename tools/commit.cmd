@echo off
rem Double-click to commit the project to GitHub and push it (see commit.ps1). Arguments are passed on, e.g.:
rem   commit.cmd -Message "Fix the queue" -Tag
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0commit.ps1" %*
pause
