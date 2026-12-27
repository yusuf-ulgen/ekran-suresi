@echo off
rem Windows'ta hazir gelen .NET Framework derleyicisiyle EkranSuresi.exe'yi yeniden derler.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
taskkill /im EkranSuresi.exe /f >nul 2>&1
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /win32icon:app.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /out:EkranSuresi.exe EkranSuresi.cs Ozellikler.cs
if errorlevel 1 (echo Derleme basarisiz. & pause & exit /b 1)
echo Derleme tamam.
pause
