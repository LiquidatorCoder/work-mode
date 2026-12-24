# Work mode

A full-screen dashboard for Windows that takes the place of the desktop while you code. The taskbar, Start menu and Explorer are closed while it is open.

![Work mode](docs/screenshot.png)

It always shows CPU, memory, disk, open windows and buttons for your apps. If you have them, it also shows:

- running [T3 Code](https://t3.codes) chats
- Linux (WSL)
- the Android emulator, with its screen and an on/off switch

Tools you do not have are left out. **Customise** in the bottom bar turns panels off and changes the colours.

## Install

You need 64-bit Windows 10 or 11. No admin rights. Paste this into PowerShell:

```powershell
irm https://github.com/LiquidatorCoder/work-mode/releases/latest/download/install.ps1 | iex
```

Then open **Work mode** from the Start menu. The first time, it explains what will happen before it closes anything. Run the same command again to update.

The program is not signed, so Windows or an antivirus may warn about it. You can [build it yourself](#build-it-yourself) instead.

## Getting back to the normal desktop

- Click **Show desktop** in the bar at the bottom.
- **Ctrl+Alt+D** opens Work mode again from any app.
- If Work mode crashes or hangs, a guard process opens the desktop again.
- If you are ever stuck, press **Ctrl+Shift+Esc**, choose **Run new task** and type `explorer.exe`.

## Uninstall

Windows Settings > Apps > Installed apps > **Work mode** > Uninstall. This also removes its settings.

## Settings

Click **Customise** in the bottom bar to:

- turn panels on and off
- pick a theme: Dark, Black, Midnight, Plum, Light or Paper
- set your own accent, background and text colours

![Customise](docs/customise.png)

Changes show at once and are saved in `config.ini`.

The rest is found by itself. To change what was found, create or edit `%LOCALAPPDATA%\WorkMode\config.ini` with any of these lines, then quit Work mode and open it again:

```ini
; panels to leave out: meters, memory, windows, chats, linux, emulator, gaming
hide = linux, gaming

; colours. theme: dark, black, midnight, plum, light, paper
; accent: green, teal, blue, violet, pink, grey, or a colour such as #FF8800
theme = midnight
accent = teal
background = #101820
text = #F0F0F0

; programs behind the Browser and editor buttons
browser = C:\Program Files\Mozilla Firefox\firefox.exe
editor = C:\Program Files\Sublime Text\sublime_text.exe

; T3 Code
t3_data = %USERPROFILE%\.t3\userdata
t3_port = 3773

; Linux. With ci_user, it shows whether that user is running a CI job.
linux_distro = Ubuntu
ci_user = runner

; Android emulator. "Off" ends every program in this folder.
emulator_folder = %LOCALAPPDATA%\Android\Sdk\emulator
avd = Pixel_8
adb_port = 5037
adb_device = emulator-5554
; start it with your own scheduled task instead
emulator_task = \my-emulator
; a program that runs while another computer uses the emulator
relay_process = relay
```

With `emulator_task`, the installer asks for admin rights once, so that you may start and stop that task. `allow-emulator-task.ps1` does the same later. Problems are written to `log.txt` in the same folder.

## Good to know

- Chats are read from T3 Code's own database, read-only. A T3 Code update can break that part.
- The dashboard covers the main screen only.
- The **Gaming mode** button only appears with a separate tool in `C:\Program Files\GamingMode`, which is not part of this project.

## Build it yourself

This needs nothing beyond Windows itself:

```powershell
git clone https://github.com/LiquidatorCoder/work-mode
cd work-mode
powershell -ExecutionPolicy Bypass -File install.ps1     # builds and installs this copy
```

- `build.ps1` only compiles, to `build\WorkMode.exe`.
- `tests\run.ps1` runs every test that touches nothing real.
- `tests\real-desktop.ps1` closes and reopens your real desktop and simulates a crash. It needs an installed Work mode.
- `build\WorkMode.exe --shot picture.png demo 1920 1080` draws the screen with made-up data.

To release, push a tag such as `v1.0.0`. GitHub Actions then tests, builds and publishes it.

## License

[MIT](LICENSE)
