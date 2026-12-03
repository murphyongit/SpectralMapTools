using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SpectralMapTools
{
    // Enemy health bar: the enemy you last hit (or are aiming at), its HP, what your last hit did, and kill time.
    public partial class Plugin
    {
        public bool showEnemyBar = true;
        public HP barTarget; public float barLastHitTime = -99f, lastHitAmount, barShownHP, killTime = -1f, firstHitTime = -1f;
        public string lastHitKind = ""; public int hitCount;
        public HP aimTarget;

        static readonly FieldInfo fType = AccessTools.Field(typeof(HP), "type"), fCur = AccessTools.Field(typeof(HP), "currentHP"),
            fMax = AccessTools.Field(typeof(HP), "maxHP"), fDead = AccessTools.Field(typeof(HP), "dead");
        static readonly FieldInfo fEnemyName = AccessTools.Field(typeof(Enemy), "Name"), fDmgMult = AccessTools.Field(typeof(PlayerManager), "DamageMultiplier");

        public static bool IsEnemy(HP h) { try { return h != null && Convert.ToInt32(fType.GetValue(h)) == 1; } catch { return false; } }
        public static float CurHP(HP h) { try { return (float)fCur.GetValue(h); } catch { return 0; } }
        public static float MaxHP(HP h) { try { return (float)fMax.GetValue(h); } catch { return 1; } }
        public static bool Dead(HP h) { try { return h == null || (bool)fDead.GetValue(h); } catch { return true; } }
        public static string EnemyName(HP h)
        {
            if (h == null) return "";
            var e = h.GetComponentInParent<Enemy>(); string n = null;
            try { if (e != null) n = fEnemyName.GetValue(e) as string; } catch { }
            if (string.IsNullOrEmpty(n)) n = (e != null ? e.gameObject : h.gameObject).name;
            int k = n.IndexOf(" ("); if (k > 0) n = n.Substring(0, k);
            return n;
        }
        public static float PlayerDamageMult() { try { return PlayerManager.Instance != null ? (float)fDmgMult.GetValue(PlayerManager.Instance) : 1f; } catch { return 1f; } }

        // called from the HP.Damage hook with the HP actually lost
        public void OnEnemyDamaged(HP h, float lost)
        {
            if (!IsEnemy(h) || lost <= 0f) return;
            if (barTarget != h) { barTarget = h; hitCount = 0; firstHitTime = Time.time; killTime = -1f; barShownHP = CurHP(h) + lost; }
            hitCount++; lastHitAmount = lost; barLastHitTime = Time.time;
            float full = 50f * PlayerDamageMult();   // the blast: 50 damage x your damage multiplier on a direct hit
            if (Mathf.Abs(lost - full * 2f) < 0.6f) lastHitKind = "AIRSHOT x2";
            else if (Mathf.Abs(lost - full) < 0.6f) lastHitKind = "direct hit";
            else if (lost < full) lastHitKind = "splash " + Mathf.RoundToInt(lost / full * 100f) + "%";
            else lastHitKind = "";
            if (Dead(h) || CurHP(h) <= 0f) killTime = Time.time - firstHitTime;
        }

        void UpdateEnemyBar()
        {
            aimTarget = null;
            var cam = Camera.main; if (cam == null || !showEnemyBar) return;
            RaycastHit hit;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out hit, 200f, ~0, QueryTriggerInteraction.Collide))
            {
                var h = hit.collider.GetComponentInParent<HP>() ?? hit.collider.GetComponentInChildren<HP>();
                if (IsEnemy(h) && !Dead(h)) aimTarget = h;
            }
            if (barTarget != null && !Dead(barTarget)) barShownHP = Mathf.MoveTowards(barShownHP, CurHP(barTarget), Time.deltaTime * MaxHP(barTarget) * 0.6f);
        }
    }

    public static class EnemyBarHooks
    {
        public static void Apply(Harmony h)
        {
            var m = AccessTools.Method(typeof(HP), "Damage");
            h.Patch(m, prefix: new HarmonyMethod(typeof(EnemyBarHooks), "Pre") { priority = Priority.Last }, postfix: new HarmonyMethod(typeof(EnemyBarHooks), "Post"));
        }
        static void Pre(HP __instance, out float __state) { __state = Plugin.CurHP(__instance); }
        static void Post(HP __instance, float __state)
        {
            try { if (Plugin.I != null) Plugin.I.OnEnemyDamaged(__instance, __state - Plugin.CurHP(__instance)); } catch { }
        }
    }
}
