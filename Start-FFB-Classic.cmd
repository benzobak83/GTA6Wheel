@echo off
setlocal
cd /d "%~dp0"
dotnet build src -c Release --artifacts-path src\bin\classic
if errorlevel 1 (
  pause
  exit /b 1
)
"src\bin\classic\bin\GTA6Wheel\release\GTA6Wheel.exe" --ffb-classic
if errorlevel 1 pause
