@echo off
setlocal
call "%~dp0Build.cmd"
if errorlevel 1 exit /b 1
set "BITCHORD_ROOT=%~dp0"
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; $root=$env:BITCHORD_ROOT; $files=@('LICENSE','README.md','docs/preview-compact.png','docs/preview-minimal.png','docs/preview-expanded.png','Build.cmd','Package.cmd','Install Helper.cmd','Start Helper.cmd','Remove Helper.cmd','extension/manifest.json','extension/background.js','extension/page.js','extension/bridge.js','native/Host.cs','native/Preferences.cs','native/AudioSpectrum.cs','native/LocalHelper.cs','native/BitChordOverlayHost.exe','native/BitChordLocalHelper.exe'); $dist=Join-Path $root 'dist'; New-Item -ItemType Directory -Path $dist -Force | Out-Null; Add-Type -AssemblyName System.IO.Compression; Add-Type -AssemblyName System.IO.Compression.FileSystem; $zip=Join-Path $dist 'BitChord-Local-Overlay-Windows.zip'; if(Test-Path -LiteralPath $zip){Remove-Item -LiteralPath $zip -Force}; $a=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create); try{foreach($name in $files){[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($a,(Join-Path $root $name),$name,[IO.Compression.CompressionLevel]::Optimal) | Out-Null}}finally{$a.Dispose()}; Write-Host ('Created '+$zip)"
if errorlevel 1 exit /b 1
exit /b 0


