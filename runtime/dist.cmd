@echo off
rem Testet und baut NordCore.dll und legt sie nach dist, von wo NordCore sie mitnimmt.
rem Nach jeder Aenderung am Spielteil ausfuehren und dist mit committen.
setlocal
cd /d "%~dp0"
call "%~dp0cargo.cmd" test || exit /b 1
call "%~dp0cargo.cmd" build --release || exit /b 1
"%SystemRoot%\System32\findstr.exe" /i /m /c:"%USERNAME%" target\release\nordcore.dll >nul && (
    echo In der DLL steht der Benutzername. Sie wird nicht uebernommen.
    exit /b 1
)
if not exist dist mkdir dist
copy /y target\release\nordcore.dll dist\NordCore.dll >nul || exit /b 1
echo Fertig: runtime\dist\NordCore.dll
