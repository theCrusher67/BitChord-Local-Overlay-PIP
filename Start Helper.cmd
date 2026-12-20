@echo off
setlocal
title BitChord Local Overlay - Start
set "BITCHORD_HELPER_EXE=%~dp0native\BitChordLocalHelper.exe"
if not exist "%BITCHORD_HELPER_EXE%" goto failed
start "" /b "%BITCHORD_HELPER_EXE%" --install-start
for /L %%I in (1,1,8) do (
    powershell.exe -NoProfile -Command "Start-Sleep -Milliseconds 700"
    start "" /wait /b "%BITCHORD_HELPER_EXE%" --probe
    if not errorlevel 1 goto verified
)
goto failed
:verified
if exist "%~dp0native\helper-status.txt" type "%~dp0native\helper-status.txt"
if exist "%~dp0native\probe-status.txt" type "%~dp0native\probe-status.txt"
exit /b 0
:failed
echo Helper could not start. Run Install Helper.cmd or send a screenshot of this message.
if exist "%~dp0native\helper-status.txt" type "%~dp0native\helper-status.txt"
if exist "%~dp0native\probe-status.txt" type "%~dp0native\probe-status.txt"
pause
exit /b 1
