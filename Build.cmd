@echo off
setlocal
title Build BitChord Local Overlay
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo The .NET Framework 4.x C# compiler could not be found.
    exit /b 1
)
"%CSC%" /nologo /target:winexe /out:"%~dp0native\BitChordOverlayHost.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "%~dp0native\Host.cs" "%~dp0native\Preferences.cs" "%~dp0native\AudioSpectrum.cs"
if errorlevel 1 exit /b 1
"%CSC%" /nologo /target:winexe /out:"%~dp0native\BitChordLocalHelper.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "%~dp0native\LocalHelper.cs"
if errorlevel 1 exit /b 1
echo Build completed.
exit /b 0

