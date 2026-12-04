"""The text the bot posts during /setup. Edit freely: it's plain text (Discord markdown)."""

WELCOME = """# Spectral Map Speedrunning
Welcome! This is the speedrunning community for the **Spectral Map** demo.

**Start here**
• Read <#RULES> and <#HOW_TO_SUBMIT>
• Get the timer/practice tool: https://github.com/murphyongit/SpectralMapTools/releases/latest
• Interactive route map: https://claude.ai/artifact/GvZGck9hi8nSBbiLfKHJrK
• Leaderboards live in <#LEADERBOARD>, verified runs in <#VERIFIED>
"""

RULES = """# Rules
**Community**
1. Be respectful. No harassment, slurs or personal attacks.
2. Keep channels on topic; clips go in the clips channel.
3. No cheating, ever. Submitting a modified run means a ban from the boards.

**Runs**
1. Runs are timed in **in-game time** from Spectral Map Tools' speedrun mode (F11 twice). The timer starts on your first movement and stops automatically when the run is complete. Loading screens, the main menu and the pause menu are not counted.
2. Start every run with **F11 twice**. That gives a fresh save, turns every cheat and overlay off, and writes the run record.
3. Allowed on screen: the speedrun timer/splits window and the speed readout. Input display and the Begsplat combo total are allowed and are listed in your run record. Nothing else.
4. Pausing (including pausing during prop flings) and quitting to the main menu are allowed.
5. No other mods, no edited game files, no external tools that change the game. Your run record checks the game files and loaded mods.
6. Every run needs **video** (YouTube, Twitch highlight, or a direct video link) showing the whole run with the game audio, and the **run ID** from the timer window must be visible at the start.
"""

HOW_TO_SUBMIT = """# How to submit a run
1. Do the run in speedrun mode (press **F11 twice** in game; the timer window says SPEEDRUN and shows a run ID).
2. When it finishes, open your game folder → `SpectralMapTools` → `runs`. Your run is the newest `run_<date>.txt` file.
3. Upload the video (YouTube, Twitch highlight, etc.).
4. In <#SUBMIT>, type `/submit`, choose the category, paste the video link and attach the `run_<date>.txt` file.
5. The bot checks the record right away (finished, verified, game files untouched, no other mods, no cheats). If something's wrong it tells you what.
6. A Run Verifier watches the video and approves it. You'll get a DM, the run appears in <#VERIFIED>, and the leaderboard updates.

**Commands:** `/submit`, `/leaderboard`, `/pb`, `/run`
"""

VERIFIER_GUIDE = """# For Run Verifiers
Each submission arrives here with the bot's automatic checks. Before approving:
1. Watch the video. Check that the **run ID** in the timer window matches the one in the submission, and that the in-game time at the end matches.
2. Check that only allowed things are on screen (timer/splits, speed, and the extras listed in the submission).
3. Check for anything the record can't see: a second program, edited video, splices.
The record file is plain text and could be edited, so the video always decides.
Press **Approve** or **Reject** (rejecting asks for a reason, which is sent to the runner).
"""
