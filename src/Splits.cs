using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace SpectralMapTools
{
    // Route splits. The order lives in SpectralMapTools\splits.txt (edit it in Notepad to reorder):
    //   tooth:<game tooth ID> = <name>    done when ToothManager says that tooth ID is collected
    //   item:<item ID> = <name>           done when the item is in the inventory
    // A split is timed the moment it happens, even out of order. The best finished run is kept in pb.txt
    // and every split shows how far ahead (green) or behind (red) of it you are.
    public class RouteSplit { public string kind, id, name; public float time = -1f; public float pb = -1f; }

    public partial class Plugin
    {
        public List<RouteSplit> route = new List<RouteSplit>();
        public float pbTotal = -1f;
        static string SplitsPath { get { return Path.Combine(Bootstrap.Dir, "splits" + Suffix + ".txt"); } }
        static string PbPath { get { return Path.Combine(Bootstrap.Dir, "pb" + Suffix + ".txt"); } }

        // the route from Murphy's 19:47.7 run (4 Dec 2026): 22 teeth and the 8 items
        const string DefaultSplits =
@"# Spectral Map Tools splits, in the order of Murphy's PB (15:45.2, 8 Dec 2026). One split per line.
# When you get a new personal best, this file is rewritten in the order you collected things in that run.
# Reorder, remove or add lines in Notepad, save, then press 'Reload splits' in the Speedrun tab.
#   tooth:<game tooth ID> = <name shown>
#   item:<item ID> = <name shown>      (items: seed spectralflame slimehook sponge lichen moldmidi bezoar homunculus)
# Note: Advanced Shroom Wall and the Plasticine Membrane pickup share the tooth ID AdvancedShroomWall.
item:seed = World Seed
item:spectralflame = Spectral Flame
tooth:begsplat = Begsplat's Tooth
item:bezoar = Polluted Bezoar
item:slimehook = Slime Hook
tooth:OnMyFace = On My Face
tooth:HiddenPathSlimeShroom = Hidden Path Slime Shroom
tooth:AdvancedShroomWall = Advanced Shroom Wall
tooth:SlimeHop = Slime Hop
tooth:SpinningShrooms = Spinning Shrooms
tooth:shrinksteptomold = Shrink Step to the Mold
tooth:ShroomHouse = Shroom House
tooth:spinningspirals = Spinning Spirals
tooth:Bozot's Tooth = Bozot's Tooth
item:moldmidi = Mold Midi
tooth:CartographerFinger = Cartographer Finger
tooth:UnderTheCartographer'sHouse = Under the Cartographer's House
tooth:ShroomWallVillage = Shroom Wall Village
tooth:RomoTooth = Romo's Tooth
tooth:GoreCastleStriker = Gore Castle Striker
tooth:BluelightTemple = Bluelight Temple
tooth:ChallengeTube = Challenge Tube
tooth:GlowingSpore = Glowing Spore
tooth:BehindTheStrafePipe = Behind the Strafe Pipe
tooth:secretsporouscave = Secret Sporous Cave
tooth:InsideTheMushroom = Inside the Mushroom
item:homunculus = Tortured Homunculus
item:lichen = Lichen Branch
tooth:AdvancedWallPurifyWell = Advanced Wall (Purify Well)
item:sponge = Fungal Sponge
";

        public void LoadSplits()
        {
            route.Clear();
            try
            {
                if (!File.Exists(SplitsPath)) File.WriteAllText(SplitsPath, DefaultSplitsFor(category));
                foreach (var raw in File.ReadAllLines(SplitsPath))
                {
                    var line = raw.Trim(); if (line.Length == 0 || line.StartsWith("#")) continue;
                    int c = line.IndexOf(':'); if (c < 0) continue;
                    string kind = line.Substring(0, c).Trim().ToLowerInvariant(), rest = line.Substring(c + 1);
                    int e = rest.IndexOf('='); string id = (e >= 0 ? rest.Substring(0, e) : rest).Trim(); string nm = e >= 0 ? rest.Substring(e + 1).Trim() : id;
                    if ((kind == "tooth" || kind == "item") && id.Length > 0) route.Add(new RouteSplit { kind = kind, id = id, name = nm });
                }
            }
            catch (Exception ex) { Debug.LogError("[SMT] splits: " + ex); }
            LoadPb(); LoadGoldsAndStats();
        }

        void LoadPb()
        {
            pbTotal = -1f;
            try
            {
                if (!File.Exists(PbPath)) return;
                var map = new Dictionary<string, float>();
                foreach (var raw in File.ReadAllLines(PbPath))
                {
                    int t = raw.LastIndexOf('\t'); if (t < 0) continue;
                    float v; if (!float.TryParse(raw.Substring(t + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                    string k = raw.Substring(0, t);
                    if (k == "TOTAL") pbTotal = v; else map[k] = v;
                }
                foreach (var s in route) { float v; s.pb = map.TryGetValue(s.kind + ":" + s.id, out v) ? v : -1f; }
            }
            catch { }
        }

        void SavePb()
        {
            try
            {
                var lines = new List<string>();
                foreach (var s in route) if (s.time >= 0) lines.Add(s.kind + ":" + s.id + "\t" + s.time.ToString("0.000", CultureInfo.InvariantCulture));
                lines.Add("TOTAL\t" + igt.ToString("0.000", CultureInfo.InvariantCulture));
                File.WriteAllLines(PbPath, lines.ToArray());
                foreach (var s in route) s.pb = s.time; pbTotal = igt;
                SplitsFollowPb();
            }
            catch (Exception ex) { Debug.LogError("[SMT] pb: " + ex); }
        }

        // a new PB becomes the split order: the splits are put in the order they were collected in that run
        void SplitsFollowPb()
        {
            try
            {
                var sorted = route.Select((s, i) => new { s, i }).OrderBy(x => x.s.time < 0 ? 1 : 0).ThenBy(x => x.s.time < 0 ? x.i : x.s.time).Select(x => x.s).ToList();
                bool same = true; for (int i = 0; i < route.Count; i++) if (route[i] != sorted[i]) { same = false; break; }
                if (same) return;
                var header = File.Exists(SplitsPath) ? File.ReadAllLines(SplitsPath).TakeWhile(l => l.TrimStart().StartsWith("#") || l.Trim().Length == 0).ToList() : new List<string>();
                var lines = new List<string>(header);
                foreach (var s in sorted) lines.Add(s.kind + ":" + s.id + " = " + s.name);
                File.WriteAllLines(SplitsPath, lines.ToArray());
                route.Clear(); route.AddRange(sorted);
                Say("Splits now follow your new PB's order");
            }
            catch (Exception ex) { Debug.LogError("[SMT] splits order: " + ex); }
        }

        public void ResetRouteSplits() { foreach (var s in route) s.time = -1f; }

        bool SplitDone(RouteSplit s)
        {
            if (s.kind == "item") { int k = Array.IndexOf(RunItems, s.id); if (k >= 0) return haveItem[k]; return InventoryHas(s.id); }
            try { var tm = ToothManager.Instance; return tm != null && tm.IsCollected(s.id); } catch { return false; }
        }

        bool InventoryHas(string id)
        {
            try
            {
                var inv = fInvInstance.GetValue(null); var list = inv != null ? fInvItems.GetValue(inv) as System.Collections.IList : null;
                if (list != null) foreach (var it in list) if (it != null && (fItemId.GetValue(it) as string) == id) return true;
            }
            catch { }
            return false;
        }

        // called every frame while the timer runs
        void UpdateRouteSplits()
        {
            if (!timerRunning) return;
            for (int i = 0; i < route.Count; i++) { var s = route[i]; if (s.time < 0 && SplitDone(s)) { s.time = igt; OnSplitReached(i); } }
        }

        // the run ended: keep it as the PB if it's the fastest finished one
        void OnRunFinished()
        {
            if (pbTotal < 0 || igt < pbTotal) { float old = pbTotal; SavePb(); KeepPbPractice(); Say("New personal best · " + Fmt(igt)); PostPbToDiscord(igt, old); }
        }

        public int CurrentSplit() { for (int i = 0; i < route.Count; i++) if (route[i].time < 0) return i; return route.Count; }
    }

    public partial class Ui
    {
        void DrawRouteSplits(float x, float y, float W, float pad, int rows)
        {
            int cur = p.CurrentSplit(), n = p.route.Count;
            int start = Mathf.Clamp(cur - 2, 0, Mathf.Max(0, n - rows)), end = Mathf.Min(n, start + rows);
            for (int i = start; i < end; i++)
            {
                var s = p.route[i]; float yy = y + (i - start) * 18 * S;
                bool isCur = i == cur && p.timerRunning;
                if (isCur) Box(new Rect(x + pad - 6 * S, yy - 1 * S, W - pad * 2 + 12 * S, 18 * S), new Color(1f, 1f, 1f, 0.08f), round6);
                string label = (i + 1) + ". " + s.name;
                Color lc = s.time >= 0 ? Sub : isCur ? Hex(0xF2C14E) : Txt;
                Text(new Rect(x + pad, yy, W * 0.62f, 20 * S), label, sSub, lc);
                string right; Color rc = Txt;
                if (s.time >= 0)
                {
                    right = Plugin.Fmt(s.time);
                    if (s.pb >= 0) { float d = s.time - s.pb; right = (d <= 0 ? "-" : "+") + Plugin.Fmt(Mathf.Abs(d)) + "  " + right; rc = d <= 0 ? Hex(0x46D18A) : Hex(0xE5534B); }
                    if (p.IsGold(i)) rc = Hex(0xF2C14E);
                }
                else right = s.pb >= 0 ? Plugin.Fmt(s.pb) : "-";
                var sz = Size(right, sSub); Text(new Rect(x + W - pad - sz.x, yy, sz.x + 4 * S, 20 * S), right, sSub, s.time >= 0 ? rc : Sub);
            }
        }
    }
}
