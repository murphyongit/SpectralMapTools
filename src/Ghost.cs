using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SpectralMapTools
{
    // The PB ghost drawn as one of the game's NPC bodies, scaled to the player's height, see-through, facing the way it moves,
    // with a short faint trail. The body is a frozen copy of an NPC's meshes (no scripts, no collision), drawn each frame.
    public partial class Plugin
    {
        public int ghostStyle;            // 0 = NPC body, 1 = outline
        public bool ghostTrail = true, ghostLabel = true;
        public string ghostBodyName = "";
        int ghostBodyIndex;
        class GhostPart { public Mesh mesh; public Matrix4x4 m; }
        List<GhostPart> ghostParts; Vector3 ghostCenter; float ghostMinY, ghostHeight = 1f; float ghostRetry;
        Material ghostFront, ghostBehind; Vector3 ghostHeading = Vector3.forward;

        // NPCs in the scene with a body that's taller than it is wide (people-shaped)
        List<NPC> GhostCandidates()
        {
            var l = new List<NPC>();
            foreach (var n in UnityEngine.Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
            {
                if (n == null) continue;
                var rs = n.GetComponentsInChildren<Renderer>(false).Where(r => r is SkinnedMeshRenderer || r is MeshRenderer).ToArray();
                if (rs.Length == 0) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                if (b.size.y > 0.3f && b.size.y > 0.9f * Mathf.Max(b.size.x, b.size.z)) l.Add(n);
            }
            return l.OrderBy(n => n.name).ToList();
        }

        Opt optGhost;
        void InitGhost()
        {
            optGhost = Cfg.Bind("Ghost", "body,trail,label,0");
            var a = optGhost.Value.Split(',');
            ghostStyle = a.Contains("outline") ? 1 : 0; ghostTrail = a.Contains("trail"); ghostLabel = a.Contains("label");
            int.TryParse(a.Length > 3 ? a[3] : "0", out ghostBodyIndex);
        }
        public void SaveGhostSettings()
        {
            optGhost.Value = (ghostStyle == 1 ? "outline" : "body") + "," + (ghostTrail ? "trail" : "notrail") + "," + (ghostLabel ? "label" : "nolabel") + "," + ghostBodyIndex;
            Cfg.Save();
        }
        public void NextGhostBody() { ghostBodyIndex++; ghostParts = null; ghostRetry = 0f; SaveGhostSettings(); }

        bool BuildGhostBody()
        {
            ghostParts = null;
            var c = GhostCandidates(); if (c.Count == 0) return false;
            var npc = c[((ghostBodyIndex % c.Count) + c.Count) % c.Count];
            var root = npc.transform; var toRoot = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
            var parts = new List<GhostPart>(); var lo = Vector3.one * 1e9f; var hi = -lo;
            foreach (var r in npc.GetComponentsInChildren<Renderer>(false))
            {
                Mesh mesh = null; Matrix4x4 m;
                var smr = r as SkinnedMeshRenderer;
                if (smr != null && smr.sharedMesh != null)
                {
                    mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave }; smr.BakeMesh(mesh);
                    m = toRoot * Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
                }
                else
                {
                    var mf = r.GetComponent<MeshFilter>(); if (!(r is MeshRenderer) || mf == null || mf.sharedMesh == null) continue;
                    mesh = mf.sharedMesh; m = toRoot * r.transform.localToWorldMatrix;
                }
                parts.Add(new GhostPart { mesh = mesh, m = m });
                var b = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                }
            }
            if (parts.Count == 0) return false;
            ghostParts = parts; ghostCenter = (lo + hi) * 0.5f; ghostMinY = lo.y; ghostHeight = Mathf.Max(0.1f, hi.y - lo.y);
            ghostBodyName = npc.name;
            if (ghostFront == null)
            {
                var sh = Shader.Find("Hidden/Internal-Colored");
                if (sh == null) { ghostParts = null; return false; }
                ghostFront = GhostMat(sh, 4, new Color(0.75f, 0.92f, 1f, 0.30f));
                ghostBehind = GhostMat(sh, 5, new Color(0.75f, 0.92f, 1f, 0.10f));
            }
            Bootstrap.Log("ghost body: " + npc.name + " (" + parts.Count + " parts, " + ghostHeight.ToString("0.00") + " tall)");
            return true;
        }
        static Material GhostMat(Shader sh, int ztest, Color c)
        {
            var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3100 };
            m.SetInt("_SrcBlend", 5); m.SetInt("_DstBlend", 10); m.SetInt("_Cull", 2); m.SetInt("_ZWrite", 0); m.SetInt("_ZTest", ztest);
            m.SetColor("_Color", c);
            return m;
        }

        // player's height and how far the feet are below the recorded position
        void PlayerSize(out float height, out float footBelow)
        {
            height = 2f; footBelow = 1f;
            if (pc == null) return;
            var col = pc.GetComponentInChildren<CapsuleCollider>();
            if (col != null) { height = col.bounds.size.y; footBelow = pc.transform.position.y - col.bounds.min.y; return; }
            var cc = pc.GetComponent<CharacterController>();
            if (cc != null) { height = cc.bounds.size.y; footBelow = pc.transform.position.y - cc.bounds.min.y; }
        }

        // the runner in a replay's third person / free camera: the same NPC body, nearly solid
        Material runnerMat;
        void DrawRunnerBody(Vector3 feet, Vector3 heading, float h)
        {
            if (ghostParts == null && (ghostRetry -= Time.unscaledDeltaTime) <= 0f) { ghostRetry = 2f; BuildGhostBody(); }
            if (ghostParts == null) { world.Circle(feet + Vector3.up * h * 0.5f, Vector3.right, Vector3.up, h * 0.5f, Color.white, 2f); world.Circle(feet + Vector3.up * h * 0.5f, Vector3.forward, Vector3.up, h * 0.5f, Color.white, 2f); return; }
            if (runnerMat == null) { var sh = Shader.Find("Hidden/Internal-Colored"); if (sh == null) return; runnerMat = GhostMat(sh, 4, new Color(0.92f, 0.95f, 1f, 0.88f)); runnerMat.SetInt("_ZWrite", 1); runnerMat.renderQueue = 2450; }
            float s = h / ghostHeight;
            var basis = Matrix4x4.TRS(feet, Quaternion.LookRotation(heading, Vector3.up), Vector3.one * s) * Matrix4x4.Translate(new Vector3(-ghostCenter.x, -ghostMinY, -ghostCenter.z));
            foreach (var part in ghostParts) { var m = basis * part.m; for (int sm = 0; sm < part.mesh.subMeshCount; sm++) Graphics.DrawMesh(part.mesh, m, runnerMat, 0, null, sm); }
        }

        void DrawGhost(WorldLines world, Vector3 gp)
        {
            // heading from the last moment of movement
            Vector3 back; if (GhostAt(igt - 0.15f, out back)) { var d = gp - back; d.y = 0; if (d.sqrMagnitude > 0.01f && d.sqrMagnitude < 400f) ghostHeading = Vector3.Slerp(ghostHeading, d.normalized, 0.25f); }
            float h, foot; PlayerSize(out h, out foot);
            var feet = gp - Vector3.up * foot;

            if (ghostTrail)   // faint, short: the last second and a half, fading out
            {
                Vector3 prev = gp; const int N = 24;
                for (int i = 1; i <= N; i++)
                {
                    Vector3 q; if (!GhostAt(igt - i * 0.0625f, out q)) break;
                    if ((q - prev).sqrMagnitude > 400f) break;   // teleport
                    world.Line(prev - Vector3.up * foot * 0.5f, q - Vector3.up * foot * 0.5f, new Color(0.75f, 0.92f, 1f, 0.28f * (1f - (float)i / N)), 1.1f);
                    prev = q;
                }
            }

            if (ghostStyle == 0)
            {
                if (ghostParts == null && (ghostRetry -= Time.unscaledDeltaTime) <= 0f) { ghostRetry = 2f; BuildGhostBody(); }
                if (ghostParts != null)
                {
                    float s = h / ghostHeight;
                    var basis = Matrix4x4.TRS(feet, Quaternion.LookRotation(ghostHeading, Vector3.up), Vector3.one * s) * Matrix4x4.Translate(new Vector3(-ghostCenter.x, -ghostMinY, -ghostCenter.z));
                    foreach (var part in ghostParts)
                    {
                        var m = basis * part.m;
                        for (int sm = 0; sm < part.mesh.subMeshCount; sm++)
                        {
                            Graphics.DrawMesh(part.mesh, m, ghostBehind, 0, null, sm);
                            Graphics.DrawMesh(part.mesh, m, ghostFront, 0, null, sm);
                        }
                    }
                    return;
                }
            }
            // outline (also used until a body is found)
            Color gc = new Color(1f, 1f, 1f, 0.9f);
            world.Circle(feet + Vector3.up * 0.05f, Vector3.right, Vector3.forward, 0.6f, gc, 2f);
            world.Circle(feet + Vector3.up * h * 0.5f, Vector3.right, Vector3.up, h * 0.5f, gc, 2f);
            world.Circle(feet + Vector3.up * h * 0.5f, Vector3.forward, Vector3.up, h * 0.5f, gc, 2f);
        }
    }
}
