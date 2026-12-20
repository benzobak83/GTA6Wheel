# Changelog

[Русская версия](CHANGELOG.ru.md)

## 0.13.0 · Build 2 (0.13.0.2)

- **Drive** shows connected devices, steering angle while driving and RPM with FFB active. Adjust nine effects and toggle dynamic FOV here. Click the angle range to open the camera settings.
- **Understeer** reduces centering force as the car runs wide. **Slide** stays independent. **Engine** follows RPM and **Shifts** adds a short pulse on a suspected upshift. For both RPM effects, choose **Vodka plugin → Update**.
- **Tune vibration** lets you set strength and frequency at idle and 7000 RPM, plus bump strength and threshold. All six settings take effect immediately and save automatically.
- Under **Wheel and pedals → Buttons and FFB…**, press a wheel button to highlight its action. Swap or move an assigned button. **Esc** cancels capture, **Ctrl+Z** undoes a change and **Ctrl+S** saves the layout.
- The driving log now includes RPM, engine and shift feedback, a traction reading and estimated understeer.

## 0.13.0 · Original build

First standard Windows x64 release. The game code is unchanged from 0.13.0-preview. The ZIP includes a revised setup guide, an FFB simulation graph and a wheel compatibility table. OpenTrack remains experimental.

## 0.13.0-preview

- Added experimental **OpenTrack (UDP)** as a Head Look source. Test the signal before launching the game, invert either axis, use horizontal tracking only and recenter with PS. No Python or virtual gamepad is required for OpenTrack.
- Tested with simulated UDP packets. The full OpenTrack setup in GTA VI remains untested.

## 0.12.1-preview

- Dynamic cockpit FOV now detects compatible camera code at startup, even when Vodka updates move the camera settings. If detection fails, Vodka keeps its default FOV.

## 0.12.0-preview

- Native cockpit FOV now widens smoothly from 90° to 110° between 20 and 160 km/h. Adjust the angles, speeds and smoothing (default 350 ms) in the launcher. Dynamic FOV requires the verified Vodka 0.7.3 build with VISE. VIper is unnecessary.
- Tap **Share** or press **F7** to change views. Hold **Share** and use the D-pad or press **Ctrl + arrows** to adjust the view. ↑/↓ change the angle by 2°, ← restores Vodka’s setting and → restores your profile.
- **Release both pedals before entering the vehicle or returning to the game.** Steering and held pedals take effect as soon as fresh input arrives, including after a pause or Alt+Tab.

## 0.11.2-preview

- Choose a webcam in **Set up Head Look…**. A single camera opens automatically. The app remembers your selection.
- Click **Install** and select the folder containing `vodka.exe`. The installer checks for VISE, creates `plugins` if needed and accepts different Vodka builds.

## 0.11.1-preview

- Choose horizontal-only eye assist independently of head pitch. The launcher remembers the Vodka folder for plugin updates and removal.
- Head Look defaults to 300% yaw gain and 18% pitch gain. Horizontal and vertical limits are 110° and 33°, with a 2° dead zone and 81 ms smoothing. Eye assist is off by default.

## 0.11.0-preview

- Smoother side views and independent yaw and pitch control. Releasing the D-pad no longer forces a return to center. Hold PS for 0.75 seconds to recenter.
- Head Look defaults to 230% yaw gain and 151% pitch gain, limits of 110° and 20°, a 2° dead zone and 75 ms smoothing. Gaze offset starts at 0°. Turn off vehicle camera auto-centering in Vodka when using head tracking.
- Eye tracking is optional. Select **Calibrate eyes…** and follow the nine points with your eyes while keeping your head straight.

## 0.10.1-preview

- The launcher defaults to the Windows display language, with English as the fallback. The launcher, console, and webcam calibration support English and Russian. Language choice is saved.

## 0.10.0-preview

- Head Look holds the view relative to the vehicle and returns the camera smoothly to center. It supports gaze offset, a **Head 1:1** preset, and plugin status in the launcher.
- While driving, the D-pad moves the camera and PS + D-pad controls the phone. On foot, those bindings swap.
- DirectInput wheels and separate USB pedals can be detected across brands. Select them manually in **Devices…** or list them in the console with `--devices`.
- Each wheel and pedal setup has a separate calibration profile. Existing T300RS profiles still work. Wheel rotation ranges now go up to 2160°. Update the app and plugin together.
- **Buttons and FFB…** lets you assign buttons and set the force direction separately for each wheel. The T300RS keeps its standard layout.
- FFB Road defaults to a 75% limit on all wheels. Test the direction at 1% on a new wheelbase. Axis input remains available if FFB is unavailable.

## 0.9.2-preview

- The launcher can install head and gaze tracking for GENERAL WEBCAM, guide you through nine-point calibration, and adjust six tracking options.
- The tracker processes horizontal and vertical movement independently. You can look sideways even if your head is tilted slightly.
- Tracking controls the view only in the driver's seat, including while driving with WASD.
- The archive includes `Start.cmd` to launch the app and a quick-start guide with a screenshot.

## 0.9.1-preview

- Road became the only FFB mode. The launcher enables it by default with a 75% limit. Clear **FFB Road** to drive without force feedback.

## 0.9.0-preview

- The self-contained app supports FFB Classic and FFB Road. The limit ranges from 1% to 100% and defaults to 75% in the launcher and console.
- The launcher lets you toggle force feedback and adjust six Road effects while driving.
- The plugin supports head and gaze tracking with GENERAL WEBCAM. The optional module starts through `Start-EyeTrack.cmd`.

## 0.8.0-preview

- One Windows launcher for checking the wheel, calibrating step by step, and starting or stopping driving controls.
- Install and remove the ASI from the launcher.
- Self-contained Windows x64 archive with a SHA-256 checksum.
- Analog throttle and brake through a virtual SDL3 gamepad in the compatible Vodka build.
- Classic and Road are available for testing from source. The preview archive runs driving controls without force feedback.
