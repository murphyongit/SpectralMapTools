#include <stdlib.h>
#include <math.h>
#include <string.h>
static int nx, ny, nz; static float cell = 1.0f;
static float LX, LY, LZ; static int ntri; static float *TR; static int *binStart, *binTri; static int BX, BY, BZ; static float BS = 2.0f; static int *stampA; static int stampN = 1;
// ---------- exact collision triangles (meshes + primitive colliders) for wall tests ----------
static inline int bidx(int x, int y, int z){ return (x * BY + y) * BZ + z; }
static void build_bins(void){
  BX = (int)ceilf(nx * cell / BS) + 1; BY = (int)ceilf(ny * cell / BS) + 1; BZ = (int)ceilf(nz * cell / BS) + 1;
  long NB = (long)BX * BY * BZ; binStart = calloc(NB + 1, 4);
  for (int pass = 0; pass < 2; pass++){
    int *fill = pass ? calloc(NB, 4) : NULL;
    for (int t = 0; t < ntri; t++){
      float *v = TR + 9 * t; float mn[3], mx[3];
      for (int a = 0; a < 3; a++){ mn[a] = fminf(v[a], fminf(v[3 + a], v[6 + a])); mx[a] = fmaxf(v[a], fmaxf(v[3 + a], v[6 + a])); }
      int x0 = (int)floorf((mn[0] - LX) / BS), x1 = (int)floorf((mx[0] - LX) / BS), y0 = (int)floorf((mn[1] - LY) / BS), y1 = (int)floorf((mx[1] - LY) / BS), z0 = (int)floorf((mn[2] - LZ) / BS), z1 = (int)floorf((mx[2] - LZ) / BS);
      if (x0 < 0) x0 = 0; if (y0 < 0) y0 = 0; if (z0 < 0) z0 = 0; if (x1 >= BX) x1 = BX - 1; if (y1 >= BY) y1 = BY - 1; if (z1 >= BZ) z1 = BZ - 1;
      for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++){ int b = bidx(x, y, z);
        if (!pass) binStart[b + 1]++; else binTri[binStart[b] + fill[b]++] = t; }
    }
    if (!pass){ for (long i = 0; i < NB; i++) binStart[i + 1] += binStart[i]; binTri = malloc(4 * ((long)binStart[NB] + 1)); }
    else free(fill);
  }
  stampA = calloc(ntri + 1, 4);
}
// does the segment p->q cross any collision triangle?
static int seg_blocked(float px, float py, float pz, float qx, float qy, float qz){
  if (ntri == 0) return 0;
  float dx = qx - px, dy = qy - py, dz = qz - pz;
  int x0 = (int)floorf((fminf(px, qx) - LX) / BS), x1 = (int)floorf((fmaxf(px, qx) - LX) / BS), y0 = (int)floorf((fminf(py, qy) - LY) / BS), y1 = (int)floorf((fmaxf(py, qy) - LY) / BS), z0 = (int)floorf((fminf(pz, qz) - LZ) / BS), z1 = (int)floorf((fmaxf(pz, qz) - LZ) / BS);
  if (x0 < 0) x0 = 0; if (y0 < 0) y0 = 0; if (z0 < 0) z0 = 0; if (x1 >= BX) x1 = BX - 1; if (y1 >= BY) y1 = BY - 1; if (z1 >= BZ) z1 = BZ - 1;
  stampN++;
  for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++){ int b = bidx(x, y, z);
    for (int k = binStart[b]; k < binStart[b + 1]; k++){ int t = binTri[k]; if (stampA[t] == stampN) continue; stampA[t] = stampN;
      float *v = TR + 9 * t; float e1x = v[3] - v[0], e1y = v[4] - v[1], e1z = v[5] - v[2], e2x = v[6] - v[0], e2y = v[7] - v[1], e2z = v[8] - v[2];
      float hx = dy * e2z - dz * e2y, hy = dz * e2x - dx * e2z, hz = dx * e2y - dy * e2x; float det = e1x * hx + e1y * hy + e1z * hz;
      if (fabsf(det) < 1e-9f) continue; float f = 1.0f / det; float sx = px - v[0], sy = py - v[1], sz = pz - v[2];
      float u = f * (sx * hx + sy * hy + sz * hz); if (u < 0 || u > 1) continue;
      float qx2 = sy * e1z - sz * e1y, qy2 = sz * e1x - sx * e1z, qz2 = sx * e1y - sy * e1x;
      float vv = f * (dx * qx2 + dy * qy2 + dz * qz2); if (vv < 0 || u + vv > 1) continue;
      float tt = f * (e2x * qx2 + e2y * qy2 + e2z * qz2); if (tt > 0.0005f && tt < 0.9995f) return 1; } }
  return 0;
}
// the player's body (centre and head) moving from feet point a to feet point b
static inline int body_blocked(float ax, float ay, float az, float bx, float by, float bz){
  return seg_blocked(ax, ay + 1.0f, az, bx, by + 1.0f, bz) || seg_blocked(ax, ay + 1.75f, az, bx, by + 1.75f, bz);
}

void seg_init(const float *tris, int n, float lx, float ly, float lz, int ex, int ey, int ez){
  if (TR){ free(TR); free(binStart); free(binTri); free(stampA); }
  ntri = n; TR = malloc(36L * (n + 1)); memcpy(TR, tris, 36L * n); LX = lx; LY = ly; LZ = lz; nx = ex; ny = ey; nz = ez; build_bins();
}
int seg_body(float ax, float ay, float az, float bx, float by, float bz){ return body_blocked(ax, ay, az, bx, by, bz); }
