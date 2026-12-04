SPECTRAL MAP TOOLS  (for the Spectral Map demo)
================================================

INSTALL
1. In Steam, right-click "Spectral Map Demo" > Manage > Browse local files.
   This opens the game folder (the one containing "Spectral Map.exe").
2. Copy EVERYTHING inside this zip into that game folder (say yes to replacing files when updating):
     winhttp.dll
     doorstop_config.ini
     .doorstop_version   (hidden-looking file, copy it too)
     SpectralMapTools\   (folder)
3. Launch the game normally from Steam. Load into the level and press F1.

HOTKEYS (change them in the menu's Keys tab)
  F1  Menu                 F6  Load state
  F2  Toggle info panel    F7  Previous slot
  F3  Fly / noclip         F8  Next slot
  F4  Unlimited meter      F9  Show triggers
  F5  Save state           F10 Show collision
  Home  Teleport to checkpoint
  Insert  Spawn carryable TV at crosshair     Delete  Remove last spawned TV
  F11  New run: press twice to turn your current save slot into a fresh save
       (speedrun mode: cheats off, run record, timer)
  C    Zoom (hold, scroll to change)

Fly controls: WASD, Space up, Ctrl down, Shift fast, Alt slow, mouse wheel = speed.

UNINSTALL / TURN OFF
  Delete winhttp.dll from the game folder (that alone disables the mod).
  To remove completely, also delete doorstop_config.ini, .doorstop_version and the SpectralMapTools folder.

UPDATING
  The newest version is always at:
  https://github.com/murphyongit/SpectralMapTools/releases/latest/download/SpectralMapTools.zip
  Unzip it into the game folder again. Your config.ini and save states are kept.

PRACTISING SEGMENTS
  Menu (F1) -> Segments tab. After a run in speedrun mode there's a practice point at every split,
  every Fungal Shrine and right before each hard part (prop flings, sky climb). Add your own hard
  parts in SpectralMapTools\segments.txt, or press "Save a point here".

REPLAYS
  Every timed run is recorded (through quit-outs too). Menu (F1) -> Replays tab -> Watch.
  Space play/pause, Left/Right 5 s back/forward (Shift 30 s), Up/Down speed, , . single frames,
  1 first person, 2 third person, 3 free camera (hold right mouse to look; WASD, Q/E down/up),
  T timeline with pickups/shrines/deaths/quit-outs marked, H hide, Backspace leave.
  Replays always show a REPLAY watermark: they aren't live footage and don't count as run videos.

DISCORD
  In the Spectral Map Speedrunning Discord type /link, copy the key, then Menu (F1) -> Speedrun tab
  -> Paste link key. Your new PBs in speedrun mode are then posted in #pbs automatically.

NOTES
- Your own settings and save states are stored in SpectralMapTools\ (config.ini, states\).
- "Set checkpoint here" writes to the game's real save slot.
- If something goes wrong, send SpectralMapTools\log.txt to Murphy.
