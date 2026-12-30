<div align="center">

<img src="docs/icon.png" width="88" alt="">

# Work mode

**A calm, full-screen dashboard that takes the place of the Windows desktop while you code.**

[![Build](https://github.com/LiquidatorCoder/work-mode/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/LiquidatorCoder/work-mode/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/LiquidatorCoder/work-mode?color=00cc6a)](https://github.com/LiquidatorCoder/work-mode/releases/latest)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4)
[![License: MIT](https://img.shields.io/github/license/LiquidatorCoder/work-mode?color=8b949e)](LICENSE)

[Install](#install) · [Getting back to the desktop](#getting-back-to-the-desktop) · [Settings](#settings) · [Build it yourself](#build-it-yourself)

<img src="docs/dashboard.png" alt="Work mode showing that one chat needs an answer, three chats on a time line, memory, weekly usage and open windows">

</div>

The taskbar, Start menu and Explorer close while Work mode is open. Your other apps keep running. One click brings the normal desktop back.

## What you get

| Part | What it shows |
|---|---|
| **A headline** | One sentence that says if anything needs you, and one for what is running |
| **Chats** | Running [T3 Code](https://t3.codes) chats on a time line, and which of them need your answer. Click one to open it |
| **Search** | Start typing to open any window, chat or app from the Start menu |
| **Your PC at a glance** | CPU, memory and disk in large numbers, and which apps are behind them |
| **Open windows** | Switch to any window, or close it |
| **Apps** | One button opens a drawer with your browser, terminal, editor, files, Task Manager and Windows Settings, and every app from the Start menu |
| **Weekly usage** | How much of its weekly limit each AI account in T3 Code has left, such as Claude, Codex or Antigravity, and when it resets. The mark below a bar shows how much would be left at an even pace |
| **Linux** | Whether WSL is running, and how much memory it uses. With `ci_user` set, also every job that GitHub Actions runners in it are running, on the same time line |
| **Android emulator** | An on/off switch, and its live screen while it runs |
| **Gaming mode** | Stops all of these tools for a game and starts them again. [Optional](#gaming-mode) |

Work mode looks for these tools by itself. If you do not have T3 Code, WSL or the emulator, that part is left out and the rest takes its place:

<img src="docs/minimal.png" alt="Work mode on a PC without T3 Code, WSL or the Android emulator">

## Install

You need 64-bit Windows 10 or 11. No admin rights. Paste this into PowerShell:

```powershell
irm https://github.com/LiquidatorCoder/work-mode/releases/latest/download/install.ps1 | iex
```

Then open **Work mode** from the Start menu. The first time, it tells you what will happen before it closes anything.

- **Updates:** Work mode looks for a new release every hour, installs it and restarts by itself. It waits while you use its screen or play in Gaming mode. Your settings are kept. To look right away, click **Check for updates** in the **Customise** panel, or right-click the icon next to the clock. This also works with `updates = off`.
- **Uninstall:** Windows Settings > Apps > Installed apps > **Work mode**. This also removes its settings.

> [!NOTE]
> The program is not signed, so Windows or an antivirus may warn about it. You can [build it yourself](#build-it-yourself) instead.

## Getting back to the desktop

| Use | What happens |
|---|---|
| **Show desktop** | The button in the bar at the bottom. Your taskbar and Start menu come back. |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>D</kbd> | Takes you back to Work mode from any app. |
| <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>Esc</kbd> | If you are ever stuck: choose **Run new task** and type `explorer.exe`. |

Command windows that open by themselves stay behind Work mode. Pick one under **Open windows** or with <kbd>Alt</kbd> + <kbd>Tab</kbd> to see it.

If Work mode crashes or hangs, a separate guard process opens the desktop again.

## Gaming mode

Your coding tools use memory and processor time that a game could use. **Turn on Gaming mode** stops T3 Code, WSL and the Android emulator, closes Work mode and opens your normal desktop.

A grey Work mode icon then stays next to the clock. Click it to start your tools again and go back to Work mode.

It also [saves battery](#saving-battery) while you work and gives full power back for a game.

| Icon | Meaning |
|---|---|
| Grey | Gaming mode is on, Work mode is off |
| Orange | Switching |
| Green | Your normal desktop is open and your tools are running |
| Red | Gaming mode is on, but something could not be stopped. Point at the icon to read more |

It is not set up at first, because stopping programs needs admin rights. To add it, run this in PowerShell and approve it once:

```powershell
powershell -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\WorkMode\gaming-mode.ps1"
```

If PowerShell says that the file does not exist, run the [install command](#install) again first. Then quit Work mode from its icon and open it again.

- **What it stops:** right-click the icon and choose **Show what Gaming mode stops**. This only makes a list.
- **T3 Code** is only stopped if a scheduled task can start it again. Running chats are interrupted.
- **Forgot to switch back?** 30 minutes after your last Steam or Epic game, Work mode comes back by itself. You can turn this off in the same menu.
- **Something did not start again?** Choose **Repair: start all work tools** in the same menu.
- **Remove it:** run the same command with `-Remove` at the end.

Run the command again after you change a setting for T3 Code, Linux, the emulator, `work_power`, `battery_power`, `gaming_power`, `defender_skip` or `defender_pause`. If an update changed Gaming mode, the menu shows **Update Gaming mode**.

### Saving battery

With Gaming mode set up, Work mode uses less power while you work. The processor is only slowed down on battery: plugged in, it runs at full power. **Turn on Gaming mode** undoes all of it before you play.

| | Work mode | Gaming mode |
|---|---|---|
| **NVIDIA graphics card** (ASUS laptops) | Off | On |
| **Windows power mode** | Best power efficiency on battery, Best performance when plugged in | Best performance |
| **Power plan** | Its own copy of your plan. On battery: no turbo speeds, and Windows' battery saver is on, which also dims the screen a little | Balanced |
| **ASUS power mode** | Silent on battery, Turbo when plugged in (the fans are louder) | Performance |
| **Built-in screen** | About 60 Hz on battery | Your own rate |
| **Armoury Crate, Aura lighting, Xbox and Gaming Services** | Stopped | Started again |
| **Steam, Epic, EA, Ubisoft, Battle.net and GOG launchers** | Closed | Those that were open start again |

The graphics card stays on while it is needed. Right-click the icon next to the clock to see why:

- **It drives the screen:** in Armoury Crate, set the GPU mode to **Standard** and restart the PC. In **Ultimate** the card can never be turned off.
- **A screen is connected to it:** this is usually the HDMI port. Unplug that screen and the card goes off within a few minutes.
- **The Android emulator is running:** turn the emulator off.

> [!IMPORTANT]
> While the card is off, a screen on its port stays black. Turn off **Save battery in Work mode** in the **Customise** panel or in the menu of the icon first.

Nothing is changed while a game runs. Quitting Work mode or turning the switch off puts everything back as it was.

### Less work for Windows Defender

Windows does not let a program pause Defender while Tamper Protection is on. Instead, with Gaming mode set up, Defender skips your code in Work mode and in Gaming mode: the folder of every T3 Code project and T3 Code's worktrees. The setup lists them.

Defender scans them again when you quit Work mode or turn off **Save battery in Work mode**. If you do that during Gaming mode, or after a crash or power loss, they stay skipped until Work mode runs without Gaming mode and you quit it or turn the switch off there.

> [!WARNING]
> A virus in a skipped folder is not found, for example in a package that a build downloads.

To add folders or turn this off, set `defender_skip` in [`config.ini`](#settings). Run the Gaming mode command again after that, and after you add a project to T3 Code:

```ini
; your code and one more folder. "off" skips nothing
defender_skip = auto; %USERPROFILE%\.gradle
```

Your user folder, Downloads, Desktop, Documents, the main Temp folder and Windows itself are refused.

#### Pausing Defender completely

This is off unless you ask for it. With `defender_pause = on`, Defender stops scanning new files while Work mode runs.

> [!CAUTION]
> New files and downloads are then not scanned anywhere on the PC. It also needs Tamper Protection off, and that lets any program with admin rights turn Defender off at any time. `defender_skip` is the safer choice.

1. Add `defender_pause = on` to [`config.ini`](#settings) and run the Gaming mode command again.
2. Turn off **Tamper Protection** yourself in **Windows Security > Virus & threat protection > Manage settings**. While it is on, Work mode tells you that Defender was not paused.

Defender scans again when you quit Work mode, turn on Gaming mode or turn off **Save battery in Work mode**. After a crash or a restart, a scheduled task turns it on again within about 5 minutes. **Repair: start all work tools** does it too. If scanning was already off, Work mode leaves it off.

To stop using it, remove the line, run the Gaming mode command again and turn Tamper Protection back on.

## Getting memory back

Linux and Windows Defender keep memory that they no longer use. While its screen is on, also behind other windows, Work mode gets it back:

- **Linux**, when it holds more than 1.5 GB: empties its file cache and tidies its memory, at most every 10 minutes and only while Linux has little to do. Programs in Linux keep running.
- **Windows Defender**, when it holds more than 800 MB: looks for new virus definitions, at most every 3 hours and not on battery. Defender lets go of old memory when it loads new ones. If there are none, nothing changes until the next look.

To turn this off, set `free_memory = off` in [`config.ini`](#settings).

## Settings

Click **Customise** in the bottom bar to:

- turn panels on and off
- open Work mode when you sign in
- pick a theme: Dark, Black, Midnight, Plum, Light or Paper
- set your own accent, background and text colours
- see your version and check for updates

<img src="docs/customise.png" alt="The Customise panel with switches for each part, six themes, colours and the update button">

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
| `hide` | Parts to leave out: `meters` (CPU, memory and disk), `memory` (apps using the most), `windows`, `chats`, `limits` (weekly usage of AI accounts), `linux`, `emulator`, `gaming` | nothing |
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
| `updates` | `off` stops the automatic updates. **Check for updates** still works | `on` |
| `free_memory` | `off` stops Work mode from [getting unused memory back](#getting-memory-back) from Linux and Windows Defender | `on` |
| `save_power` | `off` stops [saving battery](#saving-battery) in Work mode | `on` |
| `relay_process` | Program that runs while another computer uses the emulator | not used |

For [Gaming mode](#gaming-mode):

| Setting | What it does | Normally |
|---|---|---|
| `t3_task` | Scheduled task that starts T3 Code | the task named `t3code-...` |
| `linux_task` | Scheduled task that keeps WSL running, to stop and start with it | not used |
| `linux_services` | Services that must run in Linux before it counts as started, such as `ssh` | not checked |
| `auto_off_minutes` | Minutes after the last game until Work mode comes back | `30` |
| `game_folders` | More folders with games, separated by `;` | Steam and Epic |
| `work_power` | ASUS power mode in Work mode when plugged in: `silent`, `performance` or `turbo` | `turbo` |
| `battery_power` | ASUS power mode in Work mode on battery | `silent` |
| `gaming_power` | ASUS power mode in Gaming mode | `performance` |
| `defender_skip` | Folders that Windows Defender [skips in Work mode and Gaming mode](#less-work-for-windows-defender), separated by `;`. `auto` is your code, `off` is nothing | `auto` |
| `defender_pause` | `on` [stops Windows Defender from scanning new files](#pausing-defender-completely) while Work mode runs. Needs Tamper Protection off | `off` |

With `emulator_task`, the installer asks for admin rights once, so that you may start and stop that task. You can also run `allow-emulator-task.ps1` from the same folder later.

</details>

If something looks wrong, see `log.txt` in the same folder.

## Good to know

- Work mode covers your main screen only.
- Chats are read from T3 Code's own database and never changed. A T3 Code update can break that part.
- Weekly usage comes from the numbers T3 Code saves on this PC. An account shows up once it is turned on and signed in there. Work mode never reads your logins.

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
| `build.ps1` | Only compiles, to `build\WorkMode.exe` and `build\WorkModeEngine.exe` (Gaming mode) |
| `tests\run.ps1` | Builds and runs every test that touches nothing real |
| `tests\real-desktop.ps1` | Closes and reopens your **real** desktop and simulates a crash. Needs an installed Work mode |
| `build\WorkMode.exe --shot picture.png demo 1920 1080` | Draws the screen with made-up data, as in the pictures here |

To release, push a tag such as `v1.0.0`. GitHub Actions then tests, builds and publishes it.

</details>

## License

[MIT](LICENSE). The provider logos come from [Lobe Icons](https://github.com/lobehub/lobe-icons), see [THIRD-PARTY.txt](THIRD-PARTY.txt).
