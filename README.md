<div align="center">

<img src="docs/icon.png" width="88" alt="">

# Work mode

**A calm, full-screen dashboard that takes the place of the Windows desktop while you code.**

[![Build](https://github.com/LiquidatorCoder/work-mode/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/LiquidatorCoder/work-mode/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/LiquidatorCoder/work-mode?color=00cc6a)](https://github.com/LiquidatorCoder/work-mode/releases/latest)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4)
[![License: MIT](https://img.shields.io/github/license/LiquidatorCoder/work-mode?color=8b949e)](LICENSE)

[Install](#install) · [Getting back to the desktop](#getting-back-to-the-desktop) · [Settings](#settings) · [Build it yourself](#build-it-yourself)

<img src="docs/dashboard.png" alt="Work mode showing CPU, memory and disk, three running chats, open windows and the Android emulator">

</div>

The taskbar, Start menu and Explorer close while Work mode is open. Your other apps keep running. One click brings the normal desktop back.

## What you get

| Part | What it shows |
|---|---|
| **Your PC at a glance** | CPU, memory and disk, and which apps use the most memory |
| **Open windows** | Switch to any window, or close it |
| **App buttons** | Browser, terminal, editor, files, Task Manager and Windows Settings |
| **Chats** | Running [T3 Code](https://t3.codes) chats, and which of them need your answer |
| **Linux** | Whether WSL is running, and how much memory it uses. With `ci_user` set, also every job that GitHub Actions runners in it are running |
| **Android emulator** | Its live screen, with an on/off switch |

Work mode looks for these tools by itself. If you do not have T3 Code, WSL or the emulator, that part is left out and the rest takes its place:

<img src="docs/minimal.png" alt="Work mode on a PC without T3 Code, WSL or the Android emulator">

## Install

You need 64-bit Windows 10 or 11. No admin rights. Paste this into PowerShell:

```powershell
irm https://github.com/LiquidatorCoder/work-mode/releases/latest/download/install.ps1 | iex
```

Then open **Work mode** from the Start menu. The first time, it tells you what will happen before it closes anything.

- **Updates:** Work mode looks for a new release every hour, installs it and restarts by itself. It waits while you use its screen or play in Gaming mode. Your settings are kept. To update by hand, run the same command again.
- **Uninstall:** Windows Settings > Apps > Installed apps > **Work mode**. This also removes its settings.

> [!NOTE]
> The program is not signed, so Windows or an antivirus may warn about it. You can [build it yourself](#build-it-yourself) instead.

## Getting back to the desktop

| Use | What happens |
|---|---|
| **Show desktop** | The button in the bar at the bottom. Your taskbar and Start menu come back. |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>D</kbd> | Takes you back to Work mode from any app. |
| <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>Esc</kbd> | If you are ever stuck: choose **Run new task** and type `explorer.exe`. |

If Work mode crashes or hangs, a separate guard process opens the desktop again.

## Settings

Click **Customise** in the bottom bar to:

- turn panels on and off
- pick a theme: Dark, Black, Midnight, Plum, Light or Paper
- set your own accent, background and text colours

<img src="docs/customise.png" alt="The Customise panel with switches for each part, six themes and colours">

Changes show at once and are saved in `config.ini`.

Nothing else is needed. To change what Work mode found, create or edit `%LOCALAPPDATA%\WorkMode\config.ini` with only the lines you want. Then click **Show desktop**, right-click the green icon in the taskbar, choose **Quit Work mode** and open it again.

```ini
; leave parts out
hide = linux, emulator

; use other programs for the Browser and editor buttons
browser = C:\Program Files\Mozilla Firefox\firefox.exe
editor = C:\Program Files\Sublime Text\sublime_text.exe
```

<details>
<summary><b>All settings</b></summary>

<br>

| Setting | What it does | Normally |
|---|---|---|
| `hide` | Parts to leave out: `meters` (CPU, memory and disk), `memory` (apps using the most), `windows`, `chats`, `linux`, `emulator`, `gaming` | nothing |
| `theme` | `dark`, `black`, `midnight`, `plum`, `light` or `paper` | `dark` |
| `accent` | `green`, `teal`, `blue`, `violet`, `pink`, `grey` or a colour such as `#FF8800` | from the theme |
| `background`, `text` | A colour such as `#101820` | from the theme |
| `browser` | Program for the Browser button and for T3 Code | your default browser |
| `editor` | Program for the editor button | VS Code, Cursor or Windsurf |
| `t3_data` | T3 Code's data folder | `%USERPROFILE%\.t3\userdata` |
| `t3_port` | T3 Code's port | read from T3 Code, else `3773` |
| `linux_distro` | WSL distribution | your default one |
| `ci_user` | Linux user that runs CI jobs. Shows the running GitHub Actions jobs of all runners in `linux_distro`, with their current step. For other CI systems it only shows whether a job is running | not used |
| `emulator_folder` | Folder with the emulator. Turning it off ends **every program in this folder** | `emulator` in the Android SDK |
| `avd` | Virtual device to start | the first one |
| `emulator_task` | Scheduled task that starts the emulator, instead of `avd` | not used |
| `adb_port` | Port of the adb server | `5037` |
| `adb_device` | Name of the emulator in adb | `emulator-5554` |
| `updates` | `off` stops the automatic updates | `on` |
| `relay_process` | Program that runs while another computer uses the emulator | not used |

With `emulator_task`, the installer asks for admin rights once, so that you may start and stop that task. You can also run `allow-emulator-task.ps1` from the same folder later.

</details>

If something looks wrong, see `log.txt` in the same folder.

## Good to know

- Work mode covers your main screen only.
- Chats are read from T3 Code's own database and never changed. A T3 Code update can break that part.
- A **Gaming mode** button appears if you have a separate tool in `C:\Program Files\GamingMode`. That tool is not part of this project.

## Build it yourself

Windows already has everything this needs, apart from Git:

```powershell
git clone https://github.com/LiquidatorCoder/work-mode
cd work-mode
powershell -ExecutionPolicy Bypass -File install.ps1
```

This builds and installs your copy instead of downloading one. Your own build does not update itself.

<details>
<summary><b>For developers</b></summary>

<br>

| Command | What it does |
|---|---|
| `build.ps1` | Only compiles, to `build\WorkMode.exe` |
| `tests\run.ps1` | Builds and runs every test that touches nothing real |
| `tests\real-desktop.ps1` | Closes and reopens your **real** desktop and simulates a crash. Needs an installed Work mode |
| `build\WorkMode.exe --shot picture.png demo 1920 1080` | Draws the screen with made-up data, as in the pictures here |

To release, push a tag such as `v1.0.0`. GitHub Actions then tests, builds and publishes it.

</details>

## License

[MIT](LICENSE)
