// Spectral Map Tools - practice / debug mod for Spectral Map (demo)
// Loaded by Doorstop via SMLoader.dll (no BepInEx preloader). Built against Unity 6000.3.2f1.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SpectralMapTools
{
    // =====================================================================================
    //  Main tool component
    // =====================================================================================
    public partial class Plugin : MonoBehaviour
    {
        public static Plugin I;
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ---------- toggles ----------
        public static bool Noclip, InfMeter, God, NoKill;
        public bool showMenu, showHud = true, showSpeedo = true, showGraph = true, showTrail, showArrow = true, showInput = true;
        public bool showTriggers, showLabels = true, showFills = true, xray = true, showCollision, collisionMeshWire = true;
        public bool catCheckpoint = true, catKill = true, catWarp = true, catBounce = true, catEffect = true, catEvent = true, catOther = false;
        public bool noclipTriggers = false, restoreVelocity = true;
        public float noclipSpeed = 20f, drawDistance = 150f, labelDistance = 60f, collisionRadius = 40f, timeScale = 1f, uiScale = 1f, lineWidth = 2.5f;

        // ---------- keys ----------
        public class Bind { public string label; public Opt opt; public Bind(string l, Opt o) { label = l; opt = o; } }
        public readonly List<Bind> binds = new List<Bind>();
        Opt kSpawnTv, kRemoveTv, kTeeth, kBackfaces, kNextProp;
        Opt kMenu, kHud, kNoclip, kMeter, kSave, kLoad, kPrevSlot, kNextSlot, kTriggers, kCollision, kGod, kTpCheckpoint, kTpLook, kTrail, kNoKill;
        Opt cfgUiScale, cfgLineWidth;
        public Opt rebinding;

        // ---------- player refs ----------
        public PlayerControlRigid pc; public MagicManagement mm; public HP hp; Grapple grapple;
        float findTimer;
        static AccessTools.FieldRef<PlayerControlRigid, float> fYaw = AccessTools.FieldRefAccess<PlayerControlRigid, float>("cameraYaw");
        static AccessTools.FieldRef<PlayerControlRigid, float> fPitch = AccessTools.FieldRefAccess<PlayerControlRigid, float>("cameraPitch");
        public float Pitch { get { return pc != null ? fPitch(pc) : 0f; } }

        // ---------- stats ----------
        public float peakH, peakTotal;
        public readonly float[] graph = new float[240]; public int graphIdx;
        readonly List<Vector3> trailPts = new List<Vector3>(); readonly List<float> trailSpd = new List<float>(); float trailTimer;
        public float segTimer; public bool segRunning; public float lastSplit = -1f; public int splitCount;
        bool weSetPaused;
        float tvSaveTimer = 10f;
        readonly HashSet<string> seenErrors = new HashSet<string>();

        // ---------- save states ----------
        public class State { public Vector3 pos, vel, pvel; public float yaw, pitch, magic, hp; public bool used; }
        public State[] slots = new State[10]; public int slot;
        public string statusMsg = ""; public float statusTimer;

        // ---------- triggers ----------
        public enum Cat { Checkpoint, Kill, Warp, Bounce, Effect, Event, Other }
        public class TrigInfo { public Collider col; public Cat cat; public string title, detail; public Transform target; }
        public readonly List<TrigInfo> triggers = new List<TrigInfo>();
        float scanTimer;
        public readonly HashSet<Collider> inside = new HashSet<Collider>();
        readonly Collider[] overlapBuf = new Collider[256];
        Collider[] nearColliders = new Collider[0]; float nearTimer;
        readonly Dictionary<Mesh, Vector3[]> meshEdgeCache = new Dictionary<Mesh, Vector3[]>();

        // ---------- drawing ----------
        public struct Label { public Vector3 p; public string title, detail; public Color c; public float dist; public bool inside, always; }
        public readonly List<Label> labels = new List<Label>(256);
        WorldLines world;
        Ui ui;

        void Awake()
        {
            I = this;
            kMenu = BindKey("Menu", "Menu", "F1");
            kHud = BindKey("Toggle HUD", "ToggleHud", "F2");
            kNoclip = BindKey("Noclip / fly", "Noclip", "F3");
            kMeter = BindKey("Unlimited meter", "InfiniteMeter", "F4");
            kSave = BindKey("Save state", "SaveState", "F5");
            kLoad = BindKey("Load state", "LoadState", "F6");
            kPrevSlot = BindKey("Previous slot", "PrevSlot", "F7");
            kNextSlot = BindKey("Next slot", "NextSlot", "F8");
            kTriggers = BindKey("Show triggers", "Triggers", "F9");
            kCollision = BindKey("Show collision", "Collision", "F10");
            kGod = BindKey("God mode", "GodMode", "");
            kNoKill = BindKey("Disable kill zones", "NoKillZones", "");
            kTpCheckpoint = BindKey("Teleport to checkpoint", "TeleportToCheckpoint", "Home");
            kTpLook = BindKey("Teleport to crosshair", "TeleportToCrosshair", "");
            kTrail = BindKey("Movement trail", "Trail", "");
            kSpawnTv = BindKey("Spawn object at crosshair", "SpawnTV", "Insert");
            kRemoveTv = BindKey("Remove last spawned object", "RemoveTV", "Delete");
            kNextProp = BindKey("Cycle spawn object", "CycleSpawnObject", "PageUp");
            kTeeth = BindKey("Show teeth", "Teeth", "");
            kZoom = BindKey("Zoom (hold)", "Zoom", "C");
            kBackfaces = BindKey("Passable-surface scanner", "BackfaceScanner", "");
            kNewRun = BindKey("New run (fresh save, press twice)", "NewRun", "F11");
            InitCategory();
            InitDiscord();
            InitGhost();
            kTimerReset = BindKey("Reset timer", "TimerReset", "");
            cfgUiScale = Cfg.Bind("UIScale", "1");
            cfgLineWidth = Cfg.Bind("LineWidth", "2.5");
            float.TryParse(cfgUiScale.Value, NumberStyles.Float, IC, out uiScale); if (uiScale < 0.3f) uiScale = 1f;
            float.TryParse(cfgLineWidth.Value, NumberStyles.Float, IC, out lineWidth); if (lineWidth < 0.5f) lineWidth = 2.5f;
            Cfg.Save();
            for (int i = 0; i < slots.Length; i++) slots[i] = new State();
            world = new WorldLines();
            ui = new Ui(this);
            SceneManager.sceneLoaded += (s, m) => { scanTimer = 0.5f; teethTimer = 0f; trailPts.Clear(); trailSpd.Clear(); LoadSlotsFromDisk(); Invoke("LogCameras", 2f); Invoke("RestoreTvs", 2.5f); };
            LoadSlotsFromDisk();
            Application.logMessageReceived += (msg, stack, type) =>
            {
                if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
                if (seenErrors.Count >= 40 || !seenErrors.Add(msg)) return;
                Bootstrap.Log("UNITY " + type + ": " + msg + "\n" + stack);
            };
            Bootstrap.Log("Plugin component started");
            Invoke("LogCameras", 2f);
        }

        Opt BindKey(string label, string key, string def) { var o = Cfg.Bind(key, def); binds.Add(new Bind(label, o)); return o; }

        void LogCameras()
        {
            try
            {
                var sb = new StringBuilder("Cameras in scene '" + SceneManager.GetActiveScene().name + "': Screen " + Screen.width + "x" + Screen.height);
                foreach (var c in Camera.allCameras)
                    sb.Append("\n   ").Append(c.name).Append(c == Camera.main ? " [MAIN]" : "").Append(" fov=").Append(c.fieldOfView.ToString("0.#", IC))
                      .Append(" depth=").Append(c.depth).Append(" mask=0x").Append(c.cullingMask.ToString("X8"))
                      .Append(" rect=").Append(c.pixelRect).Append(" target=").Append(c.targetTexture != null ? c.targetTexture.width + "x" + c.targetTexture.height : "screen")
                      .Append(" physical=").Append(c.usePhysicalProperties);
                Bootstrap.Log(sb.ToString());
            }
            catch (Exception e) { Bootstrap.Log("LogCameras: " + e.Message); }
        }

        // ================= input helpers =================
        static bool Pressed(Opt e)
        {
            var kb = Keyboard.current; if (kb == null || string.IsNullOrEmpty(e.Value)) return false;
            try { var k = (Key)Enum.Parse(typeof(Key), e.Value, true); return kb[k].wasPressedThisFrame; } catch { return false; }
        }
        public static bool Held(Key k) { var kb = Keyboard.current; return kb != null && kb[k].isPressed; }
        public void Status(string s) { statusMsg = s; statusTimer = 2.2f; }

        // ================= main loop =================
        void Update()
        {
            if (pc == null) { findTimer -= Time.unscaledDeltaTime; if (findTimer <= 0f) { findTimer = 1f; FindPlayer(); } }
            try { UpdateEnemyBar(); } catch { }
            try { UpdateScoreTotal(); } catch { }
            try { UpdateSpeedrun(); } catch { }
            try { UpdateReplayRecording(); } catch { }
            try { UpdateReplay(); } catch (Exception e) { Bootstrap.Log("replay: " + e); }
            if (!speedrunMode) try { UpdateRangeCheck(); } catch { }
            if (statusTimer > 0f) statusTimer -= Time.unscaledDeltaTime;

            if (speedrunMode || replayOn) { if (Pressed(kMenu)) SetMenu(!showMenu); if (replayOn) return; }
            else if (rebinding != null) { HandleRebind(); }
            else
            {
                if (Pressed(kMenu)) SetMenu(!showMenu);
                if (Pressed(kHud)) showHud = !showHud;
                if (Pressed(kNoclip)) SetNoclip(!Noclip);
                if (Pressed(kMeter)) { InfMeter = !InfMeter; Status("Unlimited meter " + (InfMeter ? "ON" : "OFF")); }
                if (Pressed(kSave)) SaveState();
                if (Pressed(kLoad)) LoadState();
                if (Pressed(kPrevSlot)) { slot = (slot + slots.Length - 1) % slots.Length; Status("Slot " + (slot + 1)); }
                if (Pressed(kNextSlot)) { slot = (slot + 1) % slots.Length; Status("Slot " + (slot + 1)); }
                if (Pressed(kTriggers)) { showTriggers = !showTriggers; scanTimer = 0f; Status("Triggers " + (showTriggers ? "ON" : "OFF")); }
                if (Pressed(kCollision)) { showCollision = !showCollision; nearTimer = 0f; Status("Collision " + (showCollision ? "ON" : "OFF")); }
                if (Pressed(kGod)) { God = !God; Status("God mode " + (God ? "ON" : "OFF")); }
                if (Pressed(kNoKill)) { NoKill = !NoKill; Status("Kill zones " + (NoKill ? "DISABLED" : "ENABLED")); }
                if (Pressed(kTpCheckpoint)) TeleportToCheckpoint();
                if (Pressed(kTpLook)) TeleportToCrosshair();
                if (Pressed(kSpawnTv)) SpawnTvAtCrosshair();
                if (Pressed(kRemoveTv)) RemoveLastTv();
                if (Pressed(kNextProp)) { propType = (propType + 1) % PropNames.Length; Status("Spawn object: " + PropNames[propType]); }
                if (Pressed(kBackfaces)) { showBackfaces = !showBackfaces; Status("Passable-surface scanner " + (showBackfaces ? "ON" : "OFF")); }
                if (Pressed(kTeeth)) { showTeeth = !showTeeth; Status("Teeth markers " + (showTeeth ? "ON" : "OFF")); }
                if (Pressed(kTrail)) { showTrail = !showTrail; trailPts.Clear(); trailSpd.Clear(); Status("Trail " + (showTrail ? "ON" : "OFF")); }
            }

            if (segRunning) segTimer += Time.deltaTime;
            if (pc == null) return;

            if (showMenu && !pc.paused && !speedrunMode) { pc.paused = true; weSetPaused = true; }
            if (speedrunMode) return;              // nothing else of the tool runs during a speedrun
            if (InfMeter && mm != null) mm.magicPoints = mm.maximumMagic;
            if (Noclip) NoclipMove();

            var v = pc.rb != null ? pc.rb.linearVelocity : Vector3.zero;
            float h = new Vector2(v.x, v.z).magnitude;
            if (h > peakH) peakH = h; if (v.magnitude > peakTotal) peakTotal = v.magnitude;
            graph[graphIdx] = h; graphIdx = (graphIdx + 1) % graph.Length;

            if (showTrail)
            {
                trailTimer -= Time.deltaTime;
                if (trailTimer <= 0f) { trailTimer = 0.03f; trailPts.Add(pc.transform.position); trailSpd.Add(h); if (trailPts.Count > 1500) { trailPts.RemoveAt(0); trailSpd.RemoveAt(0); } }
            }
            UpdateTeeth();
            UpdateBackfaces();
            tvSaveTimer -= Time.unscaledDeltaTime; if (tvSaveTimer <= 0f) { tvSaveTimer = 10f; if (spawnedTVs.Count > 0) SaveTvs(); }
            if (showTriggers) { scanTimer -= Time.unscaledDeltaTime; if (scanTimer <= 0f) { scanTimer = 3f; ScanTriggers(); } UpdateInside(); }
            if (showCollision) { nearTimer -= Time.unscaledDeltaTime; if (nearTimer <= 0f) { nearTimer = 0.25f; nearColliders = Physics.OverlapSphere(pc.transform.position, collisionRadius, ~0, QueryTriggerInteraction.Ignore); } }
        }

        void HandleRebind()
        {
            var kb = Keyboard.current; if (kb == null) return;
            foreach (var k in kb.allKeys)
            {
                if (k == null || !k.wasPressedThisFrame) continue;
                if (k.keyCode == Key.Escape) { Status("Rebind cancelled"); }
                else if (k.keyCode == Key.Backspace) { rebinding.Value = ""; Cfg.Save(); Status("Key cleared"); }
                else { rebinding.Value = k.keyCode.ToString(); Cfg.Save(); Status("Bound to " + rebinding.Value); }
                rebinding = null;
                return;
            }
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (speedrunMode)
            {
                if (zooming && cam != null) { cam.fieldOfView = zoomBaseFov; zooming = false; }
                world.Begin(); labels.Clear(); world.End(cam, xray); return;
            }
            try { ApplyZoom(cam); } catch { }
            world.Begin();
            labels.Clear();
            if (replayOn) { try { LateUpdateReplay(); if (cam != null) { world.SetCamera(cam, lineWidth); DrawReplayWorld(); } } catch { } world.End(cam, xray); return; }
            if (cam != null && pc != null) { BuildWorld(cam); try { DrawWorms(cam); } catch { } }
            world.End(cam, xray);
        }

        void FindPlayer()
        {
            pc = UnityEngine.Object.FindAnyObjectByType<PlayerControlRigid>();
            if (pc == null) return;
            mm = pc.GetComponent<MagicManagement>() ?? pc.GetComponentInChildren<MagicManagement>();
            hp = pc.GetComponent<HP>() ?? pc.GetComponentInChildren<HP>();
            if (hp == null) { var hu = UnityEngine.Object.FindAnyObjectByType<HealthUI>(); if (hu != null) hp = AccessTools.Field(typeof(HealthUI), "hp").GetValue(hu) as HP; }
            grapple = pc.GetComponentInChildren<Grapple>();
            peakH = peakTotal = 0f;
        }

        public void SetMenu(bool on)
        {
            showMenu = on;
            if (!on) rebinding = null;
            if (!on && weSetPaused && pc != null) { pc.paused = false; weSetPaused = false; }
        }

        // ================= noclip =================
        public void SetNoclip(bool on)
        {
            if (pc == null || pc.rb == null) { Noclip = false; return; }
            Noclip = on;
            if (on)
            {
                if (grapple != null) try { grapple.Release(); } catch { }
                pc.rb.linearVelocity = Vector3.zero;
                pc.rb.isKinematic = true;
                if (pc.capsule != null) pc.capsule.enabled = noclipTriggers;
            }
            else
            {
                pc.rb.isKinematic = false;
                if (pc.capsule != null) pc.capsule.enabled = true;
                pc.rb.linearVelocity = Vector3.zero;
                pc.playerVelocity = Vector3.zero;
            }
            Status("Noclip " + (on ? "ON" : "OFF"));
        }

        void NoclipMove()
        {
            if (pc.capsule != null && pc.capsule.enabled != noclipTriggers) pc.capsule.enabled = noclipTriggers;
            pc.rb.isKinematic = true;
            var cam = pc.playerCamera != null ? pc.playerCamera : (Camera.main != null ? Camera.main.transform : pc.transform);
            Vector3 d = Vector3.zero;
            if (!showMenu)
            {
                if (Held(Key.W)) d += cam.forward; if (Held(Key.S)) d -= cam.forward;
                if (Held(Key.D)) d += cam.right; if (Held(Key.A)) d -= cam.right;
                if (Held(Key.Space)) d += Vector3.up; if (Held(Key.LeftCtrl) || Held(Key.C)) d -= Vector3.up;
                var ms = Mouse.current;
                if (ms != null) { float sc = ms.scroll.ReadValue().y; if (sc > 0) noclipSpeed *= 1.15f; else if (sc < 0) noclipSpeed /= 1.15f; noclipSpeed = Mathf.Clamp(noclipSpeed, 1f, 500f); }
            }
            float sp = noclipSpeed * (Held(Key.LeftShift) ? 3f : 1f) * (Held(Key.LeftAlt) ? 0.25f : 1f);
            var np = pc.transform.position + d.normalized * sp * Time.unscaledDeltaTime;
            pc.transform.position = np; pc.rb.position = np;
            pc.playerVelocity = Vector3.zero;
        }

        // ================= save states =================
        public void SaveState()
        {
            if (pc == null) return;
            var s = slots[slot];
            s.pos = pc.rb.position; s.vel = pc.rb.linearVelocity; s.pvel = pc.playerVelocity;
            s.yaw = fYaw(pc); s.pitch = fPitch(pc);
            s.magic = mm != null ? mm.magicPoints : 0f; s.hp = hp != null ? hp.currentHP : 0f; s.used = true;
            SaveSlotsToDisk();
            Status("Saved slot " + (slot + 1));
        }

        public void LoadState()
        {
            if (pc == null) return;
            var s = slots[slot];
            if (!s.used) { Status("Slot " + (slot + 1) + " is empty"); return; }
            Teleport(s.pos, s.yaw, s.pitch, restoreVelocity ? s.vel : Vector3.zero, restoreVelocity ? s.pvel : Vector3.zero);
            if (mm != null) mm.magicPoints = s.magic;
            if (hp != null && s.hp > 0f && !hp.dead) hp.currentHP = s.hp;
            segTimer = 0f; segRunning = true; lastSplit = -1f; splitCount = 0;
            Status("Loaded slot " + (slot + 1));
        }

        public void Teleport(Vector3 pos, float yaw, float pitch, Vector3 vel, Vector3 pvel)
        {
            if (grapple != null) try { grapple.Release(); } catch { }
            var rb = pc.rb;
            rb.isKinematic = true;
            rb.position = pos; pc.transform.position = pos;
            pc.SetYaw(yaw); fPitch(pc) = pitch;
            if (!Noclip)
            {
                rb.isKinematic = false;
                rb.linearVelocity = vel; rb.angularVelocity = Vector3.zero;
                pc.playerVelocity = pvel;
            }
            Physics.SyncTransforms();
        }

        public void TeleportToCheckpoint()
        {
            var cm = CheckpointManager.Instance;
            if (cm == null || pc == null || cm.currentCheckpoint == Vector3.zero) { Status("No checkpoint yet"); return; }
            float yaw = fYaw(pc);
            var parent = pc.YawPivot != null ? pc.YawPivot.transform.parent : null;
            if (parent != null && cm.checkpointForward != Vector3.zero) yaw = Quaternion.LookRotation(parent.InverseTransformDirection(cm.checkpointForward)).eulerAngles.y;
            Teleport(cm.currentCheckpoint, yaw, 0f, Vector3.zero, Vector3.zero);
            Status("Teleported to checkpoint");
        }

        public void SetCheckpointHere()
        {
            var cm = CheckpointManager.Instance; if (cm == null || pc == null) return;
            var cam = pc.playerCamera != null ? pc.playerCamera : pc.transform;
            var f = cam.forward; f.y = 0; if (f.sqrMagnitude < 0.001f) f = Vector3.forward;
            cm.SaveCurrentCheckpoint(pc.rb.position, f.normalized);
            Status("Checkpoint set here (saved to your game slot)");
        }

        public void TeleportToCrosshair()
        {
            if (pc == null) return;
            var cam = pc.playerCamera != null ? pc.playerCamera : pc.transform;
            RaycastHit hit;
            if (Physics.Raycast(cam.position + cam.forward * 1f, cam.forward, out hit, 2000f, ~0, QueryTriggerInteraction.Ignore))
            {
                Teleport(hit.point + hit.normal * 1.2f, fYaw(pc), fPitch(pc), Vector3.zero, Vector3.zero);
                Status("Teleported to crosshair");
            }
            else Status("Nothing under crosshair");
        }

        string SlotFile()
        {
            string dir = Path.Combine(Bootstrap.Dir, "states");
            Directory.CreateDirectory(dir);
            string scene = SceneManager.GetActiveScene().name; if (string.IsNullOrEmpty(scene)) scene = "unknown";
            foreach (var ch in Path.GetInvalidFileNameChars()) scene = scene.Replace(ch, '_');
            return Path.Combine(dir, "states_" + scene + ".txt");
        }
        static string V(Vector3 v) { return v.x.ToString("R", IC) + "," + v.y.ToString("R", IC) + "," + v.z.ToString("R", IC); }
        static float F(string s) { return float.Parse(s, IC); }
        static Vector3 PV(string s) { var p = s.Split(','); return new Vector3(F(p[0]), F(p[1]), F(p[2])); }
        public void SaveSlotsToDisk()
        {
            try
            {
                var sb = new StringBuilder();
                for (int i = 0; i < slots.Length; i++)
                {
                    var s = slots[i]; if (!s.used) continue;
                    sb.Append(i).Append('|').Append(V(s.pos)).Append('|').Append(V(s.vel)).Append('|').Append(V(s.pvel)).Append('|')
                      .Append(s.yaw.ToString("R", IC)).Append('|').Append(s.pitch.ToString("R", IC)).Append('|')
                      .Append(s.magic.ToString("R", IC)).Append('|').Append(s.hp.ToString("R", IC)).Append('\n');
                }
                File.WriteAllText(SlotFile(), sb.ToString());
            }
            catch (Exception e) { Bootstrap.Log("save slots: " + e.Message); }
        }
        void LoadSlotsFromDisk()
        {
            for (int i = 0; i < slots.Length; i++) slots[i] = new State();
            try
            {
                var f = SlotFile(); if (!File.Exists(f)) return;
                foreach (var line in File.ReadAllLines(f))
                {
                    var p = line.Split('|'); if (p.Length < 8) continue;
                    int i = int.Parse(p[0]); if (i < 0 || i >= slots.Length) continue;
                    slots[i] = new State { pos = PV(p[1]), vel = PV(p[2]), pvel = PV(p[3]), yaw = F(p[4]), pitch = F(p[5]), magic = F(p[6]), hp = F(p[7]), used = true };
                }
            }
            catch (Exception e) { Bootstrap.Log("load slots: " + e.Message); }
        }

        // ================= triggers =================
        public void ScanTriggers()
        {
            triggers.Clear();
            int killMask = pc != null ? pc.resetMask.value : 0;
            var all = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None);
            foreach (var c in all)
            {
                if (c == null || !c.enabled) continue;
                bool isKill = ((1 << c.gameObject.layer) & killMask) != 0;
                if (!c.isTrigger && !isKill) continue;
                if (pc != null && c.transform.IsChildOf(pc.transform)) continue;
                var ti = new TrigInfo { col = c };
                var go = c.gameObject;
                var cp = go.GetComponent<Checkpoint>();
                var warp = go.GetComponent<CollisionWarp>();
                var ct = go.GetComponent<CollisionTrigger>();
                var sb = new StringBuilder();
                if (isKill) { ti.cat = Cat.Kill; ti.title = "Kill / reset"; }
                else if (cp != null) { ti.cat = Cat.Checkpoint; ti.title = "Checkpoint"; ti.target = cp.RespawnPoint; }
                else if (warp != null) { ti.cat = Cat.Warp; ti.title = "Warp  x" + warp.SpeedMultiplier.ToString("0.##", IC); ti.target = warp.warpPoint; }
                else if (go.GetComponent<Bouncer>() != null) { ti.cat = Cat.Bounce; ti.title = "Bouncer"; }
                else if (go.GetComponent<TriggerEffect>() != null) { ti.cat = Cat.Effect; ti.title = "Effect  " + go.GetComponent<TriggerEffect>().ID; }
                else if (ct != null)
                {
                    ti.cat = Cat.Event; ti.title = "Trigger";
                    bool isCp = DescribeEvent(ct.OnPlayerEnter, "enter", sb) | DescribeEvent(ct.OnPlayerStay, "stay", sb) | DescribeEvent(ct.OnPlayerExit, "exit", sb);
                    if (isCp) { ti.cat = Cat.Checkpoint; ti.title = "Checkpoint"; }
                    ti.target = FindCheckpointTarget(ct);
                }
                else
                {
                    ti.cat = Cat.Other; ti.title = "Trigger";
                    foreach (var m in go.GetComponents<MonoBehaviour>()) if (m != null) sb.Append(sb.Length > 0 ? ", " : "").Append(m.GetType().Name);
                }
                ti.detail = go.name + (sb.Length > 0 ? "\n" + sb.ToString() : "");
                triggers.Add(ti);
            }
        }

        static bool DescribeEvent(UnityEventBase ev, string tag, StringBuilder sb)
        {
            bool cp = false;
            if (ev == null) return false;
            int n = ev.GetPersistentEventCount();
            for (int i = 0; i < n; i++)
            {
                var t = ev.GetPersistentTarget(i); var m = ev.GetPersistentMethodName(i);
                string tn = t == null ? "null" : (t is Component ? ((Component)t).gameObject.name : t.name);
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(tag).Append(" > ").Append(tn).Append('.').Append(m);
                if (t is Checkpoint || m == "SaveCheckpoint" || m == "SaveCurrentCheckpoint") cp = true;
            }
            return cp;
        }
        static Transform FindCheckpointTarget(CollisionTrigger ct)
        {
            foreach (var ev in new UnityEventBase[] { ct.OnPlayerEnter, ct.OnPlayerStay, ct.OnPlayerExit })
            {
                if (ev == null) continue;
                for (int i = 0; i < ev.GetPersistentEventCount(); i++) { var t = ev.GetPersistentTarget(i) as Checkpoint; if (t != null) return t.RespawnPoint; }
            }
            return null;
        }

        void UpdateInside()
        {
            inside.Clear();
            if (pc == null || pc.capsule == null) return;
            var cap = pc.capsule; var tr = cap.transform;
            float r = cap.radius * Mathf.Max(Mathf.Abs(tr.lossyScale.x), Mathf.Abs(tr.lossyScale.z));
            float hgt = Mathf.Max(cap.height * Mathf.Abs(tr.lossyScale.y), 2 * r);
            Vector3 c = tr.TransformPoint(cap.center);
            Vector3 up = tr.up * (hgt / 2 - r);
            int n = Physics.OverlapCapsuleNonAlloc(c - up, c + up, r + 0.05f, overlapBuf, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++) if (overlapBuf[i] != null && overlapBuf[i] != cap) inside.Add(overlapBuf[i]);
        }

        public bool CatOn(Cat c)
        {
            switch (c)
            {
                case Cat.Checkpoint: return catCheckpoint; case Cat.Kill: return catKill; case Cat.Warp: return catWarp;
                case Cat.Bounce: return catBounce; case Cat.Effect: return catEffect; case Cat.Event: return catEvent; default: return catOther;
            }
        }
        public static Color CatColor(Cat c)
        {
            switch (c)
            {
                case Cat.Checkpoint: return Ui.Hex(0x3DFF9A); case Cat.Kill: return Ui.Hex(0xFF4D63); case Cat.Warp: return Ui.Hex(0x47D7FF);
                case Cat.Bounce: return Ui.Hex(0xFF6BE6); case Cat.Effect: return Ui.Hex(0xFFB547); case Cat.Event: return Ui.Hex(0xFFE55C); default: return Ui.Hex(0xA4ADC2);
            }
        }

        // ================= world geometry =================
        void BuildWorld(Camera cam)
        {
            world.SetCamera(cam, lineWidth);
            Vector3 cp = cam.transform.position;

            if (showTriggers)
            {
                foreach (var t in triggers)
                {
                    if (t.col == null || !t.col.enabled || !t.col.gameObject.activeInHierarchy || !CatOn(t.cat)) continue;
                    var b = t.col.bounds;
                    float dist = (b.ClosestPoint(cp) - cp).magnitude;
                    if (dist > drawDistance) continue;
                    bool isIn = inside.Contains(t.col);
                    var col = CatColor(t.cat);
                    float fade = Mathf.Clamp01(1.25f - dist / drawDistance);
                    var edge = isIn ? Color.Lerp(col, Color.white, 0.55f) : col; edge.a = fade;
                    var fill = col; fill.a = (isIn ? 0.22f : 0.09f) * fade;
                    AddCollider(t.col, edge, isIn ? 1.8f : 1f, showFills ? fill : Color.clear, false);
                    if (t.target != null)
                    {
                        Vector3 rp = t.target.position;
                        var link = col; link.a = 0.45f * fade;
                        world.Line(b.center, rp, link, 0.6f);
                        if (t.cat == Cat.Checkpoint) RespawnMarker(rp, t.target.forward, col, 0.8f);
                        else world.Diamond(rp, 0.35f, col, 1f);
                    }
                    if (showLabels && dist < labelDistance)
                        labels.Add(new Label { p = b.center, title = t.title, detail = t.detail, c = col, dist = dist, inside = isIn });
                }
                var cm = CheckpointManager.Instance;
                if (cm != null && cm.currentCheckpoint != Vector3.zero)
                {
                    RespawnMarker(cm.currentCheckpoint, cm.checkpointForward, Color.white, 1.4f);
                    labels.Add(new Label { p = cm.currentCheckpoint + Vector3.up * 2.2f, title = "Current respawn", detail = null, c = Color.white, dist = (cm.currentCheckpoint - cp).magnitude, inside = false });
                }
            }

            if (showCollision)
            {
                int killMask = pc.resetMask.value;
                foreach (var c in nearColliders)
                {
                    if (c == null || !c.enabled || c.transform.IsChildOf(pc.transform)) continue;
                    bool kill = ((1 << c.gameObject.layer) & killMask) != 0;
                    var col = kill ? Ui.Hex(0xFF4D63) : (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic ? Ui.Hex(0x8FA8FF) : Ui.Hex(0xC9D2E3));
                    col.a = kill ? 0.9f : 0.55f;
                    AddCollider(c, col, 0.55f, Color.clear, collisionMeshWire);
                }
            }

            if (showTrail && trailPts.Count > 1)
            {
                for (int i = 1; i < trailPts.Count; i++)
                {
                    var c = Ui.SpeedColor(trailSpd[i]); c.a = 0.35f + 0.65f * i / trailPts.Count;
                    world.Line(trailPts[i - 1], trailPts[i], c, 1.2f);
                }
            }

            DrawTeeth(cam);
            DrawBackfaces(cam);

            if (showArrow && pc.rb != null)
            {
                var v = pc.rb.linearVelocity; var p = pc.transform.position;
                if (pc.capsule != null) p = pc.capsule.bounds.min; p = new Vector3(pc.transform.position.x, p.y + 0.05f, pc.transform.position.z);
                var hv = new Vector3(v.x, 0, v.z);
                if (hv.sqrMagnitude > 0.04f) world.Arrow(p, p + hv * 0.12f, Ui.Hex(0x47D7FF), 1.6f);
                if (Mathf.Abs(v.y) > 0.2f) world.Arrow(p, p + Vector3.up * v.y * 0.12f, Ui.Hex(0xFF6BE6), 1.3f);
            }
            try { DrawPracticeWorld(cam); } catch { }
            try { DrawTrainersWorld(cam); } catch { }
        }

        void RespawnMarker(Vector3 p, Vector3 fwd, Color c, float w)
        {
            world.Ring(p, 0.7f, c, w);
            var beam = c; beam.a = 0.6f;
            world.Line(p, p + Vector3.up * 2f, beam, w);
            fwd.y = 0; if (fwd.sqrMagnitude > 0.001f) world.Arrow(p + Vector3.up * 0.05f, p + Vector3.up * 0.05f + fwd.normalized * 1.6f, c, w);
        }

        static readonly int[] boxEdges = { 0, 1, 1, 3, 3, 2, 2, 0, 4, 5, 5, 7, 7, 6, 6, 4, 0, 4, 1, 5, 2, 6, 3, 7 };
        static readonly int[] boxFaces = { 0, 1, 3, 2, 4, 6, 7, 5, 0, 4, 5, 1, 2, 3, 7, 6, 0, 2, 6, 4, 1, 5, 7, 3 };
        readonly Vector3[] bp = new Vector3[8];
        void AddBox(Matrix4x4 m, Vector3 center, Vector3 size, Color c, float w, Color fill)
        {
            var h = size * 0.5f;
            for (int i = 0; i < 8; i++)
                bp[i] = m.MultiplyPoint3x4(center + new Vector3((i & 1) != 0 ? h.x : -h.x, (i & 2) != 0 ? h.y : -h.y, (i & 4) != 0 ? h.z : -h.z));
            if (fill.a > 0.001f)
                for (int f = 0; f < boxFaces.Length; f += 4) world.Quad(bp[boxFaces[f]], bp[boxFaces[f + 1]], bp[boxFaces[f + 2]], bp[boxFaces[f + 3]], fill);
            for (int i = 0; i < boxEdges.Length; i += 2) world.Line(bp[boxEdges[i]], bp[boxEdges[i + 1]], c, w);
        }

        void AddCollider(Collider col, Color c, float w, Color fill, bool meshWire)
        {
            var tr = col.transform;
            var box = col as BoxCollider;
            if (box != null) { AddBox(tr.localToWorldMatrix, box.center, box.size, c, w, fill); return; }
            var sph = col as SphereCollider;
            if (sph != null)
            {
                var s = tr.lossyScale; float r = sph.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                var ctr = tr.TransformPoint(sph.center);
                world.Circle(ctr, tr.right, tr.up, r, c, w); world.Circle(ctr, tr.right, tr.forward, r, c, w); world.Circle(ctr, tr.up, tr.forward, r, c, w);
                return;
            }
            var cap = col as CapsuleCollider;
            if (cap != null)
            {
                var s = tr.lossyScale;
                Vector3 axis = cap.direction == 0 ? tr.right : cap.direction == 2 ? tr.forward : tr.up;
                float axisScale = cap.direction == 0 ? Mathf.Abs(s.x) : cap.direction == 2 ? Mathf.Abs(s.z) : Mathf.Abs(s.y);
                float rs = cap.direction == 0 ? Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)) : cap.direction == 2 ? Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y)) : Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
                float r = cap.radius * rs; float half = Mathf.Max(cap.height * axisScale * 0.5f - r, 0f);
                var ctr = tr.TransformPoint(cap.center);
                Vector3 a1 = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up).normalized;
                Vector3 a2 = Vector3.Cross(axis, a1).normalized;
                var top = ctr + axis * half; var bot = ctr - axis * half;
                world.Circle(top, a1, a2, r, c, w); world.Circle(bot, a1, a2, r, c, w);
                world.Line(top + a1 * r, bot + a1 * r, c, w); world.Line(top - a1 * r, bot - a1 * r, c, w);
                world.Line(top + a2 * r, bot + a2 * r, c, w); world.Line(top - a2 * r, bot - a2 * r, c, w);
                world.Circle(top, a1, axis, r, c, w, 10, 0, 180); world.Circle(top, a2, axis, r, c, w, 10, 0, 180);
                world.Circle(bot, a1, -axis, r, c, w, 10, 0, 180); world.Circle(bot, a2, -axis, r, c, w, 10, 0, 180);
                return;
            }
            var mc = col as MeshCollider;
            if (mc != null && mc.sharedMesh != null)
            {
                var mesh = mc.sharedMesh;
                if (meshWire)
                {
                    var edges = GetMeshEdges(mesh);
                    if (edges != null)
                    {
                        var m = tr.localToWorldMatrix;
                        for (int i = 0; i + 1 < edges.Length; i += 2) world.Line(m.MultiplyPoint3x4(edges[i]), m.MultiplyPoint3x4(edges[i + 1]), c, w);
                        return;
                    }
                }
                AddBox(tr.localToWorldMatrix, mesh.bounds.center, mesh.bounds.size, c, w, fill);
                return;
            }
            var bb = col.bounds; AddBox(Matrix4x4.identity, bb.center, bb.size, c, w, fill);
        }

        Vector3[] GetMeshEdges(Mesh mesh)
        {
            Vector3[] cached;
            if (meshEdgeCache.TryGetValue(mesh, out cached)) return cached;
            Vector3[] result = null;
            try
            {
                if (mesh.isReadable)
                {
                    var v = mesh.vertices; var t = mesh.triangles;
                    if (t.Length / 3 <= 20000)
                    {
                        var set = new HashSet<long>(); var list = new List<Vector3>();
                        for (int i = 0; i + 2 < t.Length; i += 3)
                            for (int e = 0; e < 3; e++)
                            {
                                int a = t[i + e], b = t[i + (e + 1) % 3]; if (a > b) { int x = a; a = b; b = x; }
                                if (set.Add(((long)a << 32) | (uint)b)) { list.Add(v[a]); list.Add(v[b]); }
                            }
                        result = list.ToArray();
                    }
                }
            }
            catch { result = null; }
            meshEdgeCache[mesh] = result;
            return result;
        }

        void OnGUI() { ui.OnGUI(); }

        // called from patch
        public void OnCheckpointSaved()
        {
            splitCount++; lastSplit = segTimer;
            Status("Checkpoint " + splitCount + "   " + segTimer.ToString("0.000", IC) + "s");
        }
        public void ApplyUiScale(float s) { uiScale = s; cfgUiScale.Value = s.ToString(IC); Cfg.Save(); }
        public void ApplyLineWidth(float w) { lineWidth = w; cfgLineWidth.Value = w.ToString(IC); Cfg.Save(); }
    }

    // =====================================================================================
    //  World-space line renderer. Lines are real geometry drawn by the game camera,
    //  so they stay locked to the world. Camera-facing quads give constant pixel width.
    // =====================================================================================
    public class WorldLines
    {
        Mesh mesh;
        Material front, behind;
        readonly List<Vector3> v = new List<Vector3>(65536);
        readonly List<Color32> c = new List<Color32>(65536);
        readonly List<int> idx = new List<int>(98304);
        Vector3 camPos; float pxToWorld = 0.001f, basePx = 2.5f;
        bool failed;
        const int MaxVerts = 400000;

        public void Begin() { v.Clear(); c.Clear(); idx.Clear(); }

        public void SetCamera(Camera cam, float px)
        {
            camPos = cam.transform.position; basePx = px;
            float vfov = cam.fieldOfView * Mathf.Deg2Rad;
            pxToWorld = 2f * Mathf.Tan(vfov * 0.5f) / Mathf.Max(1, cam.pixelHeight);
        }

        public void Line(Vector3 a, Vector3 b, Color col, float widthMul)
        {
            if (v.Count > MaxVerts) return;
            Vector3 d = b - a; if (d.sqrMagnitude < 1e-8f) return;
            float wa = basePx * widthMul * 0.5f * pxToWorld * Mathf.Max((a - camPos).magnitude, 0.05f);
            float wb = basePx * widthMul * 0.5f * pxToWorld * Mathf.Max((b - camPos).magnitude, 0.05f);
            Vector3 sa = Vector3.Cross(d, camPos - a); Vector3 sb = Vector3.Cross(d, camPos - b);
            if (sa.sqrMagnitude < 1e-10f) sa = Vector3.Cross(d, Vector3.up); if (sb.sqrMagnitude < 1e-10f) sb = sa;
            sa = sa.normalized * wa; sb = sb.normalized * wb;
            int i = v.Count;
            v.Add(a - sa); v.Add(a + sa); v.Add(b + sb); v.Add(b - sb);
            Color32 cc = col; c.Add(cc); c.Add(cc); c.Add(cc); c.Add(cc);
            idx.Add(i); idx.Add(i + 1); idx.Add(i + 2); idx.Add(i); idx.Add(i + 2); idx.Add(i + 3);
        }

        public void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Color col)
        {
            if (v.Count > MaxVerts) return;
            int i = v.Count;
            v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
            Color32 cc = col; c.Add(cc); c.Add(cc); c.Add(cc); c.Add(cc);
            idx.Add(i); idx.Add(i + 1); idx.Add(i + 2); idx.Add(i); idx.Add(i + 2); idx.Add(i + 3);
        }

        public void Circle(Vector3 ctr, Vector3 ax1, Vector3 ax2, float r, Color col, float w, int n = 24, float start = 0f, float arc = 360f)
        {
            Vector3 prev = ctr + (ax1 * Mathf.Cos(start * Mathf.Deg2Rad) + ax2 * Mathf.Sin(start * Mathf.Deg2Rad)) * r;
            for (int i = 1; i <= n; i++)
            {
                float a = (start + arc * i / n) * Mathf.Deg2Rad;
                var p = ctr + (ax1 * Mathf.Cos(a) + ax2 * Mathf.Sin(a)) * r;
                Line(prev, p, col, w); prev = p;
            }
        }
        public void Ring(Vector3 p, float r, Color col, float w) { Circle(p, Vector3.right, Vector3.forward, r, col, w, 32); }
        public void Diamond(Vector3 p, float s, Color col, float w)
        {
            Vector3 u = Vector3.up * s, x = Vector3.right * s, z = Vector3.forward * s;
            Line(p + u, p + x, col, w); Line(p + u, p - x, col, w); Line(p + u, p + z, col, w); Line(p + u, p - z, col, w);
            Line(p - u, p + x, col, w); Line(p - u, p - x, col, w); Line(p - u, p + z, col, w); Line(p - u, p - z, col, w);
        }
        public void Arrow(Vector3 a, Vector3 b, Color col, float w)
        {
            Line(a, b, col, w);
            var d = b - a; float len = d.magnitude; if (len < 0.01f) return;
            var n = d / len; var side = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            float hs = Mathf.Min(0.5f, len * 0.35f);
            Line(b, b - n * hs + side * hs * 0.6f, col, w); Line(b, b - n * hs - side * hs * 0.6f, col, w);
        }

        void EnsureMats()
        {
            if (front != null || failed) return;
            var sh = Shader.Find("Hidden/Internal-Colored");
            if (sh == null) { failed = true; Bootstrap.Log("WorldLines: Hidden/Internal-Colored not found"); return; }
            front = MakeMat(sh, 4 /*LessEqual*/, 1f);
            behind = MakeMat(sh, 5 /*Greater*/, 0.32f);
            mesh = new Mesh { name = "SMT_Lines", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.MarkDynamic();
            mesh.hideFlags = HideFlags.HideAndDontSave;
        }
        static Material MakeMat(Shader sh, int ztest, float alpha)
        {
            var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 4000 };
            m.SetInt("_SrcBlend", 5); m.SetInt("_DstBlend", 10); m.SetInt("_Cull", 0); m.SetInt("_ZWrite", 0); m.SetInt("_ZTest", ztest);
            m.SetColor("_Color", new Color(1, 1, 1, alpha));
            return m;
        }

        public void End(Camera cam, bool xray)
        {
            if (cam == null) return;
            EnsureMats(); if (failed) return;
            mesh.Clear(false);
            if (v.Count == 0) return;
            mesh.SetVertices(v); mesh.SetColors(c); mesh.SetTriangles(idx, 0, false);
            mesh.bounds = new Bounds(camPos, Vector3.one * 200000f);
            int layer = 0;
            int mask = cam.cullingMask;
            for (int l = 0; l < 32; l++) if ((mask & (1 << l)) != 0) { layer = l; break; }
            if (xray) Graphics.DrawMesh(mesh, Matrix4x4.identity, behind, layer, cam, 0, null, false, false, false);
            Graphics.DrawMesh(mesh, Matrix4x4.identity, front, layer, cam, 0, null, false, false, false);
        }
    }

    // =====================================================================================
    //  UI: styles, HUD, labels, menu
    // =====================================================================================
    public partial class Ui
    {
        readonly Plugin p;
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static Color Hex(int rgb, float a = 1f) { return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a); }

        // palette
        static readonly Color Bg = Hex(0x0C0F16, 0.94f), Bg2 = Hex(0x161B26, 1f), Bg3 = Hex(0x1F2636, 1f), Line = Hex(0x2A3347, 1f);
        static readonly Color Txt = Hex(0xE8ECF4), Sub = Hex(0x8D96AB), Accent = Hex(0x7AA2FF), Accent2 = Hex(0xB18CFF);
        static readonly Color Good = Hex(0x3DFF9A), Warn = Hex(0xFFB547), Bad = Hex(0xFF4D63);

        Font sans, sansBold, mono;
        GUIStyle sHint, sKeyBig;
        GUIStyle sTitle, sBody, sSub, sMono, sMonoBig, sSpeed, sUnit, sLabelTitle, sLabelBody, sBtn, sBtnOn, sTab, sTabOn, sTrack, sThumb, sInvisible, sToast, sKey, sWindow, sSection;
        Texture2D white, round6, round10, round16, circle, sliderTrack;
        bool init;
        readonly Dictionary<Texture2D, GUIStyle> bgCache = new Dictionary<Texture2D, GUIStyle>();
        float hudContentH = 360f;
        float S = 1f;           // current scale
        Rect win = new Rect(0, 0, 560, 660);
        bool winPlaced;
        int tab;
        Vector2 scroll;
        static readonly string[] tabs = { "Movement", "Save states", "Spawn", "Teeth", "Visualize", "HUD", "Speedrun", "Practice", "Segments", "Replays", "Trainers", "Keys" };

        public Ui(Plugin plugin) { p = plugin; }

        public static Color SpeedColor(float h)
        {
            float t = Mathf.Clamp01(h / 60f);
            if (t < 0.33f) return Color.Lerp(Hex(0xE8ECF4), Hex(0x47D7FF), t / 0.33f);
            if (t < 0.66f) return Color.Lerp(Hex(0x47D7FF), Hex(0xB18CFF), (t - 0.33f) / 0.33f);
            return Color.Lerp(Hex(0xB18CFF), Hex(0xFF5FA2), (t - 0.66f) / 0.34f);
        }

        // ---------- textures ----------
        static Texture2D RoundTex(int size, float radius, Color col)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, radius, size - radius), cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    float a = Mathf.Clamp01(radius - d + 0.5f);
                    px[y * size + x] = new Color(col.r, col.g, col.b, col.a * a);
                }
            t.SetPixels(px); t.Apply();
            return t;
        }
        static Texture2D TrackTex()
        {
            int w = 32, h = 20; float r = 3f;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float cy = h / 2f; float cx = Mathf.Clamp(x + 0.5f, r, w - r);
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    px[y * w + x] = new Color(1, 1, 1, Mathf.Clamp01(r - d + 0.5f));
                }
            t.SetPixels(px); t.Apply(); return t;
        }

        static GUIStyle Bg9(Texture2D tex, int border)
        {
            var s = new GUIStyle(); s.normal.background = tex; s.border = new RectOffset(border, border, border, border); return s;
        }

        void Init()
        {
            init = true;
            try { sans = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Segoe UI Symbol", "Arial" }, 16); } catch { }
            // Unity 6.3 IMGUI mixes up text between different runtime fonts, so use exactly one font everywhere.
            if (sans == null) sans = GUI.skin.font;
            sansBold = sans; mono = sans;
            white = RoundTex(4, 0.01f, Color.white);
            round6 = RoundTex(24, 6f, Color.white);
            round10 = RoundTex(32, 10f, Color.white);
            round16 = RoundTex(48, 16f, Color.white);
            circle = RoundTex(32, 16f, Color.white);
            sliderTrack = TrackTex();
        }

        GUIStyle Txt_(Font f, int size, Color col, FontStyle fs = FontStyle.Normal, TextAnchor a = TextAnchor.UpperLeft)
        {
            var s = new GUIStyle(GUI.skin.label) { font = f, fontSize = Mathf.Max(6, Mathf.RoundToInt(size * S)), alignment = a, fontStyle = FontStyle.Normal, richText = true, wordWrap = false, clipping = TextClipping.Overflow };
            s.normal.textColor = col; s.padding = new RectOffset(0, 0, 0, 0); s.margin = new RectOffset(0, 0, 0, 0);
            return s;
        }

        float builtFor = -1f;
        void BuildStyles()
        {
            if (Mathf.Approximately(builtFor, S)) return;
            builtFor = S;
            sTitle = Txt_(sansBold, 13, Accent, FontStyle.Bold);
            sSection = Txt_(sansBold, 12, Sub, FontStyle.Bold);
            sBody = Txt_(sans, 16, Txt);
            sSub = Txt_(sans, 14, Sub);
            sMono = Txt_(mono, 16, Txt);
            sMonoBig = Txt_(mono, 24, Txt, FontStyle.Bold);
            sSpeed = Txt_(mono, 46, Txt, FontStyle.Bold, TextAnchor.MiddleCenter);
            sUnit = Txt_(sans, 14, Sub, FontStyle.Normal, TextAnchor.MiddleLeft);
            sLabelTitle = Txt_(sansBold, 15, Txt, FontStyle.Bold);
            sLabelBody = Txt_(mono, 12, Sub);
            sToast = Txt_(sansBold, 20, Txt, FontStyle.Bold, TextAnchor.MiddleCenter);
            sKey = Txt_(sansBold, 13, Txt, FontStyle.Bold, TextAnchor.MiddleCenter);
            sKeyBig = Txt_(sansBold, 16, Txt, FontStyle.Bold, TextAnchor.MiddleCenter);
            sHint = Txt_(sans, 13, Sub); sHint.wordWrap = true; sHint.clipping = TextClipping.Clip;
            tintCache.Clear();

            sBtn = new GUIStyle { font = sansBold, fontSize = Mathf.RoundToInt(15 * S), alignment = TextAnchor.MiddleCenter, border = new RectOffset(10, 10, 10, 10), padding = new RectOffset((int)(14 * S), (int)(14 * S), (int)(8 * S), (int)(8 * S)), margin = new RectOffset((int)(3 * S), (int)(3 * S), (int)(3 * S), (int)(3 * S)) };
            sBtn.normal.background = round10; sBtn.normal.textColor = Txt;
            sBtn.hover.background = round10; sBtn.hover.textColor = Color.white;
            sBtn.active.background = round10; sBtn.active.textColor = Color.white;
            sBtnOn = new GUIStyle(sBtn); sBtnOn.normal.textColor = Hex(0x0C0F16); sBtnOn.hover.textColor = Hex(0x0C0F16);
            sTab = new GUIStyle(sBtn) { fontSize = Mathf.RoundToInt(14 * S) };
            sTabOn = new GUIStyle(sTab); sTabOn.normal.textColor = Hex(0x0C0F16); sTabOn.hover.textColor = Hex(0x0C0F16);
            sTrack = new GUIStyle { border = new RectOffset(6, 6, 0, 0), fixedHeight = 20 * S, margin = new RectOffset(4, 4, (int)(6 * S), (int)(6 * S)) };
            sTrack.normal.background = sliderTrack;
            sThumb = new GUIStyle { fixedWidth = 18 * S, fixedHeight = 18 * S, margin = new RectOffset(0, 0, (int)(1 * S), 0) };
            sThumb.normal.background = circle; sThumb.hover.background = circle; sThumb.active.background = circle;
            sInvisible = new GUIStyle();
            sWindow = new GUIStyle(); // drawn manually
        }

        // ---------- drawing helpers ----------
        void Box(Rect r, Color c, Texture2D tex = null, int border = 10)
        {
            if (Event.current.type != EventType.Repaint) return;
            var old = GUI.color; GUI.color = c;
            tex = tex ?? round10;
            GUIStyle st;
            if (!bgCache.TryGetValue(tex, out st)) { st = Bg9(tex, tex == round16 ? 16 : tex == round6 ? 6 : tex == circle ? 0 : 10); bgCache[tex] = st; }
            st.Draw(r, false, false, false, false);
            GUI.color = old;
        }
        void Fill(Rect r, Color c) { if (Event.current.type != EventType.Repaint) return; var old = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = old; }
        void Text(Rect r, string t, GUIStyle s, Color? col = null)
        {
            // Unity 6 IMGUI batches text and keeps references, so never share GUIContent or mutate styles.
            GUI.Label(r, new GUIContent(t), col.HasValue ? Tint(s, col.Value) : s);
        }
        void Shadowed(Rect r, string t, GUIStyle s, Color col)
        {
            GUI.Label(new Rect(r.x + 1.5f * S, r.y + 1.5f * S, r.width, r.height), new GUIContent(t), Tint(s, new Color(0, 0, 0, 0.75f * col.a)));
            GUI.Label(r, new GUIContent(t), Tint(s, col));
        }
        Vector2 Size(string t, GUIStyle s) { return s.CalcSize(new GUIContent(t)); }

        // one immutable clone per (style, colour); alpha quantised so fades don't explode the cache
        readonly Dictionary<long, GUIStyle> tintCache = new Dictionary<long, GUIStyle>();
        readonly Dictionary<GUIStyle, int> styleIds = new Dictionary<GUIStyle, int>();
        GUIStyle Tint(GUIStyle s, Color c)
        {
            int sid; if (!styleIds.TryGetValue(s, out sid)) { sid = styleIds.Count + 1; styleIds[s] = sid; }
            Color32 q = c; q.a = (byte)(Mathf.RoundToInt(c.a * 16f) * 255 / 16);
            long key = ((long)sid << 32) | ((long)q.r << 24) | ((long)q.g << 16) | ((long)q.b << 8) | q.a;
            GUIStyle st;
            if (!tintCache.TryGetValue(key, out st)) { st = new GUIStyle(s); st.normal.textColor = q; st.hover.textColor = q; st.active.textColor = q; tintCache[key] = st; }
            return st;
        }

        // =====================================================================
        public void OnGUI()
        {
            if (!init) Init();
            S = Screen.height / 1080f * p.uiScale;
            BuildStyles();
            GUI.depth = -1000;
            if (p.speedrunMode) { DrawSpeedrunScreen(); return; }
            if (p.replayOn) { DrawReplayScreen(); DrawToast(); DrawSpeedrunMsg(); if (p.showMenu) DrawMenu(); return; }

            if ((p.showLabels && p.showTriggers) || (p.showTeeth && p.showTeethLabels) || p.showRouteLine || p.showGhost) DrawLabels();
            if (p.showHud) DrawHud();
            if (p.showEnemyBar) DrawEnemyBar();
            if (p.showRangeCheck && !p.showMenu) DrawRangeBadge();
            if (p.showScoreTotal) DrawScoreTotal();
            if (p.showTimer) DrawTimer();
            if (!p.showMenu) DrawTrainerHud();
            DrawSpeedrunMsg();
            DrawToast();
            if (p.showMenu) DrawMenu();
        }

        // ---------- world labels ----------
        readonly List<int> order = new List<int>();
        readonly List<Rect> placed = new List<Rect>();
        void DrawLabels()
        {
            var cam = Camera.main; if (cam == null || p.labels.Count == 0) return;
            order.Clear(); for (int i = 0; i < p.labels.Count; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                var la = p.labels[a]; var lb = p.labels[b];
                if (la.inside != lb.inside) return la.inside ? -1 : 1;
                return la.dist.CompareTo(lb.dist);
            });
            placed.Clear();
            int shown = 0;
            foreach (int i in order)
            {
                if (shown >= 40) break;
                var l = p.labels[i];
                var sp = cam.WorldToScreenPoint(l.p);
                if (sp.z <= 0.1f) continue;
                float x = sp.x, y = Screen.height - sp.y;
                if (x < -200 || x > Screen.width + 200 || y < -100 || y > Screen.height + 100) continue;
                bool detail = l.detail != null && (l.inside || (l.always ? l.dist < 120f : l.dist < p.labelDistance * 0.45f));
                string body = detail ? l.detail : null;
                var ts = Size(l.title, sLabelTitle); var bs = body != null ? sLabelBody.CalcSize(new GUIContent(body)) : Vector2.zero;
                float pad = 8 * S, bar = 4 * S;
                float w = Mathf.Max(ts.x, bs.x) + pad * 2 + bar, h = ts.y + (body != null ? bs.y + 3 * S : 0) + pad * 1.4f;
                var r = new Rect(x - w / 2, y - h - 10 * S, w, h);
                bool overlap = false; foreach (var q in placed) if (q.Overlaps(r)) { overlap = true; break; }
                if (overlap && !l.inside) continue;
                placed.Add(r); shown++;
                float a = l.always ? Mathf.Clamp(1.2f - l.dist / 1500f, 0.55f, 1f) : Mathf.Clamp01(1.3f - l.dist / p.labelDistance);
                Box(r, new Color(Bg.r, Bg.g, Bg.b, 0.9f * a), round6);
                var c = l.c; c.a = a;
                Box(new Rect(r.x, r.y, bar + 3 * S, r.height), c, round6);
                Fill(new Rect(r.x + bar, r.y, 3 * S, r.height), new Color(Bg.r, Bg.g, Bg.b, 0.9f * a));
                Text(new Rect(r.x + bar + pad, r.y + pad * 0.6f, w, ts.y), l.title, sLabelTitle, new Color(c.r, c.g, c.b, a));
                if (body != null) Text(new Rect(r.x + bar + pad, r.y + pad * 0.6f + ts.y + 2 * S, w, bs.y), body, sLabelBody, new Color(Txt.r, Txt.g, Txt.b, 0.8f * a));
                // stem to the anchor point
                Fill(new Rect(x - 1 * S, r.yMax, 2 * S, 10 * S), new Color(c.r, c.g, c.b, 0.8f * a));
            }
        }

        // ---------- HUD ----------
        void DrawRangeBadge()
        {
            if (p.rangeState == 0) return;
            string t; Color c;
            switch (p.rangeState)
            {
                case 1: t = "IN RANGE  " + p.rangeTarget + "  " + p.rangeDist.ToString("0") + " u  (" + (p.rangeDist / Plugin.FireballSpeed).ToString("0.0") + " s)"; c = Hex(0x46D18A); break;
                case 3: t = "TOO FAR  " + p.rangeTarget + "  " + p.rangeDist.ToString("0") + " u  (max 200)"; c = Hex(0xE5484D); break;
                case 4: t = "surface  " + p.rangeDist.ToString("0") + " u  (" + (p.rangeDist / Plugin.FireballSpeed).ToString("0.0") + " s)"; c = Sub; break;
                default: t = "beyond fireball range (200 u)"; c = Hex(0xE5484D); break;
            }
            var sz = Size(t, sSub); float w = sz.x + 34 * S, h = 26 * S, x = (Screen.width - w) / 2, y = Screen.height / 2 + 40 * S;
            Box(new Rect(x, y, w, h), new Color(0.05f, 0.06f, 0.09f, 0.75f), round10);
            Box(new Rect(x + 9 * S, y + 8 * S, 10 * S, 10 * S), c, circle);
            Text(new Rect(x + 25 * S, y + 2 * S, sz.x + 6 * S, h), t, sSub, c == Sub ? Sub : Txt);
        }

        void DrawEnemyBar()
        {
            HP h = null; bool recent = p.barTarget != null && Time.time - p.barLastHitTime < 6f;
            if (recent) h = p.barTarget; else if (p.aimTarget != null) h = p.aimTarget;
            if (h == null) return;
            bool dead = Plugin.Dead(h) || Plugin.CurHP(h) <= 0f;
            float max = Mathf.Max(1f, Plugin.MaxHP(h)), cur = Mathf.Max(0f, Plugin.CurHP(h)), trail = h == p.barTarget ? Mathf.Max(cur, p.barShownHP) : cur;
            float W = 640 * S, H = 26 * S, x = (Screen.width - W) / 2, y = 34 * S;
            Box(new Rect(x - 14 * S, y - 30 * S, W + 28 * S, H + 66 * S), new Color(0.05f, 0.06f, 0.09f, 0.82f), round16);
            Text(new Rect(x, y - 26 * S, W * 0.6f, 24 * S), Plugin.EnemyName(h).ToUpperInvariant(), sTitle, Txt);
            string nums = dead ? "DEAD" : (Mathf.CeilToInt(cur) + " / " + Mathf.RoundToInt(max));
            var nsz = Size(nums, sTitle); Text(new Rect(x + W - nsz.x, y - 26 * S, nsz.x + 4 * S, 24 * S), nums, sTitle, Txt);
            Box(new Rect(x, y, W, H), new Color(1f, 1f, 1f, 0.08f), round6);
            Box(new Rect(x, y, W * Mathf.Clamp01(trail / max), H), new Color(1f, 0.92f, 0.75f, 0.85f), round6);
            Box(new Rect(x, y, W * Mathf.Clamp01(cur / max), H), Hex(0xE5484D), round6);
            if (h == p.barTarget)
            {
                string info = "Last hit  -" + p.lastHitAmount.ToString("0.#") + (p.lastHitKind != "" ? "  (" + p.lastHitKind + ")" : "") + "     Hits " + p.hitCount;
                if (p.killTime >= 0f) info += "     Killed in " + p.killTime.ToString("0.00") + " s";
                else if (p.firstHitTime >= 0f && !dead) info += "     " + (Time.time - p.firstHitTime).ToString("0.00") + " s";
                Text(new Rect(x, y + H + 6 * S, W, 22 * S), info, sSub, Sub);
            }
            else Text(new Rect(x, y + H + 6 * S, W, 22 * S), "Your blast: " + (50f * Plugin.PlayerDamageMult()).ToString("0.#") + " direct, x2 airshot", sSub, Sub);
        }

        void DrawHud()
        {
            float x = 18 * S, y = 18 * S, W = 400 * S, pad = 16 * S, rowH = 24 * S;
            var pc = p.pc;
            // measure height
            float H = pc != null ? hudContentH * S : pad * 2 + 52 * S;
            var panel = new Rect(x, y, W, H);
            Box(panel, Bg, round16);
            // header
            Fill(new Rect(panel.x + pad, panel.y + pad + 18 * S, W - pad * 2, 1 * S), Line);
            Text(new Rect(panel.x + pad, panel.y + pad - 2 * S, W, 20 * S), "SPECTRAL MAP TOOLS", sTitle);
            var hint = "[" + p.binds[0].opt.Value + "] menu";
            Text(new Rect(panel.xMax - pad - Size(hint, sSub).x, panel.y + pad - 2 * S, 200 * S, 20 * S), hint, sSub);
            float cy = panel.y + pad + 28 * S;
            float lx = panel.x + pad, vx = panel.x + pad + 86 * S;

            if (pc == null || pc.rb == null)
            {
                Text(new Rect(lx, cy, W, rowH), "Waiting for player…", sSub);
                return;
            }
            var pos = pc.rb.position; var v = pc.rb.linearVelocity;
            float h = new Vector2(v.x, v.z).magnitude;
            var camT = pc.playerCamera != null ? pc.playerCamera : pc.transform; var f = camT.forward;

            // speed block
            Text(new Rect(lx, cy, 90 * S, rowH), "SPEED", sSection);
            string hs = h.ToString("0.00", IC);
            Text(new Rect(vx, cy - 6 * S, 200 * S, 30 * S), hs, sMonoBig, SpeedColor(h));
            float hsW = Size(hs, sMonoBig).x;
            Text(new Rect(vx + hsW + 6 * S, cy + 2 * S, 60 * S, 20 * S), "u/s", sSub);
            Text(new Rect(vx + 170 * S, cy, 200 * S, rowH), "peak " + p.peakH.ToString("0.0", IC), sSub);
            cy += 32 * S;
            Row(ref cy, "VELOCITY", "<color=#8D96AB>v</color> " + Num(v.y, 7) + "   <color=#8D96AB>3D</color> " + Num(v.magnitude, 6));
            Row(ref cy, "", "<color=#8D96AB>x</color> " + Num(v.x, 7) + "  <color=#8D96AB>z</color> " + Num(v.z, 7));
            cy += 6 * S; Fill(new Rect(lx, cy - 3 * S, W - pad * 2, 1 * S), Line); cy += 4 * S;
            Row(ref cy, "POSITION", "<color=#8D96AB>x</color> " + Num(pos.x, 9, "0.000") + " <color=#8D96AB>y</color> " + Num(pos.y, 8, "0.000"));
            Row(ref cy, "", "<color=#8D96AB>z</color> " + Num(pos.z, 9, "0.000"));
            Row(ref cy, "VIEW", "<color=#8D96AB>yaw</color> " + Num(Mathf.Repeat(camT.eulerAngles.y, 360f), 7) + "°  <color=#8D96AB>pitch</color> " + Num(-p.Pitch, 6) + "°");
            Row(ref cy, "DIRECTION", Num(f.x, 6, "0.000") + " " + Num(f.y, 6, "0.000") + " " + Num(f.z, 6, "0.000"));
            cy += 6 * S; Fill(new Rect(lx, cy - 3 * S, W - pad * 2, 1 * S), Line); cy += 4 * S;

            // state chips
            Text(new Rect(lx, cy + 2 * S, 90 * S, rowH), "STATE", sSection);
            float chx = vx;
            string st = pc.grappling ? "GRAPPLING" : pc.surfing ? "SURFING" : pc.grounded ? "GROUNDED" : "AIRBORNE";
            Color stc = pc.grappling ? Accent2 : pc.surfing ? Hex(0x47D7FF) : pc.grounded ? Good : Warn;
            chx = Chip(chx, cy, st, stc);
            if (Plugin.Noclip) chx = Chip(chx, cy, "NOCLIP " + p.noclipSpeed.ToString("0", IC), Hex(0xFFE55C));
            if (Plugin.InfMeter) chx = Chip(chx, cy, "∞ METER", Accent);
            if (Plugin.God) chx = Chip(chx, cy, "GOD", Bad);
            if (Plugin.NoKill) chx = Chip(chx, cy, "NO KILL", Bad);
            cy += rowH + 4 * S;

            // bars
            if (p.mm != null) Bar(ref cy, "METER", p.mm.magicPoints, p.mm.maximumMagic, Accent);
            if (p.hp != null) Bar(ref cy, "HEALTH", p.hp.currentHP, p.hp.maxHP, Good);

            // slot + timer
            var s = p.slots[p.slot];
            Row(ref cy, "SLOT", (p.slot + 1) + "/" + p.slots.Length + "  " + (s.used ? "<color=#3DFF9A>● saved</color>" : "<color=#8D96AB>○ empty</color>")
                + "    <color=#8D96AB>timer</color> " + p.segTimer.ToString("0.000", IC) + (p.lastSplit >= 0 ? "  <color=#8D96AB>cp" + p.splitCount + "</color> " + p.lastSplit.ToString("0.000", IC) : ""));
            Row(ref cy, "TEETH", "<color=#FFD34D>" + p.teethCollected + "</color> / " + (p.teethReachable - 1) + " countable  <color=#8D96AB>(+1 bugged)</color>" + (p.spawnedTVs.Count > 0 ? "    <color=#8D96AB>spawned</color> " + p.spawnedTVs.Count : ""));
            if (p.itemCount >= 0) Row(ref cy, "ITEMS", "<color=#FFD34D>" + p.itemCount + "</color> / 8" + (p.itemCount < 8 ? "    <color=#8D96AB>missing: " + MissingItems() + "</color>" : ""));
            if (p.showTriggers && p.inside.Count > 0)
            {
                var sb = new StringBuilder(); foreach (var c in p.inside) if (c != null && c.isTrigger) sb.Append(c.gameObject.name).Append("  ");
                Row(ref cy, "INSIDE", "<color=#FFE55C>" + sb + "</color>");
            }

            if (Event.current.type == EventType.Repaint) hudContentH = (cy - panel.y + pad - 6 * S) / S;
            float gy = panel.yMax + 10 * S;
            if (p.showGraph) { DrawGraph(new Rect(x, gy, W, 96 * S)); gy += 106 * S; }
            if (p.showInput) DrawInput(x, gy);
            if (p.showSpeedo) DrawSpeedo(h);
        }

        string Num(float f, int w, string fmt = "0.00") { return f.ToString(fmt, IC).PadLeft(w, '\u2007'); }

        void Row(ref float cy, string label, string value)
        {
            float pad = 16 * S;
            float lx = 18 * S + pad, vx = lx + 86 * S;
            if (label.Length > 0) Text(new Rect(lx, cy + 2 * S, 90 * S, 22 * S), label, sSection);
            Text(new Rect(vx, cy, 320 * S, 22 * S), value, sMono);
            cy += 24 * S;
        }

        float Chip(float x, float y, string t, Color c)
        {
            var sz = Size(t, sKey); float w = sz.x + 16 * S, h = 22 * S;
            Box(new Rect(x, y, w, h), new Color(c.r, c.g, c.b, 0.18f), round10);
            Text(new Rect(x, y, w, h), t, sKey, c);
            return x + w + 6 * S;
        }

        void Bar(ref float cy, string label, float val, float max, Color c)
        {
            float pad = 16 * S, lx = 18 * S + pad, vx = lx + 86 * S, bw = 400 * S - pad * 2 - 86 * S, bh = 16 * S;
            Text(new Rect(lx, cy + 2 * S, 90 * S, 22 * S), label, sSection);
            var r = new Rect(vx, cy + 3 * S, bw, bh);
            Box(r, Bg3, round6);
            float t = max > 0 ? Mathf.Clamp01(val / max) : 0f;
            if (t > 0.001f) Box(new Rect(r.x, r.y, Mathf.Max(r.height, r.width * t), r.height), c, round6);
            Text(r, val.ToString("0.#", IC) + " / " + max.ToString("0.#", IC), sKey, Color.white);
            cy += 24 * S;
        }

        void DrawGraph(Rect r)
        {
            Box(r, Bg, round16);
            float pad = 12 * S;
            var g = p.graph; int n = g.Length;
            float max = 20f; for (int i = 0; i < n; i++) if (g[i] > max) max = g[i];
            max = Mathf.Ceil(max / 10f) * 10f;
            var inner = new Rect(r.x + pad, r.y + pad + 16 * S, r.width - pad * 2, r.height - pad * 2 - 16 * S);
            Text(new Rect(r.x + pad, r.y + pad - 4 * S, 200 * S, 18 * S), "SPEED HISTORY", sSection);
            Text(new Rect(r.xMax - pad - 120 * S, r.y + pad - 4 * S, 120 * S, 18 * S), "<size=" + Mathf.RoundToInt(12 * S) + ">max " + max.ToString("0", IC) + "</size>", sSub);
            Fill(new Rect(inner.x, inner.y + inner.height * 0.5f, inner.width, 1 * S), new Color(Line.r, Line.g, Line.b, 0.6f));
            float bw = inner.width / n;
            for (int i = 0; i < n; i++)
            {
                float val = g[(p.graphIdx + i) % n];
                float hh = Mathf.Max(1f, inner.height * Mathf.Clamp01(val / max));
                var c = SpeedColor(val); c.a = 0.85f;
                Fill(new Rect(inner.x + i * bw, inner.yMax - hh, Mathf.Max(1f, bw + 0.3f), hh), c);
            }
        }

        void DrawInput(float x, float y)
        {
            float k = 40 * S, gap = 5 * S;
            KeyCap(new Rect(x + k + gap, y, k, k), "W", Plugin.Held(Key.W));
            KeyCap(new Rect(x, y + k + gap, k, k), "A", Plugin.Held(Key.A));
            KeyCap(new Rect(x + k + gap, y + k + gap, k, k), "S", Plugin.Held(Key.S));
            KeyCap(new Rect(x + (k + gap) * 2, y + k + gap, k, k), "D", Plugin.Held(Key.D));
            KeyCap(new Rect(x + (k + gap) * 3 + gap, y + k + gap, k * 2.2f, k), "JUMP", Plugin.Held(Key.Space));
            KeyCap(new Rect(x, y + (k + gap) * 2, k * 1.6f, k * 0.8f), "CTRL", Plugin.Held(Key.LeftCtrl));
            KeyCap(new Rect(x + k * 1.6f + gap, y + (k + gap) * 2, k * 1.6f, k * 0.8f), "SHIFT", Plugin.Held(Key.LeftShift));
            var ms = Mouse.current;
            if (ms != null)
            {
                float mx = x + (k + gap) * 3 + gap + k * 2.2f + gap * 2;
                KeyCap(new Rect(mx, y, k * 0.9f, k * 1.3f), "L", ms.leftButton.isPressed);
                KeyCap(new Rect(mx + k * 0.9f + gap, y, k * 0.9f, k * 1.3f), "R", ms.rightButton.isPressed);
            }
        }

        void KeyCap(Rect r, string t, bool on)
        {
            Box(r, on ? Accent : Bg, round10);
            Text(r, t, sKey, on ? Hex(0x0C0F16) : Sub);
        }

        void DrawSpeedo(float h)
        {
            float cx = Screen.width / 2f, cy = Screen.height * 0.64f;
            string t = h.ToString("0.00", IC);
            var sz = Size(t, sSpeed);
            Shadowed(new Rect(cx - sz.x / 2, cy - sz.y / 2, sz.x, sz.y), t, sSpeed, SpeedColor(h));
            float bw = 220 * S, bh = 5 * S;
            var r = new Rect(cx - bw / 2, cy + sz.y / 2 + 2 * S, bw, bh);
            Box(r, new Color(0, 0, 0, 0.45f), round6);
            float ref_ = Mathf.Max(60f, p.peakH);
            float tt = Mathf.Clamp01(h / ref_);
            if (tt > 0.01f) Box(new Rect(r.x, r.y, Mathf.Max(bh, bw * tt), bh), SpeedColor(h), round6);
            float pk = Mathf.Clamp01(p.peakH / ref_);
            Fill(new Rect(r.x + bw * pk - 1 * S, r.y - 3 * S, 2 * S, bh + 6 * S), new Color(1, 1, 1, 0.7f));
        }

        void DrawToast()
        {
            if (p.statusTimer <= 0f) return;
            float a = Mathf.Clamp01(p.statusTimer / 0.4f);
            var sz = Size(p.statusMsg, sToast);
            float w = sz.x + 40 * S, h = sz.y + 18 * S;
            var r = new Rect(Screen.width / 2f - w / 2, Screen.height * 0.16f, w, h);
            Box(r, new Color(Bg.r, Bg.g, Bg.b, 0.92f * a), round16);
            Box(new Rect(r.x, r.yMax - 3 * S, r.width, 3 * S), new Color(Accent.r, Accent.g, Accent.b, a), round6);
            Text(r, p.statusMsg, sToast, new Color(Txt.r, Txt.g, Txt.b, a));
        }

        // ---------- menu ----------
        void DrawMenu()
        {
            float W = 800 * S, H = 760 * S;
            if (!winPlaced) { win = new Rect(Screen.width - W - 30 * S, 30 * S, W, H); winPlaced = true; }
            win.width = W; win.height = H;
            win = GUI.Window(77001, win, MenuWindow, GUIContent.none, sWindow);
            win.x = Mathf.Clamp(win.x, 0, Screen.width - 60 * S); win.y = Mathf.Clamp(win.y, 0, Screen.height - 60 * S);
        }

        void MenuWindow(int id)
        {
            float W = win.width, H = win.height, pad = 20 * S;
            Box(new Rect(0, 0, W, H), Bg, round16);
            Box(new Rect(0, 0, W, 4 * S), Accent, round6);
            Text(new Rect(pad, pad - 4 * S, W, 24 * S), "SPECTRAL MAP TOOLS", sTitle);
            Text(new Rect(pad, pad + 16 * S, W, 24 * S), "Practice & debug", sSub);
            var close = new Rect(W - pad - 34 * S, pad - 6 * S, 34 * S, 34 * S);
            Box(close, Bg3, round10);
            Text(close, "✕", sKey, Sub);
            if (GUI.Button(close, GUIContent.none, sInvisible)) { p.SetMenu(false); return; }

            // tabs
            float tx = pad, ty = pad + 50 * S;
            for (int i = 0; i < tabs.Length; i++)
            {
                var sz = Size(tabs[i], sTab);
                if (tx + sz.x + 26 * S > W - pad && tx > pad) { tx = pad; ty += 40 * S; }   // wrap onto the next row
                var r = new Rect(tx, ty, sz.x + 26 * S, 34 * S);
                Box(r, i == tab ? Accent : Bg3, round10);
                Text(r, tabs[i], sKey, i == tab ? Hex(0x0C0F16) : Txt);
                if (GUI.Button(r, GUIContent.none, sInvisible)) { tab = i; scroll = Vector2.zero; }
                tx += r.width + 6 * S;
            }

            var area = new Rect(pad, ty + 50 * S, W - pad * 2, H - (ty + 50 * S) - pad);
            GUILayout.BeginArea(area);
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar);
            switch (tab)
            {
                case 0: TabMovement(); break;
                case 1: TabStates(); break;
                case 2: TabSpawn(); break;
                case 3: TabTeeth(); break;
                case 4: TabVisualize(); break;
                case 5: TabHud(); break;
                case 6: TabSpeedrun(); break;
                case 7: TabPractice(); break;
                case 8: TabSegments(); break;
                case 9: TabReplays(); break;
                case 10: TabTrainers(); break;
                case 11: TabKeys(); break;
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.DragWindow(new Rect(0, 0, W, 60 * S));
        }

        // layout widgets
        void Section(string t) { GUILayout.Space(12 * S); GUILayout.Label(new GUIContent(t), sSection); GUILayout.Space(4 * S); }
        void Hint(string t) { GUILayout.Label(new GUIContent(t), sHint); GUILayout.Space(2 * S); }

        bool Switch(bool v, string label, string key = null)
        {
            var r = GUILayoutUtility.GetRect(10, 36 * S, GUILayout.ExpandWidth(true));
            bool hover = r.Contains(Event.current.mousePosition);
            if (hover) Box(r, new Color(1, 1, 1, 0.035f), round10);
            Text(new Rect(r.x + 10 * S, r.y + 8 * S, r.width - 120 * S, 22 * S), label, sBody);
            if (!string.IsNullOrEmpty(key))
            {
                var ks = Size(key, sKey); var kr = new Rect(r.xMax - 70 * S - ks.x - 14 * S, r.y + 8 * S, ks.x + 12 * S, 20 * S);
                Box(kr, Bg3, round6); Text(kr, key, sKey, Sub);
            }
            var tr = new Rect(r.xMax - 58 * S, r.y + 7 * S, 46 * S, 22 * S);
            Box(tr, v ? Accent : Bg3, round10);
            float kx = v ? tr.xMax - 20 * S : tr.x + 2 * S;
            Box(new Rect(kx, tr.y + 2 * S, 18 * S, 18 * S), v ? Hex(0x0C0F16) : Sub, circle);
            if (GUI.Button(r, GUIContent.none, sInvisible)) v = !v;
            return v;
        }

        float Slider(float v, float min, float max, string label, string fmt)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Space(10 * S);
            GUILayout.Label(new GUIContent(label), sBody, GUILayout.Width(170 * S));
            var old = GUI.color; GUI.color = Accent;
            v = GUILayout.HorizontalSlider(v, min, max, sTrack, sThumb, GUILayout.ExpandWidth(true));
            GUI.color = old;
            GUILayout.Label(new GUIContent(v.ToString(fmt, IC)), sMono, GUILayout.Width(80 * S));
            GUILayout.EndHorizontal();
            return v;
        }

        bool Button(string t, bool accent = false, float width = 0)
        {
            var content = new GUIContent(t);
            var r = width > 0 ? GUILayoutUtility.GetRect(width, 38 * S, GUILayout.Width(width)) : GUILayoutUtility.GetRect(content, sBtn, GUILayout.Height(38 * S), GUILayout.ExpandWidth(true));
            bool hover = r.Contains(Event.current.mousePosition);
            Box(r, accent ? (hover ? Color.Lerp(Accent, Color.white, 0.15f) : Accent) : (hover ? Line : Bg3), round10);
            Text(r, t, sKey, accent ? Hex(0x0C0F16) : Txt);
            return GUI.Button(r, GUIContent.none, sInvisible);
        }

        string K(Opt o) { return string.IsNullOrEmpty(o.Value) ? null : o.Value; }
        Opt Key_(string label) { foreach (var b in p.binds) if (b.label == label) return b.opt; return null; }

        void TabMovement()
        {
            Section("FLY");
            bool nc = Switch(Plugin.Noclip, "Noclip / fly", K(Key_("Noclip / fly"))); if (nc != Plugin.Noclip) p.SetNoclip(nc);
            Hint("WASD move · Space up · Ctrl down · Shift fast · Alt slow · mouse wheel changes speed");
            p.noclipSpeed = Slider(p.noclipSpeed, 1f, 200f, "Fly speed", "0");
            p.noclipTriggers = Switch(p.noclipTriggers, "Fly still touches triggers");
            Section("CHEATS");
            Plugin.InfMeter = Switch(Plugin.InfMeter, "Unlimited meter", K(Key_("Unlimited meter")));
            Plugin.God = Switch(Plugin.God, "God mode (no damage)", K(Key_("God mode")));
            Plugin.NoKill = Switch(Plugin.NoKill, "Disable kill / reset zones", K(Key_("Disable kill zones")));
            Section("TIME");
            float ts = Slider(p.timeScale, 0.05f, 2f, "Game speed", "0.00x");
            if (Mathf.Abs(ts - p.timeScale) > 0.001f) { p.timeScale = ts; Time.timeScale = ts; }
            GUILayout.BeginHorizontal(); GUILayout.Space(10 * S);
            foreach (var preset in new[] { 0.1f, 0.25f, 0.5f, 1f })
                if (Button(preset.ToString("0.##", IC) + "x", Mathf.Approximately(p.timeScale, preset))) { p.timeScale = preset; Time.timeScale = preset; }
            GUILayout.EndHorizontal();
            Section("TELEPORT");
            GUILayout.BeginHorizontal();
            if (Button("To checkpoint")) p.TeleportToCheckpoint();
            if (Button("To crosshair")) p.TeleportToCrosshair();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Button("Set checkpoint here")) p.SetCheckpointHere();
            if (Button("Game respawn")) { if (CheckpointManager.Instance != null) CheckpointManager.Instance.ResetPlayerToCheckpoint(false); }
            GUILayout.EndHorizontal();
            Hint("\"Set checkpoint here\" writes to your real save slot.");
        }

        void TabStates()
        {
            Section("SLOT");
            GUILayout.BeginHorizontal();
            if (Button("◀", false, 50 * S)) p.slot = (p.slot + p.slots.Length - 1) % p.slots.Length;
            var s = p.slots[p.slot];
            var r = GUILayoutUtility.GetRect(10, 38 * S, GUILayout.ExpandWidth(true));
            Box(r, Bg2, round10);
            Text(r, "Slot " + (p.slot + 1) + "   " + (s.used ? "<color=#3DFF9A>● saved</color>" : "<color=#8D96AB>○ empty</color>"), sKeyBig);
            if (Button("▶", false, 50 * S)) p.slot = (p.slot + 1) % p.slots.Length;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (Button("Save  [" + (K(Key_("Save state")) ?? "-") + "]", true)) p.SaveState();
            if (Button("Load  [" + (K(Key_("Load state")) ?? "-") + "]", true)) p.LoadState();
            if (Button("Clear", false, 100 * S)) { p.slots[p.slot] = new Plugin.State(); p.SaveSlotsToDisk(); }
            GUILayout.EndHorizontal();
            if (s.used)
                Hint(string.Format(IC, "pos ({0:0.00}, {1:0.00}, {2:0.00})   speed {3:0.00} u/s   meter {4:0}", s.pos.x, s.pos.y, s.pos.z, new Vector2(s.vel.x, s.vel.z).magnitude, s.magic));
            p.restoreVelocity = Switch(p.restoreVelocity, "Restore velocity on load");
            Hint("Off = load standing still. States save your position, view, velocity, meter and health, per level, and survive restarts. Enemies/doors are not saved.");
            Section("ALL SLOTS");
            for (int i = 0; i < p.slots.Length; i++)
            {
                var si = p.slots[i];
                GUILayout.BeginHorizontal();
                var rr = GUILayoutUtility.GetRect(10, 30 * S, GUILayout.ExpandWidth(true));
                bool cur = i == p.slot;
                Box(rr, cur ? new Color(Accent.r, Accent.g, Accent.b, 0.2f) : Bg2, round6);
                Text(new Rect(rr.x + 10 * S, rr.y + 5 * S, rr.width, 22 * S), (i + 1).ToString().PadLeft(2) + "   " + (si.used ? string.Format(IC, "({0:0.0}, {1:0.0}, {2:0.0})   {3:0.0} u/s", si.pos.x, si.pos.y, si.pos.z, new Vector2(si.vel.x, si.vel.z).magnitude) : "<color=#8D96AB>empty</color>"), sMono);
                if (GUI.Button(rr, GUIContent.none, sInvisible)) p.slot = i;
                GUILayout.EndHorizontal();
            }
        }

        void TabSpawn()
        {
            Section("WATCHDOG PRACTICE");
            Hint("The watchdog is the striker at Gore Castle (2000 HP). Respawn brings it back if dead, or heals it to full if alive. Your save is not changed; killing it again counts as a normal kill.");
            GUILayout.BeginHorizontal();
            if (Button("Respawn / heal watchdog", true)) p.RespawnWatchdog();
            if (Button("Teleport to watchdog")) p.TeleportToWatchdog();
            GUILayout.EndHorizontal();
            Section("CARRYABLE OBJECTS");
            Hint("Spawns copies of the small objects you can pick up and carry. Nothing on the map is removed.");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Plugin.PropNames.Length; i++)
                if (Button(Plugin.PropNames[i], p.propType == i)) p.propType = i;
            GUILayout.EndHorizontal();
            Hint("Cycle with [" + (K(Key_("Cycle spawn object")) ?? "-") + "].");
            p.tvOnSurface = Switch(p.tvOnSurface, "Place on the surface you aim at");
            if (!p.tvOnSurface) p.tvDistance = Slider(p.tvDistance, 2f, 60f, "Distance", "0");
            GUILayout.BeginHorizontal();
            if (Button("Spawn " + Plugin.PropNames[p.propType] + "  [" + (K(Key_("Spawn object at crosshair")) ?? "-") + "]", true)) p.SpawnTvAtCrosshair();
            if (Button("Remove last  [" + (K(Key_("Remove last spawned object")) ?? "-") + "]")) p.RemoveLastTv();
            GUILayout.EndHorizontal();
            if (Button("Remove all spawned objects (" + p.spawnedTVs.Count + ")")) p.ClearTvs();
            p.tvPersist = Switch(p.tvPersist, "Keep spawned objects between sessions");
            Hint("Saved per level (where they were last placed) and respawned when the level loads.");
        }

        void TabTeeth()
        {
            Section("TEETH");
            var r0 = GUILayoutUtility.GetRect(10, 44 * S, GUILayout.ExpandWidth(true));
            Box(r0, Bg2, round10);
            Text(new Rect(r0.x + 14 * S, r0.y + 10 * S, r0.width, 26 * S), "<color=#FFD34D>" + p.teethCollected + "</color> / " + (p.teethReachable - 1) + " countable teeth counted   <color=#8D96AB>(23 reachable, but Plasticine Membrane is bugged and can't count · 2 unobtainable)</color>", sBody);
            p.showTeeth = Switch(p.showTeeth, "Show tooth markers", K(Key_("Show teeth")));
            p.showTeethLabels = Switch(p.showTeethLabels, "Tooth labels");
            p.showCollectedTeeth = Switch(p.showCollectedTeeth, "Include collected teeth");
            p.showUnreachableTeeth = Switch(p.showUnreachableTeeth, "Include unreachable teeth");
            GUILayout.BeginHorizontal();
            ToothLegend("available", Plugin.ToothState.Available); ToothLegend("locked", Plugin.ToothState.Locked); ToothLegend("NPC", Plugin.ToothState.FromNpc);
            ToothLegend("collected", Plugin.ToothState.Collected); ToothLegend("unreachable", Plugin.ToothState.Unreachable);
            GUILayout.EndHorizontal();
            Section("ALL TEETH  (click TP to teleport)");
            var list = new List<Plugin.ToothView>(p.teeth);
            list.Sort((a, b) => { int sa = Order(a.state), sb = Order(b.state); return sa != sb ? sa.CompareTo(sb) : a.dist.CompareTo(b.dist); });
            foreach (var t in list)
            {
                var r = GUILayoutUtility.GetRect(10, 40 * S, GUILayout.ExpandWidth(true));
                Box(r, Bg2, round6);
                var c = Plugin.ToothColor(t.state);
                Box(new Rect(r.x + 10 * S, r.y + 14 * S, 12 * S, 12 * S), c, circle);
                Text(new Rect(r.x + 30 * S, r.y + 3 * S, r.width - 160 * S, 20 * S), t.def.name, sBody, t.state == Plugin.ToothState.Collected ? Sub : Txt);
                Text(new Rect(r.x + 30 * S, r.y + 21 * S, r.width - 160 * S, 18 * S), t.stateText, sHint, c);
                if (t.hasPos)
                {
                    Text(new Rect(r.xMax - 150 * S, r.y + 11 * S, 80 * S, 20 * S), t.dist < 100000 ? t.dist.ToString("0", IC) + " u" : "", sSub);
                    var tb = new Rect(r.xMax - 60 * S, r.y + 6 * S, 50 * S, 28 * S);
                    bool hv = tb.Contains(Event.current.mousePosition);
                    Box(tb, hv ? Accent : Bg3, round6); Text(tb, "TP", sKey, hv ? Hex(0x0C0F16) : Txt);
                    if (GUI.Button(tb, GUIContent.none, sInvisible)) p.TeleportToTooth(t);
                }
                GUILayout.Space(3 * S);
            }
        }

        static int Order(Plugin.ToothState s)
        {
            switch (s) { case Plugin.ToothState.Available: return 0; case Plugin.ToothState.Locked: return 1; case Plugin.ToothState.FromNpc: return 2; case Plugin.ToothState.Collected: return 3; default: return 4; }
        }

        void ToothLegend(string label, Plugin.ToothState st)
        {
            var c = Plugin.ToothColor(st); var sz = Size(label, sKey);
            var r = GUILayoutUtility.GetRect(sz.x + 30 * S, 28 * S, GUILayout.Width(sz.x + 30 * S));
            Box(new Rect(r.x + 6 * S, r.y + 9 * S, 10 * S, 10 * S), c, circle);
            Text(new Rect(r.x + 20 * S, r.y, sz.x + 8 * S, r.height), label, sKey, Sub);
        }

        void TabVisualize()
        {
            Section("TRIGGERS");
            bool st = Switch(p.showTriggers, "Show triggers", K(Key_("Show triggers"))); if (st != p.showTriggers) { p.showTriggers = st; if (st) p.ScanTriggers(); }
            GUILayout.BeginHorizontal();
            p.catCheckpoint = Cat(p.catCheckpoint, "Checkpoint", Plugin.Cat.Checkpoint);
            p.catKill = Cat(p.catKill, "Kill", Plugin.Cat.Kill);
            p.catWarp = Cat(p.catWarp, "Warp", Plugin.Cat.Warp);
            p.catBounce = Cat(p.catBounce, "Bounce", Plugin.Cat.Bounce);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            p.catEffect = Cat(p.catEffect, "Effect", Plugin.Cat.Effect);
            p.catEvent = Cat(p.catEvent, "Event", Plugin.Cat.Event);
            p.catOther = Cat(p.catOther, "Other", Plugin.Cat.Other);
            GUILayout.EndHorizontal();
            p.showLabels = Switch(p.showLabels, "Labels");
            p.showFills = Switch(p.showFills, "Tinted volumes");
            p.xray = Switch(p.xray, "See through walls (dimmed)");
            p.drawDistance = Slider(p.drawDistance, 20f, 1000f, "Draw distance", "0");
            p.labelDistance = Slider(p.labelDistance, 10f, 300f, "Label distance", "0");
            if (Button("Rescan  (" + p.triggers.Count + " found)")) p.ScanTriggers();
            Section("COLLISION");
            bool sc = Switch(p.showCollision, "Show collision around you", K(Key_("Show collision"))); if (sc != p.showCollision) p.showCollision = sc;
            p.collisionRadius = Slider(p.collisionRadius, 5f, 200f, "Radius", "0");
            p.collisionMeshWire = Switch(p.collisionMeshWire, "Full mesh wireframe");
            Section("LINES");
            float lw = Slider(p.lineWidth, 1f, 8f, "Line thickness", "0.0"); if (Mathf.Abs(lw - p.lineWidth) > 0.01f) p.ApplyLineWidth(lw);
            Section("GLITCH HUNTING");
            p.showBackfaces = Switch(p.showBackfaces, "Passable-surface scanner (pink)", K(Key_("Passable-surface scanner")));
            Hint("Most level walls are one-sided triangle meshes. Pink marks surfaces whose BACK faces you: walls you are behind, which the player may be able to walk through from your side." + (p.showBackfaces ? "  (" + p.bfCount + " points)" : ""));
            p.backfaceRange = Slider(p.backfaceRange, 5f, 200f, "Scan range", "0");
            Section("ROUTE MAP");
            if (p.scanning) Hint("Scanning the level (" + p.scanStage + ")…  " + (p.scanProgress * 100f).ToString("0") + "%  — please wait, don't close the game.");
            else if (Button("Scan level collision for the route map", true)) p.StartLevelScan();
            Hint(p.scanResult != "" ? p.scanResult : "Measures every floor, wall and mold exactly as the game's physics sees it, so the route map stops guessing. Takes a few minutes.");
            Section("MOVEMENT");
            p.showArrow = Switch(p.showArrow, "Velocity arrow at your feet");
            bool tr = Switch(p.showTrail, "Movement trail (colour = speed)", K(Key_("Movement trail"))); if (tr != p.showTrail) p.showTrail = tr;
        }

        bool Cat(bool v, string label, Plugin.Cat c)
        {
            var col = Plugin.CatColor(c);
            var sz = Size(label, sKey);
            var r = GUILayoutUtility.GetRect(sz.x + 34 * S, 32 * S, GUILayout.Width(sz.x + 34 * S));
            Box(r, v ? new Color(col.r, col.g, col.b, 0.22f) : Bg2, round10);
            Box(new Rect(r.x + 10 * S, r.y + 11 * S, 10 * S, 10 * S), v ? col : Sub, circle);
            Text(new Rect(r.x + 24 * S, r.y, sz.x + 6 * S, r.height), label, sKey, v ? Txt : Sub);
            if (GUI.Button(r, GUIContent.none, sInvisible)) v = !v;
            return v;
        }

        void TabHud()
        {
            Section("PANELS");
            p.showHud = Switch(p.showHud, "Info panel", K(Key_("Toggle HUD")));
            p.showSpeedo = Switch(p.showSpeedo, "Speed under crosshair");
            p.showGraph = Switch(p.showGraph, "Speed history graph");
            p.showInput = Switch(p.showInput, "Input display");
            p.showEnemyBar = Switch(p.showEnemyBar, "Enemy health bar (top of screen)");
            p.showRangeCheck = Switch(p.showRangeCheck, "Fireball range check under the crosshair");
            p.showWorms = Switch(p.showWorms, "Mark the worms (quest slugs)");
            p.showScoreTotal = Switch(p.showScoreTotal, "Combo total + Begsplat target (top right)");
            if (Button("Reset best combo")) p.bestTotal = 0;
            Section("ZOOM");
            Hint("Hold [" + (K(Key_("Zoom (hold)")) ?? "-") + "] to zoom; scroll while holding to change how far.");
            p.zoomFactor = Slider(p.zoomFactor, 1.5f, 12f, "Zoom amount", "0.0");
            Section("SIZE");
            float us = Slider(p.uiScale, 0.5f, 2.5f, "UI scale", "0.00"); if (Mathf.Abs(us - p.uiScale) > 0.005f) p.ApplyUiScale(us);
            Section("STATS");
            if (Button("Reset peak speed")) { p.peakH = p.peakTotal = 0; }
        }

        string MissingItems()
        {
            var l = new List<string>();
            for (int i = 0; i < 8; i++) if (!p.haveItem[i]) l.Add(Plugin.RunItemNames[i]);
            return string.Join(", ", l.ToArray());
        }

        void TabPractice()
        {
            Hint("Segment practice has its own tab now: Segments.");
            Section("PB GHOST");
            p.showGhost = Switch(p.showGhost, "Show a ghost of your PB run while the timer runs");
            bool body = Switch(p.ghostStyle == 0, "Show it as a character (one of the game's NPCs, scaled to your height)");
            bool trail = Switch(p.ghostTrail, "Faint trail behind it (last 1.5 seconds)");
            bool lab = Switch(p.ghostLabel, "Label with the distance to it");
            if ((body ? 0 : 1) != p.ghostStyle || trail != p.ghostTrail || lab != p.ghostLabel) { p.ghostStyle = body ? 0 : 1; p.ghostTrail = trail; p.ghostLabel = lab; p.SaveGhostSettings(); }
            if (p.ghostStyle == 0)
            {
                GUILayout.BeginHorizontal();
                if (Button("Try another character")) p.NextGhostBody();
                GUILayout.EndHorizontal();
                Hint(string.IsNullOrEmpty(p.ghostBodyName) ? "The character is picked from the NPCs in the level the first time the ghost shows." : "Character: " + p.ghostBodyName);
            }
            Hint(p.HasGhost ? "Ghost loaded from your PB's path. It follows the timer, so in segment practice it's where your PB was at that time." : "No PB path yet: finish a run in speedrun mode.");
            Section("ROUTE IN THE GAME");
            p.showRouteLine = Switch(p.showRouteLine, "Draw the route line and stops (next stop in yellow)");
            Hint("The route comes from routeline.txt in the SpectralMapTools folder (your run's order). Blue = movement, orange = prop fling, purple = teleport.");
        }

        void TabSpeedrun()
        {
            Section("CATEGORY");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Plugin.CategoryNames.Length; i++) if (Button((p.category == i ? "● " : "") + Plugin.CategoryNames[i], p.category == i)) p.SetCategory(i);
            GUILayout.EndHorizontal();
            Hint(p.category == 0 ? "100%: all 22 teeth and all 8 body bag items. The timer stops when the last one is collected."
               : p.category == 1 ? "Teeth%: all 22 teeth. The timer stops at the 22nd tooth."
               : "Bodybag%: all 8 body bag items. The timer stops at the 8th item.");
            Hint("Each category has its own splits, personal best, gold splits and practice points.");
            Section("NEW RUN");
            Hint("Starts speedrun mode: turns the save slot you're playing on into a brand-new save (all progress, teeth, doors, dialogue, journal and checkpoints wiped; your character's look is kept), removes every object you spawned with the mod, then reloads at spawn. The key asks for a second press so you can't do it by accident. A copy of the slot as it was goes to 'save backups/before last new run' each time.");
            GUILayout.BeginHorizontal();
            if (Button("Start a new run now", true)) p.StartNewRun();
            GUILayout.EndHorizontal();
            Section("IN-GAME TIMER");
            Hint("In-game time leaves out loading screens (including the reload after pressing Q) and the pause menu. Real time is shown next to it. After a new run the timer starts the moment you move, and it stops once all 22 teeth and all 8 items are collected. Each tooth and item is a split.");
            p.showTimer = Switch(p.showTimer, "Show the timer (top right)");
            p.timerStartOnMove = Switch(p.timerStartOnMove, "Start on first movement (otherwise starts as soon as it's armed)");
            p.timerStopAtEnd = Switch(p.timerStopAtEnd, "Stop when all 22 teeth and all 8 items are collected");
            GUILayout.BeginHorizontal();
            if (Button("Start timer now")) p.StartTimer();
            if (Button("Reset timer")) { p.ResetTimer(); p.timerArmed = p.timerStartOnMove; }
            GUILayout.EndHorizontal();
            Section("LIVESPLIT");
            Hint("Sends the in-game time and every split to LiveSplit, so you can use your own LiveSplit layout. In LiveSplit: right-click → Control → Start TCP Server (port 16834), make a split file with the same splits in the same order (see splits.txt), and compare against Game Time.");
            bool ls = Switch(p.liveSplitOn, "Send to LiveSplit"); if (ls != p.liveSplitOn) { p.liveSplitOn = ls; p.liveSplitStatus = ls ? "connecting" : "off"; }
            if (p.liveSplitOn) Hint("Status: " + p.liveSplitStatus);
            DiscordSection();
            Section("SHOWN DURING A RUN (OPTIONAL)");
            Hint("Speedrun mode only shows the timer/splits and your speed. These can be added; whatever is on is listed in the run record.");
            p.runShowInputs = Switch(p.runShowInputs, "Input display (WASD, jump, mouse, pause)");
            p.runShowCombo = Switch(p.runShowCombo, "Begsplat combo total");
            Section("STATS");
            float sob = p.SumOfBest();
            Hint("Attempts: " + p.attempts + (sob >= 0 ? "   ·   sum of best: " + Plugin.Fmt(sob) : "   ·   sum of best: needs one time for every split"));
            for (int i = 0; i < p.route.Count; i++)
            {
                var rs = p.route[i]; int rc; p.reachedCount.TryGetValue(Plugin.SplitKey(rs), out rc); float g; bool hg = p.golds.TryGetValue(Plugin.SplitKey(rs), out g);
                GUILayout.Label((i + 1) + ". " + rs.name + "   reached " + rc + "/" + p.attempts + (hg ? "   best segment " + Plugin.Fmt(g) : ""), sSub);
            }
            Section("ROUTE SPLITS");
            Hint("Splits follow the route map's order (" + p.route.Count + " splits: 22 teeth + 8 items). A split is timed the moment it happens, even out of order. Edit the order in SpectralMapTools\\splits.txt in the game folder (splits_teeth.txt for Teeth%, splits_bodybag.txt for Bodybag%) (open it with Notepad), then press Reload. Your fastest finished run is kept as the personal best and every split shows how far ahead (green) or behind (red) you are.");
            GUILayout.BeginHorizontal();
            if (Button("Reload splits")) p.LoadSplits();
            if (Button("Clear personal best")) p.ClearPb();
            GUILayout.EndHorizontal();
        }

        void TabKeys()
        {
            Section("HOTKEYS");
            Hint("Click a key, then press the new key. Backspace clears it, Esc cancels.");
            foreach (var b in p.binds)
            {
                var r = GUILayoutUtility.GetRect(10, 36 * S, GUILayout.ExpandWidth(true));
                bool hover = r.Contains(Event.current.mousePosition);
                if (hover) Box(r, new Color(1, 1, 1, 0.035f), round10);
                Text(new Rect(r.x + 10 * S, r.y + 8 * S, r.width, 22 * S), b.label, sBody);
                bool wait = p.rebinding == b.opt;
                string kt = wait ? "press a key…" : (string.IsNullOrEmpty(b.opt.Value) ? "unbound" : b.opt.Value);
                var ks = Size(kt, sKey); var kr = new Rect(r.xMax - ks.x - 30 * S, r.y + 5 * S, ks.x + 20 * S, 26 * S);
                Box(kr, wait ? Accent : Bg3, round6);
                Text(kr, kt, sKey, wait ? Hex(0x0C0F16) : (string.IsNullOrEmpty(b.opt.Value) ? Sub : Txt));
                if (GUI.Button(r, GUIContent.none, sInvisible)) p.rebinding = b.opt;
            }
            Hint("Saved to SpectralMapTools\\config.ini in the game folder.");
        }
    }

    // =====================================================================================
    //  Config, bootstrap, patches
    // =====================================================================================
    public class Opt { public string Value; }

    public static class Cfg
    {
        static readonly Dictionary<string, Opt> opts = new Dictionary<string, Opt>();
        static readonly List<string> order = new List<string>();
        static Dictionary<string, string> loaded;
        static string FilePath { get { return Path.Combine(Bootstrap.Dir, "config.ini"); } }
        public static Opt Bind(string key, string def)
        {
            Opt existing; if (opts.TryGetValue(key, out existing)) return existing;
            if (loaded == null)
            {
                loaded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (File.Exists(FilePath))
                        foreach (var line in File.ReadAllLines(FilePath))
                        {
                            var l = line.Trim(); if (l.Length == 0 || l[0] == '#' || l[0] == ';') continue;
                            int eq = l.IndexOf('='); if (eq < 0) continue;
                            loaded[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
                        }
                }
                catch (Exception e) { Bootstrap.Log("config read: " + e.Message); }
            }
            string v; var o = new Opt { Value = loaded.TryGetValue(key, out v) ? v : def };
            opts[key] = o; order.Add(key); return o;
        }
        public static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("# Spectral Map Tools settings. Hotkeys use Unity Input System key names: F1..F12, Home, End, Insert,\n");
                sb.Append("# Delete, PageUp, PageDown, Numpad0..Numpad9, Digit1.., A..Z, Backquote, etc. Leave empty to unbind.\n");
                sb.Append("# Easier: change them in-game in the Keys tab of the menu.\n");
                foreach (var k in order) sb.Append(k).Append(" = ").Append(opts[k].Value).Append('\n');
                File.WriteAllText(FilePath, sb.ToString());
            }
            catch (Exception e) { Bootstrap.Log("config write: " + e.Message); }
        }
    }

    public static class Bootstrap
    {
        public static string Dir = ".";
        public const string HarmonyId = "murphy.spectralmap.tools";
        static bool spawned;
        static readonly object logLock = new object();

        public static void Log(string msg)
        {
            try { lock (logLock) File.AppendAllText(Path.Combine(Dir, "log.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + "\n"); } catch { }
        }

        // Called by SMLoader right after the game's Assembly-CSharp loads. Must not touch Unity APIs.
        public static void Init(string dir)
        {
            Dir = dir;
            Log("Bootstrap.Init");
            var h = new Harmony(HarmonyId);
            P(h, typeof(PlayerControlRigid), "FixedUpdate", "FixedUpdatePrefix", null);
            P(h, typeof(PlayerControlRigid), "ResetCheck", "ResetCheckPrefix", null);
            P(h, typeof(MagicManagement), "Drain", "DrainPrefix", null);
            P(h, typeof(HP), "Damage", "DamagePrefix", null);
            try { EnemyBarHooks.Apply(h); } catch (Exception e) { Log("Enemy bar hook failed: " + e.Message); }
            try { TrainerHooks.Apply(h); } catch (Exception e) { Log("Trick feed hook failed: " + e.Message); }
            try { WatchdogHooks.Apply(h); } catch (Exception e) { Log("Watchdog hook failed: " + e.Message); }
            P(h, typeof(CheckpointManager), "SaveCurrentCheckpoint", "SaveCpPrefix", "SaveCpPostfix");
            foreach (var t in new[] { typeof(AudioManager), typeof(CursorManager), typeof(CheckpointManager), typeof(EventManager), typeof(DeathManager), typeof(FeedManager) })
                P(h, t, "Awake", null, "Spawn");
            P(h, typeof(PlayerControlRigid), "Start", null, "Spawn");
            Log("Patches applied");
        }

        static void P(Harmony h, Type t, string method, string prefix, string postfix)
        {
            try
            {
                var m = AccessTools.Method(t, method);
                if (m == null) { Log("missing " + t.Name + "." + method); return; }
                h.Patch(m,
                    prefix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(Bootstrap), prefix)),
                    postfix == null ? null : new HarmonyMethod(AccessTools.Method(typeof(Bootstrap), postfix)));
            }
            catch (Exception e) { Log("patch " + t.Name + "." + method + " failed: " + e); }
        }

        public static void Spawn()
        {
            if (spawned) return;
            spawned = true;
            try
            {
                var go = new GameObject("SpectralMapTools");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;
                go.AddComponent<Plugin>();
                Log("Tool object created");
            }
            catch (Exception e) { Log("Spawn failed: " + e); spawned = false; }
        }

        static bool FixedUpdatePrefix() { return !Plugin.Noclip; }

        static bool ResetCheckPrefix(PlayerControlRigid __instance)
        {
            if (Plugin.NoKill || Plugin.Noclip) { __instance.reset = false; return false; }
            return true;
        }

        static bool DrainPrefix() { return !Plugin.InfMeter; }

        static bool DamagePrefix(HP __instance)
        {
            if (!Plugin.God) return true;
            var pc = __instance.GetComponentInParent<PlayerControlRigid>();
            if (pc == null) pc = __instance.GetComponentInChildren<PlayerControlRigid>();
            return pc == null;
        }

        static void SaveCpPrefix(CheckpointManager __instance, out Vector3 __state) { __state = __instance.currentCheckpoint; }

        static void SaveCpPostfix(CheckpointManager __instance, Vector3 __state)
        {
            if (__instance.currentCheckpoint != __state && Plugin.I != null) Plugin.I.OnCheckpointSaved();
        }
    }
}
