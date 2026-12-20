@echo off
setlocal
set "BITCHORD_HELPER_EXE=%~dp0native\BitChordLocalHelper.exe"
powershell.exe -NoProfile -Command "$p=Join-Path ([Environment]::GetFolderPath('Startup')) 'BitChord Local Overlay Helper.lnk'; if(Test-Path -LiteralPath $p){$w=New-Object -ComObject WScript.Shell; $s=$w.CreateShortcut($p); if($s.TargetPath -eq $env:BITCHORD_HELPER_EXE){Remove-Item -LiteralPath $p -Force; Write-Host 'Automatic startup removed.'}else{Write-Host 'Shortcut points to another copy; left unchanged.'}}"
echo Right-click the BitChord helper tray icon and choose Exit helper.
echo Remove the BitChord Frameless Mini Player extension from brave://extensions.
echo You can then delete this extracted folder.
pause
