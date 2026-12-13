@echo off
setlocal
cd /d "%~dp0"
if exist "GTA6Wheel.Launcher.exe" (
  start "" "%~dp0GTA6Wheel.Launcher.exe"
  exit /b
)
dotnet build launcher -c Release
if errorlevel 1 (
  echo Start failed. Check that the .NET 8 x64 SDK is installed.
  pause
  exit /b 1
)
start "" "%~dp0launcher\bin\Release\net8.0-windows\GTA6Wheel.Launcher.exe"
