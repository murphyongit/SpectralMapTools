using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpectralMapTools
{
    // Practice tools: a full progress snapshot at every split (save files + position, speed, view, meter, health and the
    // split times so far) that can be loaded to practise any segment as it was mid-run; a ghost of your PB; the route in 3D.
    public partial class Plugin
    {
        static readonly CultureInfo PIC = CultureInfo.InvariantCulture;
        static string PracticeDir { get { return Path.Combine(Bootstrap.Dir, "practice"); } }

        // ---------- snapshots ----------
        void OnSplitSnapshot(int i)
        {
            if (pc == null) return;
            ResolveSpeedrun();
            int slot = (int)fCurSlot.GetValue(null);
            string src = (string)mGetSlotPath.Invoke(null, new object[] { slot });
            string dir = Path.Combine(PracticeDir, "latest", (i + 1).ToString("00"));
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
            var v = pc.rb != null ? pc.rb.linearVelocity : Vector3.zero; var pos = pc.transform.position;
            var lines = new List<string>
            {
                "split\t" + (i + 1) + "\t" + route[i].name,
                "scene\t" + SceneManager.GetActiveScene().name,
                string.Format(PIC, "pos\t{0}\t{1}\t{2}", pos.x, pos.y, pos.z),
                string.Format(PIC, "vel\t{0}\t{1}\t{2}", v.x, v.y, v.z),
                string.Format(PIC, "view\t{0}\t{1}", fYaw(pc), fPitch(pc)),
                string.Format(PIC, "meter\t{0}", mm != null ? mm.magicPoints : -1f),
                string.Format(PIC, "hp\t{0}", hp != null ? hp.currentHP : -1f),
                string.Format(PIC, "igt\t{0}\t{1}", igt, rta),
            };
            for (int k = 0; k < route.Count; k++) if (route[k].time >= 0) lines.Add("done\t" + SplitKey(route[k]) + "\t" + route[k].time.ToString("0.000", PIC));
            File.WriteAllLines(Path.Combine(dir, "state.txt"), lines.ToArray());
        }

        // when a run becomes the PB, its snapshots and path become the PB ones
        void KeepPbPractice()
        {
            try
            {
                string latest = Path.Combine(PracticeDir, "latest"), pb = Path.Combine(PracticeDir, "pb");
                if (Directory.Exists(latest)) { if (Directory.Exists(pb)) Directory.Delete(pb, true); CopyDir(latest, pb); }
                if (!string.IsNullOrEmpty(runPathPath) && File.Exists(runPathPath)) { File.Copy(runPathPath, Path.Combine(PracticeDir, "pb_path.csv"), true); ghostLoaded = false; }
            }
            catch (Exception e) { Bootstrap.Log("pb practice: " + e.Message); }
        }
        static void CopyDir(string a, string b)
        {
            Directory.CreateDirectory(b);
            foreach (var f in Directory.GetFiles(a)) File.Copy(f, Path.Combine(b, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(a)) CopyDir(d, Path.Combine(b, Path.GetFileName(d)));
        }

        public List<string[]> SnapshotList(string which)
        {
            var l = new List<string[]>(); var root = Path.Combine(PracticeDir, which);
            if (!Directory.Exists(root)) return l;
            foreach (var d in Directory.GetDirectories(root).OrderBy(x => x))
            {
                var st = Path.Combine(d, "state.txt"); if (!File.Exists(st)) continue;
                var first = File.ReadAllLines(st).FirstOrDefault(x => x.StartsWith("split\t"));
                var igtL = File.ReadAllLines(st).FirstOrDefault(x => x.StartsWith("igt\t"));
                var parts = first != null ? first.Split('\t') : new[] { "", "?", Path.GetFileName(d) };
                l.Add(new[] { d, parts.Length > 2 ? parts[2] : "?", igtL != null ? igtL.Split('\t')[1] : "0" });
            }
            return l;
        }

        // load a snapshot: progress files into the current slot, reload the level, then put the player back exactly
        string pendingState; float pendingTimer;
        public void LoadSnapshot(string dir)
        {
            if (speedrunMode) { Say("Leave speedrun mode first"); return; }
            try
            {
                ResolveSpeedrun();
                int slot = (int)fCurSlot.GetValue(null);
                string dst = (string)mGetSlotPath.Invoke(null, new object[] { slot });
                foreach (var f in ProgressFiles) { var p = Path.Combine(dst, f); if (File.Exists(p)) File.Delete(p); }
                foreach (var f in Directory.GetFiles(dir)) { var n = Path.GetFileName(f); if (n != "state.txt" && n != "Character.json" && n != "Save.json") File.Copy(f, Path.Combine(dst, n), true); }
                try { ClearTvs(); } catch { }
                mOnSaveChange.Invoke(null, null);
                var lm = fLmInstance.GetValue(null);
                if (lm != null) mLoadScene.Invoke(lm, new object[] { SceneManager.GetActiveScene().name }); else SceneManager.LoadScene(SceneManager.GetActiveScene().name);
                pendingState = Path.Combine(dir, "state.txt"); pendingTimer = 20f;
                Say("Loading segment practice…");
            }
            catch (Exception e) { Say("Couldn't load: " + e.Message); }
        }

        void UpdatePendingSnapshot()
        {
            if (pendingState == null) return;
            pendingTimer -= Time.unscaledDeltaTime;
            if (pendingTimer <= 0f) { pendingState = null; return; }
            if (Loading() || pc == null || !InGame()) return;
            try
            {
                var map = File.ReadAllLines(pendingState).Select(l => l.Split('\t')).GroupBy(a => a[0]).ToDictionary(g => g.Key, g => g.ToList());
                Func<string[], int, float> F = (a, k) => float.Parse(a[k], PIC);
                var pos = map["pos"][0]; var vel = map["vel"][0]; var view = map["view"][0];
                pc.transform.position = new Vector3(F(pos, 1), F(pos, 2), F(pos, 3));
                var v = new Vector3(F(vel, 1), F(vel, 2), F(vel, 3));
                if (pc.rb != null) pc.rb.linearVelocity = v; pc.playerVelocity = v;
                fYaw(pc) = F(view, 1); fPitch(pc) = F(view, 2);
                float meter = F(map["meter"][0], 1); if (mm != null && meter >= 0) mm.magicPoints = meter;
                float h = F(map["hp"][0], 1); if (hp != null && h > 0) hp.currentHP = h;
                // timer and splits continue from this split
                ResetTimer();
                var ig = map["igt"][0]; igt = F(ig, 1); rta = F(ig, 2);
                if (map.ContainsKey("done")) foreach (var d in map["done"]) { var s = route.FirstOrDefault(r => SplitKey(r) == d[1]); if (s != null) s.time = float.Parse(d[2], PIC); }
                lastTeeth = -1; lastItems = -1;
                timerArmed = true;
                Say("Segment practice from split " + map["split"][0][1] + " · " + map["split"][0][2] + " · timer starts when you move");
            }
            catch (Exception e) { Say("Snapshot couldn't be applied: " + e.Message); }
            pendingState = null;
        }

        // ---------- PB ghost ----------
        public bool showGhost = true;
        bool ghostLoaded; readonly List<float> gT = new List<float>(); readonly List<Vector3> gP = new List<Vector3>();
        void LoadGhost()
        {
            ghostLoaded = true; gT.Clear(); gP.Clear();
            var f = Path.Combine(PracticeDir, "pb_path.csv"); if (!File.Exists(f)) return;
            foreach (var l in File.ReadAllLines(f).Skip(1))
            {
                var a = l.Split(','); if (a.Length < 5) continue;
                float t, x, y, z;
                if (float.TryParse(a[1], NumberStyles.Float, PIC, out t) && float.TryParse(a[2], NumberStyles.Float, PIC, out x) && float.TryParse(a[3], NumberStyles.Float, PIC, out y) && float.TryParse(a[4], NumberStyles.Float, PIC, out z))
                { if (gT.Count > 0 && t < gT[gT.Count - 1]) continue; gT.Add(t); gP.Add(new Vector3(x, y, z)); }
            }
        }
        public bool GhostAt(float t, out Vector3 p)
        {
            p = Vector3.zero; if (!ghostLoaded) LoadGhost(); if (gT.Count < 2) return false;
            int lo = 0, hi = gT.Count - 1; if (t <= gT[0]) { p = gP[0]; return true; } if (t >= gT[hi]) { p = gP[hi]; return true; }
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (gT[mid] <= t) lo = mid; else hi = mid; }
            float f = (t - gT[lo]) / Mathf.Max(1e-4f, gT[hi] - gT[lo]);
            if (Vector3.Distance(gP[lo], gP[hi]) > 25f) { p = f < 0.5f ? gP[lo] : gP[hi]; return true; }   // teleports
            p = Vector3.Lerp(gP[lo], gP[hi], f); return true;
        }
        public bool HasGhost { get { if (!ghostLoaded) LoadGhost(); return gT.Count > 1; } }

        // ---------- route line ----------
        public bool showRouteLine = false;
        class RoutePiece { public string kind; public List<Vector3> pts = new List<Vector3>(); }
        readonly List<RoutePiece> routePieces = new List<RoutePiece>();
        readonly List<KeyValuePair<string, Vector3>> routeStops = new List<KeyValuePair<string, Vector3>>();
        bool routeLoaded;
        void LoadRouteLine()
        {
            routeLoaded = true; routePieces.Clear(); routeStops.Clear();
            var f = Path.Combine(Bootstrap.Dir, "routeline.txt"); if (!File.Exists(f)) return;
            RoutePiece cur = null;
            foreach (var l in File.ReadAllLines(f))
            {
                if (l.StartsWith("T ")) { cur = new RoutePiece { kind = l.Substring(2).Trim() }; routePieces.Add(cur); }
                else if (l.StartsWith("P ") && cur != null) { var a = l.Substring(2).Split(' '); cur.pts.Add(new Vector3(float.Parse(a[0], PIC), float.Parse(a[1], PIC), float.Parse(a[2], PIC))); }
                else if (l.StartsWith("S ")) { int bar = l.IndexOf('|'); var a = l.Substring(2, bar - 2).Split(' '); routeStops.Add(new KeyValuePair<string, Vector3>(l.Substring(bar + 1), new Vector3(float.Parse(a[0], PIC), float.Parse(a[1], PIC), float.Parse(a[2], PIC)))); }
            }
        }

        // drawn from BuildWorld (never in speedrun mode)
        void DrawPracticeWorld(Camera cam)
        {
            Vector3 cp = cam.transform.position;
            if (showRouteLine)
            {
                if (!routeLoaded) LoadRouteLine();
                foreach (var rp in routePieces)
                {
                    Color c = rp.kind == "fling" ? new Color(1f, 0.55f, 0.2f) : rp.kind == "tp" ? new Color(0.7f, 0.5f, 1f) : new Color(0.3f, 0.85f, 1f);
                    for (int k = 0; k + 1 < rp.pts.Count; k++)
                    {
                        var a = rp.pts[k]; var b = rp.pts[k + 1];
                        if ((a - cp).sqrMagnitude > drawDistance * drawDistance * 4 && (b - cp).sqrMagnitude > drawDistance * drawDistance * 4) continue;
                        if (rp.kind == "tp" && (a - b).magnitude > 60f) continue;
                        world.Line(a, b, c, 1.6f);
                    }
                }
                // the next stop: the first split not done yet, matched to the route's stop names
                string next = null; int ci = CurrentSplit(); if (ci < route.Count) next = route[ci].name;
                for (int k = 0; k < routeStops.Count; k++)
                {
                    var s = routeStops[k]; bool isNext = next != null && s.Key.IndexOf(next, StringComparison.OrdinalIgnoreCase) >= 0;
                    float d = (s.Value - cp).magnitude; if (d > drawDistance * 3 && !isNext) continue;
                    Color c = isNext ? new Color(1f, 0.85f, 0.2f) : new Color(0.3f, 0.85f, 1f);
                    world.Circle(s.Value, Vector3.right, Vector3.forward, isNext ? 2.5f : 1.2f, c, isNext ? 2.5f : 1.5f);
                    labels.Add(new Label { p = s.Value + Vector3.up * 2.5f, title = (k + 1) + ". " + s.Key, detail = isNext ? "next" : null, c = c, dist = isNext ? 0f : d, inside = false, always = isNext });
                }
            }
            if (showGhost && (timerRunning || timerFinished) && HasGhost)
            {
                Vector3 gp; if (GhostAt(igt, out gp))
                {
                    Color gc = new Color(1f, 1f, 1f, 0.9f);
                    world.Circle(gp + Vector3.up * 0.1f, Vector3.right, Vector3.forward, 0.6f, gc, 2f);
                    world.Circle(gp + Vector3.up * 1f, Vector3.right, Vector3.up, 1f, gc, 2f);
                    world.Circle(gp + Vector3.up * 1f, Vector3.forward, Vector3.up, 1f, gc, 2f);
                    var me = pc != null ? pc.transform.position : gp;
                    labels.Add(new Label { p = gp + Vector3.up * 2.6f, title = "PB ghost", detail = (me - gp).magnitude.ToString("0", PIC) + " u away", c = gc, dist = 0f, inside = false, always = true });
                }
            }
        }
    }
}
