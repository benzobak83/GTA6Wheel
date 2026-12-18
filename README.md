# GTA6Wheel — Steering Wheel & Force Feedback for GTA VI

[Русский](README.ru.md) · **[Download for Windows x64](https://github.com/benzobak83/GTA6Wheel/releases)**

**Drive in GTA VI with a wheel and pedals.** Ease away from traffic lights, brake gently and feel the wheel react as the tires slide. With OpenTrack or a compatible webcam, you can look into a turn just by turning your head.

A DirectInput wheel and pedals are enough for your first drive. You can even pair your wheel with USB pedals from another brand. Button mapping and camera setup can wait.

## Your first drive

You’ll need **Windows x64**, **GTA VI 1.0.2.1** and **Vodka with [VISE](https://github.com/letilav0/VISE/releases)**.

1. Close the game and connect your wheel and pedals. Extract `GTA6Wheel-0.13.0-preview-win-x64.zip` into its own folder and open **Start.cmd**.
2. Click **Calibrate**, follow the prompts and click **Save**.
3. Under **Vodka plugin**, click **Install** and select the folder containing `vodka.exe`.
4. Click **Start driving** and leave the window open. Launch offline story mode through Vodka.

**Release both pedals before taking the driver’s seat or returning to the game.** Steering and pedal input take effect immediately, including after a pause or Alt+Tab.

**Next time**, open **Start.cmd → Start driving** and launch the game. Your calibration is saved.

## Make it yours

<details>
<summary><strong>Select and calibrate your wheel and pedals</strong></summary>

- Open **Devices…** to select a wheel and pedals manually. For pedals plugged into the wheel base, choose **Through wheel**. Throttle and brake must be on the same device.
- Enter the rotation range from 40° to 2160°. Click **Capture sample** in each position. Start with the wheel centered, then turn all the way left and right with the pedals released. Center the wheel again and fully press the throttle and brake one at a time.
- Recalibrate after changing the steering range or pedal connection.

A Thrustmaster T300RS with USB pedals was checked for discovery, axis readings and profile loading. Tests for Logitech G29/G920/G923, Thrustmaster T150/T248, MOZA, Fanatec, Simagic and Simucube cover name recognition only.

</details>

<details>
<summary><strong>Assign buttons and use the phone</strong></summary>

Open **Buttons and FFB…**, choose an action and press a wheel button. Click **Save**. The T300RS comes with a default layout.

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

Use **Cockpit view → Dynamic FOV → Configure…** to adjust horizontal angles at 16:9. By default the view widens smoothly from 90° to 110° between 20 and 160 km/h. Increase smoothing (default 350 ms) for slower changes. **Apply** saves `%LOCALAPPDATA%\GTA6Wheel\fov-native.json` and updates the running bridge.

Hold **Share** and press the D-pad or keyboard arrows, or use **Ctrl + arrow**. ↑/↓ temporarily change the angle by 2° within 70–120°, ← restores the Vodka setting, and → restores the saved profile without trim.

The plugin verifies the Vodka build and adjusts the native FOV scale in process memory. Disabling the feature, leaving the car or switching views restores the original values. In `vise.log`, `fov` shows the calculated horizontal angle. Zero means no override.

</details>

<details>
<summary><strong>Adjust force feedback and switch it off with F9</strong></summary>

With the car stationary and strength at **1%**, turn the wheel slightly. If it pulls away from center, press **F9** and stop wheel input. Under **Buttons and FFB…**, toggle **Invert FFB force**, save and repeat the test at 1%.

**F9** turns off force feedback while keeping wheel input active. Click **Enable FFB** to restore it. Adjust centering, damping, low forces, slide, vibration and impacts separately by clicking each effect button to change its strength in 25% steps.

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
