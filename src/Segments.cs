using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpectralMapTools
{
    // Segment practice points. During a timed run the mod saves the full game state (save files, position, speed, view,
    // meter, health, timer, and loose physics props like TVs and blocks) at:
    //   - every split
    //   - every Fungal Shrine you walk through (saved as you leave it, so an activated shrine is included)
    //   - every hard part listed in segments.txt (prop flings, the sky climb...) the moment you reach its start
    // The Segments tab lists them in route order: from your PB, your latest run, a shared pack, and your own marks.
    public partial class Plugin
    {
        static string SegFile { get { return Path.Combine(Bootstrap.Dir, "segments.txt"); } }
        const string DefaultSegments =
@"# Hard parts: the mod saves a practice point the first time you get within the radius during a run.
# One per line:  name | x y z | radius      (your position is in the HUD's coordinates; # starts a comment)
Prop fling to On My Face | 37.11 -291.53 -221.38 | 5
Prop fling to Slime Hop | 23.40 -283.90 -191.20 | 5
Prop fling to Spinning Shrooms | -80.66 -168.77 -252.70 | 5
Sky climb to Advanced Wall | 21.91 -248.76 -280.36 | 6
";
        class HardPart { public string name; public Vector3 p; public float r; }
        List<HardPart> hardParts;
        readonly HashSet<string> segDone = new HashSet<string>();
        Component[] shrines; float shrineScan; string nearShrine;

        void LoadHardParts()
        {
            hardParts = new List<HardPart>();
            try
            {
                if (!File.Exists(SegFile)) File.WriteAllText(SegFile, DefaultSegments);
                foreach (var raw in File.ReadAllLines(SegFile))
                {
                    var l = raw.Trim(); if (l.Length == 0 || l[0] == '#') continue;
                    var a = l.Split('|'); if (a.Length < 2) continue;
                    var xyz = a[1].Trim().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                    if (xyz.Length < 3) continue;
                    hardParts.Add(new HardPart { name = a[0].Trim(), p = new Vector3(float.Parse(xyz[0], PIC), float.Parse(xyz[1], PIC), float.Parse(xyz[2], PIC)), r = a.Length > 2 ? float.Parse(a[2].Trim(), PIC) : 5f });
                }
            }
            catch (Exception e) { Bootstrap.Log("segments.txt: " + e.Message); }
        }

        // a new attempt: forget last run's points
        void ClearLatestSegments()
        {
            segDone.Clear(); nearShrine = null;
            try { var d = Path.Combine(PracticeDir, "latest"); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
        }

        // called every frame
        void UpdateSegmentCapture()
        {
            if (!timerRunning || timerFinished || pc == null || Loading() || !InGame() || pendingState != null) return;
            if (hardParts == null) LoadHardParts();
            var pos = pc.transform.position;
            foreach (var h in hardParts)
                if (!segDone.Contains("h:" + h.name) && (pos - h.p).sqrMagnitude < h.r * h.r)
                { segDone.Add("h:" + h.name); SaveSegment("latest", "Hard part", h.name); }

            shrineScan -= Time.unscaledDeltaTime;
            if (shrines == null || shrineScan <= 0f)
            {
                shrineScan = 3f;
                try { shrines = UnityEngine.Object.FindObjectsByType<Checkpoint>(FindObjectsSortMode.None); } catch { shrines = new Component[0]; }
            }
            string inside = null; Component insideC = null;
            foreach (var c in shrines)
            {
                if (c == null) continue;
                if ((c.transform.position - pos).sqrMagnitude < 25f) { inside = ShrineKey(c); insideC = c; break; }
            }
            // saved as you walk away, so a shrine you just activated counts as your checkpoint
            if (nearShrine != null && inside != nearShrine && !segDone.Contains(nearShrine))
            {
                segDone.Add(nearShrine);
                int cur = CurrentSplit();
                SaveSegment("latest", "Shrine", "Fungal Shrine" + (cur < route.Count ? " · before " + route[cur].name : ""));
            }
            nearShrine = inside;
        }
        static string ShrineKey(Component c) { var p = c.transform.position; return string.Format(PIC, "s:{0:0}/{1:0}/{2:0}", p.x, p.y, p.z); }

        // writes a practice point (folders are named by in-game time so they sort in route order)
        public string SaveSegment(string which, string kind, string label)
        {
            if (pc == null) return null;
            try
            {
                ResolveSpeedrun();
                int slot = (int)fCurSlot.GetValue(null);
                string src = (string)mGetSlotPath.Invoke(null, new object[] { slot });
                string stamp = which == "custom" ? DateTime.Now.ToString("yyyyMMdd_HHmmss") : igt.ToString("00000.000", PIC);
                string dir = Path.Combine(PracticeDir, which, stamp + "_" + Safe(kind));
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                foreach (var f in Directory.GetFiles(src, "*.json")) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true);
                var v = pc.rb != null ? pc.rb.linearVelocity : Vector3.zero; var pos = pc.transform.position;
                var lines = new List<string>
                {
                    "split\t" + kind + "\t" + label,
                    "kind\t" + kind,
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
                File.WriteAllLines(Path.Combine(dir, "bodies.txt"), CaptureBodies(pos).ToArray());
                return dir;
            }
            catch (Exception e) { Bootstrap.Log("segment: " + e.Message); return null; }
        }
        static string Safe(string s) { var sb = new StringBuilder(); foreach (var c in s) sb.Append(char.IsLetterOrDigit(c) ? c : '-'); return sb.ToString(); }

        // loose physics objects near you (TVs, blocks...): a reload would put them back at their start, which breaks prop flings
        List<string> CaptureBodies(Vector3 around)
        {
            var l = new List<string>();
            foreach (var rb in UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
            {
                if (rb == null || rb.isKinematic || (pc != null && rb.transform.IsChildOf(pc.transform))) continue;
                if ((rb.position - around).sqrMagnitude > 60f * 60f) continue;
                var p = rb.position; var q = rb.rotation;
                l.Add(string.Format(PIC, "{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\t{7}", PathOf(rb.transform), p.x, p.y, p.z, q.x, q.y, q.z, q.w));
            }
            return l;
        }
        static string PathOf(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return "/" + s; }

        void RestoreBodies(string stateFile)
        {
            var f = Path.Combine(Path.GetDirectoryName(stateFile), "bodies.txt"); if (!File.Exists(f)) return;
            int moved = 0;
            foreach (var line in File.ReadAllLines(f))
            {
                var a = line.Split('\t'); if (a.Length < 8) continue;
                var go = GameObject.Find(a[0]); if (go == null) continue;
                var rb = go.GetComponent<Rigidbody>();
                var p = new Vector3(float.Parse(a[1], PIC), float.Parse(a[2], PIC), float.Parse(a[3], PIC));
                var q = new Quaternion(float.Parse(a[4], PIC), float.Parse(a[5], PIC), float.Parse(a[6], PIC), float.Parse(a[7], PIC));
                go.transform.SetPositionAndRotation(p, q);
                if (rb != null) { rb.position = p; rb.rotation = q; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                moved++;
            }
            if (moved > 0) Bootstrap.Log("segment: put back " + moved + " props");
        }

        public void DeleteSegment(string dir) { try { Directory.Delete(dir, true); } catch { } }
        public void OpenPracticeFolder(string which)
        {
            var d = Path.Combine(PracticeDir, which); Directory.CreateDirectory(d);
            try { Application.OpenURL("file:///" + d.Replace('\\', '/')); } catch { }
        }
        public void ReloadHardParts() { LoadHardParts(); Say("segments.txt reloaded · " + hardParts.Count + " hard parts"); }
        public int HardPartCount { get { if (hardParts == null) LoadHardParts(); return hardParts.Count; } }
    }

    public partial class Ui
    {
        static readonly string[] segSources = { "pb", "latest", "pack", "custom" };
        static readonly string[] segTitles = { "YOUR PERSONAL BEST", "YOUR LATEST RUN", "SHARED PACK", "YOUR OWN POINTS" };
        int segSource;

        void TabSegments()
        {
            Section("PRACTISE A SEGMENT");
            Hint("Load a point to play from there exactly as it was mid-run: teeth, items, doors, dialogue, journal, checkpoint, position, speed, view, meter, health and the props around you. The timer and splits carry on from that point and start when you move. Loading replaces the progress in the save slot you're on, so use a slot you don't mind.");
            if (p.speedrunMode) { Hint("Leave speedrun mode first (Speedrun menu → Leave speedrun mode)."); return; }

            GUILayout.BeginHorizontal();
            for (int i = 0; i < segSources.Length; i++) if (Button((segSource == i ? "● " : "") + new[] { "PB", "Latest run", "Shared pack", "My points" }[i], segSource == i)) segSource = i;
            GUILayout.EndHorizontal();

            string which = segSources[segSource];
            Section(segTitles[segSource]);
            var list = p.SnapshotList(which);
            if (list.Count == 0)
            {
                Hint(which == "pb" ? "Finish a run in speedrun mode (F11 twice): its points become your PB set."
                   : which == "latest" ? "Do a run in speedrun mode (F11 twice). Points are saved at every split, every Fungal Shrine and every hard part."
                   : which == "pack" ? "Get a segment pack from the Discord's #resources channel, unzip it, and put its folders in SpectralMapTools\\practice\\pack (button below opens the folder)."
                   : "Press 'Save a point here' below while practising.");
            }
            foreach (var e in list)
            {
                string kind = KindOf(e[0]);
                GUILayout.BeginHorizontal();
                Color c = kind == "Shrine" ? Hex(0x6FCF97) : kind == "Hard part" ? Hex(0xF2994A) : kind == "Mark" ? Hex(0xBB86FC) : Sub;
                var old = GUI.color; GUI.color = c;
                GUILayout.Label((kind == "Split" || kind == "" ? "◆ " : kind == "Shrine" ? "⌂ " : kind == "Hard part" ? "▲ " : "★ ") + e[1] + "   " + Plugin.Fmt(float.Parse(e[2], CultureInfo.InvariantCulture)), sSub);
                GUI.color = old;
                if (Button("Load", false, 70 * S)) p.LoadSnapshot(e[0]);
                if (which == "custom" && Button("Delete", false, 70 * S)) p.DeleteSegment(e[0]);
                GUILayout.EndHorizontal();
            }
            Hint("◆ split   ⌂ Fungal Shrine (Q brings you back here)   ▲ hard part   ★ your own point");

            Section("YOUR OWN POINTS");
            GUILayout.BeginHorizontal();
            if (Button("Save a point here", true)) { var d = p.SaveSegment("custom", "Mark", "My point · " + DateTime.Now.ToString("MMM d HH:mm")); Say(d != null ? "Point saved (My points)" : "Couldn't save the point"); }
            GUILayout.EndHorizontal();
            Hint("Saves where you are right now, with your progress, speed and the props around you.");

            Section("HARD PARTS");
            Hint("During a run a point is saved right before each hard part listed in SpectralMapTools\\segments.txt (" + p.HardPartCount + " now: the three prop flings and the sky climb). Add your own: stand at the start of the tricky bit, read your position from the HUD, and add a line  name | x y z | radius  with Notepad.");
            GUILayout.BeginHorizontal();
            if (Button("Reload segments.txt")) p.ReloadHardParts();
            GUILayout.EndHorizontal();

            Section("SHARING");
            Hint("To share your PB points (for #resources): open the practice folder, right-click the 'pb' folder → Send to → Compressed (zipped) folder, and upload the zip. Others unzip it into their practice\\pack folder.");
            GUILayout.BeginHorizontal();
            if (Button("Open practice folder")) p.OpenPracticeFolder("");
            if (Button("Open pack folder")) p.OpenPracticeFolder("pack");
            GUILayout.EndHorizontal();
        }

        static string KindOf(string dir)
        {
            try { var k = File.ReadAllLines(Path.Combine(dir, "state.txt")).FirstOrDefault(l => l.StartsWith("kind\t")); return k != null ? k.Split('\t')[1] : "Split"; }
            catch { return ""; }
        }
        void Say(string s) { p.Say(s); }
    }
}
