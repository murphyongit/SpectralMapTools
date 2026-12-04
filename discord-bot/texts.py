"""The text the bot posts during /setup. Edit freely: it's plain text (Discord markdown). Run /setup again to update the posts."""

RULES = """# Rules
**Community**
1. Be respectful. No harassment, slurs or personal attacks.
2. Keep channels on topic: clips in <#CLIPS>, tool problems in <#TOOL_HELP>.
3. No cheating, ever. Submitting a modified run means a ban from the boards.

**Categories**
• **100%**: all **22 teeth** and all **8 body bag items** (seed, spectral flame, slime hook, sponge, lichen, mold midi, bezoar, homunculus)
• **Teeth%**: all **22 teeth**
• **Bodybag%**: all **8 body bag items**
Pick the category in the mod (menu **F1** → Speedrun tab) before you start. The timer stops by itself when the category is complete. There's no Any% yet: the demo has no ending.

**Timing and runs**
1. Runs are timed in **in-game time** from Spectral Map Tools' speedrun mode. Loading screens, the main menu and the pause menu don't count.
2. Choose the category in the mod, then start every run with **F11 twice**. That makes a fresh save, turns every cheat and overlay off, and starts the run record. The timer starts when you first move.
3. Allowed on screen: the speedrun timer/splits window and the speed readout. The input display and the Begsplat combo total are allowed too (they're listed in your record). Nothing else.
4. Pausing (also during prop flings), pressing Q and quitting to the main menu are all allowed.
5. No other mods, no edited game files, no outside tools that change the game. The run record checks the game files and loaded mods.
6. Every run needs **video** of the whole run with game audio. The **run ID** in the timer window must be readable in the video.
"""

HOW_TO_SUBMIT = """# How to submit a run
1. Do the run in speedrun mode (**F11 twice**; the timer window says SPEEDRUN and shows a run ID).
2. Upload the video (YouTube, Twitch highlight, etc.).
3. **Easiest:** if your mod is linked (type `/link` once), your PB pops up in <#PBS> with a **Submit for the leaderboard** button. Press it and paste the video link.
4. **Or by hand:** in <#SUBMIT> type `/submit`, pick the category, paste the video link and attach the newest `run_<date>.txt` from the game folder's `SpectralMapTools\\runs` folder.
5. The bot checks the record straight away and tells you if anything's wrong. A Run Verifier then watches the video. Once approved the run is posted in <#SUBMIT>, the <#LEADERBOARD> updates, and you get a DM.

**Commands:** `/submit` · `/link` · `/leaderboard` · `/pb` · `/run`
"""

PBS_INTRO = """# Personal bests
Every new PB from speedrun mode gets posted here automatically, with the time and stats.
**To join in:** type `/link` anywhere, copy the key it shows you, then in the game press **F1** → **Speedrun** tab → **Paste link key**. That's it.
PBs here aren't on the leaderboard until they're verified: press the button under your PB to submit it with a video.
"""

RESOURCES = """# Resources
**Spectral Map Tools** (timer, splits, speedrun mode, practice tools)
Download: https://github.com/murphyongit/SpectralMapTools/releases/latest → **SpectralMapTools.zip**
Install: right-click the zip → **Extract All**, then copy everything inside into the game folder (Steam → right-click Spectral Map Demo → Manage → Browse local files), next to the game's .exe. Start the game and press **F1** for the menu.
Ask in <#TOOL_HELP> if anything goes wrong.

**Interactive route map** (every tooth, item, warp and the route in 3D)
https://claude.ai/artifact/GvZGck9hi8nSBbiLfKHJrK

**Practising segments**
In the game: **F1** → **Segments** tab. After one run in speedrun mode you get a practice point at every split, every Fungal Shrine and right before every hard part (prop flings, the sky climb). Load one and play from there with your exact progress.
"""

RESOURCES_FILES = """
**Files below**
• **Segment pack** zips: unzip, then put the folders inside into `SpectralMapTools\\practice\\pack` in the game folder (F1 → Segments → Open pack folder). They show up under **Shared pack**.
• **Save files** (SaveSlot folders): back up your own saves first, then put the folder in your save folder (Windows key + R, type `%USERPROFILE%\\AppData\\LocalLow`, Enter, then open the game's folder).
"""

RESOURCES_NO_FILES = """
**Save files and segment packs** will be posted here.
"""

VERIFIER_GUIDE = """# For Run Verifiers
Each submission arrives here with the bot's automatic checks. Before approving:
1. Watch the video. The **run ID** in the timer window must match the submission, and the in-game time at the end must match.
2. Only allowed things on screen (timer/splits, speed, and the extras listed in the submission).
3. Look for anything the record can't see: a second program, an edited video, splices.
The record is a text file and could be edited by hand, so the video always decides.
Press **Approve** or **Reject** (rejecting asks for a reason, which is sent to the runner).
"""
