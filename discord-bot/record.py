"""Reads a Spectral Map Tools speedrun record (runs/run_<date>.txt) and says whether it passes the automatic checks."""
import re

TIME_RE = r"(\d+:)?\d{1,2}(\.\d+)?|\d+(\.\d+)?"


def parse_time(s):
    """'1:23.456' / '19:47.697' / '58.2' -> seconds"""
    s = s.strip()
    parts = s.split(":")
    sec = 0.0
    for p in parts:
        sec = sec * 60 + float(p)
    return sec


def fmt_time(sec):
    m, s = divmod(sec, 60)
    h, m = divmod(int(m), 60)
    return (f"{h}:{m:02d}:{s:06.3f}" if h else f"{m}:{s:06.3f}") if m or h else f"{s:.3f}"


def parse_record(text):
    r = {"ok": False, "problems": [], "warnings": [], "splits": []}
    if "SPECTRAL MAP DEMO · SPEEDRUN RECORD" not in text:
        r["problems"].append("This isn't a Spectral Map Tools speedrun record (the run_<date>.txt file from SpectralMapTools\\runs).")
        return r
    def grab(pattern, default=None):
        m = re.search(pattern, text, re.M)
        return m.group(1).strip() if m else default
    r["mod_version"] = grab(r"Recorded by Spectral Map Tools (\S+)")
    r["run_id"] = grab(r"^Run ID: (\S+)")
    r["category"] = grab(r"^Category: (.+)$", "100%")
    r["started"] = grab(r"^Run started: (.+?)\s{2,}state:")
    r["state"] = grab(r"state: (.+)$")
    r["game"] = grab(r"^Game: (.+)$")
    r["extras"] = grab(r"^Extras shown on screen: (.+)$", "none")
    igt = grab(r"In-game time \(.*?\): (\S+)")
    rta = grab(r"Real time: (\S+)")
    r["igt"] = parse_time(igt) if igt else None
    r["rta"] = parse_time(rta) if rta else None
    m = re.search(r"teeth (\d+)/(\d+) · items (\d+)/(\d+)", text)
    if m:
        r["teeth"], r["teeth_goal"], r["items"], r["items_goal"] = map(int, m.groups())
    m = re.search(r"Paused: (\d+) times, (\S+)\s+Loading: (\S+)\s+Main menu: (\S+) \((\d+) quit-outs\)\s+Level reloads \(deaths/Q\): (\d+)", text)
    if m:
        r["pauses"], r["paused_time"], r["loading"], r["menu"], r["quits"], r["reloads"] = int(m[1]), m[2], m[3], m[4], int(m[5]), int(m[6])
    for m in re.finditer(r"^\s+(\d+)\. (.+?)\s{2,}(\S+)\s+\+(\S+)(.*)$", text, re.M):
        r["splits"].append({"n": int(m[1]), "name": m[2].strip(), "time": m[3], "segment": m[4], "gold": m[5].rstrip().endswith("*")})
    m = re.search(r"Top speed ([\d.]+) u/s · distance travelled (\d+) u", text)
    if m:
        r["top_speed"], r["distance"] = float(m[1]), int(m[2])
    m = re.search(r"Attempt (\d+)(?: · sum of best (\S+))?", text)
    if m:
        r["attempt"], r["sob"] = int(m[1]), (parse_time(m[2]) if m[2] else None)
    verify = [l.strip() for l in text.split("VERIFICATION", 1)[-1].split("TIME", 1)[0].splitlines() if l.strip()]
    r["verify_lines"] = verify
    bad = [l[3:] for l in verify if l.startswith("!!")]
    if not r["run_id"]:
        r["problems"].append("No run ID (record from an old version of the mod: update to 1.7.0 or newer).")
    if r["state"] != "finished":
        r["problems"].append(f"The run isn't finished (state: {r['state']}).")
    if "VERIFIED: no modifications active" not in text:
        r["problems"].append("The record isn't marked VERIFIED.")
    for b in bad:
        r["problems"].append(b)
    if r.get("teeth") is not None:
        need_teeth, need_items = r["category"] != "Bodybag%", r["category"] != "Teeth%"
        if (need_teeth and r["teeth"] < r["teeth_goal"]) or (need_items and r["items"] < r["items_goal"]):
            r["problems"].append(f"Not complete for {r['category']}: {r['teeth']}/{r['teeth_goal']} teeth, {r['items']}/{r['items_goal']} items.")
    if r["extras"] and r["extras"] != "none":
        r["warnings"].append(f"Extras shown on screen: {r['extras']}.")
    if r["igt"] is None:
        r["problems"].append("No in-game time in the record.")
    r["ok"] = not r["problems"]
    return r
