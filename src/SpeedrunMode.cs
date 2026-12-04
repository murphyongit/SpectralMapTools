using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpectralMapTools
{
    // Speedrun mode: entered by starting a new run (F11 twice). While it's on:
    //  - every cheat is forced off and every other key of the tool is ignored (only F11 = restart, F1 = leave the mode)
    //  - nothing is drawn but the timer/splits window (with teeth and items) and your speed in the middle of the screen
    //  - the in-game timer only runs in the actual game: not in the main menu, loading screens or the pause menu
    //  - a record of the run is written to SpectralMapTools\runs\ (a summary moderators can check, plus your path)
    public partial class Plugin
    {
        public const string ModVersion = "1.10.1";
        // SHA-256 of the demo's own Assembly-CSharp.dll (the game's code), so the record can show the game files are untouched
        const string VanillaGameHash = "03e6b68a95c00cc2a8364e6146e025a9d86b37bea2995508a1baf6fb2dca3654";

        public bool speedrunMode;
        public readonly List<string> violations = new List<string>();
        public string gameFilesNote = "", otherModsNote = "";
        public bool gameFilesOk, noOtherMods;
        public float pausedTime, loadTime, menuTime, topSpeed, distance;
        public int pauses, quits, reloads;
        bool wasPaused, wasInGame, wasLoading; Vector3 lastPos; bool haveLastPos;
        string runStamp, runSummaryPath, runPathPath; StreamWriter pathOut; float pathTimer, flushTimer;
        int splitsLogged;

        public bool InGame()
        {
            var s = SceneManager.GetActiveScene().name;
            return s != "MainMenu" && pc != null && pc.isActiveAndEnabled;
        }

        public void EnterSpeedrunMode(int slot)
        {
            // every cheat off
            if (Noclip) SetNoclip(false);
            InfMeter = God = NoKill = false;
            if (Mathf.Abs(timeScale - 1f) > 0.001f) { timeScale = 1f; if (Time.timeScale != 0f) Time.timeScale = 1f; }
            if (showMenu) SetMenu(false);
            speedrunMode = true;
            violations.Clear(); pausedTime = loadTime = menuTime = topSpeed = distance = 0f; pauses = quits = reloads = 0; haveLastPos = false; splitsLogged = 0;
            NewRunId();
            CheckIntegrity();
            OpenRunRecord(slot);
        }

        public void LeaveSpeedrunMode()
        {
            if (!speedrunMode) return;
            if (timerRunning) { timerRunning = false; Note("left speedrun mode before the end; run not finished"); }
            WriteRunSummary("left speedrun mode");
            ClosePath();
            speedrunMode = false; SetMenu(false);
            Say("Speedrun mode off · the tool's features are back");
        }

        void Note(string s) { violations.Add(Fmt(igt) + "  " + s); }

        // the game's code file against the demo's, and anything else loaded into the game besides this tool
        void CheckIntegrity()
        {
            try
            {
                var f = Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll");
                string h;
                using (var sha = SHA256.Create()) using (var fs = File.OpenRead(f)) h = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                gameFilesOk = h == VanillaGameHash;
                gameFilesNote = (gameFilesOk ? "game code matches the demo (Assembly-CSharp.dll SHA-256 " : "game code differs from the known demo build (updated or modified), SHA-256 ") + h.Substring(0, 16) + "…";
            }
            catch (Exception e) { gameFilesOk = false; gameFilesNote = "could not check the game files: " + e.Message; }
            try
            {
                string managed = Path.GetFullPath(Path.Combine(Application.dataPath, "Managed")).ToLowerInvariant();
                string ours = Path.GetFullPath(Bootstrap.Dir).ToLowerInvariant();
                var other = new List<string>();
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string loc = ""; try { loc = a.IsDynamic ? "" : a.Location; } catch { }
                    if (string.IsNullOrEmpty(loc)) continue;
                    var full = Path.GetFullPath(loc).ToLowerInvariant();
                    if (full.StartsWith(managed) || full.StartsWith(ours)) continue;
                    if (full.Contains(Path.Combine("monobleedingedge", "lib").ToLowerInvariant()) || full.Contains("monobleedingedge")) continue;
                    other.Add(Path.GetFileName(loc));
                }
                // patches on the game's code from anyone but this tool
                foreach (var m in Harmony.GetAllPatchedMethods())
                {
                    var info = Harmony.GetPatchInfo(m); if (info == null) continue;
                    foreach (var o in info.Owners) if (o != Bootstrap.HarmonyId) other.Add("patch by " + o + " on " + m.DeclaringType?.Name + "." + m.Name);
                }
                noOtherMods = other.Count == 0;
                otherModsNote = noOtherMods ? "no other mods loaded" : "other code loaded: " + string.Join(", ", other.Distinct().ToArray());
            }
            catch (Exception e) { noOtherMods = false; otherModsNote = "could not check for other mods: " + e.Message; }
        }

        public bool RunVerified { get { return speedrunMode && gameFilesOk && noOtherMods && violations.Count == 0; } }

        // called every frame from UpdateSpeedrun while speedrun mode is on
        void SpeedrunModeTick(bool loading, bool paused, bool inGame)
        {
            // cheats stay off no matter what
            if (Noclip) { SetNoclip(false); if (timerRunning) Note("noclip was switched on (forced off)"); }
            if (InfMeter || God || NoKill) { if (timerRunning) Note("a cheat was switched on (forced off)"); InfMeter = God = NoKill = false; }
            if (Time.timeScale != 0f && Mathf.Abs(Time.timeScale - 1f) > 0.001f) { if (timerRunning) Note("game speed was " + Time.timeScale.ToString("0.00", CultureInfo.InvariantCulture) + "x (reset to 1x)"); Time.timeScale = 1f; timeScale = 1f; }
            if (!timerRunning) { wasPaused = paused; wasInGame = inGame; wasLoading = loading; return; }

            float dt = Time.unscaledDeltaTime;
            if (paused && inGame) pausedTime += dt;
            if (loading) loadTime += dt;
            if (!inGame && !loading) menuTime += dt;
            if (paused && !wasPaused && inGame) { pauses++; PathEvent("pause"); }
            if (!paused && wasPaused && inGame) PathEvent("unpause");
            if (wasInGame && !inGame && SceneManager.GetActiveScene().name == "MainMenu") { quits++; PathEvent("quit to menu"); }
            if (!wasLoading && loading) { if (SceneManager.GetActiveScene().name != "MainMenu" && wasInGame) reloads++; PathEvent("loading"); }
            wasPaused = paused; wasInGame = inGame; wasLoading = loading;

            if (inGame && pc != null && !loading)
            {
                var pos = pc.transform.position;
                var v = pc.rb != null ? pc.rb.linearVelocity : Vector3.zero; float hs = new Vector2(v.x, v.z).magnitude;
                if (hs > topSpeed) topSpeed = hs;
                if (haveLastPos) { float d = Vector3.Distance(pos, lastPos); if (d < 30f) distance += d; }
                lastPos = pos; haveLastPos = true;
                pathTimer -= dt;
                if (pathTimer <= 0f && pathOut != null)
                {
                    pathTimer = 0.1f;
                    pathOut.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:0.000},{1:0.000},{2:0.00},{3:0.00},{4:0.00},{5:0.00},", rta, igt, pos.x, pos.y, pos.z, hs));
                }
            }
            else haveLastPos = false;
            flushTimer -= dt; if (flushTimer <= 0f) { flushTimer = 1f; try { pathOut?.Flush(); } catch { } }
            // a split happened: note it in the path and refresh the summary
            int done = route.Count(s => s.time >= 0);
            if (done != splitsLogged)
            {
                foreach (var s in route) if (s.time >= 0 && s.time > igt - 0.5f) PathEvent("split " + s.name);
                splitsLogged = done; WriteRunSummary(null);
            }
        }

        void PathEvent(string e)
        {
            if (pathOut == null) return;
            var p = pc != null ? pc.transform.position : Vector3.zero;
            try { pathOut.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:0.000},{1:0.000},{2:0.00},{3:0.00},{4:0.00},,{5}", rta, igt, p.x, p.y, p.z, e.Replace(",", " "))); } catch { }
        }

        void OpenRunRecord(int slot)
        {
            ClosePath();
            try
            {
                var dir = Path.Combine(Bootstrap.Dir, "runs"); Directory.CreateDirectory(dir);
                runStamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                runSummaryPath = Path.Combine(dir, "run_" + runStamp + ".txt");
                runPathPath = Path.Combine(dir, "run_" + runStamp + "_path.csv");
                pathOut = new StreamWriter(runPathPath, false, new UTF8Encoding(false));
                pathOut.WriteLine("rta,igt,x,y,z,speed,event");
                runSlot = slot;
                WriteRunSummary("in progress");
            }
            catch (Exception e) { Bootstrap.Log("run record: " + e.Message); }
        }
        int runSlot;

        void ClosePath() { try { pathOut?.Flush(); pathOut?.Close(); } catch { } pathOut = null; }

        public void WriteRunSummary(string state)
        {
            if (string.IsNullOrEmpty(runSummaryPath)) return;
            try
            {
                var IC = CultureInfo.InvariantCulture; var sb = new StringBuilder();
                string st = state ?? (timerFinished ? "finished" : timerRunning ? "in progress" : "not started");
                sb.AppendLine("SPECTRAL MAP DEMO · SPEEDRUN RECORD");
                sb.AppendLine("Recorded by Spectral Map Tools " + ModVersion + " in speedrun mode (all of the tool's features off; only timer, splits and speed shown)");
                sb.AppendLine("Run ID: " + runId + "   (shown on screen in the timer window during the run)");
                sb.AppendLine("Category: " + CategoryName);
                sb.AppendLine("Run started: " + runStamp.Replace('_', ' ') + "   state: " + st);
                sb.AppendLine("Extras shown on screen: " + ExtrasList());
                sb.AppendLine("Game: " + Application.productName + " " + Application.version + " · Unity " + Application.unityVersion);
                sb.AppendLine("Start: brand-new save in save slot " + (runSlot + 1) + " (all progress files wiped, spawned objects removed)");
                sb.AppendLine();
                sb.AppendLine("VERIFICATION");
                sb.AppendLine("  " + (gameFilesOk ? "OK " : "!! ") + gameFilesNote);
                sb.AppendLine("  " + (noOtherMods ? "OK " : "!! ") + otherModsNote);
                if (violations.Count == 0) sb.AppendLine("  OK no cheats used, game speed 1x the whole run");
                else foreach (var v in violations) sb.AppendLine("  !! " + v);
                sb.AppendLine("  => " + (RunVerified ? "VERIFIED: no modifications active" : "NOT VERIFIED (see the lines marked !!)"));
                sb.AppendLine();
                sb.AppendLine("TIME");
                sb.AppendLine("  In-game time (no loading screens, main menu or pause): " + Fmt(igt));
                sb.AppendLine("  Real time: " + Fmt(rta));
                sb.AppendLine(string.Format(IC, "  Paused: {0} times, {1}   Loading: {2}   Main menu: {3} ({4} quit-outs)   Level reloads (deaths/Q): {5}", pauses, Fmt(pausedTime), Fmt(loadTime), Fmt(menuTime), quits, reloads));
                sb.AppendLine(string.Format(IC, "  Top speed {0:0.0} u/s · distance travelled {1:0} u · teeth {2}/{3} · items {4}/{5}", topSpeed, distance, Mathf.Max(0, teethNow), TeethGoal, Mathf.Max(0, itemCount), ItemsGoal));
                sb.AppendLine();
                float sob = SumOfBest();
                sb.AppendLine("  Attempt " + attempts + (sob >= 0 ? " · sum of best " + Fmt(sob) : ""));
                sb.AppendLine();
                sb.AppendLine("SPLITS (in-game time · segment · personal best at the time · * = best segment ever)");
                float prev = 0f; int n = 0;
                foreach (var s in route.Where(x => x.time >= 0).OrderBy(x => x.time))
                {
                    n++; int ri = route.IndexOf(s);
                    sb.AppendLine(string.Format(IC, "  {0,2}. {1,-34} {2,10}   +{3,-9} {4}{5}", n, s.name, Fmt(s.time), Fmt(s.time - prev), s.pb >= 0 ? "pb " + Fmt(s.pb) : "", IsGold(ri) ? "  *" : "")); prev = s.time;
                }
                foreach (var s in route.Where(x => x.time < 0)) sb.AppendLine("   -  " + s.name + "  (not reached)");
                sb.AppendLine();
                sb.AppendLine("Path: " + Path.GetFileName(runPathPath) + " (position 10 times a second, plus pauses, loads, quit-outs and splits)");
                File.WriteAllText(runSummaryPath, sb.ToString());
            }
            catch (Exception e) { Bootstrap.Log("run summary: " + e.Message); }
        }
    }

    public partial class Ui
    {
        // the only things drawn in speedrun mode
        void DrawSpeedrunScreen()
        {
            if (p.runShowCombo) DrawScoreTotal();
            DrawTimer();
            DrawSpeedCenter();
            if (p.runShowInputs) DrawInputDisplay();
            DrawSpeedrunMsg();
            if (p.showMenu) DrawSpeedrunMenu();
        }

        void DrawSpeedCenter()
        {
            if (p.pc == null || !p.InGame()) return;
            var v = p.pc.rb != null ? p.pc.rb.linearVelocity : Vector3.zero;
            string s = new Vector2(v.x, v.z).magnitude.ToString("0.0", CultureInfo.InvariantCulture);
            var sz = Size(s, sTitle);
            float x = (Screen.width - sz.x) / 2f, y = Screen.height * 0.5f + 46 * S;
            Text(new Rect(x + 2, y + 2, sz.x + 8, sz.y + 4), s, sTitle, new Color(0, 0, 0, 0.6f));
            Text(new Rect(x, y, sz.x + 8, sz.y + 4), s, sTitle, Txt);
        }

        void DrawSpeedrunMenu()
        {
            float W = 460 * S, H = 230 * S, x = (Screen.width - W) / 2, y = (Screen.height - H) / 2;
            Box(new Rect(x, y, W, H), new Color(0.05f, 0.06f, 0.09f, 0.95f), round16);
            float pad = 18 * S, cy = y + pad;
            Text(new Rect(x + pad, cy, W, 30 * S), "Speedrun mode", sTitle, Txt); cy += 38 * S;
            string v = p.RunVerified ? "Verified so far: no modifications active." : "Not verified: " + (p.violations.Count > 0 ? p.violations[0] : !p.gameFilesOk ? p.gameFilesNote : p.otherModsNote);
            GUI.Label(new Rect(x + pad, cy, W - pad * 2, 60 * S), v, sSub); cy += 52 * S;
            GUI.Label(new Rect(x + pad, cy, W - pad * 2, 40 * S), "F11 twice restarts the run. Leaving speedrun mode ends this run's record and brings the tool's features back.", sSub); cy += 48 * S;
            if (GUI.Button(new Rect(x + pad, cy, (W - pad * 3) / 2, 34 * S), "Leave speedrun mode")) p.LeaveSpeedrunMode();
            if (GUI.Button(new Rect(x + pad * 2 + (W - pad * 3) / 2, cy, (W - pad * 3) / 2, 34 * S), "Back to the run")) p.SetMenu(false);
        }
    }
}
