@echo off
setlocal
title BitChord Local Overlay - Start
if not exist "%~dp0native\BitChordLocalHelper.exe" goto failed
start "" /b "%~dp0native\BitChordLocalHelper.exe"
timeout /t 2 /nobreak >nul
start "" /wait /b "%~dp0native\BitChordLocalHelper.exe" --probe
if errorlevel 1 goto failed
exit /b 0
:failed
echo Helper could not start. Run Install Helper.cmd or send a screenshot of this message.
pause
exit /b 1
