@echo off
setlocal
title BitChord Local Overlay - Install
set "BITCHORD_HELPER_EXE=%~dp0native\BitChordLocalHelper.exe"
if not exist "%BITCHORD_HELPER_EXE%" goto missing
if not exist "%~dp0native\BitChordOverlayHost.exe" goto missing
set "BITCHORD_ROOT=%~dp0"
echo Live spectrum is enabled by default for new installs.
echo It analyzes the Windows playback output, including other apps, only while the overlay is active.
echo Audio stays in memory and is not recorded or sent anywhere. Disable it in the overlay right-click menu.
echo.
echo Preparing a private local connection key...
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; $f=Join-Path $env:BITCHORD_ROOT 'native\key.txt'; if(Test-Path -LiteralPath $f){$k=([IO.File]::ReadAllText($f)).Trim(); if($k -notmatch '^[a-f0-9]{64}$'){throw 'Invalid existing key. Do not share it.'}}else{$r=[Security.Cryptography.RandomNumberGenerator]::Create();try{$b=New-Object byte[] 32;$r.GetBytes($b);$k=[BitConverter]::ToString($b).Replace('-','').ToLowerInvariant();[IO.File]::WriteAllText($f,$k,[Text.Encoding]::ASCII)}finally{$r.Dispose()}}"
if errorlevel 1 goto keyfailed
echo Starting local BitChord helper...
start "" /b "%BITCHORD_HELPER_EXE%" --install-start
for /L %%I in (1,1,8) do (
    powershell.exe -NoProfile -Command "Start-Sleep -Milliseconds 700"
    start "" /wait /b "%BITCHORD_HELPER_EXE%" --probe
    if not errorlevel 1 goto verified
)
goto failed
:verified
color 0A
echo.
echo Helper started and local connection verified.
if exist "%~dp0native\probe-status.txt" type "%~dp0native\probe-status.txt"
echo.
echo Allow the helper to start automatically when you sign in to Windows?
choice /C YN /N /M "[Y] Yes   [N] No: "
if errorlevel 2 goto done
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; $w=New-Object -ComObject WScript.Shell; $p=Join-Path ([Environment]::GetFolderPath('Startup')) 'BitChord Local Overlay Helper.lnk'; $s=$w.CreateShortcut($p); $s.TargetPath=$env:BITCHORD_HELPER_EXE; $s.WorkingDirectory=Split-Path -Parent $env:BITCHORD_HELPER_EXE; $s.Description='BitChord local mini player helper'; $s.Save()"
if errorlevel 1 (
    echo Could not make the optional sign-in shortcut. You can run Start Helper.cmd manually.
) else (
    echo Automatic start enabled for your Windows account.
)
:done
echo.
echo Next: open brave://extensions, remove the previous BitChord Frameless Mini Player extension,
echo enable Developer mode, choose Load unpacked, and select this folder's extension subfolder.
echo Then reload the BitChord web app and click Mini player.
pause
exit /b 0
:keyfailed
color 0C
echo Could not create the private local key. Check that this extracted folder is writable.
pause
exit /b 1
:missing
color 0C
echo Files missing. Extract the entire ZIP before running this installer.
pause
exit /b 1
:failed
color 0C
echo Could not verify the local helper.
if exist "%~dp0native\helper-status.txt" type "%~dp0native\helper-status.txt"
if exist "%~dp0native\probe-status.txt" type "%~dp0native\probe-status.txt"
echo Close any old BitChord local helper using its tray menu, then try again.
echo If it still fails, send a screenshot of this screen.
pause
exit /b 1


