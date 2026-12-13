# GTA6Wheel manual

[Русская версия](manual.ru.md) · [Quick start](../README.md)

GTA6Wheel adds DirectInput wheel and pedal support on Windows x64 for GTA VI 1.0.2.1 with Vodka 0.7.0. In the launcher, select **System language**, **Русский**, or **English** in the top-right dropdown. The console and camera calibration use the saved choice.

## GENERAL WEBCAM tracking

The tracker supports one GENERAL WEBCAM with USB VID 1B3F and PID 2247. Open **Start.cmd** and select **Install tracking** under **Head tracking** if the module is missing. Installation in `.tracking` requires Python 3.12 x64 with Tk, the `py` command, and internet access. Use an app and plugin from the same build. The plugin must support the POS1 camera data. Close the game and remove the old plugin through the launcher before updating it.

1. Mount the camera at the center of the monitor, light your face, and sit in your driving position. Click **Calibrate gaze…** and check that both eyes are visible.
2. Select **Nine-point calibration**. Follow the dot with your eyes while keeping your head straight. An orange dot indicates that you should check your position or lighting. Press Esc to cancel.
3. Check yaw and pitch in the preview. Both should be near zero when you look straight ahead. Rightward yaw is positive and upward pitch is negative. When the gaze signal is weak on either axis, head tracking can still work on that axis. Look straight ahead and click **Recenter** to set the center again.
4. Click **Save and close**, select **Enable while driving**, and click **Start driving**. Clear **FFB Road** for the first camera test. In offline story mode, take the driver's seat in a supported vehicle, release the pedals, and look straight ahead before looking to the side.

In **Settings**, adjust head gain (300% by default), gaze offset (16°), horizontal and vertical limits (85° and 25°), dead zone (2°), and smoothing (65 ms). **Head 1:1** sets gain to 100%, dead zone to 0°, and gaze offset to 0°. **Defaults** restores the original values. **Save** records the settings and keeps the calibration points.

Look straight ahead while the tracker finds its center. To recenter while driving, hold PS for 0.75 seconds with the D-pad released, then look straight for another half second. The D-pad takes priority for manual look while held. Tracking resumes afterward. Blinking can leave head tracking active. When the face is out of view, the plugin waits for a new pose before controlling the camera again.

Frames are processed locally in memory. The app writes `%LOCALAPPDATA%\GTA6Wheel\look-pose-v1.json`. If it is missing, the tracker can read gaze calibration from the older `look-v1.json` and preserve that file. The camera stays active until driving controls stop. The plugin sends camera angles only from a supported driver's seat in offline story mode. Menus, pause, window focus loss, character entry and exit, passengers, and on-foot movement suspend positional camera control. In `vise.log`, `pose=1` indicates that pose input is allowed and `targetCd` gives the requested angles in hundredths of a degree.

## S1 — Calibration outside the game

The Windows console tool reads device information and axes through nonexclusive DirectInput. Calibration and diagnostics require neither the game nor Vodka. The FFB capability shown in diagnostics comes from the driver.

Run these commands from the GTA6Wheel folder with the .NET 8 x64 SDK. The first run restores packages from NuGet.

```powershell
dotnet build src -c Release
dotnet test tests -c Release
dotnet run --project src -c Release -- --demo
```

The demo uses samples in memory and needs neither DirectInput hardware nor a calibration file.

### Device selection and calibration

Connect the wheel and pedals. Run `dotnet run --project src -c Release -- --devices` to list connected devices. The console uses the selection from **Start.cmd → Devices…**. Select **Through wheel** to read pedals connected to the wheelbase. Check the rotation range and separate pedal axes in the manufacturer's settings, close that panel, and run diagnostics.

```powershell
dotnet run --project src -c Release -- --diagnose
dotnet run --project src -c Release -- --axes
```

Check the name, device IDs, FFB capability, and axes. Separate pedals appear as **USB pedals**. Press the throttle and brake one at a time in the raw axis monitor and confirm that separate axes move. Restart the tool after changing the connected devices.

```powershell
dotnet run --project src -c Release
```

1. Enter the full rotation range from the wheel driver, from 40° to 2160°.
2. Hold each position and press Enter. Capture center with all pedals released, full left, full right, center with full throttle only, and center with full brake only.
3. The first profile is saved after five valid samples. Press Enter to confirm replacing an existing profile. If a sample is rejected, the wizard explains the reason and lets you retry without re-entering the angle. Type Q and press Enter to cancel.
4. After the profile is saved and verified, the console opens the calibrated axis monitor. Press Esc or Q to exit. If input or output is redirected, the tool prints a single reading.

Profiles are stored in `%LOCALAPPDATA%\GTA6Wheel\profiles\<wheel-and-pedals>\profile.json`. A matching setup can still use the legacy `profile.json` in the root. The app checks the format version, device and model IDs, axis configuration and ranges, and samples. An incompatible or corrupt profile starts calibration. An existing profile is replaced atomically after validation and confirmation.

Recalibrate after changing the driver, wheel range, or pedal mode, since those changes may leave device IDs and axes unchanged.

```powershell
dotnet run --project src -c Release -- --calibrate
```

The current calibration thresholds allow other axes to move up to 2% of their DirectInput range during a sample. Each pedal and each half of wheel travel must cover at least 10% of its axis range. The wheel stops must be on opposite sides of center. Mapped readings account for inversion and clamp at the endpoints. The profile also rejects pedal crosstalk if full throttle produces a nonzero mapped brake reading or full brake produces nonzero throttle.

### T1 hardware acceptance

1. After calibration, check 0% at center and with pedals released. Check −100% at the left stop and +100% at the right stop.
2. Move each pedal separately through 0%, 25%, 50%, and 100%, then back. The other pedal should stay at 0%.
3. Reopen the console without arguments. Verify that the profile and angle reload and that the readings repeat.
4. Run `--calibrate` and cancel. Then run it again and capture an invalid sample, such as leaving the throttle released on the throttle step. Verify the explanation and confirm that the previous profile still loads.
5. Disconnect the wheel or pedals while the monitor is running. Verify that readings stop with an explanation. Record the driver version, pedal model, range, readings, and outcome.

## S2 — Test drive through VISE

With no bridge, the plugin runs in diagnostic mode. Use [Start-Drive.cmd](../Start-Drive.cmd) (`--drive`) for a drive without force feedback. Since 0.3.2, the bridge accepts any wheel position once both pedals are released. Steering is sent directly. Analog pedals, on-foot input, and wheel buttons use an SDL3 controller inside Vodka.

1. Connect the wheel and pedals, close other bridge instances, and run **Start-Drive.cmd**. Check the displayed rotation range and that both pedals read zero.
2. Start offline story mode through Vodka and take the driver's seat. Supported categories include cars, pickups, SUVs, vans, trucks, service and special vehicles, buggies, and karts. Restart the game after updating the plugin.
3. Wait for the entry animation, then release the pedals, WASD, the left stick, and the triggers. A fresh sample with both pedals at or below 2% enables driving input at the current wheel position. Gently apply throttle and test steering and braking.
4. Repeat step 3 after a pause, Alt+Tab, changing vehicles, a link outage, or an input conflict. Press Ctrl+C in the bridge window to stop.

The center comes from the S1 profile. Physical left steering reads negative in the console and `--bridge`. In `--drive` the first `axes` value in `vise.log` has the opposite sign because the bridge inverts steering for the game. Throttle and brake keep their sign. Verify both steering directions while rolling slowly forward.

In `vise.log`, `waiting-for-fresh-sample` means the plugin is waiting for a fresh frame and sample. `release-pedals` means the pedals must be released. `active` means commands are being sent. `sentSteer/Throttle` contains the last commands. `keyboard-driving` and `gamepad-driving` mark temporary priority for those inputs. Conflict detection reads WASD and controller axes opened by Vodka through SDL3. Custom bindings and HID devices outside SDL3 can escape detection. Command logs show transmission, so verify vehicle response separately.

### On foot

Release both pedals when leaving the vehicle. Throttle and brake move the left stick forward and back, and the wheel steers movement relative to the camera. The first 5° of rotation from center are free, and at 90° or a shorter steering stop the movement becomes fully sideways. Releasing both pedals stops movement at any wheel angle. Use PS + D-pad for manual look and △ to enter or exit a vehicle.

Pausing, losing focus, or entering a vehicle resets on-foot movement. Release the pedals after returning if the log shows `release-pedals-on-foot`. Force feedback applies only while driving.

### Buttons and transmission

In `--drive` and `--ffb`, choose an action in **Buttons and FFB…** and press a wheel button. The first POV pad is detected automatically. Other actions start unassigned on new wheelbases. The T300 family uses the standard PC layout. [T300RS manual](https://ts.thrustmaster.com/download/accessories/Manuals/T300RS/T300_RS_manual.pdf#page=13)

| On the wheel | In the game |
| --- | --- |
| ×, ○, □, △ | A, B, X, Y |
| Left and right paddles | LB and RB |
| L2 and R2 | Full LT and RT |
| Share and Options | F7 (first-person view) and Menu |
| L3 and R3 | Left and right stick clicks |
| D-pad | Camera while driving, normal D-pad on foot or while paused |
| PS + D-pad | Phone and other D-pad functions while driving, camera on foot |

Share sends a single F7 press to the focused Vodka window. Holding it does not repeat the press, and the simultaneous View command is disabled. Share is skipped while Alt, Shift, Ctrl, Win, or F7 is held, while paused, or when the window loses focus. A press of PS by itself sends Guide, which has no assigned action in Vodka. The pedals act as analog R2 and L2, while the trigger buttons press them fully. Brake input overrides throttle from either source. After returning to the game, release held buttons to avoid reusing stale input. The `padId` and `buttons` fields show the SDL controller ID and button mask. To check SDL buttons separately after building tests, run `./plugin/bin/test.exe --buttons "$v/SDL3.dll"`.

The game handles automatic shifting. The plugin leaves the transmission alone. The 1.0.2.1 profile exposes gear count and gear range natives. Sequential shifting by constraining and then restoring that range still needs testing. The named API has no identified direct shift, current gear, or clutch operation.

### Building and installing

Install .NET 8 SDK and Zig 0.15.2 on Windows x64. Set `$env:ZIG_EXE` to the full executable path or add Zig to PATH. The script also looks in `%TEMP%\GTA6Wheel-toolchain\ziglang`. It reuses or downloads the VISE header and verifies its SHA-256 checksum. Close the game before installing. [VISE header](https://github.com/letilav0/VISE/blob/a34372794d21f3e139d93ed9d341376dbcc5f2fe/sdk/include/vise.h)

```powershell
dotnet build src -c Release --artifacts-path src\bin\s2
./plugin/build.ps1
./plugin/test.ps1
$v = 'C:\Games\Vodka'
./plugin/install.ps1 -VodkaRoot $v
```

The plugin test uses a VISE simulator and separate input and telemetry channels to verify commands, resets, failure cases, and communication with .NET. The installer checks `vodka-launcher.exe` version 0.7.0 and the hash of the verified `vodka.exe`. The plugin checks VISE ABI 1.5 or later within 1.x and the game version, image size, and timestamp for 1.0.2.1.

The installer adds `plugins\GTA6Wheel.asi` and its `.sha256` receipt. Close the game and disable the plugin in Vodka, or remove it before updating.

```powershell
./plugin/install.ps1 -VodkaRoot $v -Remove
```

Removal verifies the checksum, including when Vodka moved the plugin to `plugins\.disabled`. A changed file stops removal. Profile data, logs, saves, and launcher settings are kept.

### Diagnostics without sending commands

1. Complete T1. Close the S1 monitor and the driver settings. Disable duplicate axes from Steam Input, other bridges, or virtual devices. Stay in offline story mode. Run [Start-Bridge.cmd](../Start-Bridge.cmd) with a saved profile. It uses the S2 build in `src\bin\s2` and reads the profile. Rebuild S2 after source changes. The console reports frequency and the longest polling interval every second. Restart after a wheel or pedal reconnect, a different device setup, or a read error. Ctrl+C exits. With redirected input or output it reports one interval of about a second.
2. A poll delay above 100 ms invalidates the sample. The next fresh sample opens a new session. Release the pedals to resume axis input. FFB requires fresh data and a valid driving state. Shader compilation can interrupt polling, so measure again after loading story mode.
3. Open an independent PowerShell window using the same Vodka path and watch the log.

   ```powershell
   Get-Content -LiteralPath "$v\vise.log" -Wait | Select-String 'GTA6Wheel'
   ```

4. Verify the `Diagnostics by default` message and `bridge=fresh`. Check the profile ID, rotation range, USB flag, axis order (steering, throttle, brake), and monotonically increasing QPC. Old data and gaps above 100 ms prevent input. Stop the bridge and disconnect USB to check how state changes.
5. Track walking, passenger entry, switching to the driver's seat, driving, and exit. Compare `ped`, `driver` at seat −1, `match=1/1`, `vehicle`, `model`, `class`, `mps`, `frame`, and the stock axes `stockSteer/Throttle/Brake`. Game version 1.0.2.1 allows vehicle classes 0–7, 9–12, 17–20, 22–23, and 28–29. Classes 24–27 require `IS_THIS_MODEL_A_CAR`. Motorcycles, bicycles, boats, aircraft, and trains are excluded.
6. Verify pause, game and VISE menus, loading, cutscenes, character changes, and focus changes. Note the last sample before a tick gap and the first after it. The `VISE` field refers to its own UI. Fields such as `signedOnline=0`, `networked=0`, character hash, `playing=1`, or `avatar=0` alone are insufficient to establish eligibility. `-1` in flags, `nan` in readings, and missing IDs indicate unknown or missing data. Stay in diagnostics if values disagree.

### T2 acceptance after eligibility is verified

T2 and OKR-1 are still open. Keep the previous `vise.log` before each run. Record the date, game, launcher, mod, SDK, and driver versions, vehicle model, profile ID, wheel range, and pedal connection.

1. Approach on foot, enter as passenger, and verify that wheel input has no effect on the car. Switch to the driver's seat with the wheel turned. Release and then press the throttle. Repeat after using a gamepad. If the throttle is held during entry, acceleration must wait until it is released and pressed again.
2. Compare starting the engine with the throttle pedal and R2. Compare quarter, half, and full throttle and steering travel, and turn both ways. Brake smoothly to a stop and compare holding the pedal to holding L2. SDL3 passes both pedals as analog RT and LT. The game decides when to engage reverse. Check `gasRoute=R2`, `pedalRT`, `brakeRoute=L2`, and `pedalLT`. In trigger mode, `sentSteer/Throttle` reports `nan` for direct throttle. Until Vodka opens the virtual gamepad, the bridge can use direct throttle and `brakeRoute=brake-axis`. That route does not guarantee engine start or command reverse.
3. Check camera input from mouse and gamepad and verify that input is not duplicated. Test pause, Alt+Tab, seat changes, and vehicle changes with the throttle pressed. When eligibility is lost, output should stop on the next available tick and wait for a fresh sample with the pedals released. Exit and resume walking with the keyboard.
4. Match the UTC timestamp, vehicle and profile IDs, route, extrema, and stop reason against `%LOCALAPPDATA%\GTA6Wheel\drives.log`. Check `vise.log` on write failure. Diagnostics produce no trip record. OKR-1 requires three consecutive successful runs across two models, restarting the game between the first two runs. Test the separate SDL3 fallback with direct input disabled only after confirming a failure in the direct route.

## S3 — Force feedback tests

The launcher defaults to **FFB Road** with a 75% limit. Set the desired strength before selecting **Start driving**. The six Road buttons control individual effects. **F9** disables active FFB in the game. Click **Enable FFB** to restore it. Use the plugin and launcher from the same build.

Check force direction and release timing for each securely mounted wheelbase. Complete S1 calibration and confirm the S2 driving state in offline story mode.

### Console controls and logging

1. Close other bridge processes. Run [Start-FFB.cmd](../Start-FFB.cmd) (`--ffb`) or [Start-FFB-Road.cmd](../Start-FFB-Road.cmd) (`--ffb-road`). Calibration, `--bridge`, and `--drive` do not start an effect.
2. At the prompt, Enter or `on` enables FFB at 75%. Enter a number from 1 to 100 to choose the limit. The `%` suffix is accepted. Enter `0` or `off` to disable FFB. Invalid input also leaves it off. With redirected input or output the bridge measures polling once without force.
3. During a drive, press **0** or **1** in the console to disable or enable FFB without Enter. The selected limit is kept for the session, or defaults to 75% if FFB started off. In the game, **F9** disables active force. Press **1** in the console to re-enable it. Axis input continues. Ctrl+C stops the bridge.
4. Pausing, Alt+Tab, changing vehicles, or a short outage preserves the requested FFB state. The effect stops when driving eligibility is lost or data becomes 100 ms old. After 150 ms of fresh data in a valid driving state, force ramps up from zero at any wheel and pedal position. Force that you manually disabled stays off. After a wheel or pedal disconnect, reconnect the original devices and restart the bridge.

The plugin can provide speed and a valid driving state while waiting for released pedals. In `release-pedals`, force can be active while axis input is still suspended. Steering inversion for the game leaves force direction unaffected. Standard self-aligning force rises by up to 25 percentage points of full scale per second. During a pronounced slide up to 30% of full scale, Road can rise by up to 60 points per second. Short vibration effects have a separate combined cap of 8% of the selected limit. The final command changes sign through zero. A 100% limit permits the full DirectInput scale of 10,000. FFB uses one 100 ms ConstantForce effect on X, updated between renewals approximately every 40 ms.

`%LOCALAPPDATA%\GTA6Wheel\force-road-*.csv` records UTC, QPC and its frequency, the game and bridge sessions, trip, profile, frame, speed in km/h, steering fraction, self-aligning and damping forces, limited command, the DirectInput limit, telemetry age in ms, and the driver command. Correlate `trip` with `drives.log`. Save version and hardware details, vehicle, profile, settings, and the outcome for each run.

Positive `command` means force to the right. `driverCommand` is the signed ConstantForce sent to the driver. On a T300RS (044F:B66E) with X increasing to the right, the signs are opposite. Other wheels start from the direction in which their X-axis increases. Test at low strength after a driver or wheelbase change. Adjust **Buttons and FFB… → Invert FFB force** if needed.

### Road effects and vehicle motion

For axis-only input from the console, stop the FFB bridge with Ctrl+C and run [Start-Drive.cmd](../Start-Drive.cmd).

At rest, damping dominates. On the road, GTA6Wheel estimates cornering load from speed and steering using a 2.7 m wheelbase and a maximum 30° front wheel angle. Under high estimated load, force peaks and then decreases. Deceleration raises the load slightly and acceleration lowers it. Abrupt speed jumps reset that correction. Force scales with the selected 1–100% limit.

From 0.6.0 onward, resistance and self-aligning force near center build gradually between 30 and 110 km/h. The increase stops above 110 km/h. The variable damping approach draws on the Wreckfest 2 FFB settings, with coefficients selected for GTA6Wheel. [Wreckfest 2 FFB settings](https://steamcommunity.com/app/1203190/discussions/0/707758354935674330/)

While driving, press the Latin letters in the console without Enter. Levels cycle from 100% to 0% in 25-point steps and back to 100%. Settings last until the bridge exits. The overall strength limit still applies.

| Key | Effect |
| --- | --- |
| M | Self-aligning force, countersteer, and damage pull |
| D | Damping and near-center friction |
| B | Boost for small forces while moving |
| S | Countersteer during a slide |
| V | Road surface, wheel contact after landing, and flat-tire vibration |
| I | Short collision response |

The plugin adds the 16-byte DMG1 block after MOT1. Collision data includes a hit flag, remaining body health, and tire state. The impact direction is estimated from the velocity change in vehicle coordinates. Damage confirmation may arrive up to 80 ms later. A side collision that damages the body may cause a small pull until repair or a trip reset. A sudden speed loss can produce a weaker response when collision data is unavailable.

Vertical acceleration corrected for pitch estimates surface bumps. Wheel contact on landing uses change in vertical velocity. A front flat tire pulls toward that side. Flat-tire vibration follows speed using a 2.1 m tire circumference. [Wreckfest 2 update notes](https://steamcommunity.com/app/1203190/announcements/)

The final eight CSV fields cover `collision`, `bodyHealth` (0–1), `tyres` (bits 1/2/4/8 for front left, front right, rear left, rear right), `hit,surface,flat,pull` as fractions of the force limit, and requested vibration `detail` in DirectInput units. A value of −1 in the first three means data was unavailable. The limited output is recorded in `command`.

Since 0.5.0, the plugin sends vehicle heading, velocity, and all-wheel contact. The bridge derives longitudinal and lateral speeds, yaw rate, and lateral and vertical acceleration. Lower-than-expected turning reduces force. Self-aligning force is weaker in reverse. Vertical acceleration changes steering load, while reduced contact weakens force and disables slide assistance.

During sustained lateral slip, the wheel tends to align with movement at the front axle, modeled 1.25 m ahead of the measurement point. The target is capped at 36% of travel from center. Its contribution before vertical load adjustment is 38% of the selected limit. Low speed, reverse travel, strong rotation, and unknown contact disable assistance. Steering input still comes from the wheel.

The console status **Road effects active with chassis motion** indicates that additional motion data is available. **Road effects active with speed and steering** is the fallback for older plugins, missing motion telemetry, and sudden jumps. Missing core telemetry stops the effect. CSV fields include `motion`, `slipRad`, `target`, `slide`, forward vector `fx,fy,fz`, and velocity `vx,vy,vz` in m/s. `allWheels` is −1 for unknown, 0 for partial, and 1 for full contact. Contact data is ignored when `motion=0`.

For comparison, use the same car and limit for a slow U-turn, a steady turn at 40–60 km/h, and small corrections near center on a straight road. Press F9 and stop the test if the wheel oscillates or pulls away from center. The model estimates tire loading and steering rack torque. [Forza wheel tuning](https://support.forza.net/hc/en-us/articles/21423900676371-Forza-Motorsport-Advanced-Wheel-Tuning), [BeamNG wheel setup](https://documentation.beamng.com/support/hardware/steering_wheel_setup/)

### Acceptance sequence T4, T5, T6, T3

1. **Direction and T4.** At 1% in a stationary car, check small turns both ways. Press F9 and stop immediately if the wheel pulls away from center. Separately test F9, pause, Alt+Tab, exit, USB loss, stale data, and suspending the bridge process. For suspension, independently measure the last renewal and when physical force disappears using synchronized USB and torque measurements or equivalent evidence. The maximum is 150 ms. After F9, verify that returning to neutral or changing vehicles leaves FFB off until manually enabled.
2. **T5.** Reconnect the original hardware and restart with the throttle pressed. Verify that the car waits for pedal release. Check that FFB returns smoothly with the wheel turned before releasing the pedals, then confirm S2 controls resume after release. Stop the bridge, close the game, and disable the plugin before the next start. Verify normal keyboard, mouse, and gamepad controls.
3. **T6.** Confirm that the VISE simulator rejects an unsupported game image. On a supported setup, reproduce a failure to acquire exclusive FFB while axes are still readable. Verify the reported reason and that S2 input remains available without FFB.
4. **T3 and OKR-2.** After verifying force shutdown on a level road, perform three paired comparisons at 10 and 60 km/h, holding −10% and +10% steering in each pair. Use a limit where commands do not clip. The driver should feel stronger self-aligning force at the higher speed in all three pairs. Compare damping direction in both directions, the final command, and limit against the CSV. Record the driver's impressions separately.
