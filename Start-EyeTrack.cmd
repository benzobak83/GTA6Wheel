@echo off
setlocal
cd /d "%~dp0"
if not exist ".tracking\Scripts\python.exe" (
  py -3.12 -m venv .tracking
  if errorlevel 1 goto failed
)
".tracking\Scripts\python.exe" -c "import mediapipe,cv2,cv2_enumerate_cameras,PIL,tkinter" 2>nul
if errorlevel 1 (
  ".tracking\Scripts\python.exe" -m pip install -r tracking\requirements.txt
  if errorlevel 1 goto failed
)
if exist "GTA6Wheel.Launcher.exe" (
  start "" "%~dp0GTA6Wheel.Launcher.exe"
) else (
  call Start.cmd
)
exit /b %errorlevel%
:failed
pause
exit /b 1
