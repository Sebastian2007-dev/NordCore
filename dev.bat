@echo off
rem Baut und startet NordCore aus dem Quellcode.
rem   dev.bat        starten (Doppelklick reicht)
rem   dev.bat test   nur die Tests
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo Das .NET 10 SDK fehlt: https://dotnet.microsoft.com/download
    goto fail
)

if /i "%~1"=="test" (
    dotnet test
    if errorlevel 1 goto fail
    exit /b 0
)

if not "%~1"=="" (
    echo Unbekannt: %~1 - erlaubt ist nur: test
    goto fail
)

"%SystemRoot%\System32\tasklist.exe" /fi "imagename eq NordCore.App.exe" 2>nul | "%SystemRoot%\System32\find.exe" /i "NordCore.App.exe" >nul
if not errorlevel 1 (
    echo NordCore ist noch offen. Bitte zuerst beenden, sonst klappt der Neubau nicht.
    goto fail
)

echo NordCore wird gebaut und gestartet ...
dotnet run --project src\NordCore.App
if errorlevel 1 goto fail
exit /b 0

:fail
rem Fenster offen lassen, damit die Meldung lesbar bleibt.
pause
exit /b 1
