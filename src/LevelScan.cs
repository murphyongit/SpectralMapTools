using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SpectralMapTools
{
    // Level scanner: asks the game's own physics what is solid and where the player can stand,
    // and writes it to SpectralMapTools\scan\level_scan.bin for the route map's path model.
    public partial class Plugin
    {
        public bool scanning; public float scanProgress; public string scanStage = ""; public string scanResult = "";

        struct ScanZone { public string name; public float cell; public Vector3 lo; public int nx, ny, nz; }
        static readonly ScanZone[] ScanZones = {
            new ScanZone { name = "moldwood",   cell = 2.0f, lo = new Vector3(-472.52f, -363.19f, -640.10f), nx = 331, ny = 179, nz = 560 },
            new ScanZone { name = "bognus",     cell = 2.0f, lo = new Vector3(-379.77f, -1324.11f, -364.50f), nx = 247, ny = 157, nz = 407 },
            new ScanZone { name = "depths",     cell = 1.0f, lo = new Vector3(322.06f, -765.62f, -429.31f), nx = 279, ny = 186, nz = 338 },
            new ScanZone { name = "membrane",   cell = 1.0f, lo = new Vector3(-236.50f, -719.00f, -545.35f), nx = 87, ny = 105, nz = 258 },
            new ScanZone { name = "moldisland", cell = 1.0f, lo = new Vector3(1.47f, -513.32f, -221.45f), nx = 65, ny = 59, nz = 62 },
            new ScanZone { name = "mushroom",   cell = 1.0f, lo = new Vector3(90.13f, -500.49f, -317.00f), nx = 71, ny = 103, nz = 58 },
            new ScanZone { name = "sky",        cell = 1.5f, lo = new Vector3(-249.00f, 39932.29f, -372.50f), nx = 325, ny = 133, nz = 338 },
        };

        public void StartLevelScan()
        {
            if (scanning) return;
            if (pc == null) { Status("Load into the level first"); return; }
            StartCoroutine(LevelScanRoutine());
        }

        IEnumerator LevelScanRoutine()
        {
            scanning = true; scanProgress = 0f; scanResult = "";
            // keep the player out of the way: freeze it and switch its own collider off while scanning
            bool wasKin = pc.rb != null && pc.rb.isKinematic, capOn = pc.capsule != null && pc.capsule.enabled;
            if (pc.rb != null) { pc.rb.linearVelocity = Vector3.zero; pc.rb.isKinematic = true; }
            if (pc.capsule != null) pc.capsule.enabled = false;
            bool oldBack = Physics.queriesHitBackfaces; Physics.queriesHitBackfaces = true;

            int playerLayer = pc.gameObject.layer, mask = 0;
            for (int i = 0; i < 32; i++) if (!Physics.GetIgnoreLayerCollision(playerLayer, i)) mask |= 1 << i;
            mask &= ~(1 << playerLayer);

            float capR = 0.5f, capH = 2f;
            if (pc.capsule != null) { var s = pc.capsule.transform.lossyScale; capR = pc.capsule.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)); capH = Mathf.Max(pc.capsule.height * Mathf.Abs(s.y), 2 * capR); }

            string dir = Path.Combine(Bootstrap.Dir, "scan"); Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "level_scan.bin"), tmp = path + ".part";
            long totalCols = 0; foreach (var z in ScanZones) totalCols += (long)z.nx * z.nz;
            long doneCols = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Exception fail = null;

            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(System.Text.Encoding.ASCII.GetBytes("SMSCAN2\0"));
                w.Write(capR); w.Write(capH); w.Write(mask); w.Write(ScanZones.Length);
                var hitsY = new List<float>(64); var hitsN = new List<sbyte>(64); var hitsF = new List<byte>(64); var hitsL = new List<byte>(64);
                foreach (var z in ScanZones)
                {
                    scanStage = z.name;
                    var nm = System.Text.Encoding.ASCII.GetBytes(z.name); w.Write((byte)nm.Length); w.Write(nm);
                    w.Write(z.cell); w.Write(z.lo.x); w.Write(z.lo.y); w.Write(z.lo.z); w.Write(z.nx); w.Write(z.ny); w.Write(z.nz);
                    float c = z.cell, top = z.lo.y + z.ny * c + 2f, bottom = z.lo.y - 2f;
                    var occ = new byte[((long)z.nx * z.ny * z.nz + 7) / 8];
                    var half = Vector3.one * (c * 0.45f);
                    for (int x = 0; x < z.nx; x++)
                    {
                        for (int k = 0; k < z.nz; k++)
                        {
                            float wx = z.lo.x + (x + 0.5f) * c, wz = z.lo.z + (k + 0.5f) * c;
                            hitsY.Clear(); hitsN.Clear(); hitsF.Clear(); hitsL.Clear();
                            try
                            {
                                // every surface in this column, top to bottom (both faces of one-sided meshes)
                                Vector3 o = new Vector3(wx, top, wz); RaycastHit h;
                                while (hitsY.Count < 60 && o.y > bottom && Physics.Raycast(o, Vector3.down, out h, o.y - bottom, mask, QueryTriggerInteraction.Ignore))
                                {
                                    byte f = 0;
                                    if (h.normal.y >= 0.64f)
                                    {
                                        f |= 1;   // floor-like
                                        Vector3 a = h.point + Vector3.up * (capR + 0.06f), b = h.point + Vector3.up * (capH - capR + 0.06f);
                                        if (!Physics.CheckCapsule(a, b, capR * 0.95f, mask, QueryTriggerInteraction.Ignore)) f |= 2;   // the player fits standing here
                                    }
                                    hitsY.Add(h.point.y); hitsN.Add((sbyte)Mathf.Clamp(Mathf.RoundToInt(h.normal.y * 127f), -127, 127)); hitsF.Add(f);
                                    hitsL.Add((byte)(h.collider != null ? h.collider.gameObject.layer : 255));
                                    o = new Vector3(wx, h.point.y - 0.02f, wz);
                                }
                                // solid cells between the highest and lowest surface of the column
                                if (hitsY.Count > 0)
                                {
                                    float yHi = hitsY[0] + c, yLo = hitsY[hitsY.Count - 1] - 4f * c;
                                    int y0 = Mathf.Max(0, Mathf.FloorToInt((yLo - z.lo.y) / c)), y1 = Mathf.Min(z.ny - 1, Mathf.FloorToInt((yHi - z.lo.y) / c));
                                    for (int y = y0; y <= y1; y++)
                                    {
                                        var ctr = new Vector3(wx, z.lo.y + (y + 0.5f) * c, wz);
                                        if (Physics.CheckBox(ctr, half, Quaternion.identity, mask, QueryTriggerInteraction.Ignore))
                                        { long idx = ((long)x * z.ny + y) * z.nz + k; occ[idx >> 3] |= (byte)(1 << (int)(idx & 7)); }
                                    }
                                }
                            }
                            catch (Exception e) { fail = e; }
                            w.Write((byte)hitsY.Count);
                            for (int i = 0; i < hitsY.Count; i++) { w.Write(hitsY[i]); w.Write(hitsN[i]); w.Write(hitsF[i]); w.Write(hitsL[i]); }
                            doneCols++;
                        }
                        scanProgress = (float)doneCols / totalCols;
                        if (sw.ElapsedMilliseconds > 12) { sw.Reset(); sw.Start(); yield return null; }
                    }
                    w.Write(occ);
                }
            }
            Physics.queriesHitBackfaces = oldBack;
            if (pc != null) { if (pc.capsule != null) pc.capsule.enabled = capOn; if (pc.rb != null) pc.rb.isKinematic = wasKin; }
            try { if (File.Exists(path)) File.Delete(path); File.Move(tmp, path); } catch (Exception e) { fail = e; }
            scanning = false; scanProgress = 1f;
            scanResult = fail == null ? "Saved to SpectralMapTools\\scan\\level_scan.bin (" + (new FileInfo(path).Length / 1048576f).ToString("0.0") + " MB)" : "Problem: " + fail.Message;
            Status(fail == null ? "Level scan finished" : "Level scan had a problem");
        }
    }
}
