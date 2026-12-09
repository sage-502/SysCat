# SysCat User Manual

[한국어](MANUAL.ko.md) · [Home](../README.md)

## Contents
1. [What is SysCat](#1-what-is-syscat)
2. [Smooth vs Pixel](#2-smooth-vs-pixel)
3. [Screenshots](#3-screenshots)
4. [Download and run](#4-download-and-run)
5. [Reactions](#5-reactions)
6. [Controls and settings](#6-controls-and-settings)
7. [Start with Windows](#7-start-with-windows)
8. [Exit and uninstall](#8-exit-and-uninstall)
9. [Performance and privacy](#9-performance-and-privacy)
10. [Known limitations](#10-known-limitations)
11. [Technical documents](#11-technical-documents)

---

## 1. What is SysCat

SysCat is a desktop pet for Windows that shows your laptop's system status through a small cat's **pose** and **color**. It sits on top of the taskbar. When the CPU gets busy it walks or runs, when the battery is low it curls up, and when you step away it falls asleep.

- No AI model, no external API, no internet connection. No telemetry and no personal data collection.
- Runs without administrator rights. There is no installer: just run one exe.
- Uses .NET Framework 4.8, which ships with Windows 10/11, so there is no runtime to install.

---

## 2. Smooth vs Pixel

SysCat comes as two executables with different graphics. **State detection, reactions, settings and controls are exactly the same. Only the drawing differs.**

| | Smooth (`SysCat.smooth.exe`) | Pixel (`SysCat.pixel.exe`) |
|---|---|---|
| Graphics | Smooth curved silhouette (the original SysCat look) | 32×32 pixel art |
| Edges | Anti-aliased | Crisp square pixels, no smoothing |
| Motion | Poses computed continuously (about 10 frames per walking step) | Hand-drawn frames (4 frames per walking/running step) |
| Size | Exactly the size you set | Snapped to the nearest whole-number scale (keeps every pixel the same size) |
| Settings file | `%APPDATA%\SysCat\settings.ini` | `%APPDATA%\SysCat\settings.pixel.ini` |

- Use either one, or **run both at the same time.** Settings and position are stored separately, so they never overwrite each other.
- Each exe runs only once. Starting an edition that is already running does not open a second cat; it shows the existing one again.
- The first time Pixel runs, it copies the Smooth (or original SysCat) settings once, except the position. After that the two change independently.
- If you used the original SysCat (`SysCat.exe`), Smooth keeps using the same settings file and autostart name. The original `SysCat.exe` and Smooth share settings, so they do not run at the same time.

---

## 3. Screenshots

All images below are real captures of the running program (Windows 11, 125% scaling, size 48).

**Sitting** (left: Smooth, right: Pixel; 8-second capture)

![Smooth and Pixel sitting](assets/sit.gif)

**Walking** (CPU 10–50%)

![Smooth and Pixel walking](assets/walk.gif)

**Running** (CPU 50% and above)

![Smooth and Pixel running](assets/run.gif)

**Right-click menu** (the top line shows the cat's name and current state, in Korean)

![Right-click menu](assets/menu.png)

Captured with the default gray color, outline on, size 48. See the tables in [section 5](#5-reactions) for the state colors.

---

## 4. Download and run

### Download
The repository contains source code only. Get it and build it as shown below. The build needs no internet or NuGet, only the compiler that ships with Windows, and takes a few seconds.

```powershell
git clone https://github.com/sage-502/SysCat.git
cd SysCat
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Without git, use **Code → Download ZIP** on the GitHub page, unzip it, and run only the third line in that folder.

The build creates two files in the `dist` folder:
- `dist\SysCat.smooth.exe`
- `dist\SysCat.pixel.exe`

To build only one, add `-Target smooth` or `-Target pixel`. If a cat is running from the exe in `dist`, the build stops and tells you; exit the cat (right-click → 종료) and build again.

### Run
1. Copy the exe you want to any folder (for example `%LOCALAPPDATA%\SysCat`). Running it straight from `dist` also works.
2. Double-click it. The first time, the cat sits just above the taskbar near the right corner of the main monitor. If both editions run, Pixel sits a little to the left of Smooth.

---

## 5. Reactions

Movement and color are decided **separately**, so two states can show at once. For example, with a busy CPU and a high temperature, the cat runs and turns red.

### Gait by CPU usage
| Average CPU | Movement | Speed | Color |
|---|---|---|---|
| below 10% | Sitting (now and then wags its tail, tilts its head, stretches) | – | gray |
| 10–50% | Walking in place | faster with more usage | gray |
| 50–70% | Running in place | faster with more usage | gray |
| 70% and above | Running in place | top speed | yellow |

The cat walks and runs where you put it. It does not wander around the screen.

### Other states
| State | Movement | Color (default) |
|---|---|---|
| No input for 5+ minutes and CPU below 15% | Curls up and sleeps (slow breathing) | unchanged |
| Memory 85% or more | Flops flat on the ground | purple |
| Temperature 85°C or more | unchanged | red |
| Charging starts | Stretches, raises its tail and hops (once) | green while charging |
| Battery 20% or less (unplugged) | Head down, weak crouch | orange |
| While dragged | Held by the scruff; drops and lands when released | unchanged |

### Priority when states overlap
When several states apply at once, the one highest in the order wins, separately for pose and color. The default order is below; you can change it in the settings ([section 6](#6-controls-and-settings)).
- Color: high temperature > low battery > high CPU > high memory > charging > normal
- Movement: low battery > running > high memory > sleeping > walking > sitting (dragging and the charging hop take over briefly, whatever the order)

### No flicker
So the cat does not change every time a value blips, SysCat uses averages, separate thresholds for entering and leaving a state, and a minimum time in each state. Reactions therefore appear a few seconds after the actual change. Colors fade over 0.7 seconds.

### Temperature
Temperature comes from the ACPI thermal zone that Windows exposes. If the computer does not provide it, SysCat **does not make up a value**; it just turns off the high-temperature reaction. The tooltip then says the temperature cannot be read and the feature is off.

---

## 6. Controls and settings

### Basic controls
| Action | Result |
|---|---|
| Drag and drop | Moves the cat. The position is saved and the cat sits there next time. |
| Hover and pause | A tooltip shows the current status (CPU, memory, temperature, battery, charging, time since last input). If the cat is sitting still, it also tilts its head once (at most once every 8 seconds). In other states such as walking, running or sleeping it does not react, so the status stays visible. |
| Right-click | Menu (in Korean): 설정... (Settings), 숨기기 (Hide), 종료 (Exit) |
| After hiding, click the tray icon or run the exe again | The cat comes back. |

- The cat floats above other windows but never takes focus. It does not appear on the taskbar or in Alt+Tab.
- Clicks on the transparent area around the cat go straight through to the window below.
- Windows 11 may put a new tray icon in the hidden icons (^) area. If you cannot see it, run the exe again.

### Settings (right-click → 설정...)
The settings window and menus are in Korean. The items are:

| Item | Description |
|---|---|
| Name | The cat's name shown in the tooltip |
| Size | 24–192 (default 48), multiplied by the display scaling. Pixel snaps to the nearest whole-number scale, so a small change may leave the size as it is. |
| Animation speed | 25–300% |
| Outline | Draws a thin border in a shade of the cat's own color so it stands out from the background. |
| Colors | Base color and 5 state colors (high CPU, high memory, high temperature, charging, low battery) |
| Reactions on/off | CPU, memory, high temperature, charging, low battery and sleep, each on its own |
| Thresholds | CPU % to start walking, % to start running, % for the color change, memory %, temperature °C, battery %, minutes until sleep and the CPU limit for sleep |
| Sampling interval | 3–10 seconds |
| Priority when states overlap | Click "바꾸기..." (Change) to reorder the 5 poses and 5 colors with ▲▼. Higher in the list wins. Running cannot be moved below walking (the walking condition stays on while running, so the cat would never run). |
| Start with Windows | See [section 7](#7-start-with-windows) |
| Hide while a full-screen program runs | Hides during full-screen games, videos, presentations and similar |

Each edition saves its own settings (Smooth: `settings.ini`, Pixel: `settings.pixel.ini`, both in `%APPDATA%\SysCat`). A change in one edition does not affect the other.

---

## 7. Start with Windows

Turning on "Start with Windows" in the settings window registers the path of the running exe in your user registry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). No administrator rights are needed.

| Edition | Value name |
|---|---|
| Smooth | `SysCat` (same as the original SysCat) |
| Pixel | `SysCat.pixel` |

- The editions never touch each other's autostart value. Turn on both and both start with Windows.
- If you move the exe after turning autostart on, run the moved exe once yourself. When the cat starts and the registered file no longer exists, it rewrites the value with its current path.
- If you turned on autostart in the original SysCat, the `SysCat` value may still point to the old `SysCat.exe`. Run Smooth once from the same folder and it rewrites the value to point to Smooth. If Smooth is in a different folder, turn autostart off and on again in Smooth's settings.
- Running another copy from a different folder does not change the existing value.

---

## 8. Exit and uninstall

### Exit
Right-click the cat and choose **종료** (Exit).

### Uninstall
1. If autostart is on, turn it off in each edition's settings first. If you already deleted the exe, remove the values with this command:
   ```powershell
   Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name SysCat, SysCat.pixel -ErrorAction SilentlyContinue
   ```
2. Exit every running cat.
3. Delete the exe files (or the whole SysCat folder).
4. Delete the settings folder:
   ```powershell
   Remove-Item -Recurse -Force "$env:APPDATA\SysCat"
   ```

Nothing else is left in the registry besides the autostart values. The `%APPDATA%\SysCat` folder holds the settings files and, only if an error happened, `error.log` (256 KB at most).

---

## 9. Performance and privacy

### Performance
These numbers were measured for v2.0.0 on one PC (Intel Core 7 150U, 12 logical processors, Windows 11, on AC power) at size 48. CPU is the share of the whole CPU. The priority setting and the hover reaction added later were not measured again. State selection does the same number of checks, and the hover reaction only runs when the mouse rests on the cat.

| State | Smooth | Pixel | For reference: v1.0.0 |
|---|---|---|---|
| Sitting | 0.011% | 0.002% | 0.018% |
| Walking | 0.037% | 0.007% | 0.076% |
| Running | 0.089% | 0.022% | 0.093% |
| Sleeping | 0.037% | 0.002% | 0.039% |
| Hidden | 0.001% | 0% | 0% |

- Memory (private bytes) settles at about 18–19 MB. Right after start the working set is about 36–41 MB; 10 seconds later SysCat returns unused memory to Windows and it drops to 4–16 MB.
- Exe size: Smooth 66,048 bytes, Pixel 68,608 bytes (the measured v2.0.0 was 59,904 / 62,464 bytes).
- Running continuously for 15 minutes, the GDI/USER object counts did not grow. Smooth's memory grew by about 4.5 MB in the first 10 minutes and then stopped growing. Longer runs were not checked.

The test environment, method and full results are in [BENCHMARK.md](BENCHMARK.md) (Korean).

### Privacy
- SysCat reads only CPU usage, memory usage, battery level and charging state, time since the last input, and (when available) temperature. It does not read which keys you press, or window titles or contents. Full-screen detection checks only the foreground window's size, whether it is maximized, and its window class name (to skip the desktop and taskbar).
- It never uses the network. The values it reads are only used to draw the cat and are not saved to any file.
- The only things written to disk are the settings files and, when an error happens, the error log.

---

## 10. Known limitations

- **Temperature is the ACPI thermal zone value, not the CPU core temperature.** Many laptops do not provide it or report a fixed value. In that case the high-temperature reaction is off. The development PC does not provide it either, so reading a real temperature has not been verified.
- **Charging** follows Windows' "battery charging" flag. A fully charged laptop on AC power shows as normal (gray).
- **Display scaling** follows the system setting. On a monitor with a different scaling, the size may not adjust. Multi-monitor setups have not been tested.
- **Overlapping the taskbar**: after you click the taskbar, the part of the cat over it may be hidden for up to one sampling interval (3 seconds by default). SysCat never modifies the taskbar, by design.
- **Full-screen detection is a heuristic.** With an auto-hiding taskbar, a window that fills the screen without being maximized may hide the cat.
- **The menu works with the mouse only**, because the cat window never takes focus.
- The hidden state is not saved. The cat is always visible after a restart.
- A settings change in one edition does not carry over to the other (intended, see [section 2](#2-smooth-vs-pixel)).
- Smooth behaves the same as the original SysCat v1.0.0 but **looks slightly different because white eyes were added.**
- During testing, dragging the Pixel cat failed to start once. It did not happen again on retry, and the cause was not found.

---

## 11. Technical documents

- [ARCHITECTURE.md](ARCHITECTURE.md): internal structure, shared core and renderers, why settings are split, build (Korean)
- [BENCHMARK.md](BENCHMARK.md): performance test environment, method and results (Korean)
- License: [MIT](../LICENSE)

---

※ Made by Claude including this doc.
