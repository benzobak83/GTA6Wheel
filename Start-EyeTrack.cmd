@echo off
setlocal
cd /d "%~dp0"
set "PYTHONUTF8=1"
set "PY=.tracking\Scripts\python.exe"
set "CHECK=import mediapipe,cv2,cv2_enumerate_cameras,PIL.ImageTk,tkinter; mediapipe.solutions.face_mesh"
if not exist ".tracking\Scripts\python.exe" (
  py -3.12 -m venv .tracking
  if errorlevel 1 goto failed
)
"%PY%" -c "%CHECK%" 2>nul
if errorlevel 1 (
  "%PY%" -m pip install --disable-pip-version-check -r tracking\requirements.txt
  if errorlevel 1 goto failed
  "%PY%" -c "%CHECK%"
  if errorlevel 1 goto failed
)
echo ready> ".tracking\ready"
if /i "%~1"=="--install-only" exit /b 0
if exist "Start.cmd" (
  call Start.cmd
) else (
  start "" "%~dp0..\GTA6Wheel Launcher.exe"
)
exit /b %errorlevel%
:failed
if /i "%~1"=="--install-only" exit /b 1
pause
exit /b 1
