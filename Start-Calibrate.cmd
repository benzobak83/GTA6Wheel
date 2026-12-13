@echo off
setlocal
cd /d "%~dp0"
if not exist "src\bin\s3\bin\GTA6Wheel\release\GTA6Wheel.exe" (
  dotnet build src -c Release --artifacts-path src\bin\s3
  if errorlevel 1 (
    pause
    exit /b 1
  )
)
"src\bin\s3\bin\GTA6Wheel\release\GTA6Wheel.exe" --calibrate
