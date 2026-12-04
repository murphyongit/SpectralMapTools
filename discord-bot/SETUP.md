# Setting up the Spectral Map speedrun bot

The bot builds your server (channels, roles, rules, leaderboard) with one command, checks run submissions automatically, and lets Run Verifiers approve them with a button. It runs on your PC, so it's online while `start.bat` is open.

## 1. Install Python (once)
1. Go to https://www.python.org/downloads/ and click the big **Download Python** button.
2. Run the installer. **Tick "Add python.exe to PATH"** at the bottom of the first screen, then click **Install Now**.

## 2. Create the bot on Discord (once)
1. Go to https://discord.com/developers/applications and log in.
2. Click **New Application** (top right), name it (for example *Spectral Map Bot*), tick the box, click **Create**.
3. In the left menu click **Bot**.
   - Click **Reset Token** → **Yes, do it!** → **Copy**. This is the bot's password: keep it secret. Paste it somewhere for step 4.
   - Scroll down to **Privileged Gateway Intents** and switch on **Server Members Intent** and **Message Content Intent** (the bot reads the mod's PB posts in #pbs). Click **Save Changes**.
4. In the left menu click **OAuth2**, scroll to **OAuth2 URL Generator**:
   - Under **Scopes** tick **bot** and **applications.commands**.
   - Under **Bot Permissions** tick **Administrator** (simplest; the bot needs to create channels and roles).
   - Copy the **Generated URL** at the bottom, open it in your browser, choose your speedrun server, click **Authorize**.

## 3. Get the bot files
1. Download **SpectralMapBot.zip** from https://github.com/murphyongit/SpectralMapTools/releases/latest
2. Right-click it → **Extract All** → pick a folder you'll keep (for example `Documents\SpectralMapBot`).

## 4. Start it
1. In that folder double-click **start.bat**. The first time it sets itself up (about a minute), then opens `config.json` in Notepad.
2. Replace `PASTE-YOUR-BOT-TOKEN-HERE` with the token from step 2 (keep the quotes). The server ID is already filled in. Save and close Notepad.
3. Double-click **start.bat** again. When it says *Logged in as …* the bot is online. Leave the window open.

## 5. Build the server
1. In Discord go to **Server Settings → Roles** and drag the bot's role to the **top** of the list (it can only hand out roles below its own).
2. In any channel type **/setup** and press Enter. Your existing channels are kept and sorted, and the missing ones are added:
   - **INFO**: #announcements, #game-and-category-rules (rules + how to submit), #resources (mod download, route map, files), #leaderboard (kept up to date by the bot)
   - **RUNS**: #run-verification (/submit here; verified runs are posted here), #pbs (new PBs posted automatically by the mod)
   - **COMMUNITY**: #general, #known-glitches, #routing-and-strats, #clips, #tool-help
   - **STAFF** (verifiers only): #pending-runs, #staff-chat
   - **VOICE**: General, Running
   - Roles: **Run Verifier**, **World Record**, **Runner**
   The empty "Text Channels" and "Voice Channels" groups are removed afterwards.
3. Give the **Run Verifier** role to people you trust to review runs (you included).
4. You can run /setup again any time: it refreshes the rules and guide texts and permissions without duplicating anything.

## The #pbs feed
Each runner types **/link** once and pastes the key into the mod (F1 → Speedrun → Paste link key). After that every new personal best they get in speedrun mode is posted in #pbs with their time and stats, and a **Submit for the leaderboard** button that only asks for the video link. The key is signed, so nobody can post a PB in someone else's name. PBs posted while the bot was offline are picked up when it starts.

## Files in #resources
Make a folder called `resources` inside the bot folder and put the files to share in it (save folders zipped, segment packs, up to 10 files under 24 MB each). Run /setup again and they're attached to the #resources post.

## Changing things
- **Rules, welcome and submission texts**: edit `texts.py` in Notepad, restart the bot, run /setup.
- **Categories**: edit the `categories` list in `config.json`, they start as `["100%", "Teeth%", "Bodybag%"]` (add "Any%" when the full game is out), then restart the bot.
- Runs and the leaderboard are stored in `data.json` in the bot folder: back it up now and then.

## How a submission works
1. A runner finishes a run in speedrun mode (F11 twice) and uploads the video.
2. In #submit-runs they type `/submit`, pick the category, paste the video link and attach `run_<date>.txt` from `SpectralMapTools\runs`.
3. The bot checks the record: finished, marked VERIFIED, game files unmodified, no other mods, no cheats, and the run ID not used before. Problems are explained to the runner right away.
4. The run appears in #pending-runs with the record attached and **Approve / Reject** buttons. A verifier watches the video (the run ID on screen and the final time must match).
5. Approve → posted in #verified-runs (WR announcements included), leaderboard updated, Runner / World Record roles handed out, runner gets a DM. Reject → the reason is DM'd to the runner.
