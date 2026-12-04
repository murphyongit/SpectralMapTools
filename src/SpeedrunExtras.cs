using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SpectralMapTools
{
    // Extras for runs: LiveSplit, gold splits / sum of best, per-split reset counter, run ID, input display.
    public partial class Plugin
    {
        // ---------- LiveSplit (its TCP server, port 16834) ----------
        public bool liveSplitOn = false; public int liveSplitPort = 16834;
        public string liveSplitStatus = "off";
        readonly Queue<string> lsQueue = new Queue<string>(); readonly object lsLock = new object();
        Thread lsThread; volatile bool lsStop; float lsTimeTimer;

        void LsSend(string cmd) { if (!liveSplitOn) return; lock (lsLock) { if (lsQueue.Count < 200) lsQueue.Enqueue(cmd); } EnsureLsThread(); }
        void EnsureLsThread()
        {
            if (lsThread != null && lsThread.IsAlive) return;
            lsStop = false;
            lsThread = new Thread(() =>
            {
                TcpClient c = null; NetworkStream ns = null;
                while (!lsStop)
                {
                    try
                    {
                        if (c == null || !c.Connected)
                        {
                            try { c?.Close(); } catch { }
                            c = new TcpClient(); var ar = c.BeginConnect("127.0.0.1", liveSplitPort, null, null);
                            if (!ar.AsyncWaitHandle.WaitOne(1000) || !c.Connected) { c.Close(); c = null; liveSplitStatus = "waiting for LiveSplit (start its TCP server)"; Thread.Sleep(2000); continue; }
                            c.EndConnect(ar); ns = c.GetStream(); liveSplitStatus = "connected";
                            var init = Encoding.ASCII.GetBytes("initgametime\r\n"); ns.Write(init, 0, init.Length);
                        }
                        string cmd = null; lock (lsLock) { if (lsQueue.Count > 0) cmd = lsQueue.Dequeue(); }
                        if (cmd == null) { Thread.Sleep(15); continue; }
                        var b = Encoding.ASCII.GetBytes(cmd + "\r\n"); ns.Write(b, 0, b.Length);
                    }
                    catch { try { c?.Close(); } catch { } c = null; liveSplitStatus = "lost LiveSplit, retrying"; Thread.Sleep(1000); }
                }
                try { c?.Close(); } catch { }
            });
            lsThread.IsBackground = true; lsThread.Start();
        }
        static string LsTime(float s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}.{3:000}", (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds); }

        // hooks called by the timer code
        void LsOnStart() { LsSend("reset"); LsSend("initgametime"); LsSend("starttimer"); LsSend("pausegametime"); LsSend("setgametime 0:00:00.000"); }
        void LsOnSplit() { LsSend("setgametime " + LsTime(igt)); LsSend("split"); }
        void LsOnReset() { LsSend("reset"); }
        void LsTick() { if (!liveSplitOn || !timerRunning) return; lsTimeTimer -= Time.unscaledDeltaTime; if (lsTimeTimer <= 0f) { lsTimeTimer = 0.1f; LsSend("setgametime " + LsTime(igt)); } }

        // ---------- gold splits, sum of best, reset counter ----------
        public readonly Dictionary<string, float> golds = new Dictionary<string, float>();
        public readonly Dictionary<string, int> reachedCount = new Dictionary<string, int>();
        public int attempts;
        static string GoldsPath { get { return Path.Combine(Bootstrap.Dir, "golds" + Suffix + ".txt"); } }
        static string StatsPath { get { return Path.Combine(Bootstrap.Dir, "stats" + Suffix + ".txt"); } }
        public static string SplitKey(RouteSplit s) { return s.kind + ":" + s.id; }

        void LoadGoldsAndStats()
        {
            golds.Clear(); reachedCount.Clear(); attempts = 0;
            try
            {
                if (File.Exists(GoldsPath)) foreach (var l in File.ReadAllLines(GoldsPath)) { int t = l.LastIndexOf('\t'); float v; if (t > 0 && float.TryParse(l.Substring(t + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) golds[l.Substring(0, t)] = v; }
                if (File.Exists(StatsPath)) foreach (var l in File.ReadAllLines(StatsPath)) { int t = l.LastIndexOf('\t'); int v; if (t > 0 && int.TryParse(l.Substring(t + 1), out v)) { var k = l.Substring(0, t); if (k == "ATTEMPTS") attempts = v; else reachedCount[k] = v; } }
            }
            catch { }
        }
        void SaveGolds() { try { File.WriteAllLines(GoldsPath, golds.Select(kv => kv.Key + "\t" + kv.Value.ToString("0.000", CultureInfo.InvariantCulture)).ToArray()); } catch { } }
        void SaveStats() { try { var l = new List<string> { "ATTEMPTS\t" + attempts }; l.AddRange(reachedCount.Select(kv => kv.Key + "\t" + kv.Value)); File.WriteAllLines(StatsPath, l.ToArray()); } catch { } }

        // the time since the split before it in the route (only when that one is done)
        public float SegmentTime(int i)
        {
            if (i < 0 || i >= route.Count || route[i].time < 0) return -1f;
            if (i == 0) return route[i].time;
            return route[i - 1].time >= 0 ? route[i].time - route[i - 1].time : -1f;
        }
        public float SumOfBest()
        {
            if (route.Count == 0) return -1f; float s = 0;
            foreach (var r in route) { float g; if (!golds.TryGetValue(SplitKey(r), out g)) return -1f; s += g; }
            return s;
        }
        public bool IsGold(int i) { float seg = SegmentTime(i); float g; return seg >= 0 && golds.TryGetValue(SplitKey(route[i]), out g) && seg <= g + 0.0005f; }

        // a split just happened (called once per split)
        void OnSplitReached(int i)
        {
            var k = SplitKey(route[i]);
            int c; reachedCount.TryGetValue(k, out c); reachedCount[k] = c + 1; SaveStats();
            try { ReplayOnSplit(i); } catch { }
            float seg = SegmentTime(i); float g;
            if (seg >= 0 && (!golds.TryGetValue(k, out g) || seg < g)) { golds[k] = seg; SaveGolds(); }
            if (liveSplitOn) LsOnSplit();
            try { OnSplitSnapshot(i); } catch (Exception e) { Bootstrap.Log("snapshot: " + e.Message); }
        }
        void OnAttemptStarted() { attempts++; SaveStats(); ClearLatestSegments(); }

        // ---------- run ID ----------
        public string runId = "";
        void NewRunId() { var g = Guid.NewGuid().ToString("N").ToUpperInvariant(); runId = g.Substring(0, 3) + "-" + g.Substring(3, 3); }

        // ---------- extras allowed on screen during a run ----------
        public bool runShowInputs = false, runShowCombo = false;
        public string ExtrasList()
        {
            var l = new List<string>();
            if (runShowInputs) l.Add("input display"); if (runShowCombo) l.Add("Begsplat combo total"); if (liveSplitOn) l.Add("splits sent to LiveSplit");
            return l.Count == 0 ? "none" : string.Join(", ", l.ToArray());
        }
    }

    public partial class Ui
    {
        void DrawInputDisplay()
        {
            var kb = Keyboard.current; var ms = Mouse.current; if (kb == null) return;
            DrawInputKeys(kb.wKey.isPressed, kb.aKey.isPressed, kb.sKey.isPressed, kb.dKey.isPressed, kb.spaceKey.isPressed,
                ms != null && ms.leftButton.isPressed, ms != null && ms.rightButton.isPressed, kb.escapeKey.isPressed || Time.timeScale == 0f, 0f);
        }

        void DrawInputKeys(bool w, bool a, bool s, bool d, bool jump, bool lmb, bool rmb, bool esc, float lift)
        {
            float k = 34 * S, gap = 4 * S, x0 = 22 * S, y0 = Screen.height - 22 * S - k * 2 - gap - 30 * S - lift;
            Color on = Hex(0x46D18A), off = new Color(0.05f, 0.06f, 0.09f, 0.7f);
            System.Action<float, float, float, string, bool> key = (x, y, w, t, pressed) =>
            {
                Box(new Rect(x, y, w, k), pressed ? on : off, round6);
                var sz = Size(t, sSub); Text(new Rect(x + (w - sz.x) / 2, y + (k - sz.y) / 2, sz.x + 4, sz.y + 2), t, sSub, pressed ? Color.black : Txt);
            };
            key(x0 + k + gap, y0, k, "W", w);
            key(x0, y0 + k + gap, k, "A", a);
            key(x0 + k + gap, y0 + k + gap, k, "S", s);
            key(x0 + (k + gap) * 2, y0 + k + gap, k, "D", d);
            key(x0, y0 + (k + gap) * 2, k * 3 + gap * 2, "JUMP", jump);
            key(x0 + (k + gap) * 3 + gap * 2, y0 + k + gap, k * 1.3f, "LMB", lmb);
            key(x0 + (k + gap) * 3 + gap * 2 + k * 1.3f + gap, y0 + k + gap, k * 1.3f, "RMB", rmb);
            key(x0 + (k + gap) * 3 + gap * 2, y0, k * 1.3f, "ESC", esc);
        }
    }
}
