# Haptic for SteamController

Turn PC game audio into PlayStation-style haptic feedback in the grips of the two-stick Valve Steam Controller. Steam Input still handles your controls. Formerly **RiftPulse**, this unofficial Windows 11 x64 companion now supports multiple games.

**[Windows x64 downloads](https://github.com/Axleonex/Haptic-for-SteamController/releases)** · [Report a problem](https://github.com/Axleonex/Haptic-for-SteamController/issues) · [Build from source](#rebuild-and-check)

Under **v1.2.0 → Assets**, download **Haptic-for-SteamController-1.2.0-win-x64.zip**. Extract all files, close any previous version, then run **Haptic for SteamController.exe**. The unsigned portable build includes the .NET runtime. The GitHub source archives contain code only.

![Haptic for SteamController with the Active for selector, grip controls and effects preview](docs/haptic.png)

## Choose which games activate feedback

| Active for | Behavior |
| --- | --- |
| **Final Fantasy XIV only** | Default. Waits for the FFXIV game client, including the non-Steam edition. Keeps the original background behavior. **Play FFXIV** opens the Steam edition. |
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

The app approximates impacts from the game mix. It cannot read the dedicated DualSense haptic track or change trigger resistance. Square Enix documents [native DualSense features over USB](https://na.finalfantasyxiv.com/lodestone/topics/detail/bdd208b52ddababad086dc9679e96a8412962edf).

In FFXIV, switch **Character Configuration** to **Gamepad Mode** for the cross hotbar. Under **System Configuration → Gamepad Settings**, enable your gamepad and choose **✕○□△ + Touch Pad (Type 3)**. Apply and restart FFXIV. See [Square Enix's button icon guide](https://na.finalfantasyxiv.com/uiguide/faq/faq-interface/interface_pad_display.html).

| Steam button | PS5 prompt | Example function |
| --- | --- | --- |
| A | ✕ | Accept |
| B | ○ | Cancel |
| X | □ | Map |
| Y | △ | Jump |
| LT / RT | L2 / R2 | Left or right cross hotbar |

The icons change the display. They do not remap the physical buttons or add a PlayStation touch pad. The app leaves game and Steam settings alone.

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

The app uses [Windows process loopback](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) for the selected game process and its children. It processes 10 ms windows in memory and writes [Triton rumble reports](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_steam_triton.c) through a shared HID handle. A shared Raw Input subscription uses [Steam Controller axes](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/steam/controller_structs.h) only when needed. It never opens a microphone, saves audio or controller reports, or falls back to desktop-wide capture. The selected mode and manual executable paths are saved locally in %LOCALAPPDATA%\Haptic for SteamController\preferences.txt. Earlier RiftPulse tuning settings are imported on first launch.

## Rebuild and check

[PowerShell] From the project folder with the .NET 9 SDK, close the app and run

~~~powershell
dotnet publish src -c Release -o app -warnaserror
& ".\app\Haptic for SteamController.exe" --check "$PWD\src\obj\check.txt" | Out-Null
Get-Content .\src\obj\check.txt
~~~

The check takes about 10 seconds. It captures the silent test process, then passes simulated game audio through the background workers. Windows writes the controller reports to a local test pipe. The check covers game filtering, focus changes, minimized operation, disconnection, retry, game restart and stopping during feedback. No commands go to a physical controller. The actual feel and compatibility with Steam Input still require **Test grips** and an in-game check.
