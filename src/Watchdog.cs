using System;
using HarmonyLib;
using UnityEngine;

namespace SpectralMapTools
{
    // Watchdog (the "striker" at Gore Castle) practice: keep a hidden copy when the level loads,
    // so it can be respawned (or healed back to full) as often as you like. Your save is not changed.
    public partial class Plugin
    {
        public static GameObject watchdogTemplate; static Transform watchdogParent; static Vector3 watchdogPos; static Quaternion watchdogRot;

        public static bool IsWatchdog(Enemy e) { return e != null && (e.EnemyID == "watchdog" || e.gameObject.name == "striker"); }

        public static void CaptureWatchdog(Enemy e)
        {
            if (watchdogTemplate != null || !IsWatchdog(e)) return;
            var holder = new GameObject("SMT_WatchdogTemplate"); holder.SetActive(false);
            watchdogParent = e.transform.parent; watchdogPos = e.transform.position; watchdogRot = e.transform.rotation;
            watchdogTemplate = UnityEngine.Object.Instantiate(e.gameObject, holder.transform);
            watchdogTemplate.name = e.gameObject.name;
        }

        Enemy LiveWatchdog()
        {
            foreach (var e in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (IsWatchdog(e) && e.hp != null && !Dead(e.hp)) return e;
            return null;
        }

        public void RespawnWatchdog()
        {
            var live = LiveWatchdog();
            if (live != null)
            {
                // already alive: heal to full and put it back on its spot
                try { fCur.SetValue(live.hp, MaxHP(live.hp)); } catch { }
                if (live.rb != null) { live.rb.linearVelocity = Vector3.zero; live.rb.position = watchdogTemplate != null ? watchdogPos : live.rb.position; }
                live.transform.position = watchdogTemplate != null ? watchdogPos : live.transform.position;
                if (barTarget == live.hp) { hitCount = 0; firstHitTime = -1f; killTime = -1f; barShownHP = MaxHP(live.hp); }
                Status("Watchdog healed to full"); return;
            }
            if (watchdogTemplate == null) { Status("Reload the level once with the mod installed, then try again"); return; }
            try { if (DeathManager.Instance != null) DeathManager.Instance.SetDead("watchdog", false, false); } catch (Exception ex) { Bootstrap.Log("SetDead: " + ex.Message); }
            var go = UnityEngine.Object.Instantiate(watchdogTemplate, watchdogPos, watchdogRot, watchdogParent);
            go.name = watchdogTemplate.name; go.SetActive(true);
            barTarget = null; killTime = -1f; firstHitTime = -1f; hitCount = 0;
            Status("Watchdog respawned");
        }

        public void TeleportToWatchdog()
        {
            if (pc == null || pc.rb == null) return;
            var live = LiveWatchdog();
            Vector3 target = live != null ? live.transform.position : (watchdogTemplate != null ? watchdogPos : new Vector3(53.4f, -88.3f, -68f));
            var p = target + new Vector3(0f, 2f, 0f) - (target - pc.transform.position).normalized * 0f;
            // land a short distance away from it, facing it
            var off = new Vector3(0f, 0f, 14f);
            pc.rb.position = target + off + Vector3.up * 2f; pc.transform.position = pc.rb.position;
            pc.rb.linearVelocity = Vector3.zero; pc.playerVelocity = Vector3.zero;
            Status("Teleported to the watchdog arena");
        }
    }

    public static class WatchdogHooks
    {
        public static void Apply(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Enemy), "Start"), prefix: new HarmonyMethod(typeof(WatchdogHooks), "StartPre"));
        }
        // runs before the game deletes an enemy that your save marks dead, so we can keep a copy
        static void StartPre(Enemy __instance) { try { if (Plugin.I != null && Plugin.I.speedrunMode) return; Plugin.CaptureWatchdog(__instance); } catch (Exception e) { Bootstrap.Log("Watchdog capture: " + e.Message); } }
    }
}
