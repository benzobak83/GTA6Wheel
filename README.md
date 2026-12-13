# GTA6Wheel

[Русская версия](README.ru.md)

Drive in GTA VI's offline story mode with a **DirectInput** steering wheel and pedals. The pedals provide analog throttle and braking, and force feedback adds resistance at the wheel. With a compatible webcam, you can look around from the driver's seat using your head and eyes.

**[Download for Windows x64](https://github.com/benzobak83/GTA6Wheel/releases/download/v0.10.1-preview/GTA6Wheel-0.10.1-preview-win-x64.zip)** · [Release and SHA-256 checksum](https://github.com/benzobak83/GTA6Wheel/releases/tag/v0.10.1-preview)

**[Getting started](#getting-started)** · [Controls](#controls) · [Force feedback](#ffb-road) · [Head and gaze tracking](#head-and-gaze-tracking) · [Troubleshooting](#troubleshooting)

## Will my wheel work?

Install your manufacturer's driver, press **Win + R**, and run `joy.cpl`. Open the device properties and check that steering, throttle, and brake each move **a separate axis**. GTA6Wheel uses standard DirectInput axes and supports wheel rotation ranges from 40° to 2160°.

| Setup | What to select |
| --- | --- |
| One wheel | Leave **Auto-detect** selected. The app looks for wheelbases by device type and name. |
| Pedals plugged into the wheelbase | If no separate USB pedals are found, the app reads the pedals through the wheelbase. To always use the wheelbase, select **Pedals → Through wheel**. |
| Separate USB pedals | You can mix brands. The throttle and brake must be on the same pedal set. |
| Multiple wheels or pedal sets, or an unrecognized wheelbase | Open **Devices…**, select the wheel and pedals manually, and click **Save**. |

Detection, axis readings, and calibration loading were verified on a Thrustmaster T300RS with USB pedals. Automated tests cover example device names for the Logitech G29/G920/G923, Thrustmaster T150/T248, MOZA, Fanatec, Simagic, and Simucube. Individual models and FFB direction still require hardware testing.

## Getting started

You need **Windows x64**, **GTA VI 1.0.2.1**, and **Vodka 0.7.0** with VISE (ABI 1.5 or later within 1.x). Vodka launches the game and loads the GTA6Wheel plugin. Install the game and Vodka separately. The webcam and Python are optional for driving.

1. **Download the build.** Open **Releases → Assets** and select `GTA6Wheel-0.10.1-preview-win-x64.zip`. The **Source code** archives are for developers. Extract the entire ZIP into its own folder. It contains the app, plugin, and .NET runtime.
2. **Check the wheel.** Connect the wheel and pedals. Note the full rotation range in the driver's control panel and close it. Double-click **Start.cmd**, check the device names, and click **Check wheel**. In builds with a language selector, the dropdown is at the top right. **System language** uses Russian for a Russian Windows display language and English otherwise. You can also select **Русский** or **English** explicitly.
3. **Calibrate.** Click **Calibrate**, enter the driver's rotation range, and click **Next**. Click **Capture sample** in each position below, then click **Save**.

   | Sample | Wheel position | Pedals |
   | --- | --- | --- |
   | 1 | Center | All released |
   | 2 | Fully left | All released |
   | 3 | Fully right | All released |
   | 4 | Center | Throttle fully pressed |
   | 5 | Center | Brake fully pressed |

4. **Assign buttons.** The T300RS comes with a default layout. For another wheel, open **Buttons and FFB…**, select an action, press the wheel button, and save. You can drive with just the wheel and pedals.
5. **Install the plugin.** Close the game. Click **Install plugin…** and select the folder containing `vodka-launcher.exe`. The installer verifies the Vodka build and copies the plugin to the `plugins` subfolder.
6. **Start driving.** FFB Road defaults to a 75% limit. For the first test with a new wheelbase, reduce **Strength** to **1%** or clear **FFB Road**. Click **Start driving**, leave the launcher open, and start offline story mode through Vodka.
7. **Get into the driver's seat.** Wait for the entry animation to finish. Release both pedals, WASD, the left stick, and the gamepad triggers. Gently apply the throttle and check steering and braking.

On your next drive, open **Start.cmd**, click **Start driving**, and enter story mode. GTA6Wheel saves calibration separately for each wheel and pedal setup. Install the plugin again when updating it.

![GTA6Wheel launcher in Russian, showing wheel calibration, head tracking, FFB Road, and plugin controls](docs/launcher.png)

## Controls

The app reads the wheel, pedals, and buttons. The plugin sends the inputs to the game and returns vehicle motion data for force feedback.

The table describes the T300RS layout. On other wheels, assign **Enter / exit vehicle · Y** and **Look / recenter · PS** to buttons you can reach. The first POV pad works automatically. If your wheel has four separate buttons, assign them to the four directions.

Assigning a button to a new action moves it from its previous action. **Clear** removes one assignment. **Reset** restores the default layout and FFB direction. Click **Save** to apply your changes.

| Action | Control |
| --- | --- |
| Enter or exit a vehicle | △ on the wheel |
| Toggle first-person view | Share |
| Look around manually | D-pad while driving, PS + D-pad on foot |
| Use the phone and other D-pad functions | PS + D-pad while driving, D-pad on foot |
| Recenter tracking | Look straight ahead and hold PS for about 0.75 seconds |
| Disable force feedback while keeping controls active | **F9** in the game |
| Restore force feedback after F9 | **Enable FFB** in the launcher |
| Stop driving controls and the tracker | **Stop** |

After exiting a vehicle, release both pedals. On foot, the throttle moves your character forward and the brake moves them backward. The wheel sets direction while moving.

## FFB Road

Force feedback (FFB) applies force to the wheel. For example, the wheel can pull back toward center during a turn. **FFB Road starts enabled with a 75% limit.** Before driving, set the limit from 1% to 100% or clear **FFB Road**.

FFB requires an X-axis for steering and driver support for ConstantForce. If FFB is unavailable, GTA6Wheel can still send steering and pedal inputs.

> **First force feedback test.** Set the strength to **1%** and turn the wheel slightly in a stationary car. If it pulls away from center, press **F9** and stop driving controls. Open **Buttons and FFB…**, toggle **Invert FFB force**, save, and test again at low strength. GTA6Wheel saves the direction separately for each wheelbase.

Each effect button cycles through 100%, 75%, 50%, 25%, 0%, and back to 100%. The percentage on a button controls that effect. **Strength** sets the overall force limit.

| Button | Effect |
| --- | --- |
| Self-aligning force | How strongly the wheel pulls toward center |
| Damping | Resistance when you turn the wheel quickly |
| Low-force boost | How noticeable small force changes feel |
| Slide | How the force changes when the car slides |
| Vibration | How much vibration you feel through the wheel |
| Impacts | How strongly you feel sudden jolts |

## Head and gaze tracking

The tracker looks for one **GENERAL WEBCAM** with USB ID `1B3F:2247`. In Windows, open **Device Manager → Cameras → Properties → Details → Hardware Ids** and look for `VID_1B3F` and `PID_2247`. Installation requires Python 3.12 x64 with Tk, the `py` command, and an internet connection.

Turn your head to look toward the side of the road. Holding your head there holds the camera angle relative to the vehicle. Looking straight ahead returns the camera forward smoothly. Your gaze adds a small offset. Head tracking works in the driver's seat, with manual camera controls available on foot.

When updating, use the app and plugin from the same archive. Close the game, use **Remove plugin…**, and install the new plugin in the same Vodka folder. Your gaze calibration is kept.

1. Center the webcam above the monitor. Sit as you would while driving and make sure your face is well lit.
2. In **Head tracking**, click **Install tracking**. If tracking is already set up and calibrated, skip to step 4.
3. Select **Calibrate gaze… → Nine-point calibration**. Follow the dot with your eyes and keep your head straight. An orange dot indicates that you should check whether both eyes are visible. Click **Save and close** when done.
4. Select **Enable while driving** and click **Start driving**. The camera defaults to off each time you open the launcher.

Look straight ahead for about one second when the tracker starts. To recenter, look straight ahead, hold **PS** for about **0.75 seconds**, release it, then keep looking straight for a moment. The preview window also has a **Recenter** button.

The default dead zone is 2°. Beyond that, each degree of head movement turns the camera by 3°. For example, a 20° head turn gives a 54° camera turn before gaze offset. For direct mapping, select **Head 1:1** and click **Save**. To keep amplified head movement and turn off gaze adjustment, keep the head gain at 300% and set **Gaze offset** to 0°. If the view jitters, increase the dead zone or smoothing. Click **Defaults** to restore the amplified preset.

Frames stay in memory and are processed on your computer. The profile stores settings and numerical calibration results. The tracker stops moving the camera in menus, while paused, or when the game loses focus. The webcam stays active until you click **Stop**.

## Troubleshooting

- **Wheel not detected.** Open **Devices… → Refresh list**. Select the wheel manually if it appears. Otherwise, check the driver, USB connection, and PC mode in `joy.cpl`.
- **You connected a different wheel.** If the old wheel was selected manually, choose **Auto-detect** or select the new wheelbase. Restart driving controls after reconnecting USB.
- **Calibration fails.** If you see **Shared axis detected**, enable separate pedal axes in the driver. Move only one input at a time during calibration. Calibrate again after changing the rotation range or how the pedals connect.
- **The plugin won't install.** Close the game and select the folder containing `vodka-launcher.exe`, `vodka.exe`, `vise_core.dll`, and the `plugins` folder. The installer checks the Vodka version and checksum.
- **The app reads the wheel but the car won't move.** Confirm that Vodka has the plugin from the same GTA6Wheel build enabled. After pausing or switching windows, return to the game and release the pedals, WASD, the left stick, and the triggers.
- **Tracking won't install.** Run `py -3.12 --version` to check Python 3.12 and verify write access to the app folder. Tracking is installed in `.tracking`.
- **Head or eye movement doesn't turn the camera.** Select **Enable while driving** and get into the driver's seat. Check the tracking status and confirm that the game loaded the Head Look plugin.
- **The camera doesn't detect your eyes.** Close other programs using the camera and check its USB ID and lighting. With a weak gaze signal, the tracker can use head movement alone.

## Updating and removal

Close the game. Click **Remove plugin…** and select the Vodka folder. To update, extract the new archive into its own folder, open **Start.cmd**, and install the plugin from that build. If you use tracking, install it in the new folder.

To uninstall, remove the plugin, close the app, and delete its folder. `%LOCALAPPDATA%\GTA6Wheel` holds wheel calibration (`profiles` and the older `profile.json`), device selection (`devices.json`), button assignments and force direction (`wheels`), language selection (`ui-language.txt`), the Head Look profile (`look-pose-v1.json`), the older gaze profile (`look-v1.json`), and logs. Keep that folder to reuse your settings.

## License

GTA6Wheel is an independent project under the [MIT license](LICENSE). See the [third-party notices](THIRD-PARTY-NOTICES.md) and [changelog](CHANGELOG.md).

<!-- source-build -->

## Building from source

On Windows x64, install the .NET 8 SDK and Zig 0.15.2. Add Zig to PATH or set `ZIG_EXE` to the full path of `zig.exe`. Run these commands in PowerShell from the repository root.

```powershell
./plugin/build.ps1
./Start.cmd
```

[Detailed manual and button layout](docs/manual.md) · [Tests and release packaging](CONTRIBUTING.md)
