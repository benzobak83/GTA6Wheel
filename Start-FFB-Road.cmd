@echo off
setlocal
cd /d "%~dp0"
dotnet build src -c Release --artifacts-path src\bin\road
if errorlevel 1 (
  pause
  exit /b 1
)
"src\bin\road\bin\GTA6Wheel\release\GTA6Wheel.exe" --ffb-road
if errorlevel 1 pause
