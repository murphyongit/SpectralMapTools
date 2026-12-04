using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SpectralMapTools
{
    // Trainers (never active in speedrun mode): prop-fling arc preview, blast/pogo prediction, beat indicator,
    // trick feed, bhop strafe analyser and a progress editor. All numbers come from the game's own code:
    //  blast push   = 16 * (1 - distance/4) along (player - blast), tilted 25% toward up (Fireball / SelfExplosionForce)
    //  pogo / wall  = a blast after 0.5 s airborne on a floor (< 40°) / a wall (>= 40°)   (PlayerControlRigid.pogoTime)
    //  air strafing = adds up to airAcceleration * wishSpeed * dt along the wish direction, until dot(v, wish) reaches wishSpeed
    public partial class Plugin
    {
        static readonly Dictionary<string, System.Reflection.FieldInfo> fiCache = new Dictionary<string, System.Reflection.FieldInfo>();
        public static T Fld<T>(object o, string name)
        {
            if (o == null) return default(T);
            var key = o.GetType().FullName + "." + name; System.Reflection.FieldInfo f;
            if (!fiCache.TryGetValue(key, out f)) { f = AccessTools.Field(o.GetType(), name); fiCache[key] = f; }
            if (f == null) return default(T);
            var v = f.GetValue(o); return v is T ? (T)v : default(T);
        }
        public bool showFlingArc, showBlastPredict, showBeat, showTrickFeed, showBhop;
        public float flingSpeed = 120f;

        // ---------- trick feed (TrickManager.AddTrick postfix) ----------
        public struct FeedItem { public string name; public int pts; public int count; public float t; }
        public static readonly List<FeedItem> feed = new List<FeedItem>();
        public static void OnTrick(object t)
        {
            if (I == null || I.speedrunMode || t == null) return;
            int count = 0; try { var tm = TrickManager.Instance; if (tm != null) count = Fld<int>(tm, "TrickCount"); } catch { }
            var tr = Traverse.Create(t); string disp = tr.Field("Display").GetValue<string>(); int pts = tr.Field("Points").GetValue<int>();
            feed.Add(new FeedItem { name = string.IsNullOrEmpty(disp) ? tr.Field("Type").GetValue().ToString() : disp, pts = pts, count = count, t = Time.unscaledTime });
            if (feed.Count > 40) feed.RemoveAt(0);
        }

        // ---------- bhop analyser state ----------
        public float strafeAngle, strafeOptimal, strafeEff; public int lastJumpFrames = -1; float landedAt = -1f; bool wasGrounded;
        static System.Reflection.FieldInfo fMaxAir;
        void UpdateBhop()
        {
            if (pc == null) return;
            bool g = Fld<bool>(pc, "grounded");
            if (g && !wasGrounded) landedAt = Time.time;
            if (!g && wasGrounded && landedAt >= 0 && pc.rb != null && pc.rb.linearVelocity.y > 1f) lastJumpFrames = Mathf.RoundToInt((Time.time - landedAt) / Time.fixedDeltaTime);
            wasGrounded = g;
            if (g || pc.rb == null) return;
            var kb = Keyboard.current; if (kb == null) return;
            float fwd = (kb.wKey.isPressed ? 1 : 0) - (kb.sKey.isPressed ? 1 : 0), side = (kb.dKey.isPressed ? 1 : 0) - (kb.aKey.isPressed ? 1 : 0);
            if (fwd > 0 && side != 0) fwd = 0;                          // the game drops W while strafing in the air
            var f = pc.transform.forward; f.y = 0; f.Normalize(); var r = pc.transform.right; r.y = 0; r.Normalize();
            var wish = f * fwd + r * side; if (wish.sqrMagnitude < 0.01f) { strafeEff = 0; return; }
            wish.Normalize();
            var v = pc.rb.linearVelocity; v.y = 0; float sp = v.magnitude; if (sp < 1f) return;
            if (fMaxAir == null) fMaxAir = AccessTools.Field(AccessTools.TypeByName("MovementPhysics.MovementFunctions"), "MaxAirSpeed");
            float cap = Mathf.Min(Fld<float>(pc, "wishSpeed") > 0 ? Fld<float>(pc, "wishSpeed") : Fld<float>(pc, "airSpeed"), fMaxAir != null ? (float)fMaxAir.GetValue(null) : 100f);
            float a = Fld<float>(pc, "airAcceleration") * (Fld<float>(pc, "wishSpeed") > 0 ? Fld<float>(pc, "wishSpeed") : Fld<float>(pc, "airSpeed")) * Time.fixedDeltaTime;
            float dot = Vector3.Dot(v, wish);
            strafeAngle = Vector3.Angle(v, wish);
            float cosOpt = Mathf.Clamp((cap - a) / sp, -1f, 1f); strafeOptimal = Mathf.Acos(cosOpt) * Mathf.Rad2Deg;
            // speed gained this tick vs the best possible
            float add = Mathf.Clamp(cap - dot, 0, a); Vector3 nv = v + wish * add; float gain = nv.magnitude - sp;
            Vector3 best = v + Quaternion.AngleAxis(strafeOptimal * Mathf.Sign(Vector3.Cross(v, wish).y == 0 ? 1 : Vector3.Cross(v, wish).y), Vector3.up) * v.normalized * Mathf.Clamp(cap - cosOpt * sp, 0, a);
            float bestGain = best.magnitude - sp;
            strafeEff = bestGain > 1e-5f ? Mathf.Clamp01(gain / bestGain) : 0f;
        }

        // ---------- blast prediction ----------
        public bool blastValid; public Vector3 blastPoint, blastNormal; public float blastPush, blastApex; public string blastTrick = "";
        void UpdateBlast(Camera cam)
        {
            blastValid = false; if (pc == null || cam == null) return;
            var from = pc.transform.position + Vector3.up * 0.6f;              // the fireball leaves from the player's attack point
            RaycastHit h;
            if (!Physics.Raycast(from, cam.transform.forward, out h, 200f, ~0, QueryTriggerInteraction.Ignore)) return;
            blastValid = true; blastPoint = h.point; blastNormal = h.normal;
            float d = Vector3.Distance(pc.transform.position, h.point);
            float f = Mathf.Clamp01(1f - d / 4f) * 16f;
            var dir = Vector3.Lerp((pc.transform.position - h.point).normalized, Vector3.up, 0.25f).normalized;
            float vy = Mathf.Max(0, pc.rb != null ? pc.rb.linearVelocity.y : 0) + dir.y * f;
            blastPush = f; blastApex = vy > 0 ? vy * vy / 40f : 0f;
            float ang = Vector3.Angle(h.normal, Vector3.up);
            if (f <= 0) blastTrick = "out of range (" + d.ToString("0.0", CultureInfo.InvariantCulture) + " u, needs < 4)";
            else if (Fld<bool>(pc, "CanPogo") && ang < 40f) blastTrick = "POGO +100";
            else if (Fld<bool>(pc, "CanWall") && ang >= 40f) blastTrick = (Fld<bool>(pc, "RocketJumped") ? "" : "Blast Jump +50 & ") + "WALL +75";
            else blastTrick = Fld<bool>(pc, "RocketJumped") ? "no trick (Blast Jump already used this jump)" : "Blast Jump +50";
        }

        void DrawTrainersWorld(Camera cam)
        {
            if (speedrunMode || pc == null) return;
            UpdateBhop();
            if (showBlastPredict)
            {
                UpdateBlast(cam);
                if (blastValid)
                {
                    var t1 = Vector3.Cross(blastNormal, Vector3.up); if (t1.sqrMagnitude < 0.01f) t1 = Vector3.right; t1.Normalize(); var t2 = Vector3.Cross(blastNormal, t1).normalized;
                    world.Circle(blastPoint + blastNormal * 0.05f, t1, t2, 4f, blastPush > 0 ? new Color(1f, 0.6f, 0.2f) : new Color(0.6f, 0.6f, 0.6f), 2f);
                    world.Circle(blastPoint + blastNormal * 0.05f, t1, t2, 0.3f, Color.white, 2f);
                }
            }
            if (showFlingArc)
            {
                var start = cam.transform.position; var vel = cam.transform.forward * flingSpeed; var p = start; Vector3 land = Vector3.zero; bool hit = false;
                for (int i = 0; i < 300 && !hit; i++)
                {
                    var np = p + vel * 0.02f; vel += Vector3.down * 20f * 0.02f;
                    RaycastHit h; if (i > 2 && Physics.Linecast(p, np, out h, ~0, QueryTriggerInteraction.Ignore)) { np = h.point; hit = true; land = h.point; }
                    if (i > 1) world.Line(p, np, new Color(1f, 0.55f, 0.2f), 1.4f);
                    p = np;
                }
                if (hit) { world.Circle(land + Vector3.up * 0.1f, Vector3.right, Vector3.forward, 1.5f, new Color(1f, 0.85f, 0.2f), 2.5f); labels.Add(new Label { p = land + Vector3.up * 2f, title = "Fling lands", detail = Vector3.Distance(start, land).ToString("0", CultureInfo.InvariantCulture) + " u", c = new Color(1f, 0.85f, 0.2f), dist = 0, always = true }); }
            }
        }

        // ---------- progress editor ----------
        public void SetTooth(string id, bool on)
        {
            var tm = ToothManager.Instance; if (tm == null) return;
            var ids = Fld<List<string>>(tm, "CollectedIDs"); if (ids == null) return;
            if (on && !ids.Contains(id)) ids.Add(id);
            if (!on) ids.Remove(id);
            AccessTools.Field(typeof(ToothManager), "ToothCount").SetValue(tm, ids.Count);
            tm.SaveToothCount();
        }
        public void SetItem(string id, bool on)
        {
            var im = InventoryManager.Instance; if (im == null) return;
            if (on && !im.HasItem(id)) im.AddItem(id, Fld<Vector2Int>(im, "NextAvailableGridPosition"));
            if (!on && im.HasItem(id)) im.RemoveItem(id);
            im.SaveInventory();
        }
        public void OpenAllDoors()
        {
            var dm = DoorManager.Instance; if (dm == null || dm.AllDoors == null) return; int n = 0;
            foreach (var d in dm.AllDoors) { if (d == null) continue; try { var id = d.ID; if (!string.IsNullOrEmpty(id) && !dm.IsOpened(id)) { dm.OpenDoorRemotely(id); n++; } } catch { } }
            dm.SaveDoorProgress(); Status("Opened " + n + " doors");
        }
    }

    public static class TrainerHooks
    {
        public static void Apply(Harmony h)
        {
            var trickT = AccessTools.TypeByName("Trick");
            var m = trickT != null ? AccessTools.Method(typeof(TrickManager), "AddTrick", new[] { trickT }) : null;
            if (m != null) h.Patch(m, postfix: new HarmonyMethod(typeof(TrainerHooks), "Post"));
        }
        static void Post(object __0) { try { Plugin.OnTrick(__0); } catch { } }
    }

    public partial class Ui
    {
        void DrawTrainerHud()
        {
            float x = Screen.width * 0.5f, y = Screen.height * 0.5f + 70 * S;
            if (p.showBlastPredict && p.blastValid)
            {
                string s = p.blastTrick + "   ·   push " + p.blastPush.ToString("0.0", CultureInfo.InvariantCulture) + " u/s" + (p.blastPush > 0 ? "  ·  rise " + p.blastApex.ToString("0.0", CultureInfo.InvariantCulture) + " u" : "");
                var sz = Size(s, sSub); Box(new Rect(x - sz.x / 2 - 10 * S, y, sz.x + 20 * S, 24 * S), new Color(0.05f, 0.06f, 0.09f, 0.8f), round6);
                Text(new Rect(x - sz.x / 2, y + 3 * S, sz.x + 4, 20 * S), s, sSub, s.StartsWith("POGO") || s.Contains("WALL") ? Hex(0x46D18A) : Txt); y += 30 * S;
            }
            if (p.showBeat)
            {
                var am = AudioManager.Instance;
                if (am != null && Plugin.Fld<float>(am, "BeatDur") > 0f)
                {
                    float w = 260 * S, h = 14 * S, bx = x - w / 2;
                    float phase = Mathf.Repeat((Time.unscaledTime - Plugin.Fld<float>(am, "beatTimer")) / Plugin.Fld<float>(am, "BeatDur"), 1f);
                    Box(new Rect(bx, y, w, h), new Color(1f, 1f, 1f, 0.1f), round6);
                    float win = (Plugin.Fld<float>(am, "ClosingWindow") + Plugin.Fld<float>(am, "Buffer")) / Plugin.Fld<float>(am, "BeatDur"), winO = (Plugin.Fld<float>(am, "OpeningWindow") + Plugin.Fld<float>(am, "Buffer")) / Plugin.Fld<float>(am, "BeatDur");
                    Box(new Rect(bx, y, w * Mathf.Clamp01(win), h), new Color(0.27f, 0.82f, 0.54f, 0.5f), round6);
                    Box(new Rect(bx + w * (1 - Mathf.Clamp01(winO)), y, w * Mathf.Clamp01(winO), h), new Color(0.27f, 0.82f, 0.54f, 0.5f), round6);
                    Box(new Rect(bx + w * phase - 2 * S, y - 3 * S, 4 * S, h + 6 * S), Plugin.Fld<bool>(am, "InBeatWindow") ? Hex(0x46D18A) : Color.white, round6);
                    string t = Plugin.Fld<bool>(am, "InBeatWindow") ? "ON BEAT · reload now" : "beat " + (60f / Plugin.Fld<float>(am, "BeatDur")).ToString("0", CultureInfo.InvariantCulture) + " BPM";
                    var sz = Size(t, sSub); Text(new Rect(x - sz.x / 2, y + h + 4 * S, sz.x + 4, 20 * S), t, sSub, Plugin.Fld<bool>(am, "InBeatWindow") ? Hex(0x46D18A) : Sub); y += h + 30 * S;
                }
            }
            if (p.showBhop && p.pc != null)
            {
                string s = Plugin.Fld<bool>(p.pc, "grounded") ? "on ground" : "strafe " + p.strafeAngle.ToString("0", CultureInfo.InvariantCulture) + "° (best " + p.strafeOptimal.ToString("0", CultureInfo.InvariantCulture) + "°) · gain " + (p.strafeEff * 100f).ToString("0", CultureInfo.InvariantCulture) + "%";
                if (p.lastJumpFrames >= 0) s += "   ·   last jump " + p.lastJumpFrames + (p.lastJumpFrames == 1 ? " frame" : " frames") + " on ground";
                var sz = Size(s, sSub); Box(new Rect(x - sz.x / 2 - 10 * S, y, sz.x + 20 * S, 24 * S), new Color(0.05f, 0.06f, 0.09f, 0.8f), round6);
                Color c = Plugin.Fld<bool>(p.pc, "grounded") ? Sub : p.strafeEff > 0.9f ? Hex(0x46D18A) : p.strafeEff > 0.6f ? Hex(0xF2C14E) : Hex(0xE5534B);
                Text(new Rect(x - sz.x / 2, y + 3 * S, sz.x + 4, 20 * S), s, sSub, c); y += 30 * S;
            }
            if (p.showTrickFeed && Plugin.feed.Count > 0)
            {
                float fx = 22 * S, fy = Screen.height * 0.42f;
                int start = Mathf.Max(0, Plugin.feed.Count - 10);
                for (int i = start; i < Plugin.feed.Count; i++)
                {
                    var f = Plugin.feed[i]; float age = Time.unscaledTime - f.t; if (age > 12f) continue;
                    string s = f.name + "  +" + f.pts + "   (x" + f.count + ")";
                    Text(new Rect(fx, fy, 400 * S, 20 * S), s, sSub, f.name.ToLower().Contains("sync") ? Hex(0xF2C14E) : Txt); fy += 19 * S;
                }
            }
        }

        void TabTrainers()
        {
            Section("PROP FLING");
            p.showFlingArc = Switch(p.showFlingArc, "Show the flight arc and landing spot from where you're looking");
            p.flingSpeed = Slider(p.flingSpeed, 60f, 180f, "Fling speed", "0 u/s");
            Hint("Flings launch you at roughly 80–160 u/s depending on the fling; set the speed to match and line the landing ring up with where you want to go.");
            Section("BLASTS AND POGOS");
            p.showBlastPredict = Switch(p.showBlastPredict, "Show where a blast would land, its 4 u radius, the push and the trick you'd get");
            Hint("Push = 16 × (1 − distance/4) u/s. After 0.5 s in the air a blast on a floor is a Pogo (+100), on a wall a Wall (+75). A Blast Jump (+50) counts once per jump. Two blast hits within 0.1 s are a Sync (+500): 16 Syncs reach Begsplat's 121,393.");
            p.showTrickFeed = Switch(p.showTrickFeed, "Trick feed (every trick, its points and the multiplier)");
            Section("BEAT");
            p.showBeat = Switch(p.showBeat, "Beat bar: the game's own on-beat window for reloads");
            Section("BHOP");
            p.showBhop = Switch(p.showBhop, "Strafe analyser: your strafe angle vs the best angle, speed gain %, and frames on the ground before each jump");
            Hint("In the air the game ignores W while you hold A or D. Best gain comes from strafing at the angle shown; 0 frames on the ground means no friction was applied.");
            Section("PROGRESS EDITOR");
            Hint("Changes the save you're playing on. Teeth and items take effect right away; reload the level (or use a checkpoint) if something in the world doesn't update.");
            var tm = ToothManager.Instance;
            if (tm != null)
            {
                GUILayout.Label("Teeth (" + tm.ToothCount + "):", sSub);
                foreach (var d in Plugin.AllTeeth)
                {
                    bool has = tm.IsCollected(d.id); bool nv = Switch(has, d.name);
                    if (nv != has) p.SetTooth(d.id, nv);
                }
            }
            var im = InventoryManager.Instance;
            if (im != null)
            {
                GUILayout.Label("Items:", sSub);
                for (int i = 0; i < Plugin.RunItems.Length; i++)
                {
                    bool has = im.HasItem(Plugin.RunItems[i]); bool nv = Switch(has, Plugin.RunItemNames[i]);
                    if (nv != has) p.SetItem(Plugin.RunItems[i], nv);
                }
            }
            if (Button("Open every door")) p.OpenAllDoors();
        }
    }
}
