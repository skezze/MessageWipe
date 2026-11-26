@echo off
setlocal
dotnet --list-runtimes 2>nul | findstr /B /L /C:"Microsoft.NETCore.App 10." >nul
if errorlevel 1 (
    echo Install the .NET 10 Runtime from the official Microsoft website, then run this launcher again.
    start "" "https://dotnet.microsoft.com/download/dotnet/10.0"
    pause
    exit /b 1
)
dotnet "%~dp0MessageWipe.dll"
if errorlevel 1 pause
