<p align="center">
  <img src="docs/readme/banner-en.png" width="100%" alt="GTA6Wheel for GTA VI story mode. The rear steps out. The wheel turns into the slide.">
</p>

<p align="center">
  <strong><a href="https://github.com/benzobak83/GTA6Wheel/releases/download/v0.13.0/GTA6Wheel-0.13.0.2-win-x64.zip">Download for Windows x64</a></strong> ·
  <a href="#installation">Installation</a> ·
  <a href="#wheel-compatibility">Wheel compatibility</a> ·
  <a href="https://github.com/benzobak83/GTA6Wheel/releases/tag/v0.13.0">Release notes</a> ·
  <strong><a href="README.ru.md">Русский</a></strong>
</p>

**GTA6Wheel** is a steering wheel and pedals mod for GTA 6 (Grand Theft Auto VI) on Windows. It turns vehicle telemetry into **force feedback (FFB)** so you can feel the front end push wide, catch a slide or tell which front tire just blew.

<p align="center">
  <strong>9</strong> adjustable FFB effects &nbsp; · &nbsp; <strong>40°–2160°</strong> wheel rotation &nbsp; · &nbsp; <strong>90°–110°</strong> default cockpit FOV
</p>

## Catch a slide through the wheel

Turn into a bend too fast and the wheel gets lighter as the car runs wide. When the rear breaks loose, the wheel pulls toward the direction the front axle is traveling. **You steer the car.** The mod sends that pull to the wheel motor, and the game reads your steering input.

<img src="docs/readme/slide-en.png" width="100%" alt="Simulated at 36 km/h. As lateral speed changes from right to left, the FFB command changes direction and peaks near 34% of full scale on each side.">

*Four seconds in a simulation with the wheel held at center. Orange shows sideways speed. Green shows the command calculated by GTA6Wheel, in percent of full scale. Actual torque depends on your wheel.*

- **Over a crest** the steering lightens when the tires lose contact. You feel the landing when the car settles.
- **After a puncture** the wheel pulls toward the damaged front tire. The vibration speeds up as you accelerate.
- **After a hard side impact** the steering can keep pulling until you repair the car or start a new drive.

Want a stronger cue in a slide without feeling every bump? Turn down **Vibration** and leave **Slide** up. Centering, damping, low-force boost and impacts have their own controls.

<details>
<summary><strong>How Road FFB works and how to reproduce the graph</strong></summary>

GTA6Wheel estimates steering load from speed and steering angle, then uses chassis heading, velocity and wheel contact to adjust it. It estimates slip from the direction of travel. With only speed and steering available, basic resistance and centering remain. Loss of primary telemetry stops force.

For the graph, feed `RoadFeedback.Sample` and `ForceMixer.Mix` a sample every 10 ms for 4 seconds. Keep speed at 10 m/s, steering and steering rate at zero, heading along +Y and all wheels grounded. Set lateral velocity to `3 × sin(2π × (t − 0.5) / 3)` m/s from 0.5 to 3.5 s and zero elsewhere. Use positive forward velocity to keep total speed constant. The simulation uses the full DirectInput range without connecting a motor.

[Force model](https://github.com/benzobak83/GTA6Wheel/blob/main/src/RoadFeedback.cs) · [Chassis motion](https://github.com/benzobak83/GTA6Wheel/blob/main/src/VehicleMotion.cs) · [Road effects](https://github.com/benzobak83/GTA6Wheel/blob/main/src/RoadEffects.cs)

</details>

## Look into the next turn

Tap **F7** for the cockpit view. On compatible VODKA builds the view widens smoothly as you accelerate from 20 to 160 km/h. With an optional webcam you can turn your head to check a side street. Already using **OpenTrack**? Its experimental UDP mode works without the webcam module.

## Wheel compatibility

Use a **DirectInput** wheel with pedals plugged into the base or a separate USB pedal set from another brand. Throttle and brake must share one device. Force feedback requires steering on the **X axis** and a driver with **ConstantForce** support.

| Hardware | What has been checked |
| --- | --- |
| Thrustmaster T300RS + USB pedals | Device detection, axis readings and profile loading. Includes a button layout. |
| Logitech G29, G920, G923 · Thrustmaster T150, T248 · MOZA, Fanatec, Simagic, Simucube | Automated name recognition only. In-game steering and FFB still need confirmation on these wheels. |

[Tell us how your wheel behaves](https://github.com/benzobak83/GTA6Wheel/issues/new). Include the base, pedals, driver, VODKA and mod versions, and whether steering, pedals and FFB worked separately.

## Installation

<img src="docs/readme/launcher-en.png" width="100%" alt="Drive tab with nine FFB sliders and the dynamic FOV switch">

**Requirements** · Windows x64, GTA VI 1.0.2.1 in offline story mode, VODKA with [VISE](https://github.com/letilav0/VISE/releases) (ABI 1.5 or later in the 1.x series).

1. **Connect.** Close the game, plug in your wheel and pedals, [download the ZIP](https://github.com/benzobak83/GTA6Wheel/releases/download/v0.13.0/GTA6Wheel-0.13.0.2-win-x64.zip) and extract it to a new folder. Run **Start.cmd**.
2. **Calibrate.** Open **Wheel and pedals → Calibrate**, follow the prompts and click **Save**. Under **Vodka plugin**, click **Install** and select the folder containing `vodka.exe`. If the plugin is already installed, click **Update**. Engine and shift effects require the plugin from build 0.13.0.2.
3. **Start at 1% FFB strength.** Click **Start driving**, leave the launcher open and start story mode through VODKA. Release both pedals before taking the driver’s seat or returning from pause or Alt+Tab.

> **Check the force direction before driving.** With the car stopped, turn the wheel slightly. If it pulls away from center, press **F9** to cut force and stop the session. Toggle **Invert FFB force** under **Buttons and FFB…**, save and repeat at 1%. F9 leaves steering and pedals active.

Next time, open **Start.cmd → Start driving**. Your calibration is saved.

## Driver’s guide

<details>
<summary><strong>Select and calibrate your wheel and pedals</strong></summary>

- Open **Devices…** to select a wheel and pedals manually. For pedals plugged into the wheel base, choose **Through wheel**. Throttle and brake must be on the same device.
- Enter the rotation range from 40° to 2160°. Click **Capture sample** in each position. Start with the wheel centered, then turn all the way left and right with the pedals released. Center the wheel again and fully press the throttle and brake one at a time.
- Recalibrate after changing the steering range or pedal connection.

</details>

<details>
<summary><strong>Assign buttons and use the phone</strong></summary>

Open **Wheel and pedals → Buttons and FFB…**. Press a wheel button to highlight its action. To change a binding, select the action first, then press the desired wheel button. If the button is in use, you can swap assignments or move it. **Esc** cancels capture and **Ctrl+Z** undoes a change. Click **Save**. The T300RS comes with a default layout.

| Action | T300RS |
| --- | --- |
| Enter or exit a vehicle | △ |
| Toggle first-person view | Tap Share |
| Look around | D-pad while driving, PS + D-pad on foot |
| Use the phone | PS + D-pad while driving, D-pad on foot |
| Recenter Head Look | Look straight ahead and hold PS for about 0.75 s |

Release both pedals after leaving the vehicle. On foot, throttle moves you forward, brake moves you backward and the wheel steers your direction of movement.

</details>

<details>
<summary><strong>Smooth cockpit FOV</strong></summary>

Dynamic FOV activates when GTA6Wheel detects compatible camera code in Vodka. Tap **Share** (under 0.4 s) or press **F7** for first person. GTA6Wheel adjusts the native lens. The game controls seating position, clipping and steering wheel placement.

Toggle **Dynamic FOV** on the **Drive** tab. Click the range beside the switch to open **Camera → Cockpit view** and adjust the horizontal angles at 16:9, start and end speeds, and smoothing. By default the view widens smoothly from 90° to 110° between 20 and 160 km/h. Increase smoothing (default 350 ms) for slower changes. **Apply** saves `%LOCALAPPDATA%\GTA6Wheel\fov-native.json` and updates the running bridge.

Hold **Share** and press the D-pad or keyboard arrows, or use **Ctrl + arrow**. ↑/↓ temporarily change the angle by 2° within 70–120°, ← restores the Vodka setting, and → restores the saved profile without trim.

The plugin verifies the Vodka build and adjusts the native FOV scale in process memory. Disabling the feature, leaving the car or switching views restores the original values. In `vise.log`, `fov` shows the calculated horizontal angle. Zero means no override.

</details>

<details>
<summary><strong>Adjust force feedback and switch it off with F9</strong></summary>

With the car stationary and strength at **1%**, turn the wheel slightly. If it pulls away from center, press **F9** and stop wheel input. Under **Buttons and FFB…**, toggle **Invert FFB force**, save and repeat the test at 1%.

**F9** turns off force feedback while keeping wheel input active. Click **Enable FFB** to restore it. Use the sliders to change individual effects in 25% steps. Adjust overall strength in 1% steps before starting. Use the arrow keys for precise changes.

**Understeer** lightens the wheel when the car keeps turning less than expected for the steering angle and speed. Try the same corner at 100% and 0% to compare. **Slide** separately adjusts countersteer when the rear steps out.

**Engine** adds a light vibration at idle that gets faster and stronger as RPM rises. **Shifts** adds a short pulse when RPM drops sharply under throttle, suggesting an upshift. Both effects require the updated plugin. With FFB active, the launcher shows RPM below the Shifts slider. A dash means the reading is unavailable.

Open **Drive → Tune vibration** to adjust strength and frequency at idle and at 7000 RPM, plus bump strength and threshold. Lower the threshold to feel smaller bumps. These six settings save automatically. Click **Defaults** to restore the original values.

Force feedback requires the X steering axis and driver support for ConstantForce. Other setups can still use the wheel and pedals without force feedback.

</details>

<details>
<summary><strong>Use OpenTrack for Head Look (experimental)</strong></summary>

**Tested with simulated UDP packets only. The full setup with OpenTrack and GTA VI has not been tested.** This mode works without the built-in webcam module, Python or a virtual controller.

1. Run [OpenTrack](https://github.com/opentrack/opentrack/releases) on the same PC. Choose your usual input and filter. Set **Output → UDP over network** to `127.0.0.1`, port `4242`, and click **Start**.
2. In GTA6Wheel, select **Head Look → OpenTrack (UDP) → Test signal**. Turn your head. Yaw should increase to the right and Pitch should increase when looking up. The display also shows the incoming packet rate in Hz.
3. Click **Stop test** before changing the port or axes. Use **Invert X**, **Invert Y** or **Horizontal only** as needed. Adjust curves, dead zones and filtering in OpenTrack.
4. Check **Enable while driving** and click **Start driving**. In offline story mode, take the driver’s seat and focus the game. Look straight ahead and hold **PS** for 0.75 s to set a local center for this drive.

If the launcher keeps waiting, check the **output** address and port in OpenTrack. If the port is busy, choose the same free port in both apps. The launcher saves the port and axis settings when you test or drive. Select the source and enable tracking each time you open the launcher.

Only yaw (±110°) and pitch (±45°) affect the view. If the stream stops, GTA6Wheel drops the last pose after about 167 ms. Tracking resumes when packets return. Stopping GTA6Wheel leaves OpenTrack running.

</details>

<details>
<summary><strong>Look around by turning your head with a webcam</strong></summary>

This optional feature needs a webcam, Python 3.12 x64 with Tk and the `py` command, and internet access during setup.

1. Mount the camera centrally above or below the screen. Under **Head Look**, click **Install tracking**, then **Set up Head Look…**.
2. If you have multiple cameras, select one from the list. Look straight ahead while the tracker finds the center. Turn your head to check the preview and click **Save and close**.
3. Select **Enable while driving** and click **Start driving**. The camera starts disabled each time you open the launcher.

Head Look works from the driver’s seat. Frames are processed locally and never recorded. The webcam stays active while paused. Click **Stop** to turn it off.

</details>

## Troubleshooting

- **Wheel missing?** Open **Devices… → Refresh list** and select it manually. If it’s missing there too, check the driver, USB connection and PC mode in `joy.cpl`.
- **Plugin won’t install?** Close the game and check that the selected folder contains both `vodka.exe` and `vise_core.dll`. The plugin needs VISE ABI 1.5 or later in the 1.x series.
- **Car won’t move?** Check that Vodka has the GTA6Wheel plugin enabled. Return to the game and release WASD, the left stick and the triggers.

## Updates and removal

Close the game. To update, extract the new archive into its own folder, open **Start.cmd** and select **Update** under **Vodka plugin**. Install tracking in the new folder if you use it.

To uninstall, click **Remove** in the same section, close GTA6Wheel and delete its folder. Your calibration and settings remain in `%LOCALAPPDATA%\GTA6Wheel`.

[Changelog](CHANGELOG.md) · [MIT license](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md)

<!-- source-build -->

[Detailed manual](docs/manual.en.md)
