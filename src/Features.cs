// TV spawner + tooth tracker for Spectral Map Tools
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using HarmonyLib;

namespace SpectralMapTools
{
    public partial class Plugin
    {
        // =============================== TVs ===============================
        // Spawns copies of the small carryable "TV" props (GrabObject), not the map's screen poles.
        public static readonly string[] PropPrefixes = { "TV", "FungusObject", "BuildingBlock" };
        public static readonly string[] PropNames = { "TV", "Mushroom", "Block" };
        public int propType;
        public bool tvOnSurface = true, tvPersist = true;
        public float tvDistance = 6f;
        public readonly List<GameObject> spawnedTVs = new List<GameObject>();
        readonly List<int> spawnedPropTypes = new List<int>();
        readonly Dictionary<int, Transform> propTemplates = new Dictionary<int, Transform>();
        bool loggedMask;
        static readonly AccessTools.FieldRef<GrabObject, bool> fHeld = AccessTools.FieldRefAccess<GrabObject, bool>("isHeld");

        Transform PropTemplate(int type)
        {
            Transform t;
            if (propTemplates.TryGetValue(type, out t) && t != null) return t;
            Transform fallback = null;
            foreach (var g in UnityEngine.Object.FindObjectsByType<GrabObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (g == null || g.name.StartsWith("SMT_")) continue;
                if (g.name != PropPrefixes[type] && !g.name.StartsWith(PropPrefixes[type] + " ")) continue;
                if (fallback == null) fallback = g.transform;
                if (!fHeld(g) && g.gameObject.activeInHierarchy) { propTemplates[type] = g.transform; return g.transform; }
            }
            if (fallback != null) propTemplates[type] = fallback;
            return fallback;
        }

        static Bounds ColliderBounds(Transform root)
        {
            var cols = root.GetComponentsInChildren<Collider>(true);
            if (cols.Length == 0) return new Bounds(root.position, Vector3.one);
            var b = cols[0].bounds; for (int i = 1; i < cols.Length; i++) b.Encapsulate(cols[i].bounds);
            return b;
        }

        public void SpawnTvAtCrosshair()
        {
            if (pc == null) return;
            if (PropTemplate(propType) == null) { Status("No carryable " + PropNames[propType] + " found on this map to copy"); return; }
            var cam = pc.playerCamera != null ? pc.playerCamera : pc.transform;
            RaycastHit hit = default(RaycastHit);
            bool onSurface = tvOnSurface && Physics.Raycast(cam.position + cam.forward * 0.5f, cam.forward, out hit, 1500f, ~0, QueryTriggerInteraction.Ignore);
            var go = SpawnTv(propType, onSurface ? hit.point : cam.position + cam.forward * tvDistance, cam.eulerAngles.y + 180f, onSurface ? hit.normal : Vector3.zero);
            if (go != null)
            {
                SaveTvs();
                Status(PropNames[propType] + " spawned (" + spawnedTVs.Count + ")");
                CheckGrappleMask(go);
            }
        }

        // normal != zero: rest the TV on that surface; otherwise centre it on the point (in the air)
        GameObject SpawnTv(int type, Vector3 point, float yaw, Vector3 normal)
        {
            var tpl = PropTemplate(type); if (tpl == null) return null;
            var go = UnityEngine.Object.Instantiate(tpl.gameObject, tpl.position, tpl.rotation);
            go.name = "SMT_" + PropNames[type];
            go.SetActive(true);
            var gr = go.GetComponent<GrabObject>(); if (gr != null) fHeld(gr) = false;
            go.transform.rotation = Quaternion.Euler(0f, yaw - tpl.eulerAngles.y, 0f) * tpl.rotation;
            go.transform.localScale = tpl.lossyScale;
            go.transform.position = point;
            Physics.SyncTransforms();
            var b = ColliderBounds(go.transform);
            Vector3 offset = point - b.center;                       // centre on the point
            if (normal != Vector3.zero) offset += normal.normalized * (Vector3.Scale(b.extents, new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z))).magnitude + 0.05f);
            go.transform.position += offset;
            var rb = go.GetComponent<Rigidbody>();
            if (rb != null) { rb.position = go.transform.position; rb.rotation = go.transform.rotation; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            Physics.SyncTransforms();
            spawnedTVs.Add(go); spawnedPropTypes.Add(type);
            return go;
        }

        void CheckGrappleMask(GameObject go)
        {
            if (loggedMask || grapple == null) return;
            loggedMask = true;
            int mask = grapple.targetMask.value;
            var sb = new StringBuilder("Grapple targetMask=0x" + mask.ToString("X8") + "; spawned TV collider layers:");
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) sb.Append(' ').Append(c.gameObject.layer).Append(((1 << c.gameObject.layer) & mask) != 0 ? "(grappleable)" : "(NOT grappleable)").Append(" tag=").Append(c.gameObject.tag);
            Bootstrap.Log(sb.ToString());
        }

        public void RemoveLastTv()
        {
            for (int i = spawnedTVs.Count - 1; i >= 0; i--)
            {
                var g = spawnedTVs[i]; spawnedTVs.RemoveAt(i); spawnedPropTypes.RemoveAt(i);
                if (g != null) { UnityEngine.Object.Destroy(g); SaveTvs(); Status("Removed object (" + spawnedTVs.Count + " left)"); return; }
            }
            Status("No spawned objects");
        }

        public void ClearTvs()
        {
            foreach (var g in spawnedTVs) if (g != null) UnityEngine.Object.Destroy(g);
            spawnedTVs.Clear(); spawnedPropTypes.Clear(); SaveTvs();
            Status("All spawned objects removed");
        }

        string TvFile()
        {
            string dir = Path.Combine(Bootstrap.Dir, "states"); Directory.CreateDirectory(dir);
            string scene = SceneManager.GetActiveScene().name; if (string.IsNullOrEmpty(scene)) scene = "unknown";
            foreach (var ch in Path.GetInvalidFileNameChars()) scene = scene.Replace(ch, '_');
            return Path.Combine(dir, "grabtvs_" + scene + ".txt");
        }

        // saves where each spawned TV currently is (so ones you carried somewhere stay there)
        void SaveTvs()
        {
            if (!tvPersist) return;
            try
            {
                var sb = new StringBuilder();
                for (int i = 0; i < spawnedTVs.Count; i++)
                {
                    var g = spawnedTVs[i]; if (g == null) continue;
                    var p = g.transform.position;
                    sb.Append(spawnedPropTypes[i]).Append('|').Append(p.x.ToString("R", IC)).Append(',').Append(p.y.ToString("R", IC)).Append(',').Append(p.z.ToString("R", IC))
                      .Append('|').Append(g.transform.eulerAngles.y.ToString("R", IC)).Append('\n');
                }
                File.WriteAllText(TvFile(), sb.ToString());
            }
            catch (Exception e) { Bootstrap.Log("save tvs: " + e.Message); }
        }

        void RestoreTvs()
        {
            spawnedTVs.Clear(); spawnedPropTypes.Clear(); propTemplates.Clear();
            if (!tvPersist) return;
            try
            {
                var f = TvFile(); if (!File.Exists(f)) return;
                int n = 0;
                foreach (var line in File.ReadAllLines(f))
                {
                    var p = line.Split('|'); if (p.Length < 2) continue;
                    int type = 0, o = 0;
                    if (p.Length >= 3) { type = int.Parse(p[0]); o = 1; }    // old files had no type (TV only)
                    if (type < 0 || type >= PropNames.Length) continue;
                    var v = p[o].Split(',');
                    var pos = new Vector3(float.Parse(v[0], IC), float.Parse(v[1], IC), float.Parse(v[2], IC));
                    if (SpawnTv(type, pos, float.Parse(p[o + 1], IC), Vector3.zero) != null) n++;
                }
                if (n > 0) Bootstrap.Log("Restored " + n + " spawned TVs");
            }
            catch (Exception e) { Bootstrap.Log("restore tvs: " + e.Message); }
        }

        void OnApplicationQuit() { SaveTvs(); }

        // =============================== Teeth ===============================
        public enum ToothKind { Pickup, Locked, Npc, Unreachable }
        public class ToothDef
        {
            public string id, name, note; public ToothKind kind; public Vector3[] pos;
            public ToothDef(string id, string name, ToothKind kind, string note, params Vector3[] pos) { this.id = id; this.name = name; this.kind = kind; this.note = note; this.pos = pos; }
        }
        public enum ToothState { Collected, Available, Locked, FromNpc, Unreachable }
        public class ToothView { public ToothDef def; public ToothState state; public Vector3 pos; public bool hasPos; public float dist; public string stateText; }

        // Extracted from the demo's level data (level1 + resources). Live pickups override these positions.
        public static readonly ToothDef[] AllTeeth =
        {
            new ToothDef("UnderTheCartographer'sHouse", "Under the Cartographer's House", ToothKind.Pickup, null, new Vector3(41.92f, -490.26f, -178.88f)),
            new ToothDef("InsideTheMushroom", "Inside the Mushroom", ToothKind.Pickup, null, new Vector3(131.21f, -430.01f, -289.42f)),
            new ToothDef("CartographerFinger", "Cartographer Finger", ToothKind.Pickup, null, new Vector3(23.68f, -251.49f, -190.5f)),
            new ToothDef("SpinningShrooms", "Spinning Shrooms", ToothKind.Pickup, null, new Vector3(-246.01f, -110.85f, -117.07f)),
            new ToothDef("AdvancedWallPurifyWell", "Advanced Wall (Purify Well)", ToothKind.Pickup, "in the sky area (y ≈ 40000)", new Vector3(-137.76f, 40076.2f, -202.35f)),
            new ToothDef("BluelightTemple", "Bluelight Temple", ToothKind.Pickup, null, new Vector3(125.67f, -279.05f, 80.03f)),
            new ToothDef("OnMyFace", "On My Face", ToothKind.Pickup, null, new Vector3(-460.52f, -163.5f, -417.5f)),
            new ToothDef("AdvancedShroomWall", "Advanced Shroom Wall", ToothKind.Pickup, null, new Vector3(-131.8f, -316.38f, -478.64f)),
            new ToothDef("PlasticineMembrane", "Plasticine Membrane", ToothKind.Pickup, "BUGGED: pickup is linked to Advanced Shroom Wall, so it never counts", new Vector3(-187.89f, -685.5f, -518.37f)),
            new ToothDef("ShroomWallVillage", "Shroom Wall Village", ToothKind.Pickup, null, new Vector3(171.47f, -324.05f, -120.15f)),
            new ToothDef("SlimeHop", "Slime Hop", ToothKind.Pickup, null, new Vector3(-164.19f, -324.14f, -391.95f)),
            new ToothDef("ShroomHouse", "Shroom House", ToothKind.Pickup, null, new Vector3(-80.66f, -169.77f, -252.7f)),
            new ToothDef("spinningspirals", "Spinning Spirals", ToothKind.Pickup, null, new Vector3(-79.53f, -254.19f, -314.99f)),
            new ToothDef("ChallengeTube", "Challenge Tube", ToothKind.Pickup, null, new Vector3(83.65f, -226.67f, -328.6f)),
            new ToothDef("shrinksteptomold", "Shrink Step to the Mold", ToothKind.Pickup, null, new Vector3(-120.08f, -251.69f, -121.26f)),
            new ToothDef("secretsporouscave", "Secret Sporous Cave", ToothKind.Pickup, null, new Vector3(370.22f, -667.0f, -296.95f)),
            new ToothDef("GlowingSpore", "Glowing Spore", ToothKind.Pickup, null, new Vector3(374.8f, -626.5f, -173.73f)),
            new ToothDef("BehindTheStrafePipe", "Behind the Strafe Pipe", ToothKind.Pickup, null, new Vector3(544.05f, -700.5f, -404.99f)),
            new ToothDef("HiddenPathSlimeShroom", "Hidden Path Slime Shroom", ToothKind.Locked, "inside the hidden slime hut (opens when its hidden area is revealed)", new Vector3(-52.91f, -330.45f, -556.88f)),
            new ToothDef("RomoTooth", "Romo's Tooth", ToothKind.Locked, "appears after Romo's journal check", new Vector3(-138.04f, -254.35f, -267.55f)),
            new ToothDef("GoreCastleStriker", "Gore Castle Striker", ToothKind.Locked, "dropped by the Gore Castle striker", new Vector3(53.37f, -89.37f, -65.34f)),
            new ToothDef("begsplat", "Begsplat's Tooth", ToothKind.Npc, "from Begsplat's dialogue (Scholars)", new Vector3(63.0f, -246.9f, -273.0f)),
            new ToothDef("Bozot's Tooth", "Bozot's Tooth", ToothKind.Npc, "from Bozot's dialogue", new Vector3(-35.6f, -335.5f, -343.3f)),
            new ToothDef("Zoo", "Zoo", ToothKind.Unreachable, "Zoo area is never enabled in the demo", new Vector3(145.63f, -321.29f, -156.16f)),
            new ToothDef("FromAFellowStranger", "From a Fellow Stranger", ToothKind.Unreachable, "Slime Man never spawns in the demo", new Vector3(-98.5f, -1078.6f, -194.3f)),
        };

        public bool showTeeth = true, showTeethLabels = true, showCollectedTeeth = true, showUnreachableTeeth = true;
        public readonly List<ToothView> teeth = new List<ToothView>();
        public int teethCollected, teethReachable;
        float teethTimer;
        readonly Dictionary<string, List<ToothPickup>> livePickups = new Dictionary<string, List<ToothPickup>>();

        void UpdateTeeth()
        {
            teethTimer -= Time.unscaledDeltaTime;
            bool rescan = teethTimer <= 0f;
            if (rescan)
            {
                teethTimer = 1f;
                livePickups.Clear();
                foreach (var tp in UnityEngine.Object.FindObjectsByType<ToothPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (tp == null || tp.ToothData == null) continue;
                    List<ToothPickup> l; if (!livePickups.TryGetValue(tp.ToothData.ID, out l)) livePickups[tp.ToothData.ID] = l = new List<ToothPickup>();
                    l.Add(tp);
                }
            }
            var tm = ToothManager.Instance;
            Vector3 me = pc != null ? pc.transform.position : Vector3.zero;
            teeth.Clear(); teethCollected = 0; teethReachable = 0;
            var allLive = new List<ToothPickup>();
            foreach (var l in livePickups.Values) allLive.AddRange(l);
            foreach (var d in AllTeeth)
            {
                bool collected = tm != null && tm.IsCollected(d.id);
                bool bugged = d.id == "PlasticineMembrane";
                if (d.kind != ToothKind.Unreachable) teethReachable++;
                if (collected) teethCollected++;
                int count = Math.Max(1, d.pos.Length);
                for (int i = 0; i < count; i++)
                {
                    var v = new ToothView { def = d };
                    ToothPickup lp = null;
                    if (i < d.pos.Length)
                    {
                        float best = 4f;
                        foreach (var cand in allLive) { if (cand == null) continue; float dd = (cand.transform.position - d.pos[i]).magnitude; if (dd < best) { best = dd; lp = cand; } }
                        v.pos = lp != null ? lp.transform.position : d.pos[i]; v.hasPos = true;
                    }
                    if (lp == null && i == 0)
                    {
                        List<ToothPickup> byId; if (livePickups.TryGetValue(d.id, out byId) && byId.Count > 0 && byId[0] != null) { lp = byId[0]; v.pos = lp.transform.position; v.hasPos = true; }
                    }
                    bool liveActive = lp != null && lp && lp.gameObject.activeInHierarchy;
                    if (bugged)
                    {
                        if (liveActive) { v.state = ToothState.Available; v.stateText = "available, but BUGGED: counts as Advanced Shroom Wall"; }
                        else if (tm != null && tm.IsCollected("AdvancedShroomWall")) { v.state = ToothState.Collected; v.stateText = "gone: the game removes it once Advanced Shroom Wall is collected (bug)"; }
                        else { v.state = ToothState.Available; v.stateText = d.note; }
                    }
                    else if (collected) { v.state = ToothState.Collected; v.stateText = "collected"; }
                    else if (d.kind == ToothKind.Unreachable) { v.state = ToothState.Unreachable; v.stateText = "unreachable · " + d.note; }
                    else if (liveActive) { v.state = ToothState.Available; v.stateText = "available" + (d.note != null ? " · " + d.note : ""); }
                    else if (d.kind == ToothKind.Npc) { v.state = ToothState.FromNpc; v.stateText = d.note; }
                    else if (d.kind == ToothKind.Locked || lp != null) { v.state = ToothState.Locked; v.stateText = "locked · " + (d.note ?? "not active yet"); }
                    else { v.state = ToothState.Available; v.stateText = "available" + (d.note != null ? " · " + d.note : ""); }
                    v.dist = v.hasPos ? (v.pos - me).magnitude : float.MaxValue;
                    teeth.Add(v);
                }
            }
        }

        public static Color ToothColor(ToothState s)
        {
            switch (s)
            {
                case ToothState.Collected: return Ui.Hex(0x7E879C);
                case ToothState.Available: return Ui.Hex(0xFFD34D);
                case ToothState.Locked: return Ui.Hex(0xFF9A3D);
                case ToothState.FromNpc: return Ui.Hex(0xC08BFF);
                default: return Ui.Hex(0xFF4D63);
            }
        }

        void DrawTeeth(Camera cam)
        {
            if (!showTeeth) return;
            Vector3 cp = cam.transform.position;
            foreach (var t in teeth)
            {
                if (!t.hasPos) continue;
                if (t.state == ToothState.Collected && !showCollectedTeeth) continue;
                if (t.state == ToothState.Unreachable && !showUnreachableTeeth) continue;
                var c = ToothColor(t.state);
                float dist = (t.pos - cp).magnitude;
                float size = Mathf.Clamp(dist * 0.012f, 0.35f, 6f);
                bool important = t.state == ToothState.Available || t.state == ToothState.Locked || t.state == ToothState.FromNpc;
                world.Diamond(t.pos, size, c, important ? 1.4f : 0.9f);
                var beam = c; beam.a = important ? 0.55f : 0.25f;
                world.Line(t.pos, t.pos + Vector3.up * Mathf.Max(8f, dist * 0.15f), beam, important ? 1.2f : 0.7f);
                if (showTeethLabels)
                {
                    string title = "Tooth · " + t.def.name;
                    string detail = t.stateText + "\n" + dist.ToString("0", IC) + " u away";
                    labels.Add(new Label { p = t.pos + Vector3.up * size * 1.4f, title = title, detail = detail, c = c, dist = important ? dist * 0.5f : dist, inside = false, always = true });
                }
            }
        }

        public void TeleportToTooth(ToothView t)
        {
            if (pc == null || !t.hasPos) return;
            Teleport(t.pos + Vector3.up * 1.2f, fYaw(pc), fPitch(pc), Vector3.zero, Vector3.zero);
            Status("Teleported to " + t.def.name);
        }
    
        // =============================== Backface scanner ===============================
        // Level walls are mostly non-convex MeshColliders = one-sided triangle shells. This scans
        // in front of you for surfaces whose BACK faces you (only hit when backface queries are on).
        // Those are candidates you may be able to pass through from your side.
        public bool showBackfaces;
        public float backfaceRange = 60f;
        struct BfHit { public Vector3 p, n; public float t; }
        readonly List<BfHit> bfHits = new List<BfHit>(4096);
        float bfTimer;
        public int bfCount;

        void UpdateBackfaces()
        {
            if (!showBackfaces || pc == null) { bfHits.Clear(); bfCount = 0; return; }
            float now = Time.unscaledTime;
            bfHits.RemoveAll(h => now - h.t > 1.5f);
            bfTimer -= Time.unscaledDeltaTime;
            if (bfTimer > 0f) return;
            bfTimer = 0.1f;
            var cam = Camera.main; if (cam == null) return;
            var origin = cam.transform.position;
            int mask = ~((1 << 3) | (1 << 18) | (1 << 26) | (1 << 15)); // ignore player, feet, held, viewmodel
            bool old = Physics.queriesHitBackfaces;
            const int W = 40, H = 24;
            float jitterX = UnityEngine.Random.value, jitterY = UnityEngine.Random.value;
            for (int iy = 0; iy < H; iy++)
                for (int ix = 0; ix < W; ix++)
                {
                    var ray = cam.ViewportPointToRay(new Vector3((ix + jitterX) / W, (iy + jitterY) / H, 0f));
                    RaycastHit back, front;
                    Physics.queriesHitBackfaces = true;
                    bool hb = Physics.Raycast(ray.origin, ray.direction, out back, backfaceRange, mask, QueryTriggerInteraction.Ignore);
                    Physics.queriesHitBackfaces = false;
                    if (!hb) continue;
                    bool hf = Physics.Raycast(ray.origin, ray.direction, out front, backfaceRange, mask, QueryTriggerInteraction.Ignore);
                    if (hf && front.distance <= back.distance + 0.02f) continue;     // first thing is a normal front face
                    if (!(back.collider is MeshCollider)) continue;                  // only triangle meshes are one-sided
                    bfHits.Add(new BfHit { p = back.point, n = back.normal, t = now });
                }
            Physics.queriesHitBackfaces = old;
            bfCount = bfHits.Count;
        }

        void DrawBackfaces(Camera cam)
        {
            if (!showBackfaces) return;
            var col = Ui.Hex(0xFF3DDB);
            float now = Time.unscaledTime;
            foreach (var h in bfHits)
            {
                float a = Mathf.Clamp01(1.5f - (now - h.t));
                var n = h.n; var t1 = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.right : Vector3.up).normalized; var t2 = Vector3.Cross(n, t1);
                float s = Mathf.Clamp((h.p - cam.transform.position).magnitude * 0.012f, 0.05f, 0.6f);
                var c = col; c.a = 0.55f * a;
                var p = h.p - n * 0.01f;
                world.Quad(p - t1 * s - t2 * s, p + t1 * s - t2 * s, p + t1 * s + t2 * s, p - t1 * s + t2 * s, c);
            }
        }
    }
}
