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
        public bool showTimer = true, timerStartOnMove = true, timerStopAt23 = true;

        // progress files that make up a save; Character.json (your look) and Save.json (the slot entry) are kept
        static readonly string[] ProgressFiles = { "Checkpoint.json", "DeathLog.json", "Dialogue.json", "Doors.json", "Inventory.json", "Journal.json", "Spectrum.json", "Tooth.json" };

        public float igt, rta;                       // in-game time (no loads, no pause) and real time
        public bool timerRunning, timerArmed, timerFinished;
        public List<KeyValuePair<int, float>> splits = new List<KeyValuePair<int, float>>();
        int lastTeeth = -1;
        float newRunConfirmUntil = -1f;
        public string speedrunMsg = ""; public float speedrunMsgUntil;

        static FieldInfo fLoader, fLmInstance, fToothCount, fToothInstance, fCurSlot;
        static MethodInfo mOnSaveChange, mLoadScene, mGetSlotPath;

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
                mOnSaveChange.Invoke(null, null);                               // every manager resets to a fresh save
                var lm = fLmInstance.GetValue(null);
                if (lm != null) mLoadScene.Invoke(lm, new object[] { SceneManager.GetActiveScene().name });
                else SceneManager.LoadScene(SceneManager.GetActiveScene().name);
                ResetTimer(); timerArmed = true;
                bestTotal = 0; begsplatState = 0;
                Say("New run: save slot " + (slot + 1) + " is now a fresh save" + (timerStartOnMove ? " · timer starts when you move" : ""));
            }
            catch (Exception e) { Say("New run failed: " + e.Message); Debug.LogError("[SMT] new run: " + e); }
        }

        public void ResetTimer() { igt = rta = 0f; timerRunning = timerFinished = false; timerArmed = false; splits.Clear(); lastTeeth = -1; }
        public void StartTimer() { timerRunning = true; timerArmed = false; timerFinished = false; }

        void Say(string s) { speedrunMsg = s; speedrunMsgUntil = Time.unscaledTime + 4f; }

        void UpdateSpeedrun()
        {
            ResolveSpeedrun();
            if (Pressed(kNewRun) && !showMenu) NewRunPressed();
            if (Pressed(kTimerReset) && !showMenu) { ResetTimer(); timerArmed = timerStartOnMove; Say(timerStartOnMove ? "Timer reset · starts when you move" : "Timer reset"); }

            bool loading = Loading();
            bool paused = Time.timeScale == 0f;
            if (timerArmed && !loading && !paused)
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
                if (!loading && !paused) igt += Time.unscaledDeltaTime;
            }
            int t = Teeth();
            if (t >= 0)
            {
                if (lastTeeth >= 0 && t > lastTeeth && timerRunning) splits.Add(new KeyValuePair<int, float>(t, igt));
                lastTeeth = t;
                if (timerStopAt23 && timerRunning && t >= 23) { timerRunning = false; timerFinished = true; Say("All 23 teeth · " + Fmt(igt)); }
            }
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
            float W = 260 * S, pad = 14 * S, x = Screen.width - W - 18 * S, y = (p.showScoreTotal && (p.comboActive || p.bestTotal > 0) ? 132 : 18) * S;
            int ns = Mathf.Min(4, p.splits.Count);
            float H = (78 + ns * 18) * S;
            Box(new Rect(x, y, W, H), new Color(0.05f, 0.06f, 0.09f, 0.82f), round16);
            string head = p.timerFinished ? "FINISHED" : p.timerRunning ? "IN-GAME TIME" : p.timerArmed ? "READY · MOVE TO START" : "IN-GAME TIME";
            Text(new Rect(x + pad, y + pad - 4 * S, W, 20 * S), head, sSub, Sub);
            Color c = p.timerFinished ? Hex(0xF2C14E) : p.timerRunning ? Hex(0x46D18A) : Txt;
            Text(new Rect(x + pad, y + pad + 12 * S, W, 30 * S), Plugin.Fmt(p.igt), sTitle, c);
            string rt = "real " + Plugin.Fmt(p.rta); var rs = Size(rt, sSub);
            Text(new Rect(x + W - pad - rs.x, y + pad - 4 * S, rs.x + 4 * S, 20 * S), rt, sSub, Sub);
            int teeth = p.splits.Count > 0 ? p.splits[p.splits.Count - 1].Key : 0;
            Text(new Rect(x + pad, y + pad + 44 * S, W, 20 * S), "teeth " + Mathf.Max(0, teeth) + " / 23", sSub, Sub);
            for (int i = 0; i < ns; i++)
            {
                var sp = p.splits[p.splits.Count - ns + i];
                float prev = p.splits.Count - ns + i > 0 ? p.splits[p.splits.Count - ns + i - 1].Value : 0f;
                string l = "tooth " + sp.Key; string r = Plugin.Fmt(sp.Value) + "  (+" + Plugin.Fmt(sp.Value - prev) + ")";
                float yy = y + pad + (64 + i * 18) * S;
                Text(new Rect(x + pad, yy, W, 20 * S), l, sSub, Txt);
                var sz = Size(r, sSub); Text(new Rect(x + W - pad - sz.x, yy, sz.x + 4 * S, 20 * S), r, sSub, Txt);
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
