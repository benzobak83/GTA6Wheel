# GTA6Wheel

[Русский](README.ru.md)

Drive in offline GTA VI story mode with a **DirectInput** wheel and pedals. Use analog throttle and brake, feel the road through force feedback, and look around from the driver's seat with an optional webcam.

**[Download for Windows x64](https://github.com/benzobak83/GTA6Wheel/releases/download/v0.10.0-preview/GTA6Wheel-0.10.0-preview-win-x64.zip)** · [Release and SHA-256](https://github.com/benzobak83/GTA6Wheel/releases/tag/v0.10.0-preview)

[Getting started](#getting-started) · [Controls](#controls) · [FFB Road](#ffb-road) · [Head Look](#head-look) · [Troubleshooting](#troubleshooting)

## Will my wheel work?

Install your manufacturer's driver and open **Win + R → joy.cpl**. Check that the wheel, throttle, and brake move three separate indicators. GTA6Wheel supports standard DirectInput axes and wheel rotation from 40° to 2160°.

| Hardware | Device selection |
| --- | --- |
| One wheel base | Leave the wheel on **Auto-detect**. |
| Pedals plugged into the wheel | Auto-detection uses base pedals when it finds no separate USB pedals. Select **Through wheel** to force this mode. |
| Separate USB pedals | You can mix brands. Both throttle and brake must be on the same pedal device. |
| Multiple devices or an unnamed base | Open **Devices…**, select your wheel and pedals, and click **Save**. |

A T300RS with USB pedals was checked for discovery, axis readings, and profile loading. Tests cover example device names for the Logitech G29/G920/G923, Thrustmaster T150/T248, MOZA, Fanatec, Simagic, and Simucube. Individual models and FFB direction still require hardware testing.

## Getting started

You need **Windows x64**, **GTA VI 1.0.2.1**, and **Vodka 0.7.0** with VISE (ABI 1.5 or later in the 1.x series). Install the game and Vodka separately. Python and the webcam are optional for driving.

1. Download `GTA6Wheel-0.10.0-preview-win-x64.zip` from **Releases → Assets** and extract the whole archive. It includes the launcher, plugin, and .NET runtime.
2. Connect your wheel and pedals, check the full steering angle in the driver panel, and close that panel. Open **Start.cmd**. In builds with language support, click **English** in the top-right corner. Click **Check wheel** to check the devices.
3. Click **Calibrate**, enter the full wheel angle from the driver, and click **Next**. Click **Capture sample** in each position below, then **Save**.

   | Sample | Wheel | Pedals |
   | --- | --- | --- |
   | 1 | Centered | All released |
   | 2 | Left stop | All released |
   | 3 | Right stop | All released |
   | 4 | Centered | Only throttle fully pressed |
   | 5 | Centered | Only brake fully pressed |

4. The T300RS has a standard layout. On other wheels, open **Buttons and FFB…**, select each action, press its wheel button, and save. You can drive with just the wheel and pedals.
5. Close the game. In **Vodka plugin**, click **Choose folder…**, select the directory containing `vodka-launcher.exe`, then click **Install**. The installer checks the Vodka build and copies the plugin to `plugins`.
6. FFB Road defaults to 75%. For the first check on a new wheel base, set **Strength** to **1%** or clear **FFB Road**. Click **Start driving**, leave the launcher open, and enter offline story mode through Vodka.
7. Get into the driver's seat and wait for the entry animation to finish. Release the pedals, WASD, the left stick, and the triggers. Press the throttle lightly, then check steering and braking.

For the next drive, open **Start.cmd**, click **Start driving**, and enter story mode. Each wheel and pedal setup has a separate calibration saved between runs.

## Controls

The launcher reads the wheel, pedals, and buttons. The plugin sends input to the game and returns vehicle motion data for force feedback. The table shows the default T300RS controls. On other models, use the actions you assigned. The first POV hat works automatically. If your wheel has four direction buttons, bind them individually.

| Action | T300RS control |
| --- | --- |
| Enter or exit a vehicle | △ |
| Toggle first-person view | Share |
| Look around manually | D-pad while driving, PS + D-pad on foot |
| Use the phone and other D-pad functions | PS + D-pad while driving, D-pad on foot |
| Recenter Head Look | Look straight ahead and hold PS for about 0.75 s |
| Turn off active FFB while keeping wheel input | F9 in the game |
| Restore FFB after F9 | **Enable FFB** in the launcher |
| Stop wheel input and the tracker | **Stop** |

Assigning a button again moves it to the new action. **Unbind** clears a binding. **Reset** restores the initial bindings and FFB direction. Click **Save** to apply changes.

On foot, release both pedals after leaving the vehicle. Throttle moves you forward, brake moves you backward, and the wheel steers your direction of movement.

## FFB Road

Force feedback requires the X steering axis and driver support for ConstantForce. If that support is unavailable, the launcher continues sending wheel and pedal input. The overall limit is 75% by default and can be set from 1% to 100%.

For the first test, set **1%** and turn the wheel slightly while the vehicle is stationary. If the wheel pulls away from center, press **F9** and stop. In **Buttons and FFB…**, toggle **Invert FFB force**, save, and test again at low strength. FFB direction is saved per wheel base.

While driving, each effect button cycles through 100% → 75% → 50% → 25% → 0% → 100%. The overall limit applies at every setting.

| Effect | What it adjusts |
| --- | --- |
| Centering | Force pulling the wheel toward center |
| Damping | Resistance when turning the wheel quickly |
| Low forces | Strength of small force changes |
| Slide | Force changes when the tires slide |
| Vibration | Wheel vibration |
| Impacts | Sharp jolts |

## Head Look

The tracker expects one **GENERAL WEBCAM** with USB ID `1B3F:2247`. In Device Manager, open your camera's **Properties → Details → Hardware Ids** and look for `VID_1B3F` and `PID_2247`. Installation requires Python 3.12 x64 with Tk, the `py` command, and internet access.

1. Mount the camera centered above or below the screen. Sit in your driving position with your face well lit.
2. Under **Head Look**, click **Install tracking** if needed, then **Set up Head Look…**.
3. Look straight ahead while the tracker finds the center. Turn your head to check the preview. Click **Recenter** to set a new center, then **Save and close**.
4. Select **Enable while driving** and click **Start driving**. The camera starts disabled each time you open the launcher.

The camera follows your head while you're in the driver's seat. Hold PS for about 0.75 seconds while looking straight ahead to recenter. The D-pad takes priority for manual look. On foot, use the manual camera controls.

**Settings** includes head gain, limits, dead zone, and smoothing. The default head gain is 250%, with limits of 85° horizontally and 25° vertically, a 3° dead zone, and 120 ms of smoothing. **Horizontal only** is enabled by default. **Head 1:1** sets 100% gain and a 0° dead zone. **Defaults** restores the initial settings.

Frames are processed locally and are never recorded. The tracker stops moving the camera in menus, while paused, and whenever the game loses focus. The webcam stays active until you click **Stop**.

## Troubleshooting

- **Wheel missing.** Use **Devices… → Refresh list**. Select the wheel manually if listed. Otherwise check the driver, USB connection, and PC mode in `joy.cpl`.
- **Different wheel or pedals.** Use **Auto-detect** or select the new hardware. Restart wheel input after reconnecting USB.
- **Calibration fails.** For a shared-axis error, enable separate pedal axes in the driver. Move only the requested control in each sample. Recalibrate after changing the steering range or pedal connection.
- **Plugin installation fails.** Close the game and choose the folder containing `vodka-launcher.exe`, `vodka.exe`, `vise_core.dll`, and `plugins`. The installer verifies the Vodka version and checksum.
- **Vehicle ignores wheel input.** Check that Vodka enabled the plugin from the same GTA6Wheel build. After pausing or Alt+Tab, return to the game and release the pedals, WASD, the left stick, and the triggers.
- **Tracking installation fails.** Check `py -3.12 --version` and write permissions for the application folder. Dependencies are installed under `.tracking`.
- **Head movement has no effect.** Check **Enable while driving**, sit in the driver's seat, and read the status under **Head Look**. Verify that the matching plugin is installed.
- **Face tracking drops.** Close other apps using the camera and check its USB ID and lighting.

## Updates and removal

Close the game. To update, extract the new archive into its own folder, open **Start.cmd**, and choose **Update** under **Vodka plugin**. Install tracking in the new folder if you use it. To uninstall, use **Remove** under **Vodka plugin**, close GTA6Wheel, and delete its folder.

`%LOCALAPPDATA%\GTA6Wheel` contains calibration (`profiles` and the legacy `profile.json`), device selection (`devices.json`), button and FFB direction settings (`wheels`), Head Look settings (`look-pose-v1.json`), legacy gaze settings (`look-v1.json`), the language choice (`language.txt`), and logs. Keep this folder to reuse your settings.

## License

GTA6Wheel is an independent project under the [MIT license](LICENSE). See the [third-party notices](THIRD-PARTY-NOTICES.md) and [changelog](CHANGELOG.md).

<!-- source-build -->

## Build from source

On Windows x64, install the .NET 8 SDK and Zig 0.15.2. Add Zig to PATH or set `ZIG_EXE` to the full path of `zig.exe`. Run these commands in PowerShell from the repository root.

```powershell
./plugin/build.ps1
./Start.cmd
```

[Detailed manual](docs/manual.en.md) · [Development and release packaging](CONTRIBUTING.md)
