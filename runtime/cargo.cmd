@echo off
rem Ruft Cargo mit dem GNU-Compiler auf. Visual Studio ist nicht noetig, aber ein GCC fuer Lua:
rem WinLibs (https://winlibs.com, UCRT) nach %LOCALAPPDATA%\NordCore-Build\mingw64 entpacken.
setlocal
set "RUSTUP_TOOLCHAIN=stable-x86_64-pc-windows-gnu"
set "PATH=%LOCALAPPDATA%\NordCore-Build\mingw64\bin;%PATH%"
rem Sonst stehen eigene Ordner samt Benutzername in der fertigen DLL. In dieser Variable sind Leerzeichen erlaubt.
set "CARGO_ENCODED_RUSTFLAGS=--remap-path-prefix=%USERPROFILE%=~"
cargo %*
