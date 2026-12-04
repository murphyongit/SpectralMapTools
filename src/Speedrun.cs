using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SpectralMapTools
{
    // Speedrun helpers: a one-key "new run" that turns the current save slot into a brand-new save
    // (keeping your character), and an in-game timer that leaves out loading screens and the pause menu.
    //
    // How the game stores a save: <persistentDataPath>/SaveSlot_<n>/ holds one JSON file per system.
    // Every manager resets its state before reading its file in OnSaveChange, so deleting the files and
    // calling SaveSystem.OnSaveChange() gives exactly the state of a fresh save. The scene is then reloaded
    // the same way the game reloads after a death (LevelManager.LoadScene with the current scene).
    public partial class Plugin
    {
        public Opt kNewRun, kTimerReset;
        public bool showTimer = true, timerStartOnMove = true, timerStopAtEnd = true;
        public const int TeethGoal = 22, ItemsGoal = 8;
        // the 8 obtainable items in the demo (the rest of the game's 19 item definitions are tests or not in the demo)
        public static readonly string[] RunItems = { "seed", "spectralflame", "slimehook", "sponge", "lichen", "moldmidi", "bezoar", "homunculus" };
        public static readonly string[] RunItemNames = { "World Seed", "Spectral Flame", "Slime Hook", "Fungal Sponge", "Lichen Branch", "Mold Midi", "Polluted Bezoar", "Tortured Homunculus" };
        public bool[] haveItem = new bool[8]; public int itemCount = -1, teethNow = -1;

        // progress files that make up a save; Character.json (your look) and Save.json (the slot entry) are kept
        static readonly string[] ProgressFiles = { "Checkpoint.json", "DeathLog.json", "Dialogue.json", "Doors.json", "Inventory.json", "Journal.json", "Spectrum.json", "Tooth.json" };

        public float igt, rta;                       // in-game time (no loads, no pause) and real time
        public bool timerRunning, timerArmed, timerFinished;
        public List<KeyValuePair<string, float>> splits = new List<KeyValuePair<string, float>>();
        int lastTeeth = -1, lastItems = -1;
        float newRunConfirmUntil = -1f;
        public string speedrunMsg = ""; public float speedrunMsgUntil;

        static FieldInfo fLoader, fLmInstance, fToothCount, fToothInstance, fCurSlot;
        static MethodInfo mOnSaveChange, mLoadScene, mGetSlotPath;
        static FieldInfo fInvInstance, fInvItems, fItemId;

        static void ResolveSpeedrun()
        {
            if (mOnSaveChange != null) return;
            var ss = AccessTools.TypeByName("SaveSystem");
            mOnSaveChange = AccessTools.Method(ss, "OnSaveChange");
            mGetSlotPath = AccessTools.Method(ss, "GetSlotPath");
            fCurSlot = AccessTools.Field(ss, "CurrentSlot");
            var lm = AccessTools.TypeByName("LevelManager");
            fLmInstance = AccessTools.Field(lm, "Instance"); fLoader = AccessTools.Field(lm, "_loaderCanvas");
            mLoadScene = AccessTools.Method(lm, "LoadScene", new[] { typeof(string) });
            var tm = AccessTools.TypeByName("ToothManager");
            fToothInstance = AccessTools.Field(tm, "Instance"); fToothCount = AccessTools.Field(tm, "ToothCount");
            var im = AccessTools.TypeByName("InventoryManager");
            fInvInstance = AccessTools.Field(im, "Instance"); fInvItems = AccessTools.Field(im, "InventoryItems");
            fItemId = AccessTools.Field(AccessTools.TypeByName("Item"), "ID");
        }

        bool Loading()
        {
            try { var lm = fLmInstance.GetValue(null); var c = lm != null ? fLoader.GetValue(lm) as GameObject : null; return c != null && c.activeInHierarchy; } catch { return false; }
        }
        int Teeth()
        {
            try { var t = fToothInstance.GetValue(null); return t != null ? (int)fToothCount.GetValue(t) : -1; } catch { return -1; }
        }

        public void NewRunPressed()
        {
            if (Time.unscaledTime > newRunConfirmUntil)
            {
                newRunConfirmUntil = Time.unscaledTime + 2.5f;
                Say("Press " + (string.IsNullOrEmpty(kNewRun.Value) ? "New run" : kNewRun.Value) + " again to wipe this save slot and start a new run");
                return;
            }
            newRunConfirmUntil = -1f;
            StartNewRun();
        }

        public void StartNewRun()
        {
            try
            {
                ResolveSpeedrun();
                int slot = (int)fCurSlot.GetValue(null);
                string dir = (string)mGetSlotPath.Invoke(null, new object[] { slot });
                // safety copy of the slot as it was (overwritten each time)
                string bak = Path.Combine(Application.persistentDataPath, "save backups", "before last new run", "SaveSlot_" + slot);
                Directory.CreateDirectory(bak);
                foreach (var f in Directory.GetFiles(dir)) File.Copy(f, Path.Combine(bak, Path.GetFileName(f)), true);
                foreach (var f in ProgressFiles) { var p = Path.Combine(dir, f); if (File.Exists(p)) File.Delete(p); }
                try { ClearTvs(); } catch { }                                    // spawned practice objects are not part of a run
                mOnSaveChange.Invoke(null, null);                               // every manager resets to a fresh save
                var lm = fLmInstance.GetValue(null);
                if (lm != null) mLoadScene.Invoke(lm, new object[] { SceneManager.GetActiveScene().name });
                else SceneManager.LoadScene(SceneManager.GetActiveScene().name);
                if (speedrunMode && !timerFinished) { PathEvent("reset"); WriteRunSummary(timerRunning ? "reset before the end" : "reset before starting"); }
                ResetTimer(); timerArmed = true; if (liveSplitOn) LsOnReset(); OnAttemptStarted();
                EnterSpeedrunMode(slot);
                bestTotal = 0; begsplatState = 0;
                Say("Speedrun mode · fresh save in slot " + (slot + 1) + ", all of the tool's features off" + (timerStartOnMove ? " · timer starts when you move" : ""));
            }
            catch (Exception e) { Say("New run failed: " + e.Message); Debug.LogError("[SMT] new run: " + e); }
        }

        // which of the 8 run items are in the inventory right now (-1 if the inventory isn't loaded)
        int Items()
        {
            try
            {
                var inv = fInvInstance.GetValue(null); if (inv == null) return -1;
                var list = fInvItems.GetValue(inv) as System.Collections.IList; if (list == null) return -1;
                for (int i = 0; i < 8; i++) haveItem[i] = false;
                foreach (var it in list)
                {
                    if (it == null) continue; var id = fItemId.GetValue(it) as string;
                    int k = Array.IndexOf(RunItems, id); if (k >= 0) haveItem[k] = true;
                }
                int n = 0; for (int i = 0; i < 8; i++) if (haveItem[i]) n++;
                return n;
            }
            catch { return -1; }
        }

        public void ResetTimer() { igt = rta = 0f; timerRunning = timerFinished = false; timerArmed = false; splits.Clear(); lastTeeth = -1; lastItems = -1; ResetRouteSplits(); }
        public void StartTimer() { timerRunning = true; timerArmed = false; timerFinished = false; if (liveSplitOn) LsOnStart(); }

        public void Say(string s) { speedrunMsg = s; speedrunMsgUntil = Time.unscaledTime + 4f; }

        bool splitsLoaded;
        void UpdateSpeedrun()
        {
            ResolveSpeedrun();
            UpdatePendingSnapshot();
            UpdateSegmentCapture();
            if (!splitsLoaded) { splitsLoaded = true; LoadSplits(); }
            if (Pressed(kNewRun) && !showMenu) NewRunPressed();
            if (!speedrunMode && Pressed(kTimerReset) && !showMenu) { ResetTimer(); timerArmed = timerStartOnMove; Say(timerStartOnMove ? "Timer reset · starts when you move" : "Timer reset"); }

            bool loading = Loading();
            bool paused = Time.timeScale == 0f;
            bool inGame = InGame();
            if (speedrunMode) SpeedrunModeTick(loading, paused, inGame);
            LsTick();
            if (timerArmed && !loading && !paused && inGame)
            {
                bool moved = !timerStartOnMove;
                try
                {
                    var kb = Keyboard.current; var ms = Mouse.current;
                    if (kb != null && (kb.wKey.isPressed || kb.aKey.isPressed || kb.sKey.isPressed || kb.dKey.isPressed || kb.spaceKey.isPressed)) moved = true;
                    if (ms != null && (ms.leftButton.isPressed || ms.rightButton.isPressed)) moved = true;
                    var gp = Gamepad.current; if (gp != null && (gp.leftStick.ReadValue().sqrMagnitude > 0.1f || gp.buttonSouth.isPressed)) moved = true;
                }
                catch { }
                if (moved) StartTimer();
            }
            if (timerRunning)
            {
                rta += Time.unscaledDeltaTime;
                if (!loading && !paused && inGame) igt += Time.unscaledDeltaTime;
            }
            int t = Teeth(); teethNow = t;
            bool[] before = (bool[])haveItem.Clone();
            int it = Items(); itemCount = it;
            if (t >= 0)
            {
                if (lastTeeth >= 0 && t > lastTeeth && timerRunning) splits.Add(new KeyValuePair<string, float>("tooth " + t, igt));
                lastTeeth = t;
            }
            if (it >= 0)
            {
                if (lastItems >= 0 && it > lastItems && timerRunning)
                    for (int i = 0; i < 8; i++) if (haveItem[i] && !before[i]) splits.Add(new KeyValuePair<string, float>(RunItemNames[i], igt));
                lastItems = it;
            }
            UpdateRouteSplits();
            bool allSplits = route.Count > 0 && CurrentSplit() >= route.Count;
            if (timerStopAtEnd && timerRunning && ((t >= TeethGoal && it >= ItemsGoal) || allSplits))
            { timerRunning = false; timerFinished = true; Say("Done · " + Fmt(igt)); if (speedrunMode) { PathEvent("finish"); WriteRunSummary("finished"); ClosePath(); } OnRunFinished(); }
        }

        public static string Fmt(float s)
        {
            if (s < 0) s = 0; int m = (int)(s / 60f); float r = s - m * 60;
            return m > 0 ? m + ":" + r.ToString("00.000") : r.ToString("0.000");
        }
    }

    public partial class Ui
    {
        void DrawTimer()
        {
            float W = 330 * S, pad = 14 * S, x = Screen.width - W - 18 * S, y = (p.showScoreTotal && (p.comboActive || p.bestTotal > 0) ? 132 : 18) * S;
            int rows = Mathf.Min(8, Mathf.Max(1, p.route.Count));
            float sob = p.SumOfBest();
            float H = (84 + rows * 18 + (p.pbTotal >= 0 || sob >= 0 ? 18 : 0) + (p.speedrunMode ? 20 : 0)) * S;
            Box(new Rect(x, y, W, H), new Color(0.05f, 0.06f, 0.09f, 0.82f), round16);
            string head = (p.speedrunMode ? "SPEEDRUN " + p.runId + " · " : "") + (p.timerFinished ? "FINISHED" : p.timerRunning ? "IN-GAME TIME" : p.timerArmed ? "READY · MOVE TO START" : "IN-GAME TIME");
            Text(new Rect(x + pad, y + pad - 4 * S, W, 20 * S), head, sSub, Sub);
            Color c = p.timerFinished ? Hex(0xF2C14E) : p.timerRunning ? Hex(0x46D18A) : Txt;
            Text(new Rect(x + pad, y + pad + 12 * S, W, 30 * S), Plugin.Fmt(p.igt), sTitle, c);
            string rt = "real " + Plugin.Fmt(p.rta); var rs = Size(rt, sSub);
            Text(new Rect(x + W - pad - rs.x, y + pad - 4 * S, rs.x + 4 * S, 20 * S), rt, sSub, Sub);
            Text(new Rect(x + pad, y + pad + 44 * S, W, 20 * S), "teeth " + Mathf.Max(0, p.teethNow) + " / " + Plugin.TeethGoal + "   ·   items " + Mathf.Max(0, p.itemCount) + " / " + Plugin.ItemsGoal, sSub, Sub);
            if (p.route.Count > 0) DrawRouteSplits(x, y + pad + 66 * S, W, pad, rows);
            float fy = y + H - pad - 14 * S;
            if (p.speedrunMode)
            {
                string vs = p.RunVerified ? "✓ no modifications active" : "✗ not verified: " + (p.violations.Count > 0 ? "cheat used" : !p.gameFilesOk ? "game files" : "other mods");
                Text(new Rect(x + pad, fy, W, 20 * S), vs, sSub, p.RunVerified ? Hex(0x46D18A) : Hex(0xE5534B)); fy -= 18 * S;
            }
            if (p.pbTotal >= 0 || sob >= 0)
            {
                string pbs = (p.pbTotal >= 0 ? "PB " + Plugin.Fmt(p.pbTotal) : "") + (sob >= 0 ? (p.pbTotal >= 0 ? "   ·   " : "") + "sum of best " + Plugin.Fmt(sob) : "");
                Text(new Rect(x + pad, fy, W, 20 * S), pbs, sSub, Sub);
            }
        }

        void DrawSpeedrunMsg()
        {
            if (Time.unscaledTime > p.speedrunMsgUntil || string.IsNullOrEmpty(p.speedrunMsg)) return;
            var sz = Size(p.speedrunMsg, sSub); float w = sz.x + 40 * S, h = 34 * S, x = (Screen.width - w) / 2, y = Screen.height * 0.72f;
            Box(new Rect(x, y, w, h), new Color(0.05f, 0.06f, 0.09f, 0.88f), round16);
            Text(new Rect(x + 20 * S, y + (h - sz.y) / 2, sz.x + 4 * S, sz.y + 4), p.speedrunMsg, sSub, Txt);
        }
    }
}
