// Path search on a surface graph built from the in-game physics scan, with moves taken from the game's movement code.
// grid codes: 1 solid, 2 open air, 3 feet cell (standing spot; floor height in floorY[]).
// stdin: int nx,ny,nz; float cell, flags...; uint8 grid[N]; float floorY[N]; int16 door[N];
//        int ndoors; per door: int type (0 open, 1 one-way, 2 locked), float fx, fz;
//        int npads; per pad: int cell, float vy; int ns; int src[]; int nt; int tgt[]
// flags: canRocket (flame), canGrapple, vmax (top run speed), stepUp (1.6)
#include <stdio.h>
#include <stdlib.h>
#include <math.h>
#include <string.h>
#include <stdint.h>

typedef struct { float d; int c; } HN;
static HN *heap; static long hn, hcap;
static void push(float d, int c){ if (hn >= hcap){ hcap *= 2; heap = realloc(heap, sizeof(HN) * hcap); } long i = hn++; while (i > 0){ long p = (i - 1) / 2; if (heap[p].d <= d) break; heap[i] = heap[p]; i = p; } heap[i].d = d; heap[i].c = c; }
static HN pop(void){ HN top = heap[0], last = heap[--hn]; long i = 0; for (;;){ long l = 2 * i + 1, r = l + 1, m = i; float md = last.d;
  if (l < hn && heap[l].d < md){ m = l; md = heap[l].d; } if (r < hn && heap[r].d < md){ m = r; } if (m == i) break; heap[i] = heap[m]; i = m; } heap[i] = last; return top; }

static float rocketVy = 17.0f, LX, LY, LZ; static int ntri; static float *TR; static int *binStart, *binTri; static int BX, BY, BZ; static float BS = 2.0f; static int *stampA; static int stampN = 1;
static int nx, ny, nz; static uint8_t *g; static float *fy; static int16_t *door; static int *dtype; static float *dfx, *dfz; static float cell;
#define ID(x,y,z) (((long)(x) * ny + (y)) * nz + (z))
static inline int inb(int x, int y, int z){ return x >= 0 && y >= 0 && z >= 0 && x < nx && y < ny && z < nz; }
// can we move into cell n along (mx,mz)?  doors: locked never, one-way only forwards
static inline int door_ok(long n, float mx, float mz, long from){
  int d = door[n]; if (d < 0) return 1;
  if (dtype[d] == 2) return 0;
  if (dtype[d] == 1 && door[from] != d) return (mx * dfx[d] + mz * dfz[d]) > 0;
  return 1;
}
static inline int passable(long n){ return g[n] != 1 && !(door[n] >= 0 && dtype[door[n]] == 2); }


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
static inline int dir8(int dx, int dz){ static const int T[3][3] = {{5,4,3},{6,-1,2},{7,0,1}}; return T[dx + 1][dz + 1]; }
static inline float wx(float cx){ return LX + cx * cell; }
static inline float wz(float cz){ return LZ + cz * cell; }

static int cap = 1 << 22, ne = 0; static int *jfrom, *jto; static float *jw;
static void add_edge(int a, int b, float w){
  if (ne >= cap){ cap *= 2; jfrom = realloc(jfrom, 4 * cap); jto = realloc(jto, 4 * cap); jw = realloc(jw, 4 * cap); }
  jfrom[ne] = a; jto[ne] = b; jw[ne] = w; ne++;
}
// ballistic arc from feet cell (x,y,z): launch upward vy, horizontal speed v along (dx,dz); optional coyote run-off first.
// lands on the first feet cell reached while descending (after leaving the takeoff surface). returns landing cell or -1.
static int arc(int x, int y, int z, float dx, float dz, float v, float vy, float coyote, int needGap, float *land_d){
  float py = fy[ID(x,y,z)], hx = x + 0.5f, hz = z + 0.5f; float t = 0, dt = 0.02f, h = 0, vyy = vy, horiz = 0; int crossed = !needGap;
  // coyote: run off the edge, falling, then jump
  float ct = 0, vy0 = 0, hprev = 0;
  for (int step = 0; step < 2000; step++){
    float vx = v * dx, vz = v * dz;
    if (ct < coyote){ vy0 -= 20 * dt; h += vy0 * dt; ct += dt; if (ct >= coyote) vyy = vy; }
    else { h += vyy * dt - 10 * dt * dt; vyy -= 20 * dt; if (vyy < -50) vyy = -50; }
    float ox = hx, oz = hz, oh = hprev; hx += vx * dt / cell; hz += vz * dt / cell; horiz += v * dt; t += dt; hprev = h;
    if (body_blocked(wx(ox), py + oh, wz(oz), wx(hx), py + h, wz(hz))) return -1;      // clipped a wall, ceiling or ledge
    if (h < -40) return -1;
    int cx = (int)floorf(hx), cz = (int)floorf(hz), cy = (int)floorf((py + 1.0f + h - (fy[ID(x,y,z)] - (y + 0.0f) * cell)) / cell);
    // world y of the player's feet = py + h ; cell index from the zone origin: (py + h - lo_y)/cell; lo_y = py - (y + frac)*cell
    cy = y + (int)floorf((h + (py - (floorf((py - 0) / cell) * cell)) * 0) / cell + 0.0f);
    cy = y + (int)floorf(h / cell + 0.5f);
    if (!inb(cx, cy, cz)) return -1;
    long n = ID(cx, cy, cz);
    if (!passable(n)){ return -1; }                                  // hit a wall or ceiling
    if (cy + 1 < ny && !passable(ID(cx, cy + 1, cz))) return -1;   // head room (player is 2 u tall)
    if (!crossed && g[ID(cx, y, cz)] == 2 && (y == 0 || g[ID(cx, y - 1, cz)] != 3)) crossed = 1;
    float descending = (ct < coyote) ? 1 : (vyy < 0);
    if (descending && crossed && g[n] == 3 && fabsf(fy[n] - (py + h)) < cell * 0.75f && !(cx == x && cz == z)){ *land_d = horiz; return (int)n; }
    if (descending && crossed && cy > 0 && g[ID(cx, cy - 1, cz)] == 3 && fabsf(fy[ID(cx, cy - 1, cz)] - (py + h)) < cell * 0.6f){ *land_d = horiz; return (int)ID(cx, cy - 1, cz); }
  }
  return -1;
}

int main(void){
  float canRocket, canGrapple, vmax, stepUp;
  if (fread(&nx, 4, 1, stdin) != 1) return 1; fread(&ny, 4, 1, stdin); fread(&nz, 4, 1, stdin);
  fread(&cell, 4, 1, stdin); fread(&canRocket, 4, 1, stdin); fread(&canGrapple, 4, 1, stdin); fread(&vmax, 4, 1, stdin); fread(&stepUp, 4, 1, stdin); fread(&rocketVy, 4, 1, stdin); fread(&LX, 4, 1, stdin); fread(&LY, 4, 1, stdin); fread(&LZ, 4, 1, stdin);
  long N = (long)nx * ny * nz;
  g = malloc(N); fread(g, 1, N, stdin);
  fy = malloc(4 * N); fread(fy, 4, N, stdin);
  door = malloc(2 * N); fread(door, 2, N, stdin);
  int nd; fread(&nd, 4, 1, stdin); dtype = malloc(4 * (nd + 1)); dfx = malloc(4 * (nd + 1)); dfz = malloc(4 * (nd + 1));
  for (int i = 0; i < nd; i++){ fread(&dtype[i], 4, 1, stdin); fread(&dfx[i], 4, 1, stdin); fread(&dfz[i], 4, 1, stdin); }
  int nb; fread(&nb, 4, 1, stdin); int *bcell = malloc(4 * (nb + 1)); float *bvy = malloc(4 * (nb + 1));
  for (int i = 0; i < nb; i++){ fread(&bcell[i], 4, 1, stdin); fread(&bvy[i], 4, 1, stdin); }
  int nr_; fread(&nr_, 4, 1, stdin); int *ra = malloc(4 * (nr_ + 1)), *rb = malloc(4 * (nr_ + 1)); float *rc = malloc(4 * (nr_ + 1));
  for (int i = 0; i < nr_; i++){ fread(&ra[i], 4, 1, stdin); fread(&rb[i], 4, 1, stdin); fread(&rc[i], 4, 1, stdin); }
  fread(&ntri, 4, 1, stdin); TR = malloc(36L * (ntri + 1)); fread(TR, 36, ntri, stdin); build_bins();
  int ns; fread(&ns, 4, 1, stdin); int *src = malloc(4 * ns); fread(src, 4, ns, stdin);
  int nt; fread(&nt, 4, 1, stdin); int *tgt = malloc(4 * nt); fread(tgt, 4, nt, stdin);
  jfrom = malloc(4 * cap); jto = malloc(4 * cap); jw = malloc(4 * cap);

  // walking wall test for every standing spot and each of 8 directions (to the best neighbouring standing spot, else straight across at the same height)
  int kUpW = (int)ceilf(stepUp / cell) + 1;
  uint8_t *wmask = calloc(N, 1); uint8_t *fcache = calloc(N, 1); long nblk = 0;
  { int DX[8] = {1,1,0,-1,-1,-1,0,1}, DZ[8] = {0,1,1,1,0,-1,-1,-1};
    for (int x = 1; x < nx - 1; x++) for (int y = 0; y < ny; y++) for (int z = 1; z < nz - 1; z++){ long c = ID(x, y, z); if (g[c] != 3) continue;
      for (int d = 0; d < 8; d++){ int X = x + DX[d], Z = z + DZ[d]; float ty = fy[c], best = 1e9f;
        for (int dy = -2; dy <= kUpW; dy++){ int Y = y + dy; if (!inb(X, Y, Z)) continue; long n = ID(X, Y, Z); if (g[n] != 3) continue;
          float dh = fy[n] - fy[c]; if (dh > stepUp || dh < -2 * cell) continue; if (fabsf(dh) < best){ best = fabsf(dh); ty = fy[n]; } }
        if (!body_blocked(wx(x + 0.5f), fy[c], wz(z + 0.5f), wx(X + 0.5f), fmaxf(ty, fy[c]) , wz(Z + 0.5f))) wmask[c] |= (uint8_t)(1 << d); else nblk++; } } }
  fprintf(stderr, "wall-blocked walking steps %ld ", nblk);
  { const char *mp = getenv("WMASK_OUT"); if (mp){ FILE *mf = fopen(mp, "wb"); fwrite(wmask, 1, N, mf); fclose(mf); } }

  const int ND = 16; float speeds[6] = { 8, 12, 18, 26, 34, 42 };
  long nfeet = 0, njump = 0, nrocket = 0, ngrap = 0;
  for (int x = 1; x < nx - 1; x++) for (int y = 1; y < ny - 2; y++) for (int z = 1; z < nz - 1; z++){
    long c = ID(x, y, z); if (g[c] != 3) continue; nfeet++;
    int edge = (g[ID(x+1,y,z)] == 2 && g[ID(x+1,y-1,z)] != 3) || (g[ID(x-1,y,z)] == 2 && g[ID(x-1,y-1,z)] != 3) || (g[ID(x,y,z+1)] == 2 && g[ID(x,y-1,z+1)] != 3) || (g[ID(x,y,z-1)] == 2 && g[ID(x,y-1,z-1)] != 3);
    for (int k = 0; k < ND; k++){
      float a = 6.2831853f * k / ND, dx = cosf(a), dz = sinf(a);
      int room = 1; for (int b = 1; b <= 3; b++){ int bx = (int)lroundf(x - dx * b), bz = (int)lroundf(z - dz * b); if (!inb(bx, y, bz)) { room = 0; break; }
        if (g[ID(bx, y, bz)] != 3 && g[ID(bx, y + 1, bz)] != 3 && g[ID(bx, y - 1, bz)] != 3){ room = 0; break; } }
      int last = -1;
      // ordinary jumps across gaps (with and without coyote time)
      if (edge) for (int si = 0; si < 6; si++){
        float v = speeds[si]; if (v > vmax + 0.1f) break; if (si > 1 && !room) break;
        for (int co = 0; co < 2; co++){
          float ld; int n = arc(x, y, z, dx, dz, v, 8.0f, co ? 0.25f : 0.0f, 1, &ld);
          if (n >= 0 && n != last){ float pen = v > 12 ? (v * v - 64) / 225.0f * 4.0f : 0; add_edge((int)c, n, (ld + pen) / cell); last = n; njump++; }
        }
      }
      // rocket jumps (jump + Spectral Flame blast at your feet): ~21 u/s up, any spot
      if (canRocket > 0.5f) for (int si = 0; si < 6; si++){
        float v = si == 0 ? 0.0f : speeds[si - 1]; if (v > vmax + 0.1f) break;
        float ld; int n = arc(x, y, z, dx, dz, v, rocketVy, 0.0f, 0, &ld);
        if (n >= 0 && n != last && fy[n] > fy[c] + stepUp){ add_edge((int)c, n, (ld + 6.0f) / cell); last = n; nrocket++; }
        if (v == 0.0f) break;   // straight up only once per spot... continue with moving launches below
      }
      if (canRocket > 0.5f) for (int si = 0; si < 5; si++){
        float v = speeds[si]; if (v > vmax + 0.1f) break;
        float ld; int n = arc(x, y, z, dx, dz, v, rocketVy, 0.0f, 0, &ld);
        if (n >= 0 && n != last){ add_edge((int)c, n, (ld + 6.0f) / cell); last = n; nrocket++; }
      }
      // grapple: aim up to 20 u, get pulled to the surface you hit, step onto it
      if (canGrapple > 0.5f) for (int el = 1; el <= 5; el++){
        float e = el * 0.2618f, cy = sinf(e), ch = cosf(e);
        float px = x + 0.5f, pyc = y + 0.5f + 1.0f / cell, pz = z + 0.5f;
        for (float s = 0.5f; s <= 20.0f / cell; s += 0.5f){
          int cx = (int)floorf(px + dx * ch * s), cyy = (int)floorf(pyc + cy * s), cz = (int)floorf(pz + dz * ch * s);
          if (!inb(cx, cyy, cz)) break;
          int trihit = s > 0.5f && seg_blocked(wx(px + dx * ch * (s - 0.5f)), LY + (pyc + cy * (s - 0.5f)) * cell, wz(pz + dz * ch * (s - 0.5f)), wx(px + dx * ch * s), LY + (pyc + cy * s) * cell, wz(pz + dz * ch * s));
          if (g[ID(cx, cyy, cz)] == 1 || trihit){
            // find standing spot on/near what we hit
            for (int up = 0; up <= 3; up++){ int yy = cyy + up; if (!inb(cx, yy, cz)) break; long m = ID(cx, yy, cz);
              if (g[m] == 3 && fy[m] > fy[c] + stepUp){ float dd = s * cell; add_edge((int)c, (int)m, (dd + 4.0f) / cell); ngrap++; break; } }
            break;
          }
        }
      }
    }
  }
  // bounce pads
  for (int bi = 0; bi < nb; bi++){
    long c = bcell[bi]; int x = c / (ny * nz), y = (c / nz) % ny, z = c % nz;
    for (int k = 0; k < 32; k++){ float a = 6.2831853f * k / 32, dx = cosf(a), dz = sinf(a);
      for (int si = 0; si < 5; si++){ float v = speeds[si] * (si == 0 ? 0.5f : 1.0f); if (v > vmax + 0.1f) break;
        float ld; int n = arc(x, y, z, dx, dz, v, bvy[bi], 0.0f, 0, &ld); if (n >= 0) add_edge((int)c, n, (ld + 2.0f) / cell); } }
  }
  for (int i = 0; i < nr_; i++){ add_edge(ra[i], rb[i], rc[i]); add_edge(rb[i], ra[i], rc[i]); }   /* moving platforms */
  fprintf(stderr, "rides %d ", nr_);
  fprintf(stderr, "feet %ld jumps %ld rocket %ld grapple %ld\n", nfeet, njump, nrocket, ngrap);
  int *jstart = calloc(N + 1, 4);
  for (int i = 0; i < ne; i++) jstart[jfrom[i] + 1]++;
  for (long i = 0; i < N; i++) jstart[i + 1] += jstart[i];
  int *jt = malloc(4 * (ne + 1)); float *jww = malloc(4 * (ne + 1)); int *fill = calloc(N, 4);
  for (int i = 0; i < ne; i++){ long p = jstart[jfrom[i]] + fill[jfrom[i]]++; jt[p] = jto[i]; jww[p] = jw[i]; }
  free(jfrom); free(jto); free(jw); free(fill);

  float *dist = malloc(4 * N); int *par = malloc(4 * N); uint8_t *done = malloc(N);
  hcap = 1 << 24; heap = malloc(sizeof(HN) * hcap);
  char *istgt = calloc(N, 1); for (int i = 0; i < nt; i++) istgt[tgt[i]] = 1;
  int *path = malloc(4 * 4000000);
  int kUp = (int)ceilf(stepUp / cell) + 1;
  for (int s = 0; s < ns; s++){
    for (long i = 0; i < N; i++){ dist[i] = INFINITY; par[i] = -1; } memset(done, 0, N);
    hn = 0; dist[src[s]] = 0; push(0, src[s]); int remaining = nt;
    while (hn && remaining > 0){
      HN cur = pop(); int c = cur.c; if (done[c]) continue; done[c] = 1;
      if (istgt[c]){ for (int t = 0; t < nt; t++) if (tgt[t] == c) remaining--; }
      int x = c / (ny * nz), y = (c / nz) % ny, z = c % nz;
      if (g[c] == 3){
        // walk to neighbouring standing spots: up a step of at most stepUp (a jump), down up to 2 cells
        for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++){ if (!dx && !dz) continue;
          for (int dy = -2; dy <= kUp; dy++){
            int X = x + dx, Y = y + dy, Z = z + dz; if (!inb(X, Y, Z)) continue; long n = ID(X, Y, Z);
            if (g[n] != 3 || done[n]) continue;
            float dh = fy[n] - fy[c]; if (dh > stepUp || dh < -2 * cell) continue;
            if (!door_ok(n, (float)dx, (float)dz, c)) continue;
            if (!(wmask[c] & (1 << dir8(dx, dz)))) continue;            // a wall the grid is too coarse to see
            if (dx && dz && (!passable(ID(X, y, z)) && !passable(ID(X, y + 1, z)) || !passable(ID(x, y, Z)) && !passable(ID(x, y + 1, Z)))) continue;
            if (dy > 0 && !passable(ID(x, y + dy, z))) continue;      // head room on the way up
            float w = sqrtf((float)(dx * dx + dz * dz)) + (dh > 0.6f ? 0.4f : 0.0f);
            float nd = cur.d + w; if (nd < dist[n]){ dist[n] = nd; par[n] = c; push(nd, (int)n); }
          }
        }
        // step off a ledge into the air (start falling)
        int ax[4] = {1,-1,0,0}, az[4] = {0,0,1,-1};
        for (int j = 0; j < 4; j++){ int X = x + ax[j], Z = z + az[j];
          for (int Y = y; Y >= y - 1; Y--){ if (!inb(X, Y, Z)) continue; long n = ID(X, Y, Z);
            if (g[n] != 2 || done[n] || !door_ok(n, (float)ax[j], (float)az[j], c)) continue;
            if (Y == y && g[ID(X, y - 1, Z)] == 3) continue;            // that's just floor, not a ledge
            if (!(wmask[c] & (1 << dir8(ax[j], az[j])))) continue;
            float nd = cur.d + 1.0f; if (nd < dist[n]){ dist[n] = nd; par[n] = c; push(nd, (int)n); } } }
        if (canRocket > 0.5f && inb(x, y + 1, z)){ int wall = 0; int wx[4] = {1,-1,0,0}, wz[4] = {0,0,1,-1};
          for (int j = 0; j < 4; j++) if (inb(x + wx[j], y + 1, z + wz[j]) && g[ID(x + wx[j], y + 1, z + wz[j])] == 1) wall = 1;
          long n = ID(x, y + 1, z); if (wall && !done[n] && g[n] == 2){ float nd = cur.d + 4.0f; if (nd < dist[n]){ dist[n] = nd; par[n] = c; push(nd, (int)n); } } }
      } else if (g[c] == 2){
        // falling: straight down or drifting one cell sideways per cell dropped (1:1)
        int fx[5] = {0,1,-1,0,0}, fz[5] = {0,0,0,1,-1};
        for (int j = 0; j < 5; j++){ int X = x + fx[j], Y = y - 1, Z = z + fz[j]; if (!inb(X, Y, Z)) continue; long n = ID(X, Y, Z);
          if (done[n] || !passable(n) || (g[n] != 2 && g[n] != 3)) continue;
          if (j && !passable(ID(X, y, Z))) continue;
          if (j){ int bit = j - 1; if (!(fcache[c] & (1 << bit))){ fcache[c] |= (uint8_t)(1 << bit);
              float cx0 = wx(x + 0.5f), cz0 = wz(z + 0.5f), yy0 = LY + y * cell; if (body_blocked(cx0, yy0, cz0, wx(X + 0.5f), yy0 - cell, wz(Z + 0.5f))) fcache[c] |= (uint8_t)(16 << bit); }
            if (fcache[c] & (16 << bit)) continue; }
          float nd = cur.d + (j ? 1.2f : 0.9f); if (nd < dist[n]){ dist[n] = nd; par[n] = c; push(nd, (int)n); } }
        if (canRocket > 0.5f){
          // wall climb with the Spectral Flame: shoot low at the wall you are against, ~3.5 u per shot (0.66 s)
          int wall = 0; for (int j = 1; j < 5; j++){ int X = x + fx[j], Z = z + fz[j]; if (inb(X, y, Z) && g[ID(X, y, Z)] == 1) wall = 1; }
          if (wall && inb(x, y + 1, z)){ long n = ID(x, y + 1, z);
            if (!done[n] && passable(n) && (g[n] == 2 || g[n] == 3)){ float nd = cur.d + cell * 2.5f / cell * 1.0f + 1.5f; if (nd < dist[n]){ dist[n] = nd; par[n] = c; push(nd, (int)n); } } }
          // ...and step onto the ledge at the top
          if (wall) for (int j = 1; j < 5; j++){ for (int dy = 0; dy <= 1; dy++){ int X = x + fx[j], Y = y + dy, Z = z + fz[j]; if (!inb(X, Y, Z)) continue; long n = ID(X, Y, Z);
            if (done[n] || g[n] != 3 || !door_ok(n, (float)fx[j], (float)fz[j], c)) continue;
            float nd = cur.d + 1.0f; if (nd < dist[n]){ dist[n] = nd; par[n] = c; push(nd, (int)n); } } }
        }
      }
      for (int e = jstart[c]; e < jstart[c + 1]; e++){
        int n = jt[e]; if (done[n]) continue; float nd = cur.d + jww[e];
        if (nd < dist[n]){ dist[n] = nd; par[n] = c; push(nd, n); }
      }
    }
    for (int t = 0; t < nt; t++){
      if (tgt[t] == src[s]) continue;
      if (!done[tgt[t]]){ printf("N %d %d\n", s, t); continue; }
      int n = 0, c = tgt[t]; while (c >= 0 && n < 4000000){ path[n++] = c; c = par[c]; }
      printf("P %d %d %d", s, t, n); for (int i = n - 1; i >= 0; i--) printf(" %d", path[i]); printf("\n");
    }
    fflush(stdout);
  }
  return 0;
}
