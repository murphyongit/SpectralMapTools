using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SpectralMapTools
{
    // =====================================================================================
    //  Replays. While the timer runs, every frame of the run is written to a file: camera, player, speed, inputs,
    //  meter and health, plus moving props and enemies 20 times a second, the grapple rope, and key moments
    //  (pickups, checkpoints, deaths/Q, quit-outs). The clock is in-game time, so pauses, loads and the main menu
    //  are left out and a run with quit-outs plays as one piece.
    //  Playback runs in the real level (a fresh save, the player's own save is put back afterwards) with first person,
    //  third person and free cameras, speed control, rewind, skipping and a timeline. Every frame of a replay carries
    //  a "REPLAY · name" watermark at the top: replays aren't live footage and don't count as run videos.
    // =====================================================================================
    public partial class Plugin
    {
        const uint ReplayMagic = 0x31524D53; // "SMR1"
        static string ReplayDir { get { return Path.Combine(Bootstrap.Dir, "replays"); } }
        const int KeepRecent = 10;

        // ---------- recording ----------
        BinaryWriter recW; string recPath; float recLastObj, recLastFlush, recLastDoor, recLastIgt = -1f;
        readonly Dictionary<int, int> recIds = new Dictionary<int, int>();           // instance id -> object id in the file
        readonly Dictionary<int, Vector3> recLastPos = new Dictionary<int, Vector3>();
        readonly HashSet<string> recDoorsOpen = new HashSet<string>();
        readonly HashSet<int> recAlive = new HashSet<int>();
        int recReloads; bool recWasLoading, recWasInGame; string recShrine; Component[] recShrines; float recShrineScan;
        public bool recordReplays = true;

        void UpdateReplayRecording()
        {
            if (replayOn) return;
            bool running = timerRunning && !timerFinished;
            if (running && recW == null && recordReplays) OpenReplay();
            if (recW == null) return;
            if (!running) { CloseReplay(timerFinished); return; }
            try { RecordFrame(); } catch (Exception e) { Bootstrap.Log("replay rec: " + e.Message); CloseReplay(false); }
        }

        void OpenReplay()
        {
            try
            {
                var dir = Path.Combine(ReplayDir, "recent"); Directory.CreateDirectory(dir);
                recPath = Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".smr");
                recW = new BinaryWriter(new BufferedStream(new FileStream(recPath, FileMode.Create, FileAccess.Write, FileShare.Read), 1 << 16));
                recW.Write(ReplayMagic);
                recW.Write(ModVersion); recW.Write(CategoryName); recW.Write(speedrunMode ? runId ?? "" : ""); recW.Write(SceneManager.GetActiveScene().name);
                recW.Write(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                recIds.Clear(); recLastPos.Clear(); recAlive.Clear(); recDoorsOpen.Clear(); recLastIgt = -1f; recLastObj = recLastDoor = 0f; recLastFlush = Time.unscaledTime;
                recReloads = 0; recWasLoading = false; recWasInGame = true; recShrine = null; recShrines = null;
                var dm = DoorManager.Instance;
                if (dm != null && dm.AllDoors != null) foreach (var d in dm.AllDoors) { try { if (d != null && dm.IsOpened(d.ID)) recDoorsOpen.Add(d.ID); } catch { } }
                // splits already done (practising from a segment point)
                foreach (var s in route) if (s.time >= 0) RecEvent(s.time, s.kind == "tooth" ? 1 : 2, SplitKey(s) + "|" + s.name);
            }
            catch (Exception e) { Bootstrap.Log("replay open: " + e.Message); recW = null; }
        }

        void CloseReplay(bool finished)
        {
            if (recW == null) return;
            try { recW.Write((byte)0); recW.Flush(); recW.Close(); } catch { }
            recW = null;
            try
            {
                string name = (finished ? "" : "Attempt · ") + CategoryName + " " + Fmt(igt) + " · " + DateTime.Now.ToString("MMM d HH:mm", CultureInfo.InvariantCulture);
                var meta = new[] { "name\t" + name, "category\t" + CategoryName, "time\t" + igt.ToString("0.000", PIC), "finished\t" + (finished ? "1" : "0"), "speedrun\t" + (speedrunMode ? "1" : "0"), "runid\t" + (runId ?? "") };
                string path = recPath;
                if (finished)
                {
                    var sd = Path.Combine(ReplayDir, "saved"); Directory.CreateDirectory(sd);
                    var np = Path.Combine(sd, Path.GetFileName(recPath)); File.Move(recPath, np); path = np;
                    Say("Replay saved · " + name);
                }
                File.WriteAllLines(Path.ChangeExtension(path, ".txt"), meta);
                // keep the last few attempts
                var recent = new DirectoryInfo(Path.Combine(ReplayDir, "recent")).GetFiles("*.smr").OrderByDescending(f => f.Name).Skip(KeepRecent);
                foreach (var f in recent) { try { f.Delete(); File.Delete(Path.ChangeExtension(f.FullName, ".txt")); } catch { } }
            }
            catch (Exception e) { Bootstrap.Log("replay close: " + e.Message); }
        }

        void RecEvent(float t, int kind, string text) { if (recW == null) return; recW.Write((byte)3); recW.Write(t); recW.Write((byte)kind); recW.Write(text ?? ""); }
        // called when a split is reached
        void ReplayOnSplit(int i) { if (recW != null) RecEvent(igt, route[i].kind == "tooth" ? 1 : 2, SplitKey(route[i]) + "|" + route[i].name); }

        void RecordFrame()
        {
            bool loading = Loading(), inGame = InGame();
            if (!recWasLoading && loading && recWasInGame && SceneManager.GetActiveScene().name != "MainMenu") RecEvent(igt, 4, "Death / Q");
            if (recWasInGame && !inGame && SceneManager.GetActiveScene().name == "MainMenu") RecEvent(igt, 5, "Quit to menu");
            recWasLoading = loading; recWasInGame = inGame;
            if (loading || !inGame || pc == null || Time.timeScale == 0f || igt <= recLastIgt) return;
            recLastIgt = igt;

            var cam = Camera.main; if (cam == null) return;
            var ct = cam.transform; var v = pc.rb != null ? pc.rb.linearVelocity : Vector3.zero; var kb = Keyboard.current; var ms = Mouse.current;
            int bits = 0;
            if (kb != null)
            {
                if (kb.wKey.isPressed) bits |= 1; if (kb.aKey.isPressed) bits |= 2; if (kb.sKey.isPressed) bits |= 4; if (kb.dKey.isPressed) bits |= 8;
                if (kb.spaceKey.isPressed) bits |= 16; if (kb.leftCtrlKey.isPressed) bits |= 128;
            }
            if (ms != null) { if (ms.leftButton.isPressed) bits |= 32; if (ms.rightButton.isPressed) bits |= 64; }
            recW.Write((byte)1); recW.Write(igt); recW.Write(rta);
            W3(pc.transform.position); W3(ct.position); W4(ct.rotation); recW.Write(cam.fieldOfView); W3(v);
            recW.Write((byte)bits); recW.Write(mm != null ? mm.magicPoints : 0f); recW.Write(hp != null ? hp.currentHP : 0f);

            // grapple rope
            var rope = RopePoints();
            recW.Write((byte)rope.Count); foreach (var p in rope) W3(p);

            float now = Time.unscaledTime;
            if (now - recLastObj >= 0.05f) { recLastObj = now; RecordObjects(pc.transform.position); }
            if (now - recLastDoor >= 0.5f) { recLastDoor = now; RecordDoors(); RecordShrines(); }
            if (now - recLastFlush >= 2f) { recLastFlush = now; recW.Flush(); }
        }
        void W3(Vector3 v) { recW.Write(v.x); recW.Write(v.y); recW.Write(v.z); }
        void W4(Quaternion q) { recW.Write(q.x); recW.Write(q.y); recW.Write(q.z); recW.Write(q.w); }

        List<Vector3> RopePoints()
        {
            var l = new List<Vector3>();
            if (grapple == null) return l;
            foreach (var lr in grapple.GetComponentsInChildren<LineRenderer>(false))
            {
                if (!lr.enabled || lr.positionCount < 2) continue;
                int n = Mathf.Min(lr.positionCount, 24);
                for (int i = 0; i < n; i++) { var p = lr.GetPosition(i * (lr.positionCount - 1) / Mathf.Max(1, n - 1)); l.Add(lr.useWorldSpace ? p : lr.transform.TransformPoint(p)); }
                break;
            }
            return l;
        }

        void RecordObjects(Vector3 around)
        {
            var moved = new List<KeyValuePair<int, Transform>>();
            foreach (var rb in UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
            {
                if (rb == null || rb.transform.IsChildOf(pc.transform) || rb.GetComponentInParent<Enemy>() != null) continue;
                var t = rb.transform; if ((t.position - around).sqrMagnitude > 150f * 150f) continue;
                int iid = t.GetInstanceID(); Vector3 last;
                if (recLastPos.TryGetValue(iid, out last) && (last - t.position).sqrMagnitude < 0.0004f) continue;
                recLastPos[iid] = t.position; moved.Add(new KeyValuePair<int, Transform>(ObjId(t, 0), t));
            }
            var alive = new HashSet<int>();
            foreach (var e in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (e == null) continue; var t = e.transform;
                if ((t.position - around).sqrMagnitude > 200f * 200f) continue;
                int id = ObjId(t, 1); alive.Add(id); moved.Add(new KeyValuePair<int, Transform>(id, t));
            }
            foreach (var id in recAlive) if (!alive.Contains(id)) RecEvent(igt, 9, id.ToString(CultureInfo.InvariantCulture)); // enemy gone
            recAlive.Clear(); foreach (var id in alive) recAlive.Add(id);
            recW.Write((byte)2); recW.Write(igt); recW.Write((ushort)moved.Count);
            foreach (var kv in moved) { recW.Write((ushort)kv.Key); W3(kv.Value.position); W4(kv.Value.rotation); }
        }

        int ObjId(Transform t, int kind)
        {
            int iid = t.GetInstanceID(), id;
            if (recIds.TryGetValue(iid, out id)) return id;
            id = recIds.Count; recIds[iid] = id;
            recW.Write((byte)4); recW.Write((ushort)id); recW.Write((byte)kind); recW.Write(ScenePath(t));
            return id;
        }
        // path with sibling indices, so objects with the same name are told apart
        static string ScenePath(Transform t)
        {
            var parts = new List<string>();
            while (t != null) { parts.Add(t.name + "#" + (t.parent != null ? t.GetSiblingIndex() : Array.IndexOf(t.gameObject.scene.GetRootGameObjects(), t.gameObject))); t = t.parent; }
            parts.Reverse(); return string.Join("/", parts.ToArray());
        }
        static Transform FindByPath(string path)
        {
            var parts = path.Split('/'); Transform cur = null;
            foreach (var part in parts)
            {
                int h = part.LastIndexOf('#'); string nm = h >= 0 ? part.Substring(0, h) : part; int idx = -1; if (h >= 0) int.TryParse(part.Substring(h + 1), out idx);
                Transform next = null;
                if (cur == null)
                {
                    for (int s = 0; s < SceneManager.sceneCount && next == null; s++)
                    {
                        var roots = SceneManager.GetSceneAt(s).GetRootGameObjects();
                        if (idx >= 0 && idx < roots.Length && roots[idx].name == nm) next = roots[idx].transform;
                        else foreach (var r in roots) if (r.name == nm) { next = r.transform; break; }
                    }
                }
                else
                {
                    if (idx >= 0 && idx < cur.childCount && cur.GetChild(idx).name == nm) next = cur.GetChild(idx);
                    else for (int c = 0; c < cur.childCount; c++) if (cur.GetChild(c).name == nm) { next = cur.GetChild(c); break; }
                }
                if (next == null) return null; cur = next;
            }
            return cur;
        }

        void RecordDoors()
        {
            var dm = DoorManager.Instance; if (dm == null || dm.AllDoors == null) return;
            foreach (var d in dm.AllDoors) { try { if (d != null && !recDoorsOpen.Contains(d.ID) && dm.IsOpened(d.ID)) { recDoorsOpen.Add(d.ID); RecEvent(igt, 7, d.ID); } } catch { } }
        }
        void RecordShrines()
        {
            if (recShrines == null || (recShrineScan -= 0.5f) <= 0f) { recShrineScan = 5f; try { recShrines = UnityEngine.Object.FindObjectsByType<Checkpoint>(FindObjectsSortMode.None); } catch { recShrines = new Component[0]; } }
            string inside = null; var pos = pc.transform.position;
            foreach (var c in recShrines) if (c != null && (c.transform.position - pos).sqrMagnitude < 25f) { inside = ShrineKey(c); break; }
            if (inside != null && inside != recShrine) { int cur = CurrentSplit(); RecEvent(igt, 6, "Fungal Shrine" + (cur < route.Count ? " · before " + route[cur].name : "")); }
            recShrine = inside;
        }

        // ---------- the replay in memory ----------
        public class RFrame { public float t, rta, fov, meter, hp; public Vector3 pos, camPos, vel; public Quaternion camRot; public int bits; public Vector3[] rope; }
        public class RObj { public string path; public int kind; public Transform tr; public List<float> t = new List<float>(); public List<Vector3> p = new List<Vector3>(); public List<Quaternion> q = new List<Quaternion>(); public List<float> gone = new List<float>(); }
        public class REvent { public float t; public int kind; public string text; }
        public class Replay
        {
            public string path, name, version, category, runId, scene, date;
            public List<RFrame> frames = new List<RFrame>(); public List<RObj> objs = new List<RObj>(); public List<REvent> events = new List<REvent>();
            public float Length { get { return frames.Count > 0 ? frames[frames.Count - 1].t : 0f; } }
            public float Start { get { return frames.Count > 0 ? frames[0].t : 0f; } }
        }

        public static Replay ReadReplay(string path)
        {
            var r = new Replay { path = path };
            using (var br = new BinaryReader(new BufferedStream(File.OpenRead(path), 1 << 16)))
            {
                if (br.ReadUInt32() != ReplayMagic) throw new Exception("not a Spectral Map Tools replay");
                r.version = br.ReadString(); r.category = br.ReadString(); r.runId = br.ReadString(); r.scene = br.ReadString(); r.date = br.ReadString();
                Func<Vector3> R3 = () => new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                Func<Quaternion> R4 = () => new Quaternion(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                var byId = new Dictionary<int, RObj>();
                try
                {
                    while (br.BaseStream.Position < br.BaseStream.Length)
                    {
                        byte k = br.ReadByte();
                        if (k == 0) break;
                        if (k == 1)
                        {
                            var f = new RFrame { t = br.ReadSingle(), rta = br.ReadSingle(), pos = R3(), camPos = R3(), camRot = R4(), fov = br.ReadSingle(), vel = R3(), bits = br.ReadByte(), meter = br.ReadSingle(), hp = br.ReadSingle() };
                            int n = br.ReadByte(); f.rope = new Vector3[n]; for (int i = 0; i < n; i++) f.rope[i] = R3();
                            r.frames.Add(f);
                        }
                        else if (k == 2)
                        {
                            float t = br.ReadSingle(); int n = br.ReadUInt16();
                            for (int i = 0; i < n; i++) { int id = br.ReadUInt16(); var p = R3(); var q = R4(); RObj o; if (byId.TryGetValue(id, out o)) { o.t.Add(t); o.p.Add(p); o.q.Add(q); } }
                        }
                        else if (k == 3)
                        {
                            var e = new REvent { t = br.ReadSingle(), kind = br.ReadByte(), text = br.ReadString() };
                            if (e.kind == 9) { int id; RObj o; if (int.TryParse(e.text, out id) && byId.TryGetValue(id, out o)) o.gone.Add(e.t); }
                            else r.events.Add(e);
                        }
                        else if (k == 4)
                        {
                            // the same object gets a new id after a level reload: keep one track per object
                            int id = br.ReadUInt16(); int kind = br.ReadByte(); string path2 = br.ReadString();
                            var o = r.objs.FirstOrDefault(x => x.path == path2);
                            if (o == null) { o = new RObj { kind = kind, path = path2 }; r.objs.Add(o); }
                            byId[id] = o;
                        }
                        else break;
                    }
                }
                catch (EndOfStreamException) { }   // a run cut off mid-write (game closed): keep what's there
            }
            var meta = Path.ChangeExtension(path, ".txt");
            if (File.Exists(meta)) foreach (var l in File.ReadAllLines(meta)) if (l.StartsWith("name\t")) r.name = l.Substring(5);
            if (string.IsNullOrEmpty(r.name)) r.name = Path.GetFileNameWithoutExtension(path);
            return r;
        }

        public class ReplayInfo { public string path, name, time, category; public bool finished; }
        public List<ReplayInfo> ReplayList(string which)
        {
            var l = new List<ReplayInfo>(); var d = Path.Combine(ReplayDir, which);
            if (!Directory.Exists(d)) return l;
            foreach (var f in Directory.GetFiles(d, "*.smr").OrderByDescending(x => x))
            {
                var ri = new ReplayInfo { path = f, name = Path.GetFileNameWithoutExtension(f) };
                var meta = Path.ChangeExtension(f, ".txt");
                if (File.Exists(meta)) foreach (var line in File.ReadAllLines(meta))
                {
                    var a = line.Split('\t'); if (a.Length < 2) continue;
                    if (a[0] == "name") ri.name = a[1]; else if (a[0] == "time") ri.time = a[1]; else if (a[0] == "category") ri.category = a[1]; else if (a[0] == "finished") ri.finished = a[1] == "1";
                }
                l.Add(ri);
            }
            return l;
        }
        public void SaveReplay(ReplayInfo r)
        {
            try
            {
                var sd = Path.Combine(ReplayDir, "saved"); Directory.CreateDirectory(sd);
                File.Move(r.path, Path.Combine(sd, Path.GetFileName(r.path)));
                var m = Path.ChangeExtension(r.path, ".txt"); if (File.Exists(m)) File.Move(m, Path.Combine(sd, Path.GetFileName(m)));
                Say("Replay kept in Saved");
            }
            catch (Exception e) { Say("Couldn't move it: " + e.Message); }
        }
        public void DeleteReplay(ReplayInfo r) { try { File.Delete(r.path); File.Delete(Path.ChangeExtension(r.path, ".txt")); } catch { } }
        public void RenameReplay(ReplayInfo r, string name)
        {
            try
            {
                var m = Path.ChangeExtension(r.path, ".txt");
                var lines = File.Exists(m) ? File.ReadAllLines(m).Where(l => !l.StartsWith("name\t")).ToList() : new List<string>();
                lines.Insert(0, "name\t" + name.Replace('\t', ' ').Replace('\n', ' ')); File.WriteAllLines(m, lines.ToArray()); r.name = name;
            }
            catch { }
        }
        public void OpenReplayFolder() { var d = ReplayDir; Directory.CreateDirectory(d); try { Application.OpenURL("file:///" + d.Replace('\\', '/')); } catch { } }

        // ---------- playback ----------
        public bool replayOn; public Replay rp; public float rpT, rpSpeed = 1f; public bool rpPlaying = true;
        public int rpCam;                          // 0 first person, 1 third person, 2 free
        public bool rpTimeline = true, rpHideUi, rpShowTimer = true, rpShowSpeed = true, rpShowInputs = true, rpShowGameHud = true, rpViewmodel = true;
        public int rpState;                               // 1 loading the level, 2 playing, 3 leaving
        string rpBackup; Vector3 rpFreePos; float rpFreeYaw, rpFreePitch, rpFreeSpeed = 12f, rpOrbitYaw, rpOrbitPitch = 15f, rpOrbitDist = 5f;
        int rpFrame; readonly HashSet<string> rpDoorsDone = new HashSet<string>();
        Dictionary<string, List<GameObject>> rpTeeth; List<Canvas> rpCanvases; List<Renderer> rpViewRenderers;
        static readonly float[] Speeds = { 0.05f, 0.1f, 0.25f, 0.5f, 1f, 2f, 4f, 8f };
        bool rpHooked;

        public void StartReplay(string path)
        {
            if (speedrunMode) { Say("Leave speedrun mode first"); return; }
            if (replayOn) return;
            try { rp = ReadReplay(path); } catch (Exception e) { Say("Couldn't open the replay: " + e.Message); return; }
            if (rp.frames.Count < 2) { Say("That replay is empty"); return; }
            try
            {
                if (timerRunning) ResetTimer();
                if (Noclip) SetNoclip(false);
                ResolveSpeedrun();
                // the player's own progress is put aside and comes back when the replay closes
                int slot = (int)fCurSlot.GetValue(null);
                string src = (string)mGetSlotPath.Invoke(null, new object[] { slot });
                rpBackup = Path.Combine(Bootstrap.Dir, "save backups", "during replay");
                if (Directory.Exists(rpBackup)) Directory.Delete(rpBackup, true);
                Directory.CreateDirectory(rpBackup);
                foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(rpBackup, Path.GetFileName(f)), true);
                File.WriteAllText(Path.Combine(Bootstrap.Dir, "save backups", "replay_active.txt"), src);   // if the game closes mid-replay, the save is put back on the next start
                foreach (var f in ProgressFiles) { var p = Path.Combine(src, f); if (File.Exists(p)) File.Delete(p); }
                try { ClearTvs(); } catch { }
                mOnSaveChange.Invoke(null, null);
                string scene = !string.IsNullOrEmpty(rp.scene) && rp.scene != "MainMenu" ? rp.scene : SceneManager.GetActiveScene().name;
                var lm = fLmInstance.GetValue(null);
                if (lm != null) mLoadScene.Invoke(lm, new object[] { scene }); else SceneManager.LoadScene(scene);
                replayOn = true; rpState = 1; rpT = rp.Start; rpSpeed = 1f; rpPlaying = true; rpFrame = 0; rpDoorsDone.Clear(); rpTeeth = null; rpCanvases = null; rpViewRenderers = null;
                timerRunning = false; timerArmed = false; timerFinished = false;
                if (!rpHooked) { Camera.onPreCull += ReplayPreCull; Application.onBeforeRender += LateUpdateReplay; rpHooked = true; }
                SetMenu(false);
            }
            catch (Exception e) { replayOn = false; Say("Couldn't start the replay: " + e.Message); }
        }

        public void StopReplay()
        {
            if (!replayOn) return;
            replayOn = false; rpState = 0; Time.timeScale = 1f;
            try
            {
                int slot = (int)fCurSlot.GetValue(null);
                string dst = (string)mGetSlotPath.Invoke(null, new object[] { slot });
                foreach (var f in ProgressFiles) { var p = Path.Combine(dst, f); if (File.Exists(p)) File.Delete(p); }
                if (rpBackup != null && Directory.Exists(rpBackup)) foreach (var f in Directory.GetFiles(rpBackup)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                try { File.Delete(Path.Combine(Bootstrap.Dir, "save backups", "replay_active.txt")); } catch { }
                mOnSaveChange.Invoke(null, null);
                var lm = fLmInstance.GetValue(null); var scene = SceneManager.GetActiveScene().name;
                if (lm != null) mLoadScene.Invoke(lm, new object[] { scene }); else SceneManager.LoadScene(scene);
            }
            catch (Exception e) { Say("Couldn't restore your save: " + e.Message + " (a copy is in save backups\\during replay)"); }
            ResetTimer(); timerArmed = false;
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
            rp = null;
        }

        bool rpCrashChecked;
        // the game was closed during a replay last time: put the player's save back
        void CheckReplayCrash()
        {
            rpCrashChecked = true;
            try
            {
                var marker = Path.Combine(Bootstrap.Dir, "save backups", "replay_active.txt");
                var backup = Path.Combine(Bootstrap.Dir, "save backups", "during replay");
                if (!File.Exists(marker) || !Directory.Exists(backup)) return;
                var dst = File.ReadAllText(marker).Trim();
                if (Directory.Exists(dst))
                {
                    foreach (var f in ProgressFiles) { var p = Path.Combine(dst, f); if (File.Exists(p)) File.Delete(p); }
                    foreach (var f in Directory.GetFiles(backup)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                    ResolveSpeedrun(); mOnSaveChange.Invoke(null, null);
                    Say("Your save was put back (the game closed during a replay)");
                }
                File.Delete(marker);
            }
            catch (Exception e) { Bootstrap.Log("replay restore: " + e.Message); }
        }

        void UpdateReplay()
        {
            if (!rpCrashChecked && !replayOn) CheckReplayCrash();
            if (!replayOn) return;
            if (rpState == 1)
            {
                if (Loading() || pc == null || !InGame()) return;
                rpState = 2; SetupReplayWorld();
            }
            if (rpState != 2 || pc == null) return;

            ReplayKeys();
            float dt = Time.unscaledDeltaTime;
            if (rpPlaying) rpT += dt * rpSpeed;
            if (rpT >= rp.Length) { rpT = rp.Length; rpPlaying = false; }
            if (rpT < rp.Start) rpT = rp.Start;
            Time.timeScale = rpPlaying ? Mathf.Min(rpSpeed, 4f) : 0f;

            var f = FrameAt(rpT);
            // keep the real (frozen, collision-free) player where the runner was, so the level streams and sounds around them
            pc.paused = true;
            if (pc.rb != null) { pc.rb.isKinematic = true; pc.rb.position = f.pos; }
            pc.transform.position = f.pos; if (pc.capsule != null) pc.capsule.enabled = false;
            if (mm != null) mm.magicPoints = f.meter;

            ApplyObjects(rpT);
            ApplyWorldState(rpT);

            // the tool's timer and splits show the run as it was at this moment
            igt = f.t; rta = f.rta;
            foreach (var s in route) s.time = -1f;
            int teeth = 0, items = 0;
            foreach (var e in rp.events)
            {
                if (e.t > rpT) continue;
                if (e.kind == 1 || e.kind == 2)
                {
                    if (e.kind == 1) teeth++; else items++;
                    var key = e.text.Split('|')[0]; var s = route.FirstOrDefault(r => SplitKey(r) == key); if (s != null) s.time = e.t;
                }
            }
            teethNow = teeth; itemCount = items;
            timerFinished = rpT >= rp.Length - 0.001f && rp.events.Count(e => e.kind == 1 || e.kind == 2) > 0;

            if (rpViewRenderers != null) foreach (var r in rpViewRenderers) if (r != null) r.enabled = rpCam == 0 && rpViewmodel;
            if (rpCanvases != null) foreach (var c in rpCanvases) if (c != null) c.enabled = rpShowGameHud && !rpHideUi;
        }

        void SetupReplayWorld()
        {
            foreach (var o in rp.objs)
            {
                o.tr = FindByPath(o.path);
                if (o.tr == null) continue;
                var rb = o.tr.GetComponent<Rigidbody>(); if (rb != null) { rb.isKinematic = true; rb.detectCollisions = false; }
                if (o.kind == 1) foreach (var mb in o.tr.GetComponents<MonoBehaviour>()) { if (mb != null) mb.enabled = false; }
            }
            // enemies that weren't recorded are switched off too so nothing attacks the frozen player
            foreach (var e in UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsSortMode.None)) if (e != null) e.enabled = false;
            rpTeeth = new Dictionary<string, List<GameObject>>();
            foreach (var tp in UnityEngine.Object.FindObjectsByType<ToothPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                try { var id = tp.ToothData.ID; List<GameObject> l; if (!rpTeeth.TryGetValue(id, out l)) rpTeeth[id] = l = new List<GameObject>(); l.Add(tp.gameObject); } catch { }
            }
            rpCanvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.isRootCanvas).ToList();
            var cam = Camera.main;
            rpViewRenderers = cam != null ? cam.GetComponentsInChildren<Renderer>(true).ToList() : new List<Renderer>();
            var f = FrameAt(rpT); rpFreePos = f.camPos; var e2 = f.camRot.eulerAngles; rpFreeYaw = e2.y; rpFreePitch = e2.x > 180 ? e2.x - 360 : e2.x;
            Say("Replay · " + rp.name);
        }

        public RFrame FrameAt(float t)
        {
            var fr = rp.frames; int lo = 0, hi = fr.Count - 1;
            if (t <= fr[0].t) return fr[0]; if (t >= fr[hi].t) return fr[hi];
            if (rpFrame > 0 && rpFrame < hi && fr[rpFrame].t <= t && fr[rpFrame + 1].t > t) lo = rpFrame;
            else { while (hi - lo > 1) { int mid = (lo + hi) / 2; if (fr[mid].t <= t) lo = mid; else hi = mid; } }
            rpFrame = lo;
            var a = fr[lo]; var b = fr[Mathf.Min(lo + 1, fr.Count - 1)];
            float k = Mathf.Clamp01((t - a.t) / Mathf.Max(1e-5f, b.t - a.t));
            if ((a.pos - b.pos).sqrMagnitude > 400f) return k < 0.5f ? a : b;   // teleport or respawn
            return new RFrame
            {
                t = Mathf.Lerp(a.t, b.t, k), rta = Mathf.Lerp(a.rta, b.rta, k), pos = Vector3.Lerp(a.pos, b.pos, k), camPos = Vector3.Lerp(a.camPos, b.camPos, k),
                camRot = Quaternion.Slerp(a.camRot, b.camRot, k), fov = Mathf.Lerp(a.fov, b.fov, k), vel = Vector3.Lerp(a.vel, b.vel, k),
                bits = k < 0.5f ? a.bits : b.bits, meter = Mathf.Lerp(a.meter, b.meter, k), hp = k < 0.5f ? a.hp : b.hp, rope = k < 0.5f ? a.rope : b.rope
            };
        }

        void ApplyObjects(float t)
        {
            foreach (var o in rp.objs)
            {
                if (o.tr == null || o.t.Count == 0) continue;
                if (o.kind == 1)
                {
                    float lastGone = -1f; foreach (var g in o.gone) if (g <= t) lastGone = g;
                    int firstSample = 0; while (firstSample < o.t.Count && o.t[firstSample] < lastGone) firstSample++;
                    bool alive = lastGone < 0f || (firstSample < o.t.Count && o.t[firstSample] <= t);   // respawned after a Q reload
                    if (o.tr.gameObject.activeSelf != alive) o.tr.gameObject.SetActive(alive);
                    if (!alive) continue;
                }
                int lo = 0, hi = o.t.Count - 1;
                if (t <= o.t[0]) { lo = hi = 0; }
                else if (t >= o.t[hi]) { lo = hi; }
                else { while (hi - lo > 1) { int mid = (lo + hi) / 2; if (o.t[mid] <= t) lo = mid; else hi = mid; } }
                float k = hi == lo ? 0f : Mathf.Clamp01((t - o.t[lo]) / Mathf.Max(1e-5f, o.t[hi] - o.t[lo]));
                if ((o.p[lo] - o.p[hi]).sqrMagnitude > 400f) k = k < 0.5f ? 0f : 1f;
                o.tr.SetPositionAndRotation(Vector3.Lerp(o.p[lo], o.p[hi], k), Quaternion.Slerp(o.q[lo], o.q[hi], k));
            }
        }

        void ApplyWorldState(float t)
        {
            var collected = new HashSet<string>();
            foreach (var e in rp.events) if (e.kind == 1 && e.t <= t) { var key = e.text.Split('|')[0]; collected.Add(key.Substring(key.IndexOf(':') + 1)); }
            if (rpTeeth != null) foreach (var kv in rpTeeth) { bool show = !collected.Contains(kv.Key); foreach (var go in kv.Value) if (go != null && go.activeSelf != show) go.SetActive(show); }
            var dm = DoorManager.Instance;
            if (dm != null) foreach (var e in rp.events) if (e.kind == 7 && e.t <= t && !rpDoorsDone.Contains(e.text)) { rpDoorsDone.Add(e.text); try { if (!dm.IsOpened(e.text)) dm.OpenDoorRemotely(e.text); } catch { } }
        }

        void ReplayKeys()
        {
            if (showMenu) return;
            var kb = Keyboard.current; if (kb == null) return;
            if (kb.spaceKey.wasPressedThisFrame) { if (rpT >= rp.Length) rpT = rp.Start; rpPlaying = !rpPlaying; }
            if (kb.upArrowKey.wasPressedThisFrame) rpSpeed = Speeds.FirstOrDefault(s => s > rpSpeed + 1e-4f) > 0 ? Speeds.First(s => s > rpSpeed + 1e-4f) : rpSpeed;
            if (kb.downArrowKey.wasPressedThisFrame) rpSpeed = Speeds.LastOrDefault(s => s < rpSpeed - 1e-4f) > 0 ? Speeds.Last(s => s < rpSpeed - 1e-4f) : rpSpeed;
            float jump = kb.leftShiftKey.isPressed ? 30f : 5f;
            if (kb.leftArrowKey.wasPressedThisFrame) Seek(rpT - jump);
            if (kb.rightArrowKey.wasPressedThisFrame) Seek(rpT + jump);
            if (!rpPlaying && kb.commaKey.wasPressedThisFrame) Seek(rpT - 1f / 60f);
            if (!rpPlaying && kb.periodKey.wasPressedThisFrame) Seek(rpT + 1f / 60f);
            if (kb.tKey.wasPressedThisFrame) rpTimeline = !rpTimeline;
            if (kb.hKey.wasPressedThisFrame) rpHideUi = !rpHideUi;
            if (kb.digit1Key.wasPressedThisFrame) rpCam = 0;
            if (kb.digit2Key.wasPressedThisFrame) rpCam = 1;
            if (kb.digit3Key.wasPressedThisFrame) { if (rpCam != 2) { var f = FrameAt(rpT); rpFreePos = f.camPos; var e = f.camRot.eulerAngles; rpFreeYaw = e.y; rpFreePitch = e.x > 180 ? e.x - 360 : e.x; } rpCam = 2; }
            if (kb.cKey.wasPressedThisFrame) { if (rpCam == 1) { var f = FrameAt(rpT); rpFreePos = f.camPos; var e = f.camRot.eulerAngles; rpFreeYaw = e.y; rpFreePitch = e.x > 180 ? e.x - 360 : e.x; } rpCam = (rpCam + 1) % 3; }
            if (kb.backspaceKey.wasPressedThisFrame) StopReplay();

            var ms = Mouse.current; float dt = Time.unscaledDeltaTime;
            bool look = ms != null && ms.rightButton.isPressed;
            Cursor.lockState = look ? CursorLockMode.Locked : CursorLockMode.None; Cursor.visible = !look;
            Vector2 md = look ? ms.delta.ReadValue() * 0.12f : Vector2.zero;
            float wheel = ms != null ? ms.scroll.ReadValue().y : 0f;
            if (rpCam == 1)
            {
                rpOrbitYaw += md.x; rpOrbitPitch = Mathf.Clamp(rpOrbitPitch - md.y, -80f, 80f);
                if (wheel != 0) rpOrbitDist = Mathf.Clamp(rpOrbitDist * (wheel > 0 ? 0.9f : 1.1f), 1.5f, 40f);
            }
            else if (rpCam == 2)
            {
                rpFreeYaw += md.x; rpFreePitch = Mathf.Clamp(rpFreePitch - md.y, -89f, 89f);
                if (wheel != 0) rpFreeSpeed = Mathf.Clamp(rpFreeSpeed * (wheel > 0 ? 1.15f : 1f / 1.15f), 1f, 300f);
                var rot = Quaternion.Euler(rpFreePitch, rpFreeYaw, 0); Vector3 d = Vector3.zero;
                if (kb.wKey.isPressed) d += rot * Vector3.forward; if (kb.sKey.isPressed) d -= rot * Vector3.forward;
                if (kb.dKey.isPressed) d += rot * Vector3.right; if (kb.aKey.isPressed) d -= rot * Vector3.right;
                if (kb.eKey.isPressed) d += Vector3.up; if (kb.qKey.isPressed) d -= Vector3.up;
                rpFreePos += d.normalized * rpFreeSpeed * (kb.leftShiftKey.isPressed ? 3f : 1f) * (kb.leftAltKey.isPressed ? 0.25f : 1f) * dt;
            }
        }

        public void Seek(float t) { rpT = Mathf.Clamp(t, rp.Start, rp.Length); if (rpT < rp.Length) { } }

        // camera pose for the frame being drawn
        void ReplayPreCull(Camera cam)
        {
            if (!replayOn || rpState != 2 || rp == null || cam != Camera.main) return;
            var f = FrameAt(rpT);
            if (rpCam == 0) { cam.transform.SetPositionAndRotation(f.camPos, f.camRot); cam.fieldOfView = f.fov; }
            else if (rpCam == 1)
            {
                float h, foot; PlayerSize(out h, out foot);
                var target = f.pos + Vector3.up * (h * 0.85f - foot);
                var dir = Quaternion.Euler(rpOrbitPitch, YawOf(f.camRot) + rpOrbitYaw, 0) * Vector3.back;
                float dist = rpOrbitDist; RaycastHit hit;
                if (Physics.SphereCast(target, 0.2f, dir, out hit, dist, ~0, QueryTriggerInteraction.Ignore)) dist = Mathf.Max(0.5f, hit.distance - 0.1f);
                cam.transform.SetPositionAndRotation(target + dir * dist, Quaternion.LookRotation(-dir, Vector3.up)); cam.fieldOfView = f.fov;
            }
            else { cam.transform.SetPositionAndRotation(rpFreePos, Quaternion.Euler(rpFreePitch, rpFreeYaw, 0)); }
        }
        static float YawOf(Quaternion q) { var fw = q * Vector3.forward; return Mathf.Atan2(fw.x, fw.z) * Mathf.Rad2Deg; }
        void LateUpdateReplay() { var cam = Camera.main; if (cam != null) ReplayPreCull(cam); }

        // drawn with the tool's world lines: the runner's body in third person / free camera, and the grapple rope
        void DrawReplayWorld()
        {
            if (!replayOn || rpState != 2 || rp == null) return;
            var f = FrameAt(rpT);
            float h, foot; PlayerSize(out h, out foot);
            var fw = f.camRot * Vector3.forward; fw.y = 0; if (fw.sqrMagnitude < 1e-4f) fw = Vector3.forward;
            if (rpCam != 0) DrawRunnerBody(f.pos - Vector3.up * foot, fw.normalized, h);
            if (f.rope != null && f.rope.Length > 1)
                for (int i = 1; i < f.rope.Length; i++) world.Line(f.rope[i - 1], f.rope[i], new Color(0.15f, 0.15f, 0.18f, 0.95f), 1.6f);
        }
    }

    public partial class Ui
    {
        void DrawReplayScreen()
        {
            var p = this.p; if (p.rp == null) return;
            // watermark: always on, can't be hidden
            string wm = "REPLAY  ·  " + p.rp.name;
            var ws = Size(wm, sTitle); float wx = (Screen.width - ws.x) / 2f, wy = 10 * S;
            Box(new Rect(wx - 14 * S, wy - 4 * S, ws.x + 28 * S, ws.y + 22 * S), new Color(0, 0, 0, 0.55f), round10);
            Text(new Rect(wx, wy, ws.x + 4, ws.y + 2), wm, sTitle, Hex(0xFF6B6B));
            string sub = "not live footage · recorded with Spectral Map Tools " + p.rp.version;
            var ss = Size(sub, sSub); Text(new Rect((Screen.width - ss.x) / 2f, wy + ws.y, ss.x + 4, ss.y), sub, sSub, new Color(1, 1, 1, 0.7f));

            if (p.rpState == 1) { var t = "Loading the level…"; var z = Size(t, sTitle); Text(new Rect((Screen.width - z.x) / 2, Screen.height / 2f, z.x + 4, z.y + 2), t, sTitle, Txt); return; }
            if (p.rpHideUi) return;
            var f = p.FrameAt(p.rpT);
            if (p.rpShowTimer && p.route.Count > 0) DrawTimer();
            if (p.rpShowSpeed)
            {
                string s = new Vector2(f.vel.x, f.vel.z).magnitude.ToString("0.0", CultureInfo.InvariantCulture);
                var sz = Size(s, sTitle); float x = (Screen.width - sz.x) / 2f, y = Screen.height * 0.5f + 46 * S;
                Text(new Rect(x + 2, y + 2, sz.x + 8, sz.y + 4), s, sTitle, new Color(0, 0, 0, 0.6f)); Text(new Rect(x, y, sz.x + 8, sz.y + 4), s, sTitle, Txt);
            }
            if (p.rpShowInputs) DrawInputKeys((f.bits & 1) != 0, (f.bits & 2) != 0, (f.bits & 4) != 0, (f.bits & 8) != 0, (f.bits & 16) != 0, (f.bits & 32) != 0, (f.bits & 64) != 0, false, p.rpTimeline ? 96 * S : 0f);
            if (p.rpTimeline) DrawReplayTimeline();
        }

        static readonly string[] CamNames = { "First person", "Third person", "Free camera" };
        bool rpDragging;
        void DrawReplayTimeline()
        {
            var p = this.p; var rp = p.rp;
            float H = 84 * S, pad = 16 * S, x = 20 * S, W = Screen.width - 40 * S, y = Screen.height - H - 14 * S;
            Box(new Rect(x, y, W, H), new Color(0.05f, 0.06f, 0.09f, 0.88f), round16);
            float tx = x + pad, tw = W - pad * 2, ty = y + 38 * S;
            Box(new Rect(tx, ty, tw, 6 * S), new Color(1, 1, 1, 0.12f), round6);
            float len = Mathf.Max(0.01f, rp.Length - rp.Start), k = (p.rpT - rp.Start) / len;
            Box(new Rect(tx, ty, tw * k, 6 * S), Accent, round6);

            // key moments
            string hover = null; var mouse = Event.current.mousePosition;
            foreach (var e in rp.events)
            {
                if (e.kind == 7) continue;   // doors aren't marked
                float ex = tx + tw * Mathf.Clamp01((e.t - rp.Start) / len);
                Color c = e.kind == 1 ? Hex(0xF2C14E) : e.kind == 2 ? Hex(0xBB86FC) : e.kind == 6 ? Hex(0x6FCF97) : e.kind == 4 ? Hex(0xEB5757) : Hex(0x9AA0A6);
                float sz = (e.kind == 1 || e.kind == 2 ? 10 : 8) * S;
                var r = new Rect(ex - sz / 2, ty - sz - 4 * S, sz, sz);
                Box(r, c, e.kind == 6 ? round6 : circle);
                if (new Rect(r.x - 3 * S, r.y - 3 * S, r.width + 6 * S, r.height + 16 * S).Contains(mouse))
                    hover = (e.kind == 1 || e.kind == 2 ? e.text.Substring(e.text.IndexOf('|') + 1) : e.text) + " · " + Plugin.Fmt(e.t);
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(mouse)) { p.Seek(e.t - 1.5f); Event.current.Use(); }
            }
            // scrubbing
            var bar = new Rect(tx, ty - 6 * S, tw, 20 * S);
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && bar.Contains(mouse)) { rpDragging = true; Event.current.Use(); }
            if (Event.current.type == EventType.MouseUp && Event.current.button == 0) rpDragging = false;
            if (rpDragging) p.Seek(rp.Start + len * Mathf.Clamp01((mouse.x - tx) / tw));
            var knob = tx + tw * k; Box(new Rect(knob - 6 * S, ty - 4 * S, 12 * S, 14 * S), Color.white, round6);

            string left = Plugin.Fmt(p.rpT) + " / " + Plugin.Fmt(rp.Length) + "   ·   " + (p.rpPlaying ? "▶ " : "❚❚ ") + p.rpSpeed.ToString("0.##", CultureInfo.InvariantCulture) + "x   ·   " + CamNames[p.rpCam];
            Text(new Rect(tx, y + 8 * S, tw, 20 * S), left, sSub, Txt);
            string keys = "Space play · ←/→ 5s (Shift 30s) · ↑/↓ speed · , . frame · 1/2/3 camera · RMB look · T timeline · H hide · Backspace exit";
            var ks = Size(keys, sSub); Text(new Rect(tx + tw - ks.x, y + 8 * S, ks.x + 4, 20 * S), keys, sSub, Sub);
            Text(new Rect(tx, ty + 14 * S, tw, 20 * S), "● tooth   ● item   ■ shrine   ● death / Q   ● quit-out", sSub, Sub);
            if (hover != null) { var hs = Size(hover, sSub); var hr = new Rect(Mathf.Clamp(mouse.x - hs.x / 2, 10, Screen.width - hs.x - 20), ty - 44 * S, hs.x + 16 * S, 22 * S); Box(hr, new Color(0, 0, 0, 0.85f), round6); Text(new Rect(hr.x + 8 * S, hr.y + 2 * S, hs.x + 4, 20 * S), hover, sSub, Txt); }
        }

        int rpTab; string rpRename; Plugin.ReplayInfo rpRenaming;
        void TabReplays()
        {
            var p = this.p;
            Section("REPLAYS");
            Hint("Every timed run is recorded: camera, movement, inputs, props, enemies, the grapple rope, pickups, checkpoints, deaths and quit-outs. Finished runs are kept in Saved automatically; the last " + 10 + " unfinished attempts stay in Recent. Watching one loads the level with a fresh save; your own save comes back when you leave. Replays always show a REPLAY watermark: they aren't live footage and can't be used as run videos.");
            p.recordReplays = Switch(p.recordReplays, "Record replays of timed runs");
            if (p.speedrunMode) { Hint("Leave speedrun mode to watch replays."); }
            GUILayout.BeginHorizontal();
            if (Button((rpTab == 0 ? "● " : "") + "Saved", rpTab == 0)) rpTab = 0;
            if (Button((rpTab == 1 ? "● " : "") + "Recent attempts", rpTab == 1)) rpTab = 1;
            if (Button("Open folder")) p.OpenReplayFolder();
            GUILayout.EndHorizontal();
            var list = p.ReplayList(rpTab == 0 ? "saved" : "recent");
            if (list.Count == 0) Hint(rpTab == 0 ? "No saved replays yet: finish a timed run." : "No attempts yet.");
            foreach (var r in list)
            {
                GUILayout.BeginHorizontal();
                if (rpRenaming == r || (rpRenaming != null && rpRenaming.path == r.path))
                {
                    rpRename = GUILayout.TextField(rpRename ?? "", GUILayout.Width(360 * S));
                    if (Button("OK", true, 60 * S)) { p.RenameReplay(r, rpRename); rpRenaming = null; }
                }
                else
                {
                    GUILayout.Label(r.name, sSub);
                    if (Button("Watch", true, 80 * S)) p.StartReplay(r.path);
                    if (Button("Rename", false, 80 * S)) { rpRenaming = r; rpRename = r.name; }
                    if (rpTab == 1 && Button("Keep", false, 70 * S)) p.SaveReplay(r);
                    if (Button("Delete", false, 70 * S)) p.DeleteReplay(r);
                }
                GUILayout.EndHorizontal();
            }
            Section("WHILE WATCHING");
            p.rpShowTimer = Switch(p.rpShowTimer, "Timer and splits");
            p.rpShowSpeed = Switch(p.rpShowSpeed, "Speed");
            p.rpShowInputs = Switch(p.rpShowInputs, "Input display (the keys pressed in the run)");
            p.rpShowGameHud = Switch(p.rpShowGameHud, "The game's own HUD");
            p.rpViewmodel = Switch(p.rpViewmodel, "Hands/viewmodel in first person (they don't move like in the run)");
            Hint("Keys: Space play/pause · ←/→ back/forward 5 s (Shift: 30 s) · ↑/↓ slower/faster (0.05x to 8x) · , and . step one frame when paused · 1 first person, 2 third person, 3 free camera (C cycles) · hold right mouse to look around (third person orbits, wheel zooms; free camera: WASD, Q/E down/up, Shift fast, Alt slow, wheel speed) · T timeline · H hide everything but the watermark · Backspace leaves (or F1 → Replays → Leave the replay). Click a marker on the timeline to jump just before it, or drag along it.");
            if (p.replayOn) { GUILayout.BeginHorizontal(); if (Button("Leave the replay", true)) p.StopReplay(); GUILayout.EndHorizontal(); }
        }
    }
}
