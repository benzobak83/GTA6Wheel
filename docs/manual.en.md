# GTA6Wheel reference manual

[Русский](manual.ru.md) · [Getting started](../README.md)

GTA6Wheel adds DirectInput wheel and pedal controls to offline story mode. The target setup is Windows x64, GTA VI 1.0.2.1, and Vodka with VISE. Open **GTA6Wheel Launcher.exe** and select **English** in the top-right corner to switch the launcher, console, and tracker to English. Select **Русский** to switch back.

In the 0.14.0-preview archive, run **GTA6Wheel Launcher.exe**. **Data** contains the plugin and camera files. **Docs** contains instructions and licenses. Check the version in the window title. From a source checkout, use **Start.cmd** in the repository root.

## Head Look with a webcam

**Install tracking** creates the `Data/.tracking` environment and requires Python 3.12 x64 with Tk, the `py` command, and internet access. Sending angles requires a Head Look plugin with POS1 support. Close the game and use **Vodka plugin → Update** to replace an older plugin.

1. Mount the camera centrally and take your normal driving position. Click **Set up Head Look…**. If you have multiple cameras, choose one above the preview. Click **Refresh list** after connecting a new camera.
2. Look straight ahead until the tracker finds the center. Turn your head and check the preview angle. Click **Recenter** to set a new center.
3. Click **Save and close**, select **Enable while driving**, and start wheel input.

Head Look defaults to 300% yaw gain and 18% pitch gain. Horizontal and vertical limits are 110° and 33°, with a 2° dead zone and 81 ms smoothing. Eye assist is off by default.

**Eye assist** adds a small horizontal turn when you glance sideways. Clear **Horizontal eye movement only** to enable vertical eye movement. **Horizontal only** blocks vertical movement for both head and eyes. Try 4° or set it to 0° to disable it. The effect fades out as you turn your head and stops at 12°. Look at the centre of the screen when starting or recentering.

With `NativeAim = 1` and a valid `AimSensitivity` in `bindings.ini`, the plugin sends relative mouse movement while the game has focus. In `vise.log`, `camera=head-mouse` identifies this mode and `mouse` shows X and Y movement. Yaw and pitch gains are independent. Pitch gain defaults to 18%. The D-pad takes priority. Start Vodka with `GTA6WHEEL_STICK_LOOK=1` to use the virtual stick. The plugin also selects the stick when native mouse input is unavailable in the configuration.

Look straight ahead when the tracker starts. To recenter, hold PS for 0.75 seconds with the D-pad released, then keep looking straight for another half second. Releasing the D-pad gives control back to Head Look. Blinking preserves tracking. If your face disappears, the plugin waits for fresh coordinates.

The tracker processes frames locally and keeps no recordings. Settings are saved in `%LOCALAPPDATA%\GTA6Wheel\look-pose-v1.json`. The webcam stays active until wheel input stops. Head Look controls the camera from the driver's seat of supported vehicles in offline story mode. Camera input is suspended on foot, on the passenger seat, during entry, while paused, in menus, and when the game loses focus. In `vise.log`, `pose=1` means Head Look is eligible, and `targetCd` gives the requested angles in hundredths of a degree.

## S1 — Offline calibration

The Windows x64 console reads DirectInput device details and axes in non-exclusive mode. You can run S1 without the game or Vodka. A driver reporting FFB support is a capability check.

Use the .NET 8 x64 SDK. The first run restores dependencies from NuGet. In PowerShell, from the repository root, run these commands.

```powershell
dotnet build src -c Release
dotnet test tests -c Release
dotnet run --project src -c Release -- --demo
```

The demo uses simulated samples in memory without opening DirectInput or working with profile files.

### Setup

Connect your wheel and pedals. List devices with `dotnet run --project src -c Release -- --devices`. The launcher and console share the selection. If several devices match, use **GTA6Wheel Launcher.exe → Devices…**. Select **Through wheel** to read the pedals from the base. Set the steering angle and separate pedal axes in the driver panel, close it, and run diagnostics.

```powershell
dotnet run --project src -c Release -- --diagnose
```

Check the wheel name, IDs, FFB status, and axis readings. Separate pedals appear as **USB pedals**. Use `--axes` to see raw readings before calibration. Throttle and brake should move different axes. Restart after changing devices. The profile checks both device IDs.

```powershell
dotnet run --project src -c Release
```

1. On the first run, enter the actual full rotation from the driver, from 40° to 2160°.
2. Hold each position until you press Enter. Start with the wheel centered and all pedals released, followed by the left and right stops. Center the wheel again and fully press throttle, then fully press brake on its own.
3. The first profile is saved after five valid samples. Press Enter to confirm replacing an existing profile. If validation fails, read the reason and repeat the measurements without re-entering the angle. Enter Q to cancel.
4. Wait for **Profile saved and verified**. At that point the application has read the saved file back and started monitoring. Press Esc or Q to exit. If input or output is redirected, the monitor emits one reading.

When it loads `%LOCALAPPDATA%\GTA6Wheel\profiles\<device-set>\profile.json`, the application validates the version, device instance and product IDs, axis layout, ranges, and raw samples. It can reuse the old root `profile.json` for its matching set. A corrupt or incompatible profile opens the wizard. An existing profile is replaced atomically after validation and confirmation.

Recalibrate after changing the steering angle, pedal mode, or driver settings. These can change the readings without changing the IDs or axis layout.

```powershell
dotnet run --project src -c Release -- --calibrate
```

During a single-control sample, other axes may move up to 2% of their DirectInput ranges. Each pedal and each half of the steering range must travel at least 10% of its axis range. Steering stops must be on opposite sides of center. The monitor accounts for inverted axes and normalizes and clamps to the measured endpoints. A profile still fails if full throttle produces nonzero calibrated brake, or full brake produces nonzero throttle.

### T1 hardware acceptance

1. After calibration, verify 0% at center and with pedals released. Confirm −100% at the left stop and +100% at the right stop.
2. Move each pedal separately through 0%, 25%, 50%, and 100% and back. The other pedal should remain on 0%.
3. Restart without arguments and check the loaded profile, angle, and readings from steps 1 and 2.
4. Start `--calibrate`, cancel, and try again with an invalid sample, such as leaving the throttle released on its step. Verify the rejection message and that the previous profile still loads on restart.
5. Disconnect USB while monitoring. Verify that monitoring stops and reports the cause. Record the driver version, pedal model, angle, readings, and result.

## S2 — Test drive through VISE

With no input bridge, the plugin defaults to diagnostics. Use [Start-Drive.cmd](../Start-Drive.cmd) (`--drive`) to drive with FFB off. Steering uses a direct input route, while a virtual SDL3 gamepad inside Vodka handles analog pedals, walking, and buttons.

1. Connect the wheel and pedals. Close other bridges, including `Start-Bridge.cmd`. Open **Start-Drive.cmd** and leave it running. Verify wheel rotation and zero pedal readings.
2. Start offline story mode through Vodka and enter the driver's seat. As of 0.5.1, pickups, SUVs, vans, trucks, service and special vehicles, buggies, and karts can also use wheel input and FFB. Restart the game after replacing the plugin.
3. Steering and held pedals take effect as soon as the entry animation finishes. Test light throttle, steering, and braking.
4. Input resumes automatically on the first fresh frame and sample after a pause, Alt+Tab, or a brief interruption. Holding the accelerator applies throttle immediately. Press Ctrl+C in the bridge window to stop it.

Physical left steering is negative in the console and in `--bridge`. The game route under `--drive` reverses the steering sign, so the first coordinate in the VISE `axes` field has the opposite sign. Throttle and brake use their original signs. Check both steering directions when moving slowly forward.

In `vise.log`, `active` indicates input is being sent and `waiting-for-frame` means the plugin is waiting for the next game frame. `sentSteer/Throttle` contains the last commands. WASD and gamepads do not disable the wheel or pedals while driving. Check the vehicle's response separately.

### On foot

Release both pedals after leaving the car. Throttle moves forward, brake moves backward, and steering changes the direction of movement relative to the camera. The first 5° of wheel travel from center is a dead zone. At 90° or the steering stop, whichever comes first, movement is purely sideways. With both pedals released, the character stays still at any steering angle. PS + D-pad controls the camera. △ maps to Y to enter or exit a vehicle.

In `on-foot` mode, pedals drive the left stick. Vehicle input resumes from the driver's seat. Movement is reset on pause, upon losing focus, and during entry. On return, release the pedals if the log shows `release-pedals-on-foot`. FFB is inactive on foot.

### Wheel buttons and transmission

Open **Wheel and pedals → Buttons and FFB…**. Press a button to highlight its current action. To change a binding, click an action, release all buttons, then press one. For a conflict, **Swap** exchanges the two buttons and **Move** leaves the old action unbound. Click the × on the right to unbind. **Esc** cancels capture and **Ctrl+Z** undoes the last change. **Reset buttons** restores the layout without changing FFB direction. **Save** or **Ctrl+S** writes the settings for this wheel.

`--drive` and `--ffb` use the wheel buttons directly. In **Buttons and FFB…**, select an action and press a wheel button. The first POV hat works automatically. Other actions start unbound for generic wheel bases. The T300 family uses the standard [T300RS PC layout](https://ts.thrustmaster.com/download/accessories/Manuals/T300RS/T300_RS_manual.pdf#page=13). Game action assignments follow the game's settings.

| Wheel input | Game input |
| --- | --- |
| ×, ○, □, △ | A, B, X, Y |
| Left and right paddles | LB and RB |
| L2 and R2 | Full LT and RT pressure |
| Share and Options | F7 (first-person view) and Menu |
| L3 and R3 on the base | Left and right stick clicks |
| D-pad | Look while driving, regular D-pad on foot or while paused |
| PS + D-pad | Phone and regular D-pad functions while driving, look on foot |

A short Share tap (under 0.4 s) sends F7 on release. Holding Share or using a direction skips the toggle. With Dynamic FOV enabled in the cockpit, hold Share and press ↑/↓ on the D-pad or keyboard to adjust the field of view by 2°. The View command is disabled. Share skips the press while Alt, Shift, Ctrl, Win, or F7 is held, during pause, or after loss of focus.

A single PS press maps to Guide, which has no assigned action in Vodka. The throttle pedal acts as analog R2 and brake as L2. The R2 and L2 buttons supply full pressure. The brake pedal suppresses both throttle sources while pressed. Wheel buttons work throughout offline story mode. On refocus, release held buttons to avoid reusing a stale press. In `vise.log`, `padId` and `buttons` show the SDL ID and outgoing button mask. To check SDL in a separate process after building the tests, run `./plugin/bin/test.exe --buttons "$v/SDL3.dll"`.

The transmission remains automatic. Research for 1.0.2.1 identified `_GET_NUM_AVAILABLE_VEHICLE_GEARS` and `_SET_VEHICLE_MAXIMUM_AND_MINIMUM_GEAR`. Sequential shifting would require verifying single-gear limits and restoring the original range.

### Build and installation

Use Windows x64, .NET SDK 8, and Zig 0.15.2. Set `$env:ZIG_EXE` to the full executable path or add Zig to PATH. The script also checks `%TEMP%\GTA6Wheel-toolchain\ziglang`. It reads the [public VISE header](https://github.com/letilav0/VISE/blob/a34372794d21f3e139d93ed9d341376dbcc5f2fe/sdk/include/vise.h) from the cache or downloads it and checks SHA-256. Close the game and run from the repository root.

```powershell
dotnet build src -c Release --artifacts-path src\bin\s2
./plugin/build.ps1
./plugin/test.ps1
$v = 'C:\Games\Vodka'
./plugin/install.ps1 -VodkaRoot $v
```

The tests use a VISE simulator and separate input and telemetry channels to check failures, command calculation, resets, and .NET interop. The installer looks for `vodka.exe` and `vise_core.dll` in the chosen folder and creates `plugins` if needed. There is no Vodka version check. Updates and removal verify the installed plugin checksum. The plugin requires VISE ABI 1.5 or a newer 1.x minor version, and checks the version, size, and timestamp of the 1.0.2.1 game image.

The installer manages `plugins\GTA6Wheel.asi` and `plugins\GTA6Wheel.asi.sha256`. It can update an existing verified installation. Close the game and use Vodka to disable the plugin, or remove it with the following command.

```powershell
./plugin/install.ps1 -VodkaRoot $v -Remove
```

Removal verifies the checksum, including when Vodka moved the plugin to `plugins\.disabled`. A mismatch stops the script. Profiles, logs, saves, and launcher settings can be retained for later use.

### Check telemetry in diagnostic mode

1. Complete T1. Close the S1 monitor and driver panels and remove duplicate input from Steam Input, other bridges, and virtual devices. Stay in offline story mode. Run `.\Start-Bridge.cmd` from interactive PowerShell. It uses the separate S2 build in `--bridge` mode and reads the saved profile. Rebuild after source changes with `dotnet build src -c Release --artifacts-path src\bin\s2`. The bridge reports frequency and the longest interval once per second. It survives unplugging a mouse or Xbox controller. Restart after reconnecting a wheel or USB pedals, a configuration mismatch, or input errors. Ctrl+C stops the bridge. Redirected input or output performs a single frequency sample lasting about one second.

   A polling gap over 100 ms invalidates the sample. The next fresh sample starts a new session. Vehicle input resumes automatically. FFB resumes with fresh data once eligible. Check sampling again once the story has loaded, since shader compilation can stall the game.
2. Launch the game with the verified Vodka build. For a live log in another terminal, set the same `$v` there and run:

   ```powershell
   Get-Content -LiteralPath "$v\vise.log" -Wait | Select-String 'GTA6Wheel'
   ```

3. Check plugin loading and `Diagnostics by default`. State changes are logged on transition and once per second. `bridge=fresh` means the input sample is fresh. Check the profile ID, angle, USB flag, and steering, throttle, and brake axis order. QPC is monotonic. Samples older than 100 ms are rejected. Test stopping the bridge and disconnecting USB.
4. Record the times for walking, entering as a passenger, moving to the driver's seat, driving, and exiting. Compare `ped`, `driver` at seat −1, `match=1/1`, `vehicle`, `model`, `class`, `mps`, and changing `frame` values. In 1.0.2.1, classes 0–7, 9–12, 17–20, 22–23, and 28–29 are eligible. Classes 24–27 require a positive `IS_THIS_MODEL_A_CAR` result. Motorcycles, bicycles, boats, aircraft, and trains are excluded. Compare `stockSteer/Throttle/Brake` during braking and reversing.
5. Check pause, the game and VISE menus, loading, cutscenes, character switching, and focus loss and recovery separately. Record the last row before each tick gap and the first after it. `VISE` refers only to the VISE overlay. Individual indicators such as `signedOnline=0`, `networked=0`, character hash, `playing=1`, or `avatar=0` are insufficient by themselves. Flags of −1, `nan` measurements, and empty IDs mark unknown or missing data. If results diverge, keep the plugin in diagnostics.

### T2 after confirming eligibility

T2 and OKR-1 remain open. After each reset, check automatic activation with a pedal held. Save the previous `vise.log` before each run. Record the date, game, launcher, mod, SDK, and driver versions, vehicle model, profile ID, steering angle, and pedal connection.

1. Walk to a vehicle. Confirm the wheel has no effect as a passenger. As the driver, hold a steering angle and light throttle during entry. Verify both take effect immediately and remain active while using WASD and a gamepad.
2. With the engine off, compare engine start from the throttle and R2. Compare one-quarter, half, and full throttle and steering in both directions. Check smooth braking to a stop and continued pedal pressure against L2. Both pedals have used analog SDL3 RT and LT since 0.8.0. The game decides when to engage reverse. Check `gasRoute=R2`, `pedalRT`, `brakeRoute=L2`, and `pedalLT`. In trigger mode, the throttle field of `sentSteer/Throttle` is `nan` because the game handles throttle. Before Vodka opens the virtual gamepad, the bridge uses the direct throttle route and `brakeRoute=brake-axis`. That fallback does not guarantee engine start or command reverse.
3. Check mouse and gamepad look, duplicate input, pause, Alt+Tab, a seat change, and a vehicle change while holding throttle. On loss of eligibility, output should stop within the next available tick. Input should resume with a fresh sample when back in the driver’s seat. Exit and resume walking with the keyboard.
4. Compare the result against `%LOCALAPPDATA%\GTA6Wheel\drives.log` by UTC, vehicle and profile IDs, route, range extremes, and end reason. Check `vise.log` if writing fails. Diagnostics produce no drive records. OKR-1 requires three consecutive successful runs across two models, with a game restart between runs one and two. Test the separate SDL3 fallback with direct input disabled only after confirming T2 failure on the direct route.

## S3 — Force feedback testing

In 0.14.0-preview, set **Overall FFB strength** on **Drive** before starting. The slider scales all effects in 1% steps, keeping their relative gains before limiting. The initial 75% limit corresponds to 7500 of 10,000 DirectInput units. At 0% the launcher starts input only and leaves the force effect closed. To enable force after such a start, stop driving and set a positive limit. Use 1% for the first direction check on a securely mounted wheel. **F9** stops active force. **Enable FFB** restores it after the connection check.

**FFB rise rate** on **Drive** controls how quickly the main force builds. The default is **100%/s**. After startup, the command can rise from zero to 50% of full scale in 500 ms. **Unlimited** may cause sudden jolts. The overall strength limit still applies.

Choose a rate from 25 to 2000%/s or **Unlimited**. Changes apply immediately, including during slides. The launcher saves the selection as `RiseRate` in `road-v1.json`. A value of `0` disables the rise rate limit. The console uses the same setting. Each time FFB starts or resumes, the maximum permitted main force rises from zero to the selected strength over 500 ms in all modes. Normal steering reversals do not restart this interval.

Before driving, open **Drive → All effects**. The **Steering dead zone** slider at the bottom right sets the threshold from 0 to 15% of travel on either side of center in 1% steps. The default is 0%. If the axis jitters, try 1–2%. On a 900° wheel, 2% removes the first 9° on each side. The remaining travel scales to full lock. The wheel indicator shows the physical angle. The **FFB command** meter below the wheel shows the signed percentage of full scale before driver inversion. Positive means rightward force. The two marks indicate the selected limit.

With plugin 0.13.0.2 the launcher compensates for the built-in 2% in a vehicle once fresh S3 data confirms an active drive. The built-in 2% applies before confirmation and on S3 loss. Transitions use the previous poll's snapshot. Centering follows the selected dead zone. Damping still responds to physical motion inside it. The setting also works with FFB off. Pedal thresholds and the separate 5° walking dead zone are unchanged.

**All effects** lets you adjust nine levels while driving in 25% steps. **Centering** starts at 75%, **Damping** and **Low forces** at 50%, **Engine** at 25% and the other five effects at 100%. **Reset effects** restores only those nine levels. The launcher automatically saves them with overall strength, rise rate and dead zone to `%LOCALAPPDATA%\GTA6Wheel\road-v1.json`, shared across wheels. An invalid file sets launcher strength to 0%. If the button file has ambiguous force direction, check inversion under **Buttons and FFB…** and save it again. The console reads effect levels and the dead zone but prompts separately for strength.

Check physical force direction and duration for each mounted wheel base. Finish S1 calibration and confirm S2 eligibility in offline story mode.

### Console controls

1. Close other bridges. Use [Start-FFB.cmd](../Start-FFB.cmd) (`--ffb`) or [Start-FFB-Road.cmd](../Start-FFB-Road.cmd) (`--ffb-road`). Calibration, `--bridge`, and `--drive` leave FFB off.
2. At startup, Enter or `on` enables FFB at 75%. Enter an integer from 1 to 100, optionally with `%`, to change the limit. Use `0` or `off` to disable it. An invalid entry leaves it off. Redirected input or output performs a single frequency check with FFB off. Strength is a percentage of the DirectInput scale.
3. Press **0** to disable or **1** to enable in the terminal without Enter. The chosen limit lasts until exit. If started with FFB off, enabling sets 75%. Press **F9** in the game to stop active force while wheel axes continue working. Press **1** in the terminal to restore force. Ctrl+C exits.
4. The requested enabled state survives pauses, Alt+Tab, vehicle changes, and brief interruptions. Force stops when paused, on loss of eligibility, or when data reaches 100 ms in age. Once back in the focused driver's seat, force ramps up from zero after 150 ms of fresh data at any wheel or pedal position. Manual disable stays in effect until **1**. After disconnecting USB, restore the original devices and restart the bridge.

The plugin sends speed and eligibility on fresh game frames. The game's steering sign reversal does not affect force. Combined short vibrations are capped at 8% of the selected limit. The final command passes through zero when it changes direction. The selected limit is capped at 10,000 out of 10,000, so 100% gives the full DirectInput scale. One 100 ms ConstantForce effect acts on the X axis and is renewed roughly every 40 ms. The nonzero magnitude can change between renewals without restarting the effect.

`%LOCALAPPDATA%\GTA6Wheel\force-road-*.csv` records UTC, QPC and its frequency, game and bridge sessions, trip, profile, frame, speed in km/h, steering fraction from center, centering, damping, limited command, limit in DirectInput units, telemetry age in ms, and the driver command. Match `trip` to `drives.log`. For each run, record the game, launcher, mod, SDK, and driver versions, vehicle, profile, settings, and result.

Match `diagnostics-v1-force-road-*.csv` to the main log by `qpc`. It records wheel read and Renew boundaries, game frame time, restarts, demand, signals before and after limiting, output and stop reason. The background writer queues up to 1024 records. The cumulative `dropped` count tracks overflow. An abrupt exit may lose pending rows. Windows scheduling affects the 4 ms polling target.

In `command`, positive means desired force to the right. `driverCommand` is the signed ConstantForce sent to the driver. On a T300RS (044F:B66E) with X increasing rightward, the signs are opposite. Other wheels start with a sign based on the direction of the X axis. Test at low strength after a base or driver change. If needed, use **Buttons and FFB… → Invert FFB force**.

### Road and chassis motion

To drive without force from the console, stop the bridge with Ctrl+C and open [Start-Drive.cmd](../Start-Drive.cmd).

At a standstill, resistance to turning dominates. While moving, the model estimates cornering load from speed and steering. The modeled wheelbase is 2.7 m and peak front-wheel angle is 30°. As estimated load increases, force reaches a peak and fades. Frame-to-frame deceleration increases the estimated load slightly and acceleration decreases it. A sudden speed jump resets the correction. Force scales with the selected 1–100% limit.

Since 0.6.0, turning resistance and near-center return increase between 30 and 110 km/h. The increase levels off above 110 km/h. The damping approach follows [Wreckfest 2's settings description](https://steamcommunity.com/app/1203190/discussions/0/707758354935674330/), with coefficients tuned for GTA6Wheel.

### Road effects

Press the letter keys in the console without Enter. Each effect cycles from 100% down to 0% in 25-point steps, then back to 100%. Settings last until exit. At 100%, an effect uses the model's standard level. The overall limit is selected at launch.

| Key | Effect |
| --- | --- |
| M | Centering, countersteer, and damage pull |
| D | Turning resistance and friction near center |
| B | Low-force boost while moving |
| S | Countersteer contribution during a slide |
| V | Road bumps, landings, and flat-tyre vibration |
| I | Brief impact feedback |
| E | Engine vibration based on RPM |
| G | Shift pulse for a probable upshift |
| U | Understeer — additional reduction of centering force when the car runs wide |

**Understeer** compares the requested turn with yaw rate and lateral acceleration. If both responses remain low for more than 120 ms, the wheel gradually lightens. At 100% the effect removes up to 35% of current centering torque. At 0% the regular Road model remains active. Only force feedback changes. The effect switches off in reverse, at speeds up to 8 m/s, with lost wheel contact, on collision or during a pronounced rear slide.

The CSV field `understeer` is the estimated level from 0 to 1 before applying the U setting. A delayed steering response can also trigger this estimate. The diagnostic field `traction` logs the vehicle-wide [`_GET_VEHICLE_WHEEL_TRACTION`](https://github.com/letilav0/VISE/blob/v0.9.1/docs/re-shards/vehicles-customization-1.0.2.1.md) value from TRC1. A missing reading is logged as −1. Zero is ambiguous. This signal has no effect on torque. Compare straight driving, a normal turn, understeer and a rear slide using one row per game frame within the same trip.

On GTA VI 1.0.2.1 the plugin reads [average engine RPM](https://github.com/letilav0/VISE/blob/v0.9.1/plugins/luau/src/engine_audio.hpp#L35) and separately checks whether the engine is running. The launcher shows 0 RPM for a stopped engine and a dash for missing data. Both conditions silence engine and shift feedback. Older plugins without RPM1 still support the other Road effects.

Open **Drive → Tune vibration** in the launcher. Set engine strength and frequency separately at idle and 7000 RPM. Values blend smoothly between these endpoints. At 100% **Engine**, the default amplitudes before limiting are 3.4% of the selected limit at idle (12 Hz) and 6.4% at 7000 RPM (17 Hz). **Engine** starts at 25%. Press **Defaults** here to restore all seven settings, including bump strength (50%), threshold (0.150 g) and kickback (15%). Lower **Bump threshold** to feel smaller bumps. **Bump strength** ranges from 0 to 50% of overall FFB. The first 8% uses the vibration channel. The portion above 8% contributes to the main force and follows its rise rate. The settings on this tab apply without restarting the bridge and save automatically to `%LOCALAPPDATA%\GTA6Wheel\vibration-v1.json`. The **Engine** and **Vibration** sliders under **All effects** scale the respective effects.

**Steering kickback** caps the steering impulse on larger bumps at 0–50% of overall FFB. New profiles start at 15%. Older vibration profiles without this setting keep it at 0%. **Vibration** scales both kickback and bump vibration. Kickback contributes to the main steering force and follows its limit and rise rate. The mod estimates the direction from body motion corrected for cornering. An 80 ms stroke is followed by a gentler 120 ms rebound. Loss of road contact cancels the effect. The diagnostic CSV records the requested contribution in DirectInput units before limiting as `kickback`.

**Vibration** controls bumps, landings and flat tyres. This slider has no effect on engine vibration at a standstill. A rapid RPM drop while moving under throttle without braking can trigger a 120 ms pulse peaking at 3.6% of the limit. This estimate can miss shifts or trigger on other RPM drops. To compare the effects, set **Engine** and **Shifts** to 0% one at a time and accelerate along the same stretch of road.

The plugin appends a 16-byte DMG1 block after MOT1. It reads collision status, remaining body health, and tyre state. The collision side is estimated from velocity changes in vehicle coordinates. Damage confirmation may arrive up to 80 ms later. A side impact that lowers body health can produce a slight pull until repair or trip reset. Suspension geometry is unavailable to the estimate. A rapid speed loss can produce a weaker response when collision data is unavailable.

Road bumps come from vertical acceleration corrected for vehicle tilt. Regaining ground contact uses the change in vertical velocity. A front puncture pulls toward that tyre. Front and rear puncture vibration depends on vehicle speed and an estimated tyre circumference of 2.1 m. See the [Wreckfest 2 updates](https://steamcommunity.com/app/1203190/announcements/) for the vibration reference.

The CSV includes `collision`, `bodyHealth` (0–1), `tyres` (bits 1/2/4/8 for front-left, front-right, rear-left, and rear-right punctures), `hit,surface,flat,pull` as fractions of the limit, `detail` as requested vibration in DirectInput units, engine speed (`rpm`), and `engine,shift` as fractions of the limit. A value of −1 in `collision`, `bodyHealth`, `tyres` or `rpm` means the data is unavailable. The final limited command is in `command`.

Since 0.5.0, the plugin sends chassis heading, velocity vector, and full wheel contact. The bridge calculates longitudinal and lateral velocity, yaw rate, and lateral and vertical acceleration. If the car turns less than predicted, force falls. Centering is weaker in reverse. Vertical acceleration changes wheel load. Losing full contact reduces force and stops slide assistance.

During a sustained slide, the wheel tends to follow the front axle's direction of travel. The axle is modeled 1.25 m ahead of the measurement point. The target is limited to 36% of travel from center and its force contribution to 38% of the selected limit before vertical load correction. Assistance is off at low speed, in reverse, during a sharp spin, or with unknown contact. The physical wheel continues to supply steering commands.

The console displays **Road active, using chassis motion** when that data is available, and **Road active, using speed and steering** in fallback mode. The fallback covers plugin 0.4.0, missing supplemental data, or motion spikes. Loss of primary data stops force. `motion` shows data availability, `slipRad` the vehicle slip angle estimate in radians, `target` the front axle direction as a steering fraction, and `slide` the slide-assistance fraction. Heading is stored in `fx,fy,fz`, speed in m/s in `vx,vy,vz`. `allWheels` is −1 for unknown, 0 for partial, and 1 for full contact. Contact is ignored at `motion=0`.

The model references [Forza Motorsport steering torque](https://support.forza.net/hc/en-us/articles/21423900676371-Forza-Motorsport-Advanced-Wheel-Tuning) and [BeamNG low-speed FFB](https://documentation.beamng.com/support/hardware/steering_wheel_setup/). Individual tyre load and steering-rack torque are modeled estimates.

For comparison, use the same car and strength limit. Check a slow U-turn, a steady 40–60 km/h turn, and slight steering around center on a straight. Press F9 and stop the test if the wheel oscillates or pulls away from center.

### Acceptance order T4, T5, T6, T3

1. **Direction and T4.** At 1% in a stationary car, check small deviations to both sides. If the wheel pulls away from center, press F9 and stop. Check F9, pause, Alt+Tab, exiting the vehicle, USB loss, stale data, and full suspension of the bridge process separately. For process suspension, independently record the last effect renewal and the disappearance of mechanical torque, for example with synchronized USB capture and a torque sensor. The measured interval must be no more than 150 ms. Command logs and nominal effect duration are insufficient. After F9, make sure force stays off through neutral input and vehicle changes until explicitly enabled.
2. **T5.** Reconnect the equipment while holding throttle and restart the bridge. Verify immediate throttle and smooth FFB recovery with the wheel turned. Stop the bridge, close the game, and disable the plugin before the next start. Check the normal keyboard, mouse, and gamepad.
3. **T6.** Check rejection of an unsupported game image in the VISE simulator. On the supported setup, reproduce exclusive acquisition failure while axes remain readable and check that S2 continues without force with the reason displayed.
4. **T3 and OKR-2.** After verifying that force stops correctly, perform three paired comparisons at 10 and 60 km/h on a level road, holding −10% and +10% steering in each pair. Use a verified limit that avoids saturation. For all three pairs the driver should distinguish stronger centering at higher speed in both directions. Compare damping direction on turns both ways, final command, and limit against the CSV. Record the driver's impressions separately.
