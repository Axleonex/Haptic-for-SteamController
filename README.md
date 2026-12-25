# RiftPulse · Final Fantasy XIV haptics for Steam Controller

RiftPulse brings PlayStation-style haptic feedback to **Final Fantasy XIV (FFXIV)** on Windows. It turns game audio into short pulses in the left and right grips of the **two-stick Valve Steam Controller**. Steam Input still handles your controls.

**[Windows x64 downloads](https://github.com/Axleonex/RiftPulse/releases)** · [Report a problem](https://github.com/Axleonex/RiftPulse/issues) · [Build from source](#rebuild-and-check)

For the **v1.1.0** test build, choose **RiftPulse-1.1.0-win-x64.zip** under **Assets**. Extract the whole ZIP before opening **RiftPulse.exe**. The unsigned portable build includes the .NET runtime. The GitHub source archives contain code only.

RiftPulse is an unofficial companion for Windows 11 x64. It approximates impacts from the game mix. It cannot read FFXIV's dedicated DualSense haptic track or change trigger resistance. For players using a PlayStation controller, Square Enix documents [native DualSense features over USB](https://na.finalfantasyxiv.com/lodestone/topics/detail/bdd208b52ddababad086dc9679e96a8412962edf).

![RiftPulse showing Selective mode, grip strength, trigger feedback and the effect preview](docs/riftpulse.png)

## First session

1. Connect the controller with a USB data cable. Open Steam. Use a Gamepad layout with Steam Input enabled for FFXIV.
2. Open **RiftPulse.exe**. At the default 40% strength, click **Test grips**. Expect a short vibration on the left, a pause, then the right. If using a Puck, wake the controller and try the listed slots one at a time. An open wireless interface alone does not confirm that the paired controller is awake.
3. Click **Try 4 effects** before opening FFXIV. Feel a soft brush, hollow double tap, sharp tick and heavier landing. Adjust grip strength to comfort.
4. Click **Play via Steam** for the Steam edition (app 39210), or use your usual launcher. RiftPulse waits for the game itself. Minimize the tool while playing. **Pause feedback** stops automatic feedback. Manual tests still work while paused. Close the window to stop the tool.
5. In FFXIV, switch **Character Configuration** to **Gamepad Mode** for the cross hotbar. Under **System Configuration → Gamepad Settings**, enable your gamepad and choose **✕○□△ + Touch Pad (Type 3)**. Apply and restart FFXIV. See [Square Enix's button icon guide](https://na.finalfantasyxiv.com/uiguide/faq/faq-interface/interface_pad_display.html).

| Steam button | PS5 prompt | Example function |
| --- | --- | --- |
| A | ✕ | Accept |
| B | ○ | Cancel |
| X | □ | Map |
| Y | △ | Jump |
| LT / RT | L2 / R2 | Left or right cross hotbar |

The icons change the display. They do not remap the physical buttons or add a PlayStation touch pad. RiftPulse leaves game and Steam settings alone.

## Selective feedback

Start in **Selective** at 40% strength and 100% sensitivity. Try walking the same distance on grass, wooden boards and stone. The sound's attack and balance of bass, midrange and treble determine which pulse plays. Similar sounds can produce the same pulse. The app does not know the terrain or whether you are airborne.

While FFXIV has focus and Windows supplies the selected controller's reports, moving the left stick lowers the threshold for soft steps. Standing still raises it. Autorun and keyboard movement can miss quieter steps. With no reports, audio alone drives the detector. **Flight** is a manual preset for stronger, spaced impacts. Switch back to Selective after landing.

**Grip pulse on trigger pull** is optional and off initially. Pull LT or RT past roughly 55% to feel a short tap on that side. Release below 25% before the next tap. It requires live controller reports with FFXIV in focus. No trigger force or in-game action changes. [Valve lists analog triggers and grip motors](https://store.steampowered.com/hardware/steamcontroller). [Square Enix describes game-specific movement cues separately from adaptive triggers](https://na.finalfantasyxiv.com/lodestone/topics/detail/1cc2ab61c569bf2d07deeb95d7fb407013d3d9df).

## Tuning and troubleshooting

- Increase sensitivity if the game audio meter moves but the L/R meters stay low. Strength scales the actual motor commands. The original **Impacts only**, **Balanced** and **Immersive** profiles are still available.
- Music or dialogue can trigger the motors. Reduce background music inside FFXIV or lower sensitivity. If two vibration effects fight each other, disable the game's regular vibration and keep Steam Input enabled.
- **No controller detected** means no accessible matching Valve HID output was found. Try USB directly, another data cable, or close competing controller utilities. Check the controller in Steam first. Bluetooth and Puck support depend on the Windows HID interfaces available to the app. The meters show commands, not proof of motor movement.
- **Waiting for FFXIV** persists at the launcher. Once the client opens, check that game audio is enabled. If Steam offers to reinstall the game, check **Steam → Settings → Storage** for your existing library before downloading.
- For a useful bug report, include your connection type, selected profile, whether each grip pulsed during the test and any error text. Leave out account details.

## How it works

RiftPulse uses [Windows process loopback](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) for the first matching FFXIV client and its children. It processes 10 ms windows in memory and writes [Triton rumble reports](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_steam_triton.c) through a shared HID handle. A shared Raw Input subscription uses [Steam Controller axes](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/steam/controller_structs.h) only when needed. It never opens a microphone, saves audio or controller reports, or falls back to desktop-wide capture. Preferences are saved on exit in %LOCALAPPDATA%\RiftPulse\preferences-1.1.txt. The first 1.1 launch keeps your earlier strength, sensitivity and slot, and starts in Selective.

## Rebuild and check

[PowerShell] From the project folder with the .NET 9 SDK, close the app and run

~~~powershell
dotnet publish src -c Release -o app -warnaserror
& .\app\RiftPulse.exe --check "$PWD\src\obj\check.txt" | Out-Null
Get-Content .\src\obj\check.txt
~~~

The check takes about 10 seconds. It captures the silent test process, then passes simulated game audio through the background workers. Windows writes the controller reports to a local test pipe. The check covers minimized operation, disconnection, retry, game restart and stopping during feedback. No commands go to a physical controller. The actual feel and compatibility with Steam Input still require **Test grips** and an in-game check.
