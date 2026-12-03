// Dijkstra on a 3D grid with walking moves plus physically simulated jump edges.
// grid codes: 0 = standable (within ~3.5 u above ground), 2 = open air, 1 = solid.
// stdin: int nx,ny,nz; float cell, upf, dnf, airu, v0, vmax; uint8 grid[]; int ns; int src[]; int nt; int tgt[]
// stdout: "P s t n c0..cn-1" per reached pair, "N s t" otherwise; jump edges show up as non-adjacent consecutive cells.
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

static int nx, ny, nz; static uint8_t *g;
#define ID(x,y,z) (((long)(x) * ny + (y)) * nz + (z))
static inline int inb(int x, int y, int z){ return x >= 0 && y >= 0 && z >= 0 && x < nx && y < ny && z < nz; }

int main(void){
  float cell, upf, dnf, airu, v0, vmax;
  if (fread(&nx, 4, 1, stdin) != 1) return 1; fread(&ny, 4, 1, stdin); fread(&nz, 4, 1, stdin);
  fread(&cell, 4, 1, stdin); fread(&upf, 4, 1, stdin); fread(&dnf, 4, 1, stdin); fread(&airu, 4, 1, stdin); fread(&v0, 4, 1, stdin); fread(&vmax, 4, 1, stdin);
  long N = (long)nx * ny * nz;
  g = malloc(N); fread(g, 1, N, stdin);
  int nb; fread(&nb, 4, 1, stdin); int *bcell = malloc(4 * (nb + 1)); float *bvy = malloc(4 * (nb + 1));
  for (int i = 0; i < nb; i++){ fread(&bcell[i], 4, 1, stdin); fread(&bvy[i], 4, 1, stdin); }
  int ns; fread(&ns, 4, 1, stdin); int *src = malloc(4 * ns); fread(src, 4, ns, stdin);
  int nt; fread(&nt, 4, 1, stdin); int *tgt = malloc(4 * nt); fread(tgt, 4, nt, stdin);

  // ---------- precompute jump edges ----------
  // takeoff: standable cell with open air beside it
  int *jstart = calloc(N + 1, 4); // CSR offsets built in two passes
  int cap = 1 << 22, ne = 0; int *jfrom = malloc(4 * cap), *jto = malloc(4 * cap); float *jw = malloc(4 * cap);
  float speeds[4] = { v0, v0 + (vmax - v0) * 0.33f, v0 + (vmax - v0) * 0.66f, vmax };
  const int ND = 16;
  for (int x = 1; x < nx - 1; x++) for (int y = 1; y < ny - 1; y++) for (int z = 1; z < nz - 1; z++){
    long c = ID(x, y, z); if (g[c] != 3) continue;   // take off with feet on a surface
    if (!(g[ID(x+1,y,z)] == 2 || g[ID(x-1,y,z)] == 2 || g[ID(x,y,z+1)] == 2 || g[ID(x,y,z-1)] == 2)) continue;
    int last = -1;
    for (int k = 0; k < ND; k++){
      float a = 6.2831853f * k / ND, dx = cosf(a), dz = sinf(a);
      // run-up room behind the takeoff (needed for anything faster than a standing jump)
      int room = 1; for (int b = 1; b <= 3; b++){ int bx = (int)lroundf(x - dx * b), bz = (int)lroundf(z - dz * b);
        if (!inb(bx, y, bz) || (g[ID(bx, y, bz)] != 3 && !(inb(bx, y+1, bz) && g[ID(bx, y+1, bz)] == 3) && !(inb(bx, y-1, bz) && g[ID(bx, y-1, bz)] == 3))){ room = 0; break; } }
      for (int si = 0; si < 4; si++){
        float v = speeds[si]; if (si > 0 && !room) break;
        int crossed = 0, landed = -1; float land_s = 0, land_dy = 0;
        for (float s = 0.5f; s < 80.0f; s += 0.5f){
          float tau = s * cell / v, hgt = 8.0f * tau - 10.0f * tau * tau;   // jump speed 8, gravity 20 (u)
          if (hgt < -12.0f) break;
          int hx = (int)lroundf(x + dx * s), hz = (int)lroundf(z + dz * s), hy = y + (int)floorf(hgt / cell + 0.5f);
          if (!inb(hx, hy, hz) || !inb(hx, y, hz)) break;
          // head clearance: the player is ~2 u tall
          if (g[ID(hx, hy, hz)] == 1){
            if (hgt < 0.5f * 8.0f * tau && 8.0f - 20.0f * tau < 0 && inb(hx, hy + 1, hz) && g[ID(hx, hy + 1, hz)] == 3 && crossed){ landed = ID(hx, hy + 1, hz); land_s = s; land_dy = (hy + 1 - y) * cell; }
            break;
          }
          if (g[ID(hx, y, hz)] == 2 && (y == 0 || g[ID(hx, y - 1, hz)] == 2)) crossed = 1;
          if (crossed && 8.0f - 20.0f * tau < 0 && g[ID(hx, hy, hz)] == 3){   /* land with feet on a surface */ landed = ID(hx, hy, hz); land_s = s; land_dy = hgt; break; }
        }
        if (landed >= 0 && landed != last){
          float d = land_s * cell;
          float T = (8.0f + sqrtf(fmaxf(0.0f, 64.0f - 40.0f * land_dy))) / 20.0f;   // flight time to that height
          float vneed = d / T;
          float w = (d + (vneed > v0 * 1.05f ? 12.0f : 0.0f)) / cell;            // pre-speed penalty in distance units
          if (ne >= cap){ cap *= 2; jfrom = realloc(jfrom, 4 * cap); jto = realloc(jto, 4 * cap); jw = realloc(jw, 4 * cap); }
          jfrom[ne] = (int)c; jto[ne] = (int)landed; jw[ne] = w; ne++; last = (int)landed;
        }
      }
    }
  }
  // bounce pads: launch straight up at vy, steer sideways at up to vmax, land on any surface the arc reaches
  for (int bi = 0; bi < nb; bi++){
    long c = bcell[bi]; int x = c / (ny * nz), y = (c / nz) % ny, z = c % nz; float vy = bvy[bi];
    for (int k = 0; k < 32; k++){
      float a = 6.2831853f * k / 32, dx = cosf(a), dz = sinf(a);
      for (int si = 0; si < 4; si++){
        float v = speeds[si] * (si == 0 ? 0.5f : 1.0f); int landed = -1; float land_s = 0; int up = 1;
        for (float s = 0.25f; s < 200.0f; s += 0.25f){
          float tau = s * cell / v, hgt = vy * tau - 10.0f * tau * tau;
          if (hgt < -30.0f) break;
          int hx = (int)lroundf(x + dx * s), hz = (int)lroundf(z + dz * s), hy = y + (int)floorf(hgt / cell + 0.5f);
          if (!inb(hx, hy, hz)) break;
          if (g[ID(hx, hy, hz)] == 1){ if (vy - 20.0f * tau < 0 && inb(hx, hy + 1, hz) && g[ID(hx, hy + 1, hz)] == 3){ landed = ID(hx, hy + 1, hz); land_s = s; } break; }
          if (vy - 20.0f * tau < 0 && g[ID(hx, hy, hz)] == 3 && s > 1.0f){ landed = ID(hx, hy, hz); land_s = s; break; }
        }
        if (landed >= 0){
          if (ne >= cap){ cap *= 2; jfrom = realloc(jfrom, 4 * cap); jto = realloc(jto, 4 * cap); jw = realloc(jw, 4 * cap); }
          jfrom[ne] = (int)c; jto[ne] = landed; jw[ne] = land_s + 2.0f; ne++;
        }
      }
    }
  }
  // CSR
  for (int i = 0; i < ne; i++) jstart[jfrom[i] + 1]++;
  for (long i = 0; i < N; i++) jstart[i + 1] += jstart[i];
  int *jt = malloc(4 * (ne + 1)); float *jww = malloc(4 * (ne + 1)); int *fill = calloc(N, 4);
  for (int i = 0; i < ne; i++){ long p = jstart[jfrom[i]] + fill[jfrom[i]]++; jt[p] = jto[i]; jww[p] = jw[i]; }
  free(jfrom); free(jto); free(jw); free(fill);
  fprintf(stderr, "jump edges %d\n", ne);

  float *dist = malloc(4 * N); int *par = malloc(4 * N); uint8_t *done = malloc(N);
  hcap = 1 << 24; heap = malloc(sizeof(HN) * hcap);
  int off[26][3]; float w[26]; int k = 0;
  for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++){
    if (!dx && !dy && !dz) continue; off[k][0] = dx; off[k][1] = dy; off[k][2] = dz;
    float h = sqrtf((float)(dx*dx + dz*dz)), vv = (float)dy;
    w[k] = sqrtf(h*h + vv*vv) * (dy > 0 ? upf : dy < 0 ? dnf : 1.0f); k++; }
  char *istgt = calloc(N, 1); for (int i = 0; i < nt; i++) istgt[tgt[i]] = 1;
  int *path = malloc(4 * 4000000);
  for (int s = 0; s < ns; s++){
    for (long i = 0; i < N; i++){ dist[i] = INFINITY; par[i] = -1; } memset(done, 0, N);
    hn = 0; dist[src[s]] = 0; push(0, src[s]); int remaining = nt;
    while (hn && remaining > 0){
      HN cur = pop(); int c = cur.c; if (done[c]) continue; done[c] = 1;
      if (istgt[c]){ for (int t = 0; t < nt; t++) if (tgt[t] == c) remaining--; }
      int x = c / (ny * nz), y = (c / nz) % ny, z = c % nz;
      for (int j = 0; j < 26; j++){
        int X = x + off[j][0], Y = y + off[j][1], Z = z + off[j][2];
        if (!inb(X, Y, Z)) continue;
        long nc = ID(X, Y, Z); if (g[nc] == 1 || done[nc]) continue;
        if (off[j][0] && off[j][2]){ if (g[ID(X, y, z)] == 1 || g[ID(x, y, Z)] == 1) continue; }
        float wj = w[j];
        if (g[nc] == 2){
          if (off[j][1] == 0) continue;                                       // no hovering
          if (off[j][1] < 0 && off[j][0] && off[j][2]) continue;            // falling drift at most 1:1 (about 38 u/s sideways at full fall speed)
          if (off[j][1] > 0){ if (off[j][0] || off[j][2]) continue; wj = w[j] / upf * airu; }   // blast/grapple climb, straight up only
        } else if (g[c] == 2 && off[j][1] > 0 && (off[j][0] || off[j][2])) continue;       /* after a blast/grapple climb you can step sideways onto the ledge, not diagonally up */
        float nd = cur.d + wj;
        if (nd < dist[nc]){ dist[nc] = nd; par[nc] = c; push(nd, (int)nc); }
      }
      for (int e = jstart[c]; e < jstart[c + 1]; e++){
        int nc = jt[e]; if (done[nc]) continue; float nd = cur.d + jww[e];
        if (nd < dist[nc]){ dist[nc] = nd; par[nc] = c; push(nd, nc); }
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
