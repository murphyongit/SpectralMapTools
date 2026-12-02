// Multi-target Dijkstra on a 3D occupancy grid (26-neighbour), with climb penalty.
// Input (stdin, binary): int nx,ny,nz; float upf, dnf; uint8 grid[nx*ny*nz] (1 = solid);
//   int nsrc; int src[nsrc]; int ntgt; int tgt[ntgt];
// Output (stdout, text): for each source s and each target t (t != s) reached:
//   "P s_index t_index n c0 c1 ... c(n-1)\n" (cells from source to target), or "N s t\n" if unreachable.
#include <stdio.h>
#include <stdlib.h>
#include <math.h>
#include <string.h>
#include <stdint.h>

typedef struct { float d; int c; } HN;
static HN *heap; static int hn;
static void push(float d, int c){ int i = hn++; while (i > 0){ int p = (i - 1) / 2; if (heap[p].d <= d) break; heap[i] = heap[p]; i = p; } heap[i].d = d; heap[i].c = c; }
static HN pop(void){ HN top = heap[0], last = heap[--hn]; int i = 0; for (;;){ int l = 2 * i + 1, r = l + 1, m = i; float md = last.d;
  if (l < hn && heap[l].d < md){ m = l; md = heap[l].d; } if (r < hn && heap[r].d < md){ m = r; } if (m == i) break; heap[i] = heap[m]; i = m; } heap[i] = last; return top; }

int main(void){
  int nx, ny, nz; float upf, dnf, airf, airu;
  if (fread(&nx, 4, 1, stdin) != 1) return 1; fread(&ny, 4, 1, stdin); fread(&nz, 4, 1, stdin); fread(&upf, 4, 1, stdin); fread(&dnf, 4, 1, stdin); fread(&airf, 4, 1, stdin); fread(&airu, 4, 1, stdin);
  long N = (long)nx * ny * nz;
  uint8_t *g = malloc(N); fread(g, 1, N, stdin);
  int ns; fread(&ns, 4, 1, stdin); int *src = malloc(4 * ns); fread(src, 4, ns, stdin);
  int nt; fread(&nt, 4, 1, stdin); int *tgt = malloc(4 * nt); fread(tgt, 4, nt, stdin);
  float *dist = malloc(4 * N); int *par = malloc(4 * N); uint8_t *done = malloc(N);
  heap = malloc(sizeof(HN) * (size_t)(N < 60000000 ? N : 60000000));
  int off[26][3]; float w[26]; int k = 0;
  for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++){
    if (!dx && !dy && !dz) continue; off[k][0] = dx; off[k][1] = dy; off[k][2] = dz;
    float h = sqrtf((float)(dx*dx + dz*dz)), v = (float)dy;
    w[k] = sqrtf(h*h + v*v) * (dy > 0 ? upf : dy < 0 ? dnf : 1.0f); k++; }
  char *istgt = calloc(N, 1); for (int i = 0; i < nt; i++) istgt[tgt[i]] = 1;
  int *path = malloc(4 * 2000000);
  for (int s = 0; s < ns; s++){
    for (long i = 0; i < N; i++){ dist[i] = INFINITY; par[i] = -1; } memset(done, 0, N);
    hn = 0; dist[src[s]] = 0; push(0, src[s]); int remaining = nt;
    while (hn && remaining > 0){
      HN cur = pop(); int c = cur.c; if (done[c]) continue; done[c] = 1;
      if (istgt[c]){ for (int t = 0; t < nt; t++) if (tgt[t] == c) remaining--; }
      int x = c / (ny * nz), y = (c / nz) % ny, z = c % nz;
      for (int j = 0; j < 26; j++){
        int X = x + off[j][0], Y = y + off[j][1], Z = z + off[j][2];
        if (X < 0 || Y < 0 || Z < 0 || X >= nx || Y >= ny || Z >= nz) continue;
        int nc = (X * ny + Y) * nz + Z; if (g[nc] == 1 || done[nc]) continue;
        // no diagonal corner cutting through solid
        if (off[j][0] && off[j][2]){ int a = (X * ny + y) * nz + z, b = (x * ny + y) * nz + Z; if (g[a] == 1 || g[b] == 1) continue; }
        float wj = w[j];
        if (g[nc] == 2){
          if (off[j][1] == 0) continue;                                   // no hovering sideways in open air
          if (off[j][1] > 0){ if (off[j][0] || off[j][2]) continue; wj = w[j] / upf * airu; }   // straight up only (blast / grapple), expensive
        }
        float nd = cur.d + wj;
        if (nd < dist[nc]){ dist[nc] = nd; par[nc] = c; push(nd, nc); }
      }
    }
    for (int t = 0; t < nt; t++){
      if (tgt[t] == src[s]) continue;
      if (!done[tgt[t]]){ printf("N %d %d\n", s, t); continue; }
      int n = 0, c = tgt[t]; while (c >= 0 && n < 2000000){ path[n++] = c; c = par[c]; }
      printf("P %d %d %d", s, t, n); for (int i = n - 1; i >= 0; i--) printf(" %d", path[i]); printf("\n");
    }
    fflush(stdout);
  }
  return 0;
}
