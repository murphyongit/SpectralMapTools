"""Spectral Map speedrun bot.

/setup        (admins) builds the server: roles, channels, permissions, rules, resources, leaderboard, the #pbs feed
/submit       runners submit a run: category, video link, and the run record file from Spectral Map Tools
/link         gives a runner the key that links the mod to their Discord, so new PBs post in #pbs automatically
/leaderboard  shows a category's board          /pb  shows someone's best times          /run  looks a run up by its ID
Submissions are checked automatically, then a Run Verifier approves or rejects them with buttons.
"""
import asyncio
import base64
import datetime as dt
import hashlib
import hmac
import json
import secrets
import os
import re
import uuid

import discord
from discord import app_commands
from discord.ext import commands

import texts
from record import fmt_time, parse_record

HERE = os.path.dirname(os.path.abspath(__file__))
CONFIG = json.load(open(os.path.join(HERE, "config.json"), encoding="utf-8"))
DATA_PATH = os.path.join(HERE, "data.json")
GUILD = discord.Object(id=int(CONFIG["guild_id"]))
CATEGORIES = CONFIG.get("categories", ["100%", "Teeth%", "Bodybag%"])
VERIFIER_ROLE = CONFIG.get("verifier_role", "Run Verifier")
RUNNER_ROLE = CONFIG.get("runner_role", "Runner")
WR_ROLE = CONFIG.get("wr_role", "World Record")
VIDEO_RE = re.compile(r"^https?://\S+$")
RESOURCES_DIR = os.path.join(HERE, "resources")


def load_data():
    if os.path.exists(DATA_PATH):
        return json.load(open(DATA_PATH, encoding="utf-8"))
    return {"channels": {}, "submissions": {}, "board": {}, "leaderboard_messages": {}, "links": {}, "pbs": {}}


def save_data():
    tmp = DATA_PATH + ".tmp"
    json.dump(DATA, open(tmp, "w", encoding="utf-8"), indent=1)
    os.replace(tmp, DATA_PATH)


DATA = load_data()
for k in ("links", "pbs", "posts"):
    DATA.setdefault(k, {})
intents = discord.Intents.default()
intents.members = True
intents.message_content = True  # to read the mod's posts in #pbs
bot = commands.Bot(command_prefix="!", intents=intents)


def chan(guild, key):
    cid = DATA["channels"].get(key)
    return guild.get_channel(int(cid)) if cid else None


def is_verifier(member):
    return member.guild_permissions.administrator or any(r.name == VERIFIER_ROLE for r in member.roles)


def run_embed(sub, title=None, colour=None):
    r = sub["record"]
    e = discord.Embed(title=title or f"{sub['category']} · {fmt_time(r['igt'])}", colour=colour or discord.Colour.blurple(), url=sub["video"])
    e.add_field(name="Runner", value=f"<@{sub['user_id']}>")
    e.add_field(name="In-game time", value=fmt_time(r["igt"]))
    if r.get("rta"):
        e.add_field(name="Real time", value=fmt_time(r["rta"]))
    e.add_field(name="Run ID", value=r.get("run_id") or "?")
    if r.get("teeth") is not None:
        e.add_field(name="Teeth / items", value=f"{r['teeth']}/{r['teeth_goal']} · {r['items']}/{r['items_goal']}")
    if r.get("pauses") is not None:
        e.add_field(name="Pauses / quit-outs / reloads", value=f"{r['pauses']} ({r['paused_time']}) · {r['quits']} · {r['reloads']}")
    e.add_field(name="Video", value=sub["video"], inline=False)
    checks = "\n".join(("✅ " if l.startswith("OK") or "VERIFIED" in l else "❌ ") + l.lstrip("!OK =>").strip() for l in r.get("verify_lines", []))
    if checks:
        e.add_field(name="Automatic checks", value=checks[:1024], inline=False)
    if r.get("warnings"):
        e.add_field(name="Notes", value="\n".join("⚠️ " + w for w in r["warnings"])[:1024], inline=False)
    if r.get("splits"):
        lines = [f"`{s['n']:>2}` {s['name']} — {s['time']} (+{s['segment']})" for s in r["splits"]]
        e.add_field(name="Splits", value="\n".join(lines)[:1024], inline=False)
    if sub.get("notes"):
        e.add_field(name="Runner's notes", value=sub["notes"][:1024], inline=False)
    e.set_footer(text=f"Submission {sub['id']} · mod {r.get('mod_version')} · {r.get('game')}")
    return e


# ---------- leaderboard ----------
def board_rows(category):
    rows = []
    for uid, sid in DATA["board"].get(category, {}).items():
        s = DATA["submissions"].get(sid)
        if s:
            rows.append(s)
    rows.sort(key=lambda s: s["record"]["igt"])
    return rows


def board_embed(category):
    rows = board_rows(category)
    e = discord.Embed(title=f"🏆 {category}", colour=discord.Colour.gold())
    if not rows:
        e.description = "No verified runs yet. Be the first!"
    else:
        medals = ["🥇", "🥈", "🥉"]
        e.description = "\n".join(
            f"{medals[i] if i < 3 else f'`{i + 1:>2}.`'} **{fmt_time(s['record']['igt'])}** · <@{s['user_id']}> · [video]({s['video']}) · {s['approved_at'][:10]}"
            for i, s in enumerate(rows[:25]))
    e.set_footer(text="In-game time · one run per runner (their best)")
    e.timestamp = dt.datetime.now(dt.timezone.utc)
    return e


async def refresh_leaderboards(guild):
    ch = chan(guild, "leaderboard")
    if not ch:
        return
    for cat in CATEGORIES:
        mid = DATA["leaderboard_messages"].get(cat)
        msg = None
        if mid:
            try:
                msg = await ch.fetch_message(int(mid))
            except discord.NotFound:
                msg = None
        if msg:
            await msg.edit(embed=board_embed(cat))
        else:
            msg = await ch.send(embed=board_embed(cat))
            DATA["leaderboard_messages"][cat] = str(msg.id)
    save_data()


async def update_wr_role(guild):
    role = discord.utils.get(guild.roles, name=WR_ROLE)
    if not role:
        return
    holders = {int(board_rows(c)[0]["user_id"]) for c in CATEGORIES if board_rows(c)}
    for m in role.members:
        if m.id not in holders:
            await m.remove_roles(role, reason="no longer holds a world record")
    for uid in holders:
        m = guild.get_member(uid)
        if m and role not in m.roles:
            await m.add_roles(role, reason="world record")


# ---------- approve / reject buttons (survive restarts) ----------
class ReviewButton(discord.ui.DynamicItem[discord.ui.Button], template=r"smr:(?P<action>approve|reject):(?P<sid>[0-9a-f]+)"):
    def __init__(self, action: str, sid: str):
        super().__init__(discord.ui.Button(
            label="Approve" if action == "approve" else "Reject",
            style=discord.ButtonStyle.success if action == "approve" else discord.ButtonStyle.danger,
            custom_id=f"smr:{action}:{sid}"))
        self.action, self.sid = action, sid

    @classmethod
    async def from_custom_id(cls, interaction, item, match):
        return cls(match["action"], match["sid"])

    async def callback(self, interaction: discord.Interaction):
        if not is_verifier(interaction.user):
            return await interaction.response.send_message("Only Run Verifiers can review runs.", ephemeral=True)
        sub = DATA["submissions"].get(self.sid)
        if not sub or sub["status"] != "pending":
            return await interaction.response.send_message("This submission was already reviewed.", ephemeral=True)
        if self.action == "approve":
            await approve(interaction, sub)
        else:
            await interaction.response.send_modal(RejectModal(sub))


def review_view(sid):
    v = discord.ui.View(timeout=None)
    v.add_item(ReviewButton("approve", sid))
    v.add_item(ReviewButton("reject", sid))
    return v


async def approve(interaction, sub):
    guild = interaction.guild
    sub.update(status="approved", reviewer_id=str(interaction.user.id), approved_at=dt.datetime.now(dt.timezone.utc).isoformat())
    cat = sub["category"]
    board = DATA["board"].setdefault(cat, {})
    prev = DATA["submissions"].get(board.get(sub["user_id"], ""))
    is_pb = not prev or sub["record"]["igt"] < prev["record"]["igt"]
    old_wr = board_rows(cat)[0] if board_rows(cat) else None
    if is_pb:
        board[sub["user_id"]] = sub["id"]
    save_data()
    await interaction.response.edit_message(embed=run_embed(sub, title=f"✅ Approved by {interaction.user.display_name} · {cat} · {fmt_time(sub['record']['igt'])}", colour=discord.Colour.green()), view=None)
    new_wr = board_rows(cat)[0] if board_rows(cat) else None
    wr = new_wr and new_wr["id"] == sub["id"] and (not old_wr or old_wr["id"] != sub["id"])
    vch = chan(guild, "verified")
    if vch:
        headline = "🏆 **NEW WORLD RECORD!**" if wr else ("Personal best!" if is_pb else "Verified run")
        await vch.send(content=f"{headline} <@{sub['user_id']}>", embed=run_embed(sub, colour=discord.Colour.gold() if wr else discord.Colour.green()))
    ach = chan(guild, "announcements")
    if wr and ach:
        await ach.send(content=f"🏆 **New world record in {cat}!** <@{sub['user_id']}> · {fmt_time(sub['record']['igt'])}", embed=run_embed(sub, colour=discord.Colour.gold()))
    member = guild.get_member(int(sub["user_id"]))
    runner = discord.utils.get(guild.roles, name=RUNNER_ROLE)
    if member and runner and runner not in member.roles:
        await member.add_roles(runner, reason="first verified run")
    await refresh_leaderboards(guild)
    await update_wr_role(guild)
    if member:
        try:
            await member.send(f"Your {cat} run ({fmt_time(sub['record']['igt'])}) was verified" + (" and it's a new world record! 🏆" if wr else "!"))
        except discord.Forbidden:
            pass


class RejectModal(discord.ui.Modal, title="Reject run"):
    reason = discord.ui.TextInput(label="Reason (sent to the runner)", style=discord.TextStyle.paragraph, max_length=800)

    def __init__(self, sub):
        super().__init__()
        self.sub = sub

    async def on_submit(self, interaction):
        self.sub.update(status="rejected", reviewer_id=str(interaction.user.id), reason=str(self.reason))
        save_data()
        await interaction.response.edit_message(embed=run_embed(self.sub, title=f"❌ Rejected by {interaction.user.display_name}: {self.reason}", colour=discord.Colour.red()), view=None)
        member = interaction.guild.get_member(int(self.sub["user_id"]))
        if member:
            try:
                await member.send(f"Your {self.sub['category']} run ({fmt_time(self.sub['record']['igt'])}) was not approved.\nReason: {self.reason}")
            except discord.Forbidden:
                pass


# ---------- commands ----------
async def category_autocomplete(interaction, current):
    return [app_commands.Choice(name=c, value=c) for c in CATEGORIES if current.lower() in c.lower()][:25]


@bot.tree.command(name="submit", description="Submit a run: category, video link and your run record file", guild=GUILD)
@app_commands.describe(category="Run category", video="Link to the full run video", record="run_<date>.txt from SpectralMapTools\\runs", notes="Anything the verifiers should know (optional)")
@app_commands.autocomplete(category=category_autocomplete)
async def submit(interaction: discord.Interaction, category: str, video: str, record: discord.Attachment, notes: str = None):
    if category not in CATEGORIES:
        return await interaction.response.send_message(f"Unknown category. Choose one of: {', '.join(CATEGORIES)}", ephemeral=True)
    if not VIDEO_RE.match(video.strip()):
        return await interaction.response.send_message("The video has to be a link (YouTube, Twitch, etc.).", ephemeral=True)
    if record.size > 200_000 or not record.filename.lower().endswith(".txt"):
        return await interaction.response.send_message("Attach the run record: the `run_<date>.txt` file from `SpectralMapTools\\runs` (not the _path.csv).", ephemeral=True)
    text = (await record.read()).decode("utf-8", errors="replace")
    await interaction.response.send_message(await queue_submission(interaction, category, video.strip(), text, record.filename, notes), ephemeral=True)


async def queue_submission(interaction, category, video, text, filename, notes):
    """Checks a record and puts it in the verifiers' queue. Returns the message for the runner."""
    import io
    if not VIDEO_RE.match(video):
        return "The video has to be a link (YouTube, Twitch, etc.)."
    r = parse_record(text)
    if r.get("category") and r["category"] != category:
        return f"This run was done as **{r['category']}** (set in the mod's Speedrun tab), not {category}. Submit it under {r['category']}."
    if not r["ok"]:
        return "This record can't be submitted:\n" + "\n".join("• " + p for p in r["problems"])
    if any(s["record"].get("run_id") == r["run_id"] and s["status"] != "rejected" for s in DATA["submissions"].values()):
        return f"Run {r['run_id']} was already submitted."
    sid = uuid.uuid4().hex[:10]
    sub = {"id": sid, "user_id": str(interaction.user.id), "category": category, "video": video, "notes": notes, "record": r,
           "status": "pending", "submitted_at": dt.datetime.now(dt.timezone.utc).isoformat()}
    DATA["submissions"][sid] = sub
    save_data()
    pch = chan(interaction.guild, "pending")
    if pch:
        await pch.send(content="New submission", embed=run_embed(sub, title=f"⏳ {category} · {fmt_time(r['igt'])}"), view=review_view(sid),
                       file=discord.File(io.BytesIO(text.encode("utf-8")), filename=filename))
    return f"Thanks! Your {category} run ({fmt_time(r['igt'])}, run ID {r['run_id']}) passed the automatic checks and is waiting for a verifier. Make sure the run ID shows in your video."


@bot.tree.command(name="leaderboard", description="Show a category's leaderboard", guild=GUILD)
@app_commands.autocomplete(category=category_autocomplete)
async def leaderboard(interaction: discord.Interaction, category: str = None):
    await interaction.response.send_message(embed=board_embed(category or CATEGORIES[0]))


@bot.tree.command(name="pb", description="Show someone's best verified times", guild=GUILD)
async def pb(interaction: discord.Interaction, runner: discord.Member = None):
    runner = runner or interaction.user
    lines = []
    for cat in CATEGORIES:
        sid = DATA["board"].get(cat, {}).get(str(runner.id))
        s = DATA["submissions"].get(sid or "")
        if s:
            rank = [x["id"] for x in board_rows(cat)].index(s["id"]) + 1
            lines.append(f"**{cat}**: {fmt_time(s['record']['igt'])} (#{rank}) · [video]({s['video']})")
    await interaction.response.send_message(embed=discord.Embed(title=f"{runner.display_name}'s PBs", description="\n".join(lines) or "No verified runs yet.", colour=discord.Colour.blurple()))


@bot.tree.command(name="run", description="Look a run up by its run ID", guild=GUILD)
async def run_lookup(interaction: discord.Interaction, run_id: str):
    for s in DATA["submissions"].values():
        if (s["record"].get("run_id") or "").lower() == run_id.strip().lower():
            return await interaction.response.send_message(embed=run_embed(s, title=f"{s['status'].title()} · {s['category']} · {fmt_time(s['record']['igt'])}"))
    await interaction.response.send_message("No run with that ID.", ephemeral=True)


# ---------- linking the mod and the #pbs feed ----------
def make_key(guild_id_unused, user_id):
    hook = DATA.get("pbs_webhook")
    if not hook:
        return None
    secret = DATA["links"].get(str(user_id))
    if not secret:
        secret = secrets.token_hex(16)
        DATA["links"][str(user_id)] = secret
        save_data()
    raw = f"https://discord.com/api/webhooks/{hook['id']}|{hook['token']}|{user_id}|{secret}"
    return "SMT1." + base64.urlsafe_b64encode(raw.encode()).decode().rstrip("=")


@bot.tree.command(name="link", description="Link Spectral Map Tools to your Discord so your new PBs post in #pbs", guild=GUILD)
@app_commands.describe(new_key="Make a new key (the old one stops working)")
async def link(interaction: discord.Interaction, new_key: bool = False):
    if new_key:
        DATA["links"].pop(str(interaction.user.id), None)
    key = make_key(None, interaction.user.id)
    if not key:
        return await interaction.response.send_message("The #pbs feed isn't set up yet: an admin needs to run /setup.", ephemeral=True)
    await interaction.response.send_message(
        "**Your link key** (only you can see this; don't share it):\n```\n" + key + "\n```\n"
        "1. Select the whole key above and copy it (Ctrl+C).\n"
        "2. In the game press **F1** → **Speedrun** tab → **DISCORD** → **Paste link key**.\n"
        "From then on, when you get a new personal best in speedrun mode, it shows up in #pbs with your time and stats. "
        "If the key ever leaks, run `/link new_key:True` for a fresh one.", ephemeral=True)


def pb_embed(member_id, r, old_pb, verified):
    imp = f" (−{fmt_time(old_pb - r['igt'])})" if old_pb and old_pb > r["igt"] else (" · first finished run" if not old_pb else "")
    e = discord.Embed(title=f"New {r.get('category', '100%')} PB · {fmt_time(r['igt'])}{imp}", colour=discord.Colour.gold() if verified else discord.Colour.orange())
    e.description = f"<@{member_id}>" + ("" if verified else "\n⚠️ Not a verified run: " + "; ".join(r["problems"])[:300])
    e.add_field(name="In-game time", value=fmt_time(r["igt"]))
    if r.get("rta"):
        e.add_field(name="Real time", value=fmt_time(r["rta"]))
    if r.get("sob"):
        e.add_field(name="Sum of best", value=fmt_time(r["sob"]))
    if r.get("teeth") is not None:
        e.add_field(name="Teeth · items", value=f"{r['teeth']}/{r['teeth_goal']} · {r['items']}/{r['items_goal']}")
    if r.get("pauses") is not None:
        e.add_field(name="Pauses · quit-outs · Q/deaths", value=f"{r['pauses']} · {r['quits']} · {r['reloads']}")
    if r.get("top_speed"):
        e.add_field(name="Top speed", value=f"{r['top_speed']:.1f} u/s")
    if r.get("attempt"):
        e.add_field(name="Attempt", value=f"#{r['attempt']}")
    golds = sum(1 for s in r.get("splits", []) if s.get("gold"))
    if r.get("splits"):
        e.add_field(name="Gold splits", value=f"{golds}/{len(r['splits'])}")
    if r.get("warnings"):
        e.add_field(name="Notes", value="\n".join(r["warnings"])[:1024], inline=False)
    e.set_footer(text=f"Run ID {r.get('run_id')} · Spectral Map Tools {r.get('mod_version')}")
    e.timestamp = dt.datetime.now(dt.timezone.utc)
    return e


class PbSubmitButton(discord.ui.DynamicItem[discord.ui.Button], template=r"smr:pbsubmit:(?P<pid>[0-9a-f]+)"):
    def __init__(self, pid: str):
        super().__init__(discord.ui.Button(label="Submit for the leaderboard", style=discord.ButtonStyle.primary, emoji="🏁", custom_id=f"smr:pbsubmit:{pid}"))
        self.pid = pid

    @classmethod
    async def from_custom_id(cls, interaction, item, match):
        return cls(match["pid"])

    async def callback(self, interaction: discord.Interaction):
        pb = DATA["pbs"].get(self.pid)
        if not pb:
            return await interaction.response.send_message("This PB isn't stored any more.", ephemeral=True)
        if str(interaction.user.id) != pb["user_id"]:
            return await interaction.response.send_message("Only the runner can submit their own run.", ephemeral=True)
        await interaction.response.send_modal(PbSubmitModal(self.pid))


class PbSubmitModal(discord.ui.Modal, title="Submit this PB"):
    video = discord.ui.TextInput(label="Link to the full run video", placeholder="https://youtu.be/...", max_length=300)
    notes = discord.ui.TextInput(label="Notes for the verifiers (optional)", style=discord.TextStyle.paragraph, required=False, max_length=800)

    def __init__(self, pid):
        super().__init__()
        self.pid = pid

    async def on_submit(self, interaction):
        pb = DATA["pbs"][self.pid]
        cat = pb["record"].get("category") or CATEGORIES[0]
        if cat not in CATEGORIES:
            return await interaction.response.send_message(f"The {cat} category isn't on the boards.", ephemeral=True)
        msg = await queue_submission(interaction, cat, str(self.video).strip(), pb["record_text"], f"run_{pb['record']['run_id']}.txt", str(self.notes) or None)
        await interaction.response.send_message(msg, ephemeral=True)


async def handle_pb_post(message: discord.Message):
    """The mod posted a PB through the #pbs webhook: check the signature and the record, then replace it with a proper card."""
    try:
        footer = message.embeds[0].footer.text if message.embeds and message.embeds[0].footer else ""
        parts = (footer or "").split("|")
        if len(parts) < 3 or parts[0] != "smt-pb" or not message.attachments:
            return await message.delete()
        user_id, sig = parts[1], parts[2]
        old_pb = float(parts[3]) if len(parts) > 3 and parts[3] else None
        secret = DATA["links"].get(user_id)
        data = await message.attachments[0].read()
        if not secret or not hmac.compare_digest(hmac.new(secret.encode(), data, hashlib.sha256).hexdigest(), sig):
            return await message.delete()  # forged or from an old key
        text = data.decode("utf-8", errors="replace")
        r = parse_record(text)
        if r["igt"] is None:
            return await message.delete()
        pid = uuid.uuid4().hex[:10]
        DATA["pbs"][pid] = {"user_id": user_id, "record": {k: v for k, v in r.items() if k != "splits"}, "record_text": text, "at": dt.datetime.now(dt.timezone.utc).isoformat()}
        save_data()
        view = None
        if r["ok"]:
            view = discord.ui.View(timeout=None)
            view.add_item(PbSubmitButton(pid))
        await message.channel.send(embed=pb_embed(user_id, r, old_pb, r["ok"]), view=view, allowed_mentions=discord.AllowedMentions.none())
        await message.delete()
    except discord.HTTPException as e:
        print("pb post:", e)


@bot.event
async def on_message(message: discord.Message):
    hook = DATA.get("pbs_webhook")
    if hook and message.webhook_id and str(message.webhook_id) == str(hook["id"]):
        await handle_pb_post(message)


async def catch_up_pbs():
    """PBs the mod posted while the bot was offline."""
    hook = DATA.get("pbs_webhook")
    guild = bot.get_guild(GUILD.id)
    ch = chan(guild, "pbs") if guild and hook else None
    if not ch:
        return
    async for m in ch.history(limit=100):
        if m.webhook_id and str(m.webhook_id) == str(hook["id"]):
            await handle_pb_post(m)


# ---------- /setup ----------
def fill(t):
    for key, ph in (("rules", "RULES"), ("rules", "HOW_TO_SUBMIT"), ("leaderboard", "LEADERBOARD"), ("verified", "VERIFIED"),
                    ("submit", "SUBMIT"), ("pbs", "PBS"), ("resources", "RESOURCES"), ("tool_help", "TOOL_HELP"), ("glitches", "GLITCHES"), ("clips", "CLIPS")):
        if key in DATA["channels"]:
            t = t.replace(f"<#{ph}>", f"<#{DATA['channels'][key]}>")
    return t


async def post_or_edit(g, key, slot, body, files=None):
    """One bot message per slot, edited in place when /setup runs again."""
    ch = chan(g, key)
    mid = DATA["posts"].get(slot)
    msg = None
    if mid:
        try:
            msg = await ch.fetch_message(int(mid))
        except discord.NotFound:
            msg = None
    if msg and not files:
        await msg.edit(content=fill(body))
        return
    if msg:
        await msg.delete()
    msg = await ch.send(fill(body), files=files or [], suppress_embeds=True)
    DATA["posts"][slot] = str(msg.id)


@bot.tree.command(name="setup", description="(Admins) Build the server: roles, channels, rules, resources, leaderboard, #pbs", guild=GUILD)
@app_commands.default_permissions(administrator=True)
async def setup(interaction: discord.Interaction):
    await interaction.response.defer(ephemeral=True, thinking=True)
    g = interaction.guild
    everyone = g.default_role

    async def role(name, colour, hoist=False):
        r = discord.utils.get(g.roles, name=name)
        return r or await g.create_role(name=name, colour=colour, hoist=hoist, mentionable=True, reason="speedrun server setup")

    verifier = await role(VERIFIER_ROLE, discord.Colour.teal(), True)
    await role(WR_ROLE, discord.Colour.gold(), True)
    await role(RUNNER_ROLE, discord.Colour.blurple())

    me = discord.PermissionOverwrite(view_channel=True, send_messages=True, embed_links=True, attach_files=True, manage_messages=True, manage_webhooks=True, read_message_history=True)
    read_only = {everyone: discord.PermissionOverwrite(send_messages=False, add_reactions=True, create_public_threads=False), g.me: me}
    staff_only = {everyone: discord.PermissionOverwrite(view_channel=False), verifier: discord.PermissionOverwrite(view_channel=True, send_messages=True), g.me: me}
    commands_only = {everyone: discord.PermissionOverwrite(send_messages=False, use_application_commands=True), g.me: me}

    # (channel name, key, permissions, topic) — existing channels with these names are reused and moved
    layout = [
        ("📌 INFO", [("announcements", "announcements", read_only, "News, tool updates and new world records"),
                     ("game-and-category-rules", "rules", read_only, "Rules, categories and how to submit"),
                     ("resources", "resources", read_only, "The mod download, the route map, save files and segment packs"),
                     ("leaderboard", "leaderboard", read_only, "The boards, kept up to date by the bot")]),
        ("🏁 RUNS", [("run-verification", "submit", commands_only, "Submit runs with /submit · verified runs are posted here"),
                     ("pbs", "pbs", read_only, "Everyone's new personal bests, posted automatically by the mod (link it with /link)")]),
        ("💬 COMMUNITY", [("general", "general", None, "Talk about anything Spectral Map"),
                          ("known-glitches", "glitches", None, "Glitches, skips and how to do them"),
                          ("routing-and-strats", "strats", None, "Routes, movement, flings, pogos, Begsplat"),
                          ("clips", "clips", None, "Show off"),
                          ("tool-help", "tool_help", None, "Help with Spectral Map Tools and the bot")]),
        ("🛡️ STAFF", [("pending-runs", "pending", staff_only, "Runs waiting for review"),
                      ("staff-chat", "staff", staff_only, "Verifier discussion")]),
    ]
    made, old_cats = [], set()
    for cat_name, chans in layout:
        cat = discord.utils.get(g.categories, name=cat_name) or await g.create_category(cat_name, reason="speedrun server setup")
        for pos, (name, key, ow, topic) in enumerate(chans):
            ch = chan(g, key) or discord.utils.get(g.text_channels, name=name)
            if not ch:
                ch = await g.create_text_channel(name, category=cat, topic=topic, overwrites=ow or {}, position=pos, reason="speedrun server setup")
                made.append(f"#{name}")
            else:
                if ch.category and ch.category != cat:
                    old_cats.add(ch.category)
                kw = {"category": cat, "topic": topic, "position": pos}
                if ow:
                    kw["overwrites"] = ow
                await ch.edit(**kw)
            DATA["channels"][key] = str(ch.id)
    DATA["channels"]["verified"] = DATA["channels"]["submit"]
    vcat = discord.utils.get(g.categories, name="🔊 VOICE") or await g.create_category("🔊 VOICE")
    for vname in ("General", "Running"):
        vc = discord.utils.get(g.voice_channels, name=vname)
        if not vc:
            await g.create_voice_channel(vname, category=vcat)
        elif vc.category != vcat:
            if vc.category:
                old_cats.add(vc.category)
            await vc.edit(category=vcat)
    for c in old_cats:  # the old "Text Channels" / "Voice Channels" groups, now empty
        if not c.channels:
            await c.delete(reason="emptied by speedrun server setup")
    save_data()

    # webhook the mod posts PBs through
    pbs = chan(g, "pbs")
    hook = DATA.get("pbs_webhook")
    hooks = await pbs.webhooks()
    if not hook or not any(str(h.id) == str(hook["id"]) for h in hooks):
        h = await pbs.create_webhook(name="PB tracker", reason="Spectral Map Tools posts new PBs here")
        DATA["pbs_webhook"] = {"id": str(h.id), "token": h.token}
        DATA["links"] = {}  # old keys pointed at the old webhook
    save_data()

    await post_or_edit(g, "rules", "rules", texts.RULES)
    await post_or_edit(g, "rules", "how_to_submit", texts.HOW_TO_SUBMIT)
    await post_or_edit(g, "pbs", "pbs_intro", texts.PBS_INTRO)
    await post_or_edit(g, "pending", "verifier_guide", texts.VERIFIER_GUIDE)
    files = []
    if os.path.isdir(RESOURCES_DIR):
        for f in sorted(os.listdir(RESOURCES_DIR))[:10]:
            p = os.path.join(RESOURCES_DIR, f)
            if os.path.isfile(p) and os.path.getsize(p) < 24_000_000:
                files.append(discord.File(p))
    await post_or_edit(g, "resources", "resources", texts.RESOURCES + (texts.RESOURCES_FILES if files else texts.RESOURCES_NO_FILES), files)
    save_data()
    await refresh_leaderboards(g)
    await interaction.followup.send("Server set up. " + (f"Created {', '.join(made)}." if made else "All channels existed; they were sorted, and texts and permissions refreshed.")
                                    + f"\nGive trusted people the **{VERIFIER_ROLE}** role so they can review runs.", ephemeral=True)


@bot.event
async def setup_hook():
    bot.add_dynamic_items(ReviewButton, PbSubmitButton)
    await bot.tree.sync(guild=GUILD)


@bot.event
async def on_ready():
    print(f"Logged in as {bot.user} · serving guild {CONFIG['guild_id']}")
    await catch_up_pbs()


if __name__ == "__main__":
    bot.run(CONFIG["token"])
