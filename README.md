<h3 align="center"><a href="README.ru.md">🇷🇺 Читать на русском</a></h3>

<p align="center">
  <img src="docs/readme/banner-en.png" width="100%" alt="GTA6Wheel for GTA VI story mode. The rear steps out. The wheel turns into the slide.">
</p>

<p align="center">
  <strong><a href="https://github.com/benzobak83/GTA6Wheel/releases/download/v0.13.0/GTA6Wheel-0.13.0.2-win-x64.zip">Download for Windows x64</a></strong> ·
  <a href="https://benzobak83.github.io/GTA6Wheel/">Website</a> ·
  <a href="https://benzobak83.github.io/GTA6Wheel/demo/">FOV demo</a> ·
  <a href="#installation">Installation</a> ·
  <a href="#wheel-compatibility">Wheel compatibility</a> ·
  <a href="https://github.com/benzobak83/GTA6Wheel/releases/tag/v0.13.0">Release notes</a>
</p>

**GTA6Wheel** brings steering wheels and pedals to GTA VI story mode on Windows.

<p align="center">
  <picture>
    <source media="(max-width: 700px)" srcset="docs/readme/features-en-mobile.png">
    <img src="docs/readme/features-en.png" width="100%" alt="Catch a slide with force feedback tuned for GTA VI. Dynamic FOV widens the view as you accelerate. Head tracking lets you look around with both hands on the wheel.">
  </picture>
</p>

## Force feedback for arcade driving

Steering felt unnatural in GTA VI with off-the-shelf racing sim settings. We tuned **force feedback (FFB)** specifically for the game’s arcade handling.

**Wreckfest 2** inspired how we handle vibration and vary steering resistance with speed. The wheel gains weight on the highway and goes light as the front tires start to slide in a corner.

## Make the wheel your own

On the **Drive** tab, you can adjust overall strength and fine-tune **nine effects** individually. Steering resistance, engine vibration, impacts, understeer and slides each have their own slider.

<p align="center">
  <img src="docs/readme/launcher-en.png" width="100%" alt="The Drive tab shows a Thrustmaster T300RS with Sim Pedals, nine force feedback sliders and the dynamic FOV switch.">
</p>

## What else will you feel through the wheel?

- 🚦 **At the lights**, the wheel hums gently at idle. Press the throttle and the hum quickens as the revs climb.
- 🌉 **Over a jump**, the steering goes light. You’ll feel a thump as the tires touch down.
- 🛞 **After a puncture**, the wheel pulls toward the damaged front tire. The faster you go, the faster it shakes.

<details>
<summary><strong>Gear changes, slides and crash damage</strong></summary>

**Gear changes.** A sudden RPM drop under power signals a likely upshift and sends a short pulse through the wheel.

**Slides.** When the rear steps out, the wheel pulls into the slide. It’s up to you to catch it.

**Side impacts.** A hard hit can leave the wheel pulling to one side until you repair the car or start a new drive.

</details>

<details>
<summary><strong>Engine vibration and road feel · screenshot</strong></summary>

Open **Drive → Tune vibration**. Set the strength and frequency at idle and at 7000 RPM. The bump threshold determines how small a bump you can feel. All six settings save automatically.

<p align="center">
  <img src="docs/readme/tune-en.png" width="100%" alt="GTA6Wheel vibration settings with engine and bump strength on the left, frequencies and bump threshold on the right.">
</p>

</details>

<details>
<summary><strong>Force feedback during a slide · graph and simulation</strong></summary>

<p align="center">
  <img src="docs/readme/slide-en.png" width="100%" alt="Simulated at 36 km/h. As lateral speed changes from right to left, the FFB command changes direction and peaks near 34% of full scale on each side.">
</p>

*Four seconds in a simulation with the wheel held at center. Orange shows sideways speed. Green shows the command calculated by GTA6Wheel, in percent of full scale. Actual torque depends on your wheel.*

GTA6Wheel estimates steering load from speed and steering angle, then uses chassis heading, velocity and wheel contact to adjust it. It estimates slip from the direction of travel. With only speed and steering available, basic resistance and centering remain. Loss of primary telemetry stops force.

For the graph, feed `RoadFeedback.Sample` and `ForceMixer.Mix` a sample every 10 ms for 4 seconds. Keep speed at 10 m/s, steering and steering rate at zero, heading along +Y and all wheels grounded. Set lateral velocity to `3 × sin(2π × (t − 0.5) / 3)` m/s from 0.5 to 3.5 s and zero elsewhere. Use positive forward velocity to keep total speed constant. The simulation uses the full DirectInput range without connecting a motor.

[Force model](https://github.com/benzobak83/GTA6Wheel/blob/main/src/RoadFeedback.cs) · [Chassis motion](https://github.com/benzobak83/GTA6Wheel/blob/main/src/VehicleMotion.cs) · [Road effects](https://github.com/benzobak83/GTA6Wheel/blob/main/src/RoadEffects.cs)

</details>

💡 **Have an idea to make GTA6Wheel even better? [Let us know!](https://github.com/benzobak83/GTA6Wheel/issues/new?template=feature_request.yml)**

## Wheel compatibility

Use a **DirectInput** wheel with pedals plugged into the base or a separate USB pedal set from another brand. Throttle and brake must share one device. Force feedback requires steering on the **X axis** and a driver with **ConstantForce** support.

<details>
<summary><strong>Compatibility table and test results</strong></summary>

| Hardware | What has been checked |
| --- | --- |
| Thrustmaster T300RS + USB pedals | Device detection, axis readings and profile loading. Includes a button layout. |
| Logitech G29, G920, G923 · Thrustmaster T150, T248 · MOZA, Fanatec, Simagic, Simucube | Automated name recognition only. In-game steering and FFB still need confirmation on these wheels. |

[Tell us how your wheel behaves](https://github.com/benzobak83/GTA6Wheel/issues/new). Include the base, pedals, driver, VODKA and mod versions, and whether steering, pedals and FFB worked separately.

</details>

## Installation

**You’ll need** Windows x64, GTA VI 1.0.2.1 in offline story mode and VODKA with [VISE](https://github.com/letilav0/VISE/releases) (ABI 1.5 or later in the 1.x series).

1. **Connect your wheel and pedals.** Close the game, [download the ZIP](https://github.com/benzobak83/GTA6Wheel/releases/download/v0.13.0/GTA6Wheel-0.13.0.2-win-x64.zip), extract it to a new folder and run **Start.cmd**.
2. **Set up the wheel.** Open **Wheel and pedals → Calibrate** and save the result. Then select **Vodka plugin → Install** and choose the folder containing `vodka.exe`.
3. **Start your drive.** Set overall strength to the minimum. Click **Start driving**, leave the window open and launch story mode through VODKA. Release both pedals before taking the driver’s seat.

> **Check the force direction before your first drive.** With the car stopped, turn the wheel slightly. If it pulls away from center, press **F9** to cut the force and check the FFB inversion setting.

<details>
<summary><strong>First launch, language and wheel checks</strong></summary>

If the launcher opens in Russian, click **English** in the top right.

- Open **Devices…** to select a wheel and pedals manually. For pedals plugged into the wheel base, choose **Through wheel**. Throttle and brake must be on the same device.
- Enter the rotation range from 40° to 2160°. Click **Capture sample** in each position. Start with the wheel centered, then turn all the way left and right with the pedals released. Center the wheel again and fully press the throttle and brake one at a time.
- Recalibrate after changing the steering range or pedal connection.

If the wheel pulls away from center, stop the session. Under **Buttons and FFB…**, toggle **Invert FFB force**, save and repeat the test at 1%.

Release both pedals when returning from pause or Alt+Tab. Next time, open **Start.cmd → Start driving**. Your calibration is saved.

</details>

## Driver’s guide

<details>
<summary><strong>Wheel buttons, phone controls and the T300RS layout</strong></summary>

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
<summary><strong>Force feedback strength and effects</strong></summary>

**F9** turns off force feedback. Click **Enable FFB** to restore it. Use the sliders to change individual effects in 25% steps. Adjust overall strength in 1% steps before starting. Use the arrow keys for precise changes.

**Understeer** lightens the wheel when the car keeps turning less than expected for the steering angle and speed. Try the same corner at 100% and 0% to compare. **Slide** separately adjusts countersteer when the rear steps out.

**Engine** adds a light vibration at idle that gets faster and stronger as RPM rises. **Shifts** adds a short pulse when RPM drops sharply under throttle, suggesting an upshift. Both effects require the updated plugin. With FFB active, the launcher shows RPM below the Shifts slider. A dash means the reading is unavailable.

</details>

<details>
<summary><strong>Cockpit view and dynamic FOV</strong></summary>

Dynamic FOV activates when GTA6Wheel detects compatible camera code in Vodka. Tap **Share** (under 0.4 s) or press **F7** for first person. GTA6Wheel adjusts the native lens. The game controls seating position, clipping and steering wheel placement.

Toggle **Dynamic FOV** on the **Drive** tab. Click the range beside the switch to open **Camera → Cockpit view** and adjust the horizontal angles at 16:9, start and end speeds, and smoothing. By default the view widens smoothly from 90° to 110° between 20 and 160 km/h. Increase smoothing (default 350 ms) for slower changes. **Apply** saves `%LOCALAPPDATA%\GTA6Wheel\fov-native.json` and updates the running bridge.

Hold **Share** and press the D-pad or keyboard arrows, or use **Ctrl + arrow**. ↑/↓ temporarily change the angle by 2° within 70–120°, ← restores the Vodka setting, and → restores the saved profile without trim.

The plugin verifies the Vodka build and adjusts the native FOV scale in process memory. Disabling the feature, leaving the car or switching views restores the original values. In `vise.log`, `fov` shows the calculated horizontal angle. Zero means no override.

</details>

<details>
<summary><strong>Head tracking with a webcam</strong></summary>

This optional feature needs a webcam, Python 3.12 x64 with Tk and the `py` command, and internet access during setup.

1. Mount the camera centrally above or below the screen. Under **Head Look**, click **Install tracking**, then **Set up Head Look…**.
2. If you have multiple cameras, select one from the list. Look straight ahead while the tracker finds the center. Turn your head to check the preview and click **Save and close**.
3. Select **Enable while driving** and click **Start driving**. The camera starts disabled each time you open the launcher.

Head Look works from the driver’s seat. Frames are processed locally and never recorded. The webcam stays active while paused. Click **Stop** to turn it off.

</details>

<details>
<summary><strong>Head tracking with OpenTrack · experimental</strong></summary>

**Tested with simulated UDP packets only. The full setup with OpenTrack and GTA VI has not been tested.** This mode works without the built-in webcam module, Python or a virtual controller.

1. Run [OpenTrack](https://github.com/opentrack/opentrack/releases) on the same PC. Choose your usual input and filter. Set **Output → UDP over network** to `127.0.0.1`, port `4242`, and click **Start**.
2. In GTA6Wheel, select **Head Look → OpenTrack (UDP) → Test signal**. Turn your head. Yaw should increase to the right and Pitch should increase when looking up. The display also shows the incoming packet rate in Hz.
3. Click **Stop test** before changing the port or axes. Use **Invert X**, **Invert Y** or **Horizontal only** as needed. Adjust curves, dead zones and filtering in OpenTrack.
4. Check **Enable while driving** and click **Start driving**. In offline story mode, take the driver’s seat and focus the game. Look straight ahead and hold **PS** for 0.75 s to set a local center for this drive.

If the launcher keeps waiting, check the **output** address and port in OpenTrack. If the port is busy, choose the same free port in both apps. The launcher saves the port and axis settings when you test or drive. Select the source and enable tracking each time you open the launcher.

Only yaw (±110°) and pitch (±45°) affect the view. If the stream stops, GTA6Wheel drops the last pose after about 167 ms. Tracking resumes when packets return. Stopping GTA6Wheel leaves OpenTrack running.

</details>

<details>
<summary><strong>Troubleshooting the wheel, plugin or controls</strong></summary>

- **Wheel missing?** Open **Devices… → Refresh list** and select it manually. If it’s missing there too, check the driver, USB connection and PC mode in `joy.cpl`.
- **Plugin won’t install?** Close the game and check that the selected folder contains both `vodka.exe` and `vise_core.dll`. The plugin needs VISE ABI 1.5 or later in the 1.x series.
- **Car won’t move?** Check that Vodka has the GTA6Wheel plugin enabled. Return to the game and release WASD, the left stick and the triggers.

</details>

<details>
<summary><strong>Updating and uninstalling the mod</strong></summary>

Close the game. To update, extract the new archive into its own folder, open **Start.cmd** and select **Update** under **Vodka plugin**. Engine and shift effects require the plugin from build 0.13.0.2. Install tracking in the new folder if you use it.

To uninstall, click **Remove** in the same section, close GTA6Wheel and delete its folder. Your calibration and settings remain in `%LOCALAPPDATA%\GTA6Wheel`.

</details>

[Changelog](CHANGELOG.md) · [MIT license](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md)

<!-- source-build -->

[Detailed manual](docs/manual.en.md)
