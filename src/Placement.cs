using System;
using System.Collections.Generic;
using System.Drawing;

namespace AoeUnitTool
{
    /// <summary>An obstacle on the map: buildings/trees are boxes (half-extents Rx, Ry), moving units are circles (R).</summary>
    class Obs
    {
        public float X, Y, Rx, Ry;
        public bool Box;
    }

    static class Placement
    {
        const float Gap = 0.02f;

        /// <summary>
        /// Grid positions (step = spacing) that are inside the region, on suitable terrain and do not overlap any obstacle,
        /// nearest to <paramref name="center"/> first. Returns at most <paramref name="count"/> positions.
        /// </summary>
        public static List<PointF> Compute(ScenarioFile s, List<Obs> obstacles, float rn, float spacing,
            Func<float, float, bool> region, PointF center, float maxDist, int count, bool water)
        {
            int W = s.W, H = s.H;
            var grid = new List<Obs>[W * H];
            Action<Obs> add = o =>
            {
                int gx = Math.Max(0, Math.Min(W - 1, (int)o.X));
                int gy = Math.Max(0, Math.Min(H - 1, (int)o.Y));
                int i = gy * W + gx;
                if (grid[i] == null) grid[i] = new List<Obs>();
                grid[i].Add(o);
            };
            foreach (var o in obstacles) add(o);

            var cands = new List<KeyValuePair<float, PointF>>();
            int nx = (int)(W / spacing), ny = (int)(H / spacing);
            for (int i = 0; i < nx; i++)
            {
                float gx = spacing * (i + 0.5f);
                if (gx < rn || gx > W - rn) continue;
                for (int j = 0; j < ny; j++)
                {
                    float gy = spacing * (j + 0.5f);
                    if (gy < rn || gy > H - rn) continue;
                    float dx = gx - center.X, dy = gy - center.Y, d2 = dx * dx + dy * dy;
                    if (maxDist > 0 && d2 > maxDist * maxDist) continue;
                    if (region != null && !region(gx, gy)) continue;
                    if (!TerrainOk(s, gx, gy, rn, water)) continue;
                    cands.Add(new KeyValuePair<float, PointF>(d2, new PointF(gx, gy)));
                }
            }
            cands.Sort((a, b) => a.Key.CompareTo(b.Key));

            var res = new List<PointF>();
            foreach (var c in cands)
            {
                if (res.Count >= count) break;
                if (Collides(grid, W, H, c.Value.X, c.Value.Y, rn)) continue;
                res.Add(c.Value);
                add(new Obs { X = c.Value.X, Y = c.Value.Y, Rx = rn, Ry = rn, Box = false });
            }
            return res;
        }

        static bool TerrainOk(ScenarioFile s, float x, float y, float r, bool water)
        {
            float[] ox = { 0, -r, r, -r, r };
            float[] oy = { 0, -r, -r, r, r };
            for (int k = 0; k < 5; k++)
            {
                int tx = Math.Max(0, Math.Min(s.W - 1, (int)(x + ox[k])));
                int ty = Math.Max(0, Math.Min(s.H - 1, (int)(y + oy[k])));
                int t = s.Terrain(tx, ty);
                if (water) { if (!Terrain.IsWater(t)) return false; }
                else if (Terrain.IsWater(t) || Terrain.IsForest(t)) return false;
            }
            return true;
        }

        static bool Collides(List<Obs>[] grid, int W, int H, float x, float y, float r)
        {
            int x0 = Math.Max(0, (int)x - 4), x1 = Math.Min(W - 1, (int)x + 4);
            int y0 = Math.Max(0, (int)y - 4), y1 = Math.Min(H - 1, (int)y + 4);
            for (int gy = y0; gy <= y1; gy++)
                for (int gx = x0; gx <= x1; gx++)
                {
                    var l = grid[gy * W + gx];
                    if (l == null) continue;
                    foreach (var o in l)
                    {
                        if (o.Box)
                        {
                            if (Math.Abs(o.X - x) < o.Rx + r + Gap && Math.Abs(o.Y - y) < o.Ry + r + Gap) return true;
                        }
                        else
                        {
                            float dx = o.X - x, dy = o.Y - y, rr = Math.Max(o.Rx, o.Ry) + r + Gap;
                            if (dx * dx + dy * dy < rr * rr) return true;
                        }
                    }
                }
            return false;
        }

        /// <summary>Center of the 17x17-tile window containing the most of the given points.</summary>
        public static PointF Densest(IEnumerable<PointF> pts, int W, int H, out int best)
        {
            var sat = new int[W + 1, H + 1];
            var cnt = new int[W, H];
            foreach (var p in pts)
            {
                int x = Math.Max(0, Math.Min(W - 1, (int)p.X)), y = Math.Max(0, Math.Min(H - 1, (int)p.Y));
                cnt[x, y]++;
            }
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                    sat[x + 1, y + 1] = cnt[x, y] + sat[x, y + 1] + sat[x + 1, y] - sat[x, y];
            best = -1;
            PointF c = new PointF(W / 2f, H / 2f);
            const int R = 8;
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                {
                    int ax = Math.Max(0, x - R), ay = Math.Max(0, y - R), bx = Math.Min(W, x + R + 1), by = Math.Min(H, y + R + 1);
                    int n = sat[bx, by] - sat[ax, by] - sat[bx, ay] + sat[ax, ay];
                    if (n > best) { best = n; c = new PointF(x + 0.5f, y + 0.5f); }
                }
            return c;
        }
    }
}
