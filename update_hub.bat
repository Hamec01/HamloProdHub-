@echo off
rem Close the hub first, then run this to update the hub itself.
cd /d "%~dp0"
git pull --ff-only
pause
