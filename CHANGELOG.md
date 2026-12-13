# Changelog

[Русский](CHANGELOG.ru.md)

## Unreleased

- Added English and Russian to the launcher, wheel console, and Head Look setup. The launcher remembers the selected language.
- Added English and Russian READMEs, manuals, and contributor guides.

## 0.10.0-preview

- Head Look holds the view relative to the vehicle and returns the camera forward smoothly. Added additional gaze movement, the **Head 1:1** preset, and plugin status in the launcher.
- While driving, the D-pad moves the camera and PS + D-pad controls the phone. The combinations are reversed on foot.
- Detects DirectInput wheels and separate USB pedals from different manufacturers. Select devices manually in **Devices…** or list them in the console with `--devices`.
- Saves calibration per wheel and pedal setup. Existing T300RS profiles remain compatible. The rotation range now goes up to 2160°. Update the plugin with the app.
- **Buttons and FFB…** lets you bind actions and set FFB direction separately for each wheel. The T300RS keeps its standard layout.
- FFB Road defaults to a 75% limit for all models. Use 1% for the first direction check on a new wheel base. Wheel input stays available when force feedback is unavailable.

## 0.9.2-preview

- Install GENERAL WEBCAM eye and head tracking, run nine-point calibration, and adjust six tracking settings in the launcher.
- Horizontal and vertical movement are tracked independently, so a slight tilt does not prevent looking sideways.
- Tracking moves the camera from the driver's seat, including while driving with WASD.
- The archive includes `Start.cmd` and a quick-start guide with a screenshot.

## 0.9.1-preview

- Road became the sole FFB mode, enabled by default in the launcher at 75%. Clear **FFB Road** to drive with force feedback off.

## 0.9.0-preview

- The standalone launcher offers FFB Classic and FFB Road. The limit ranges from 1% to 100% and defaults to 75% in the launcher and console.
- Toggle force feedback and adjust six Road effects during a drive.
- Added gaze and head-based camera control with GENERAL WEBCAM. Launch the optional module with `Start-EyeTrack.cmd`.

## 0.8.0-preview

- Windows launcher with wheel diagnostics, guided calibration, and start and stop controls.
- Install or remove the ASI from the launcher.
- Standalone Windows x64 archive with SHA-256.
- Analog throttle and brake through a virtual SDL3 gamepad on the compatible Vodka build.
- Classic and Road are available for source-build testing. The preview archive runs with FFB off.
