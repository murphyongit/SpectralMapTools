# Spectral Map Tools

**Download the latest version:** [SpectralMapTools.zip](https://github.com/murphyongit/SpectralMapTools/releases/latest/download/SpectralMapTools.zip). Unzip it into the game folder (Steam → right-click Spectral Map Demo → Manage → Browse local files). Updates are published automatically.

Practice / debug mod for the **Spectral Map** demo (Unity 6000.3, Mono).

## Features
- **Noclip / fly** (WASD, Space/Ctrl up/down, Shift fast, Alt slow, wheel = speed)
- **Save states**: 10 slots per level: position, view, velocity, meter, health (persist between sessions)
- **HUD**: speed (game units/s), velocity vector, position, yaw/pitch/direction, state, meter/HP bars, speed graph, input display, centre speedometer
- **Unlimited meter**, god mode, disable kill zones, game-speed slider, teleports
- **Trigger visualizer**: checkpoints (with respawn point and facing), kill zones, warps, bouncers, effects and event triggers, with labels showing what each trigger calls; x-ray through walls
- **Collision view** around the player
- **Tooth tracker**: all 25 teeth marked (available / locked / NPC / collected / unreachable) with a list and teleport buttons
- **Carryable TV spawner** at the crosshair
- **Speedrun mode** (F11 twice): fresh save, every cheat and overlay off, only the timer/splits window (teeth and items counted) and your speed on screen; the in-game timer stops in the main menu, loading screens and pause; each run writes a record to SpectralMapTools/runs/ that shows the game files are unmodified, no other mods are loaded and no cheats were used, with your splits, pauses, quit-outs and full path
- **LiveSplit** (Speedrun tab): sends in-game time and every split to LiveSplit's TCP server
- **Gold splits, sum of best, attempts and a per-split reached counter**; optional input display and combo total during runs (listed in the run record); a run ID shown on screen and in the record
- **Practice tab**: full progress snapshot at every split (load any segment exactly as it was mid-run, timer and splits continue), PB ghost, the route drawn in 3D with the next stop highlighted
- **Trainers tab**: prop-fling arc preview, blast radius/push/trick prediction, the game's beat window, trick feed, bhop strafe analyser with frames-on-ground, and a progress editor (teeth, items, doors)
- **Speedrun tab**: one key (F11, press twice) turns your current save slot into a brand-new save and reloads at spawn (your character is kept, a backup of the old slot is saved); an in-game timer that leaves out loading screens and pause, starts when you move, splits on every tooth and item, and stops once all 22 teeth and all 8 items are collected; item counter (x / 8, with what is missing) in the F2 panel; route splits in the route map order (editable splits.txt) with personal-best comparison
- **Combo total** (top right): the running score × trick count as you go, a progress bar to Begsplat's 121,393 target (green when reached), and your best combo
- **Striker practice**: enemy health bar, respawn the striker (watchdog), zoom (hold C), fireball range check, worm markers
- In-game menu (F1) with rebindable hotkeys

## Install
See `dist/README.txt` (included in the release zip). In short: copy `winhttp.dll`, `doorstop_config.ini`,
`.doorstop_version` and the `SpectralMapTools` folder into the game folder, then launch from Steam.

## How it loads
BepInEx 5's preloader crashes this game (Unity 6000.3 can't handle a patched `UnityEngine.CoreModule` loaded from memory),
so the mod uses **UnityDoorstop 4.6.0** directly with a tiny loader (`SMLoader.dll`). The loader waits for `Assembly-CSharp` to load,
then `SpectralMapTools.dll` applies Harmony patches and creates its MonoBehaviour from the first manager `Awake`.

### Unity 6.3 IMGUI gotcha
Mixing more than one runtime `Font` (`Font.CreateDynamicFontFromOSFont`) in IMGUI makes labels show other labels' text.
The UI uses a single font for everything.

## Build
```
mkdir refs && cp "<game>/Spectral Map_Data/Managed/"*.dll refs/ && cp 0Harmony.dll refs/
./build.sh
```
Runtime deps shipped alongside: HarmonyX `0Harmony.dll`, `MonoMod.RuntimeDetour.dll`, `MonoMod.Utils.dll`, `Mono.Cecil*.dll` (from BepInEx 5.4.23).

## tools/
Python (dnfile / UnityPy) scripts used to reverse the game: metadata dump, IL disassembly, tooth/trigger/dialogue/UnityEvent extraction.
