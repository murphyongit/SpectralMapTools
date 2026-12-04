using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SpectralMapTools
{
    // Live combo total. The game shows "score x tricks" during a combo and only multiplies them
    // when the combo ends (TrickManager.CompleteCombo: FinalScore = Score * TrickCount).
    // Begsplat's challenge (EventManager.BegsplatChallenge) passes when FinalScore >= 121,393.
    public partial class Plugin
    {
        public const int BegsplatTarget = 121393;
        public bool showScoreTotal = true;
        public int comboScore, comboTricks, comboTotal, comboFinal, bestTotal;
        public bool comboActive, comboDone;
        public int begsplatState;   // 0 unknown/not started, 1 challenge accepted, 2 already passed

        static FieldInfo fTmInstance, fTmScore, fTmCount, fTmFinal, fTmCompleted;
        static MethodInfo mHasJournal; static FieldInfo fJmInstance; static PropertyInfo pJmInstance;
        float nextJournalCheck;

        void UpdateScoreTotal()
        {
            if (!showScoreTotal) return;
            if (fTmInstance == null)
            {
                var t = AccessTools.TypeByName("TrickManager"); if (t == null) return;
                fTmInstance = AccessTools.Field(t, "Instance");
                fTmScore = AccessTools.Field(t, "Score");
                fTmCount = AccessTools.Field(t, "TrickCount");
                fTmFinal = AccessTools.Field(t, "FinalScore");
                fTmCompleted = AccessTools.Field(t, "completed");
                var j = AccessTools.TypeByName("JournalManager");
                if (j != null)
                {
                    fJmInstance = AccessTools.Field(j, "Instance"); if (fJmInstance == null) pJmInstance = AccessTools.Property(j, "Instance");
                    mHasJournal = AccessTools.Method(j, "HasJournalEntry", new[] { typeof(string), typeof(int) });
                }
            }
            var tm = fTmInstance != null ? fTmInstance.GetValue(null) : null;
            if (tm == null) { comboActive = false; return; }
            comboScore = (int)fTmScore.GetValue(tm);
            comboTricks = (int)fTmCount.GetValue(tm);
            comboFinal = (int)fTmFinal.GetValue(tm);
            comboDone = (bool)fTmCompleted.GetValue(tm);
            comboTotal = comboDone ? comboFinal : comboScore * comboTricks;
            comboActive = comboScore > 0;
            if (comboTotal > bestTotal) bestTotal = comboTotal;

            if (Time.unscaledTime >= nextJournalCheck && mHasJournal != null)
            {
                nextJournalCheck = Time.unscaledTime + 1f;
                try
                {
                    var jm = fJmInstance != null ? fJmInstance.GetValue(null) : pJmInstance?.GetValue(null, null);
                    if (jm != null)
                    {
                        bool passed = (bool)mHasJournal.Invoke(jm, new object[] { "begsplatchallenge", 1 });
                        bool accepted = (bool)mHasJournal.Invoke(jm, new object[] { "begsplatchallenge", 0 });
                        begsplatState = passed ? 2 : accepted ? 1 : 0;
                    }
                }
                catch { }
            }
        }
    }

    public partial class Ui
    {
        void DrawScoreTotal()
        {
            if (!p.comboActive && p.bestTotal == 0) return;
            float W = 330 * S, pad = 14 * S, x = Screen.width - W - 18 * S, y = 18 * S, H = 104 * S;
            Box(new Rect(x, y, W, H), new Color(0.05f, 0.06f, 0.09f, 0.82f), round16);
            bool hit = p.comboTotal >= Plugin.BegsplatTarget;
            Color green = Hex(0x46D18A), gold = Hex(0xF2C14E);
            string head = p.comboActive ? (p.comboDone ? "COMBO FINISHED" : "COMBO TOTAL") : "COMBO TOTAL";
            Text(new Rect(x + pad, y + pad - 4 * S, W, 20 * S), head, sSub, Sub);
            string big = p.comboActive ? p.comboTotal.ToString("#,##0") : "0";
            Text(new Rect(x + pad, y + pad + 12 * S, W, 30 * S), big, sTitle, hit ? green : Txt);
            if (p.comboActive && !p.comboDone)
            {
                string calc = p.comboScore.ToString("#,##0") + " x " + p.comboTricks;
                var cs = Size(calc, sSub); Text(new Rect(x + W - pad - cs.x, y + pad + 16 * S, cs.x + 4 * S, 20 * S), calc, sSub, Sub);
            }
            // progress to Begsplat's target
            float bx = x + pad, by = y + pad + 46 * S, bw = W - pad * 2, bh = 10 * S;
            float f = Mathf.Clamp01(p.comboActive ? p.comboTotal / (float)Plugin.BegsplatTarget : 0f);
            Box(new Rect(bx, by, bw, bh), new Color(1f, 1f, 1f, 0.08f), round6);
            if (f > 0f) Box(new Rect(bx, by, Mathf.Max(bh, bw * f), bh), hit ? green : gold, round6);
            string goal = hit ? "BEGSPLAT TARGET REACHED  (121,393)" : "Begsplat: " + (f * 100f).ToString("0") + "% of 121,393";
            string st = p.begsplatState == 2 ? "  · done" : p.begsplatState == 1 ? "  · challenge on" : "";
            Text(new Rect(bx, by + 13 * S, bw, 20 * S), goal + st, sSub, hit ? green : Sub);
            string best = "best " + p.bestTotal.ToString("#,##0");
            var bs = Size(best, sSub);
            Text(new Rect(x + W - pad - bs.x, y + pad - 4 * S, bs.x + 4 * S, 20 * S), best, sSub, Sub);
        }
    }
}
