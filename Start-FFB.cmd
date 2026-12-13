@echo off
setlocal
cd /d "%~dp0"
dotnet build src -c Release --artifacts-path src\bin\s7
if errorlevel 1 (
  pause
  exit /b 1
)
"src\bin\s7\bin\GTA6Wheel\release\GTA6Wheel.exe" --ffb
if errorlevel 1 pause
