# Haptic for SteamController

Turn PC game audio into PlayStation-style grip feedback on the two-stick Valve Steam Controller. Steam Input still handles your controls. This unofficial Windows companion was formerly called **RiftPulse**.

[![Download for Windows x64](docs/download-windows.svg)](https://github.com/Axleonex/Haptic-for-SteamController/releases/download/v1.13.0/Haptic-for-SteamController-1.13.0-Setup-x64.exe)

**Windows 10 (22H2) and Windows 11 · x64 · v1.13.0 prerelease** · [Portable ZIP](https://github.com/Axleonex/Haptic-for-SteamController/releases/download/v1.13.0/Haptic-for-SteamController-1.13.0-win-x64.zip) · [All releases](https://github.com/Axleonex/Haptic-for-SteamController/releases) · [Report a problem](https://github.com/Axleonex/Haptic-for-SteamController/issues)

## Install and play

1. [Download the Windows installer](https://github.com/Axleonex/Haptic-for-SteamController/releases/download/v1.13.0/Haptic-for-SteamController-1.13.0-Setup-x64.exe). Close any running copy of Haptic or RiftPulse, then open **Haptic-for-SteamController-1.13.0-Setup-x64.exe** from Downloads.
2. Choose whether to create a desktop shortcut. Click **Install**, then **Finish** to open Haptic. Setup adds a Start menu shortcut for your Windows account.
3. Open Steam, connect the controller and select **Guided setup → Game audio**. Test both grips before starting your game.

**Windows 10** requires version 22H2 (build 19045) on a 64-bit PC. Press **Win + R**, enter **winver** and check the version. Use the same installer as Windows 11. If you see **Game volume • simplified feedback**, Haptic is using the game's volume meter. Set the game to your default Windows playback device. Pulses follow volume changes and have less detail. This mode works without an extra driver.

Both downloads are unsigned test builds and include the .NET runtime. If Windows blocks the download or launch, leave security protections on and report the warning. For portable use, extract the ZIP and run **Haptic for SteamController.exe** directly.

To uninstall, open **Settings → Apps**. Choose **Apps & features** on Windows 10 or **Installed apps** on Windows 11. Select **Haptic for SteamController → Uninstall**. Your preferences stay on this PC.

Regular audio mode works without extra drivers. The optional [FFXIV DualSense beta](docs/DualSense%20setup.txt) requires a separate VIIPER server and Windows USB/IP driver. Use **Check audio** to inspect the controller’s playback settings and haptic signals.

![Haptic for SteamController with the Active for selector, grip controls and effects preview](docs/haptic.png)

## Choose your FFXIV launcher

Under **Active for**, select **Final Fantasy XIV only**. Click **Launcher…** beside **Play FFXIV**, choose how you normally start the game and click **Save**. The name above the buttons shows your selection. Saving does not start the game.

| How you normally play | Choose |
| --- | --- |
| You click Final Fantasy XIV in Steam, including when its launch options open XIVLauncher | **Steam** (default). Haptic uses the same Steam entry. |
| You have a separate XIVLauncher entry in your Steam Library | **XIVLauncher via Steam**. Import its desktop shortcut once using the steps below. |
| You open XIVLauncher directly in Windows | **XIVLauncher**. Haptic looks in the standard Windows installation folders. |
| You use another launcher or a portable copy of XIVLauncher | **Custom**. Browse to a trusted local launcher `.exe`. This opens the file directly without extra arguments. |

### Use a separate Steam shortcut

1. In Steam, right-click **XIVLauncher** in your Library and choose **Manage → Add desktop shortcut**. If you already have a shortcut created by Steam, use that one.
2. In Haptic, choose **Launcher… → XIVLauncher via Steam → Browse…**. Select the XIVLauncher desktop shortcut (`.url`). Windows may hide its extension.
3. Click **Save**. Haptic keeps the numeric Steam game ID. You can remove the desktop shortcut afterwards. If you delete and re-add the Steam Library entry, import its new shortcut.
4. If using the **FFXIV DualSense beta**, connect the bridge before opening the game. Click **Play FFXIV** on the dashboard or in Guided setup. You can also start the game yourself.

![The XIVLauncher via Steam option and Browse button](docs/launcher.png)

**Waiting for FFXIV** is expected during launcher sign-in. Haptic detects the running game client. If Steam opens the wrong entry, double-check which shortcut you imported and try it directly from your Library. If the direct launcher moved, choose **Custom** and select the new file. To undo, choose **Steam → Save**.

Haptic leaves your Steam launch options, controller layouts and trackpad settings alone. For Steam service accounts, sign in to Steam first. See the [XIVLauncher FAQ](https://goatcorp.github.io/faq/xl_troubleshooting.html) for Steam account and overlay setup. These launcher routes were checked with simulated installations and shortcut files. In-game Steam Overlay and controller behavior still need testing.

## Tune while playing

**Sensitivity** works in both Game audio and the FFXIV DualSense beta. Move the sliders at any time. In the beta, switch back to FFXIV to feel the change. To keep the game in focus, open **Live tuning**, check **Enable shortcuts while the game has focus**, click **Done** and minimize Haptic.

Hold **Ctrl + Shift** and tap one key per step.

| Control | Decrease | Increase | What changes |
| --- | --- | --- | --- |
| Sensitivity | F5 | F6 | 5 points per tap. Detect quieter sounds in Game audio or adjust incoming signal strength in the beta. |
| Grip strength | F7 | F8 | 5 points per tap. Limit how strongly both grips vibrate. |
| Noise floor | F9 | F10 | 1 point per tap. Ignore quieter signals before applying sensitivity. |

Start at **100% sensitivity, 40% grip strength and 0% noise floor**. If the grips buzz between footsteps, raise the floor one step and repeat the same walk. Lower it if soft steps disappear. For weaker vibration across the board, lower grip strength. **Live tuning → Reset sliders** restores these three values. The two modes remember sensitivity and noise floor separately. Grip strength is shared.

Shortcuts start off. They require an active controller, feedback enabled and the selected game in focus. If **Key busy** appears, open **Live tuning** to see which shortcut is taken. Free that combination and return to the game to retry, or leave shortcuts off and use the sliders. Check for conflicts with your game bindings.

**For dedicated FFXIV effects only**, connect the DualSense beta and check **Clean signal (rear audio only)**. This skips ordinary rumble and turns off optional trigger taps. If only rumble or speaker audio arrives, Haptic stays quiet. Open **Check audio** to look for rear activity. Uncheck Clean signal to restore rumble fallback. Re-enable trigger taps separately if wanted. Other software can still vibrate your controller.

### Rear detail for FFXIV

**The original feel is still the default.** To try the new settings, connect the DualSense beta, click **Rear detail… → Subtle → Done**, then return to FFXIV. Walk the same route across two surfaces at the same speed. Choose **Original** to switch off all three enhancements without changing your main sliders. You can also open **Rear detail…** from **Live tuning**.

![Rear detail with the Subtle preset selected](docs/detail.png)

| Control | What you may feel |
| --- | --- |
| **Texture** | Brief taps stand out from steadier vibrations with the same average strength. Lower this if rough surfaces feel too sharp. |
| **Fine detail** | Soft cues above the noise floor become stronger. Loud impacts keep their strength. If quiet steps are missing, check the floor first. |
| **Wide dynamic range** | Strong hits stay more distinct at higher sensitivity. Medium hits may feel softer. |

**Subtle** sets Texture to 35%, Fine detail to 25% and Wide dynamic range on. Changes apply immediately and are saved when Haptic closes. They only affect rear audio. Game audio, fallback rumble and manual tests keep their previous behavior.

**Check the source.** Turn on **Clean signal**, open **Check audio → Clear signals**, walk for a few seconds in FFXIV, then check the time since the last rear signal and the left and right peaks. Each peak is the highest 10 ms average level (RMS) since clearing, before tuning. A filtered side stayed at or below your current noise floor. Try **Pause feedback** on the same route to check for vibration from other software.

Haptic compares four 2.5 ms slices within each 10 ms window for Texture. It converts the rear channels to independent grip intensities. It cannot identify the terrain, tell which program sent a sample or reproduce the exact DualSense waveform.

## Guided setup

Open **Guided setup → Game audio**. Connect your controller, click **Test grips** and confirm that you felt the left grip followed by the right. **Ready to play** means the controller passed the test and automatic feedback is enabled. Launch your game and minimize Haptic.

Green indicates a passed check. Yellow means a check needs attention. Red identifies a problem. Each status includes text. **Fix problems** gives instructions for the current step. Unplugging the controller clears the grip confirmation.

![Guided setup awaiting a Steam Controller in regular game audio mode](docs/setup.png)

## Choose which games activate feedback

| Active for | Behavior |
| --- | --- |
| **Final Fantasy XIV only** | Default. Waits for the FFXIV game client, including the non-Steam edition. Keeps the original background behavior. **Play FFXIV** opens your saved launcher. Steam is the default. |
| **Any game** | Follows the focused game using local Steam or Epic install records, FFXIV detection and your additional games. |
| **PlayStation PC only** | Follows the focused game if it matches the built-in PlayStation Publishing list or you have checked it in **Game list**. |

Both multi-game modes stop automatic feedback when you switch to an unrelated window. Keep the game in focus and minimize this tool. When you return to the app, look for the last game it detected.

The PlayStation filter uses a snapshot of the [PlayStation Publishing catalog on Steam](https://store.steampowered.com/search/?publisher=PlayStation%20Publishing%20LLC&category1=998) with Steam app IDs and normalized Epic titles. A PlayStation console release alone does not qualify a game. FFXIV has its own mode. Recognition can miss new games, alternate editions, inaccessible processes or unusual install locations. Utilities installed through a game store can sometimes match the install-folder check.

For other stores or missed games, choose either multi-game mode, then **Game list → Add game**. Select the actual game executable and click **Save**. Every added path works in **Any game**. A checked box also includes it in **PlayStation PC only**. Remove deletes a manual entry from the list without deleting the file or disabling automatic store detection. Only add games whose audio you want to use.

## First session

1. Open Steam and connect your two-stick Steam Controller with a USB data cable. Use a Gamepad layout with Steam Input.
2. Click **Test grips**. Expect a short vibration on the left, a pause, then the right. With a Puck, wake the controller and try the listed slots one at a time.
3. Click **Try 4 effects** to compare a soft brush, hollow double tap, sharp tick and heavier landing. Adjust strength to comfort.
4. Choose **Active for**, start the game and minimize the app. **Pause feedback** stops automatic effects. Manual tests still work while paused. Close the window to quit.

## Final Fantasy XIV and PlayStation button prompts

Regular mode approximates impacts from the game mix. [Steam Input](https://partner.steamgames.com/doc/features/steam_controller/steam_input_gamepad_emulation_bestpractices?l=english) can present an Xbox 360 controller to the game. [XInput supports ordinary rumble](https://learn.microsoft.com/en-us/windows/win32/xinput/getting-started-with-xinput). The label alone cannot establish whether FFXIV sends it. Use **Pause feedback** to compare the same action with the app’s automatic effects off.

In FFXIV, switch **Character Configuration** to **Gamepad Mode** for the cross hotbar. Under **System Configuration → Gamepad Settings**, enable your gamepad and choose **✕○□△ + Touch Pad (Type 3)**. Apply and restart FFXIV. See [Square Enix's button icon guide](https://na.finalfantasyxiv.com/uiguide/faq/faq-interface/interface_pad_display.html).

| Steam button | PS5 prompt | Example function |
| --- | --- | --- |
| A | ✕ | Accept |
| B | ○ | Cancel |
| X | □ | Map |
| Y | △ | Jump |
| LT / RT | L2 / R2 | Left or right cross hotbar |

The icons change the display. They do not remap the physical buttons or add a PlayStation touch pad. The app leaves game and Steam settings alone.

## Optional FFXIV DualSense beta

Square Enix documents [DualSense features over USB](https://na.finalfantasyxiv.com/lodestone/topics/detail/bdd208b52ddababad086dc9679e96a8412962edf). The beta tests whether FFXIV will send those signals to a separate virtual USB controller. **Real Windows attachment, FFXIV recognition and Steam overlay behavior remain unverified.** No extra software is required for regular mode.

1. Open **Guided setup → FFXIV DualSense beta** and test both grips. The wizard checks for the [USB/IP driver](https://github.com/vadimgrn/usbip-win2/releases/latest) and VIIPER **0.10.1, 0.10.2 or 0.10.3**. If the version and port appear, skip the download. Otherwise, exit any unused server from its tray icon, get the [official Windows x64 server](https://github.com/Alia5/VIIPER/releases/tag/v0.10.3) and use **Start server**. Haptic verifies the file before launching it. The server stays open until you exit it separately.
2. Click **Connect** before launching FFXIV. Keep Steam Input enabled for the Valve controller and your usual speakers and microphone as Windows defaults. In FFXIV, go to **System Configuration → Gamepad Settings → Device**. Select **Wireless Controller** or **DualSense**, enable **DualSense / DUALSHOCK 4 functionality** and apply. **Gamepad Type** only changes the icons. In Haptic, click **I selected it**, then switch back to FFXIV and walk or jump. Haptic cannot read the selected device in the game. **Ready to play** requires your confirmation, quadraphonic playback and fresh input and haptic signals. If Windows hides the rear controls, both rear channels must register.
3. [Test and assign the trackpads](#trackpad-modes). Steam handles both by default. The bridge sends your chosen controls while FFXIV has focus. Check for duplicate actions and compare movement on different surfaces.
4. Open **Check audio**. Click **Clear signals**, try one action in FFXIV, then check which signals arrived. The [full DualSense stream](https://github.com/Alia5/VIIPER/blob/v0.10.3/docs/devices/dualsense_full.md) provides separate speaker and haptic channels. The app detects and discards the front speaker samples and translates rear intensity into independent grip vibration. It cannot identify which process sent a sample, reproduce the exact waveform or apply adaptive trigger resistance.
5. **Pause feedback** leaves controls connected. **Return to audio** ends the session. Select your previous device in FFXIV and stop the dedicated server when finished. The bridge is off on every launch.

### Trackpad modes

Open **Trackpads** from the main window or Guided setup. You can test your controller before starting FFXIV or VIIPER. Game audio mode always leaves both pads with Steam.

| Mode | Left pad | Right pad |
| --- | --- | --- |
| **Steam Input** (default) | Steam layout | Steam layout |
| **Split DualSense Touchpad** | Left half of virtual touchpad | Right half of virtual touchpad |
| **Hybrid** with left selected | Left half of virtual touchpad | Steam layout |
| **Hybrid** with right selected | Steam layout | Right half of virtual touchpad |
| **Right pad as D-pad** | Steam layout or optional left virtual touch | Four directions, no virtual right touch or click |

#### Switch between a mouse and D-pad in FFXIV

If moving the mouse also moves a game menu, Haptic may be reading the same gesture as a direction. Use **Hold for D-pad** to keep your Steam mouse available between swipes. This requires the FFXIV DualSense beta.

1. In Steam, save a copy of the layout for the entry you launch, including XIVLauncher if applicable. Keep the right pad as a mouse in your normal layout. Leave Steam Input enabled for the Valve controller.
2. Pick a spare rear button, for example **R4**. In Steam, have it apply an [action layer](https://partner.steamgames.com/doc/features/steam_controller/action_set_layers) while held and remove that layer on release. In that layer only, disable the right pad's mouse, swipe and click actions. Check for inherited bindings. Haptic will send the directions.
3. In Haptic choose **Trackpads → Right pad as D-pad → Swipe once → Hold for D-pad → R4**. If you prefer a traditional D-pad, choose **Touch and hold** instead of **Swipe once**. Leave **Left to DualSense** off if Steam handles the left pad.
4. Test in the preview. Without R4, the right pad should show **Steam**. Lift your finger, hold R4 and swipe. **Last** should show one direction. Release R4 to return to Steam. Click **Save**.
5. In FFXIV select **Wireless Controller**. Check that a mouse drag moves only the cursor, a held R4 plus a swipe moves one menu row and releasing R4 restores the mouse. Switch while dragging to check that Haptic waits for a lift before starting a direction.

![Swiping right while holding R4 in the Trackpads preview](docs/mixed.png)

| Switch | How to use it |
| --- | --- |
| **Always D-pad** | Previous behavior. Every right gesture is available for directions. |
| **Hold for D-pad** | Steam handles your mouse or selection wheel until you hold the chosen button. |
| **Tap to toggle** | Start with Steam, then tap once per change. Use a matching Steam toggle. The tester runs separately. Saving the mapping or reconnecting starts on Steam again. |
| **Hold for Steam** | Use directions normally. Hold the button for a mouse or radial menu configured in Steam. |

Haptic reads **L4, L5, R4 or R5** from the controller. It cannot detect automatic Steam layer changes, edit your layout, stop Steam from sending its own commands or create a selection wheel. For a Steam wheel, keep the wheel binding on the Steam side. If both actions fire, check the right pad and rear button bindings in each layer. If toggles get out of sync, return Steam to its mouse layout and save the Haptic mapping again, or use a hold switch.

#### If right swipes act like Select

**For mouse control or your existing Steam gestures**, choose **Use Steam Input → Save**. Keep Steam Input enabled for the Valve controller. On the Library entry you launch, including a separate XIVLauncher shortcut, check both the swipe and the pad click for a View, Select or Tab binding. Haptic cannot read or import Steam's custom actions.

**For a full-time D-pad in the FFXIV DualSense beta**, use **Always D-pad**. For mixed mouse use, follow the instructions above.

1. Save a copy of your Steam layout. Clear conflicting right pad actions, including the click, in the copy. Keep the rest of your layout.
2. Open **Trackpads → Right pad as D-pad**. Choose **Touch and hold** for a traditional D-pad. Touch an edge for Up, Down, Left or Right. Lift your finger or return to the center to release. Choose **Swipe once** for one directional tap per swipe, lifting between swipes.
3. Watch **D-pad** and **Last** in the tester. A ring means a physical press. Haptic sends no right touchpad click in either directional mode. Leave **Left to DualSense** unchecked if Steam already handles the left pad. Click **Save**.
4. Choose **Wireless Controller** in FFXIV. Try moving one row in a menu, then test the physical D-pad and left pad. Physical D-pad input takes priority. The action follows FFXIV's D-pad bindings. These gestures do not send keyboard Tab or recreate Steam action layers.

![Trackpad tester showing a right edge press mapped to D-pad Right](docs/dpad.png)

If Select still fires, check **Physical buttons** for **View / Select** and test with the left pad untouched. Haptic preserves a real View press, and a forwarded left click can still press the shared touchpad button. Steam or another remapper can also send its own actions. To undo, choose **Use Steam Input → Save** and restore your original Steam layout.

#### Using the virtual touchpad

1. Keep the tester in focus. A dot follows a touch. A ring indicates a physical press. **Physical buttons** shows separate buttons such as **View / Select**. **Last** keeps a brief press visible after release. If no dots appear, check your controller or Puck slot and try USB.
2. To keep virtual touches, choose **Split DualSense Touchpad**. Clear **Send right click** to keep left clicks and right swipes. **Touch Only** clears both click boxes. In **Hybrid**, only the selected pad can send a click. Press the right pad with its click off. Expect **Pressed** with **Virtual click preview · None**. Click **Save** to apply. Older profiles keep their previous click behavior.
3. Save a copy of your FFXIV Steam layout. For Split or Hybrid, clear conflicting Steam touch and click bindings on the forwarded pads. A mouse movement or click during a touch, or a running remapper, can trigger a warning. Haptic cannot detect every duplicate or suppress Steam bindings.
4. Connect the beta, select **Wireless Controller** in FFXIV, then test one press per side and both fingers together. The [virtual DualSense](https://github.com/Alia5/VIIPER/blob/v0.10.3/docs/devices/dualsense.md) has two touch points and one shared click button. FFXIV decides whether a left and right press do different things. The preview shows physical input and your proposed mapping.
5. To undo, click **Use Steam Input → Save** and restore your original Steam layout.

![Right pad physically pressed with only the left click enabled](docs/trackpads.png)

**Why does a wired controller say Wireless Controller?** The tester shows the physical Valve connection separately from the virtual USB device. [VIIPER’s USB descriptor](https://github.com/Alia5/VIIPER/blob/v0.10.3/device/dualsense/full/descriptor.go) includes “Wireless Controller” in the product name. Plugging in the Valve controller need not change that name. Check the physical line for USB cable or Steam Puck. For a comparison, use the same action and check rear activity under **Check audio** on each connection.

**Overlay test** opens a manual comparison guide. Save the same Haptic and Steam layout for both runs. Exit FFXIV, change only the Steam Overlay setting for the entry you launch, then restart and test a swipe and a press on each pad. Compare Overlay on and off, then restore the original setting. Haptic does not change Steam settings.

### Checking the four-channel path

**Check audio → Refresh** reads the [Windows shared mix format](https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudioclient-getmixformat), mute state, available rear levels and [FFXIV session](https://learn.microsoft.com/en-us/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessioncontrol2-getprocessid) on the playback device matched to the controller. It never changes Windows volume, speaker settings or Steam preferences. An inactive session after switching windows is inconclusive.

| Observation | What to try |
| --- | --- |
| Playback disabled or stereo | Choose **Windows Sound**. Enable the virtual controller playback device. Choose **Configure → Quadraphonic** if offered. Check both rear levels under **Properties → Levels → Balance** if available. Keep your usual speakers as the default. |
| VIIPER running but missing from Guided setup | Check the version and local API port. Haptic tries 43242 first, then 3242. Use **Start server** for a verified local launch. Keep authentication enabled where required. |
| Windows detects the pad but FFXIV shows Xbox only | Click **Only Xbox?**. Restart FFXIV with the bridge connected. If needed, temporarily turn off the Steam Overlay for FFXIV only, restart and retest. Restore the overlay afterwards. Check for remapping by Steam, DS4Windows or reWASD. Process names are hints. Try [native PlayStation handling](https://store.steampowered.com/news/posts/?enddate=1701367882) for the virtual device while keeping Steam Input on for Valve. Disabling Steam Input for the entire game can disrupt trackpads. |
| Stream present with only speaker audio | Front effects alone cannot drive the grips. Verify the selected gamepad, check rear balance and try another action. |
| Rear left or right lights up | Haptic data reached the bridge before filtering. Check **Test grips**, resume feedback, set noise floor to 0% and check grip strength. |
| L2 or R2 lights up | The game may have configured a trigger effect. The optional checkbox in **Check audio** gives a grip tap on a fresh pull while the effect is active. It defaults off each session. |

Try terrain, mounts, combat, job gauge changes, crafting and gathering separately. Signal indicators retain activity while the game has focus until cleared. They do not identify gameplay events or promise a specific effect for any action.

## Selective feedback

Start in **Selective** at 40% strength and 100% sensitivity. Try walking the same distance on grass, wooden boards and stone. The sound's attack and balance of bass, midrange and treble determine which pulse plays. Similar sounds can produce the same pulse. The app does not know the terrain or whether you are airborne.

While the game has focus and Windows supplies the selected controller's reports, moving the left stick lowers the threshold for soft steps. Standing still raises it. Autorun and keyboard movement can miss quieter steps. With no reports, audio alone drives the detector. **Flight** is a manual preset for stronger, spaced impacts. Switch back to Selective after landing.

**Grip pulse on trigger pull** is optional and off initially. Pull LT or RT past roughly 55% to feel a short tap on that side. Release below 25% before the next tap. It requires live controller reports with the game in focus. No trigger force or in-game action changes. [Valve lists analog triggers and grip motors](https://store.steampowered.com/hardware/steamcontroller). [Square Enix describes game-specific movement cues separately from adaptive triggers](https://na.finalfantasyxiv.com/lodestone/topics/detail/1cc2ab61c569bf2d07deeb95d7fb407013d3d9df).

## Tuning and troubleshooting

- Increase sensitivity if the game audio meter moves but the L/R meters stay low. Strength scales the actual motor commands. The original **Impacts only**, **Balanced** and **Immersive** profiles are still available.
- Music or dialogue can trigger the motors. Reduce background music in the game or lower sensitivity. If two vibration effects fight each other, disable the game's regular vibration and keep Steam Input enabled.
- **No controller detected** means no accessible matching Valve HID output was found. Try USB directly, another data cable, or close competing controller utilities. Check the controller in Steam first. Bluetooth and Puck support depend on the Windows HID interfaces available to the app. The meters show commands, not proof of motor movement.
- **Waiting for FFXIV** persists at the launcher. Once the client opens, check that game audio is enabled. If Steam offers to reinstall the game, check **Steam → Settings → Storage** for your existing library before downloading.
- For a useful bug report, include your connection type, selected profile, whether each grip pulsed during the test and any error text. Leave out account details.

## How it works

Haptic first tries [Windows process loopback](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) for the selected game process and its children. On Windows 10, if Windows cannot open that stream, Haptic looks for an active [audio session owned by the game](https://learn.microsoft.com/en-us/windows/win32/api/audiopolicy/nf-audiopolicy-iaudiosessioncontrol2-getprocessid) on the default playback device. It skips sessions shared by different processes. A game that plays audio through a separate helper process may have no feedback in this mode.

Haptic analyzes full audio in 10 ms windows or reads the game's peak levels in compatibility mode. It writes [Triton rumble reports](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_steam_triton.c) through a shared HID handle. A shared Raw Input subscription uses [Steam Controller axes](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/steam/controller_structs.h) only when needed. It never opens a microphone, saves audio or controller reports, or falls back to desktop-wide capture. The launcher selection, Steam shortcut ID, selected mode and manual executable paths are saved locally in %LOCALAPPDATA%\Haptic for SteamController\preferences.txt. Earlier RiftPulse tuning settings are imported on first launch.

## Rebuild and check

To rebuild the installer, save the original v1.13.0 portable ZIP in `releases` without renaming it. Install [Inno Setup](https://jrsoftware.org/isdl.php) (tested with 6.7.3). The build verifies the ZIP checksum before packaging.

[PowerShell] From the repository root, run `.\installer\Build-Installer.ps1`. To test installation, repair, shortcuts and removal on a clean Windows account, run `.\installer\Test-Installer.ps1 -TestRoot "$env:TEMP\HapticInstallTest"` with a new folder name.

[PowerShell] From the project folder with the .NET 9 SDK, close the app and run

~~~powershell
dotnet publish src -c Release -o app -warnaserror
& ".\app\Haptic for SteamController.exe" --check "$PWD\src\obj\check.txt" | Out-Null
Get-Content .\src\obj\check.txt
~~~

The check tests a silent playback session, simulates Windows 10 audio activation failure and passes simulated game audio through the background workers. It also tests full process capture when available. The Windows 10 fallback was exercised on Windows 11. Testing on a Windows 10 PC is still pending. Windows writes the controller reports to a local test pipe. A loopback simulator exercises the bridge protocol without starting VIIPER or attaching USB devices. Separate tests connected the control and audio streams to all three supported Windows servers on both ports with USB attachment disabled. The check covers game filtering, focus changes, minimized operation, disconnection, retry, game restart and stopping during feedback. No commands go to a physical controller. The actual feel and compatibility with Steam Input still require **Test grips** and an in-game check.
