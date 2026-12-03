using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SpectralMapTools
{
    // Zoom (hold key, scroll to adjust), fireball range check under the crosshair, and worm markers.
    public partial class Plugin
    {
        // ---------- zoom ----------
        public Opt kZoom;
        public float zoomFactor = 4f; bool zooming; float zoomBaseFov = -1f, zoomCurFov = -1f;
        public bool showRangeCheck = true, showWorms = true;

        void ApplyZoom(Camera cam)
        {
            if (cam == null) return;
            bool held = false;
            try { var kb = Keyboard.current; if (kb != null && kZoom != null && !string.IsNullOrEmpty(kZoom.Value) && !showMenu) held = kb[(Key)Enum.Parse(typeof(Key), kZoom.Value, true)].isPressed; } catch { }
            if (held)
            {
                if (!zooming) { zooming = true; zoomBaseFov = cam.fieldOfView; zoomCurFov = zoomBaseFov; }
                var ms = Mouse.current;
                if (ms != null) { float sc = ms.scroll.ReadValue().y; if (Mathf.Abs(sc) > 0.01f) zoomFactor = Mathf.Clamp(zoomFactor * (sc > 0 ? 1.15f : 1f / 1.15f), 1.5f, 12f); }
                float target = zoomBaseFov / zoomFactor;
                zoomCurFov = Mathf.Lerp(zoomCurFov, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f));
                cam.fieldOfView = zoomCurFov;
            }
            else if (zooming)
            {
                zoomCurFov = Mathf.Lerp(zoomCurFov, zoomBaseFov, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f));
                cam.fieldOfView = zoomCurFov;
                if (Mathf.Abs(zoomCurFov - zoomBaseFov) < 0.05f) { cam.fieldOfView = zoomBaseFov; zooming = false; }
            }
        }

        // ---------- fireball range check ----------
        public const float FireballSpeed = 20f, FireballLife = 10f, FireballRange = FireballSpeed * FireballLife;   // straight line, no gravity
        public int rangeState;            // 0 nothing aimed at, 1 target in range, 2 blocked by a wall first, 3 target too far, 4 surface in range, 5 nothing within range
        public float rangeDist; public string rangeTarget = "";

        void UpdateRangeCheck()
        {
            rangeState = 0; rangeTarget = "";
            var cam = Camera.main; if (cam == null || pc == null || !showRangeCheck) return;
            int playerLayer = pc.gameObject.layer, mask = ~(1 << playerLayer);
            var o = cam.transform.position; var d = cam.transform.forward;
            RaycastHit[] hits = Physics.RaycastAll(o, d, FireballRange + 300f, mask, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            float wall = float.MaxValue; HP target = null; float tDist = 0f;
            foreach (var h in hits)
            {
                if (h.collider == null) continue;
                var hp = h.collider.GetComponentInParent<HP>();
                if (hp != null && hp != this.hp && !Dead(hp)) { target = hp; tDist = h.distance; break; }
                if (!h.collider.isTrigger) { wall = h.distance; break; }
            }
            if (target != null)
            {
                rangeDist = tDist; rangeTarget = EnemyName(target);
                rangeState = tDist <= FireballRange ? 1 : 3;
            }
            else if (wall < float.MaxValue) { rangeDist = wall; rangeState = wall <= FireballRange ? 4 : 5; }
            else { rangeDist = FireballRange; rangeState = 5; }
        }

        // ---------- worms (the three slugs the quest asks you to kill) ----------
        readonly List<Transform> worms = new List<Transform>(); float wormScan;
        static readonly System.Reflection.FieldInfo fNpcId = AccessTools.Field(typeof(NPC), "npcID");

        void DrawWorms(Camera cam)
        {
            if (!showWorms) return;
            wormScan -= Time.unscaledDeltaTime;
            if (wormScan <= 0f)
            {
                wormScan = 2f; worms.Clear();
                foreach (var n in UnityEngine.Object.FindObjectsByType<NPC>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    string id = null; try { id = fNpcId.GetValue(n) as string; } catch { }
                    string nm = n.gameObject.name.ToLowerInvariant();
                    if ((id != null && id.StartsWith("slug")) || nm.StartsWith("slug")) worms.Add(n.transform);
                }
            }
            var cp = cam.transform.position; var c = new Color(1f, 0.55f, 0.15f);
            foreach (var w in worms)
            {
                if (w == null || !w.gameObject.activeInHierarchy) continue;
                var h = w.GetComponentInChildren<HP>(); if (h != null && Dead(h)) continue;
                var p = w.position + Vector3.up * 1.2f; float dist = (p - cp).magnitude;
                float size = Mathf.Clamp(dist * 0.015f, 0.5f, 6f);
                world.Diamond(p, size, c, 1.6f);
                world.Line(p, p + Vector3.up * Mathf.Max(10f, dist * 0.2f), new Color(c.r, c.g, c.b, 0.6f), 1.4f);
                string detail = dist.ToString("0", IC) + " u away · " + (dist <= FireballRange ? "in fireball range (" + (dist / FireballSpeed).ToString("0.0", IC) + " s to arrive)" : "OUT of fireball range (200 u)");
                labels.Add(new Label { p = p + Vector3.up * size * 1.4f, title = "Worm", detail = detail, c = c, dist = dist * 0.4f, inside = false, always = true });
            }
        }
    }
}
