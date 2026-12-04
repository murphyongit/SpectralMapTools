"""Spectral Map speedrun bot.

/setup        (admins) builds the server: roles, channels, permissions, welcome/rules/how-to-submit posts, leaderboard
/submit       runners submit a run: category, video link, and the run record file from Spectral Map Tools
/leaderboard  shows a category's board          /pb  shows someone's best times          /run  looks a run up by its ID
Submissions are checked automatically, then a Run Verifier approves or rejects them with buttons.
"""
import asyncio
import datetime as dt
import json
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
CATEGORIES = CONFIG.get("categories", ["All Teeth + Items"])
VERIFIER_ROLE = CONFIG.get("verifier_role", "Run Verifier")
RUNNER_ROLE = CONFIG.get("runner_role", "Runner")
WR_ROLE = CONFIG.get("wr_role", "World Record")
VIDEO_RE = re.compile(r"^https?://\S+$")


def load_data():
    if os.path.exists(DATA_PATH):
        return json.load(open(DATA_PATH, encoding="utf-8"))
    return {"channels": {}, "submissions": {}, "board": {}, "leaderboard_messages": {}}


def save_data():
    tmp = DATA_PATH + ".tmp"
    json.dump(DATA, open(tmp, "w", encoding="utf-8"), indent=1)
    os.replace(tmp, DATA_PATH)


DATA = load_data()
intents = discord.Intents.default()
intents.members = True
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
    r = parse_record(text)
    if not r["ok"]:
        return await interaction.response.send_message("This record can't be submitted:\n" + "\n".join("• " + p for p in r["problems"]), ephemeral=True)
    if any(s["record"].get("run_id") == r["run_id"] and s["status"] != "rejected" for s in DATA["submissions"].values()):
        return await interaction.response.send_message(f"Run {r['run_id']} was already submitted.", ephemeral=True)
    sid = uuid.uuid4().hex[:10]
    sub = {"id": sid, "user_id": str(interaction.user.id), "category": category, "video": video.strip(), "notes": notes, "record": r,
           "status": "pending", "submitted_at": dt.datetime.now(dt.timezone.utc).isoformat()}
    DATA["submissions"][sid] = sub
    save_data()
    pch = chan(interaction.guild, "pending")
    if pch:
        await pch.send(content="New submission", embed=run_embed(sub, title=f"⏳ {category} · {fmt_time(r['igt'])}"), view=review_view(sid), file=await record.to_file())
    await interaction.response.send_message(f"Thanks! Your {category} run ({fmt_time(r['igt'])}, run ID {r['run_id']}) passed the automatic checks and is waiting for a verifier.", ephemeral=True)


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


@bot.tree.command(name="setup", description="(Admins) Build the server: roles, channels, rules, leaderboard", guild=GUILD)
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

    read_only = {everyone: discord.PermissionOverwrite(send_messages=False, add_reactions=True, create_public_threads=False), g.me: discord.PermissionOverwrite(send_messages=True, embed_links=True, manage_messages=True)}
    staff_only = {everyone: discord.PermissionOverwrite(view_channel=False), verifier: discord.PermissionOverwrite(view_channel=True, send_messages=True), g.me: discord.PermissionOverwrite(view_channel=True, send_messages=True, embed_links=True, attach_files=True)}
    commands_only = {everyone: discord.PermissionOverwrite(send_messages=False, use_application_commands=True), g.me: discord.PermissionOverwrite(send_messages=True)}

    layout = [
        ("📌 INFO", [("welcome", "welcome", read_only, "Start here"), ("rules", "rules", read_only, "Community and run rules"),
                     ("announcements", "announcements", read_only, "News, tool updates, new records"), ("how-to-submit", "how_to_submit", read_only, "How to submit a run")]),
        ("🏁 RUNS", [("submit-runs", "submit", commands_only, "Use /submit here"), ("verified-runs", "verified", read_only, "Approved runs"), ("leaderboard", "leaderboard", read_only, "The boards")]),
        ("💬 COMMUNITY", [("general", "general", None, "Talk about anything Spectral Map"), ("routing", "routing", None, "Routes, the route map, ideas"),
                          ("strats-and-tech", "strats", None, "Movement, flings, pogos, Begsplat, skips"), ("clips", "clips", None, "Show off"),
                          ("tool-help", "tool_help", None, "Help with Spectral Map Tools")]),
        ("🛡️ STAFF", [("pending-runs", "pending", staff_only, "Runs waiting for review"), ("staff-chat", "staff", staff_only, "Verifier discussion")]),
    ]
    made = []
    for cat_name, chans in layout:
        cat = discord.utils.get(g.categories, name=cat_name) or await g.create_category(cat_name, reason="speedrun server setup")
        for name, key, ow, topic in chans:
            ch = chan(g, key) or discord.utils.get(g.text_channels, name=name)
            if not ch:
                ch = await g.create_text_channel(name, category=cat, topic=topic, overwrites=ow or {}, reason="speedrun server setup")
                made.append(f"#{name}")
            elif ow:
                await ch.edit(category=cat, topic=topic, overwrites=ow)
            DATA["channels"][key] = str(ch.id)
    vcat = discord.utils.get(g.categories, name="🔊 VOICE") or await g.create_category("🔊 VOICE")
    for vname in ("Racing", "Hangout"):
        if not discord.utils.get(g.voice_channels, name=vname):
            await g.create_voice_channel(vname, category=vcat)
    save_data()

    def fill(t):
        for key, ph in (("rules", "RULES"), ("how_to_submit", "HOW_TO_SUBMIT"), ("leaderboard", "LEADERBOARD"), ("verified", "VERIFIED"), ("submit", "SUBMIT")):
            t = t.replace(f"<#{ph}>", f"<#{DATA['channels'][key]}>")
        return t

    for key, body in (("welcome", texts.WELCOME), ("rules", texts.RULES), ("how_to_submit", texts.HOW_TO_SUBMIT), ("pending", texts.VERIFIER_GUIDE)):
        ch = chan(g, key)
        mid = DATA.setdefault("posts", {}).get(key)
        msg = None
        if mid:
            try:
                msg = await ch.fetch_message(int(mid))
            except discord.NotFound:
                msg = None
        if msg:
            await msg.edit(content=fill(body))
        else:
            msg = await ch.send(fill(body))
            DATA["posts"][key] = str(msg.id)
    save_data()
    await refresh_leaderboards(g)
    await interaction.followup.send("Server set up. " + (f"Created {', '.join(made)}." if made else "Everything already existed; texts and permissions were refreshed.") + f"\nGive trusted people the **{VERIFIER_ROLE}** role so they can review runs.", ephemeral=True)


@bot.event
async def setup_hook():
    bot.add_dynamic_items(ReviewButton)
    await bot.tree.sync(guild=GUILD)


@bot.event
async def on_ready():
    print(f"Logged in as {bot.user} · serving guild {CONFIG['guild_id']}")


if __name__ == "__main__":
    bot.run(CONFIG["token"])
