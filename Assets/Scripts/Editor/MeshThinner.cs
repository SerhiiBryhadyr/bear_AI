// =====================================================================
// MeshThinner - makes a light copy of a plant's mesh (23.12)
// ---------------------------------------------------------------------
// Pure geometry, used by BushLodBuilder. A bush is hundreds of separate
// pieces (leaves, twigs). Every piece is simplified on its own: a vertex
// slides into its neighbour where that changes the shape least (quadric
// error), so flat leaves lose their inner grid but keep outline and
// texture. Vertices are only removed, never moved: normals and UV stay.
// For the far copy some leaves are dropped, the rest grow to fill in.
// =====================================================================
using System;
using System.Collections.Generic;
using UnityEngine;

public static class MeshThinner
{
    public struct Level
    {
        public float LeafRatio, TwigRatio;      // share of triangles to keep in a piece
        public int LeafMin, TwigMin;            // never fewer triangles than this
        public int KeepEveryLeaf;               // 1 - all leaves, 3 - every third
        public float LeafGrow;                  // size of the kept leaves
        public float TwigShare;                 // share of twigs to keep, the longest first
    }

    // Pieces with fewer triangles than this (median of the part) are leaves
    const int LeafPiece = 150;

    // One material part -> new triangles (indices into the same vertices).
    // moved: new positions of vertices of the enlarged leaves.
    public static List<int> Thin(Vector3[] positions, int[] triangles, Level level, Dictionary<int, Vector3> moved)
    {
        var result = new List<int>();
        List<List<int>> pieces = Split(positions, triangles);
        if (pieces.Count == 0)
            return result;

        var sizes = new List<int>();
        foreach (List<int> piece in pieces) sizes.Add(piece.Count / 3);
        sizes.Sort();
        bool leaves = sizes[sizes.Count / 2] < LeafPiece;

        if (!leaves && level.TwigShare < 1f)
        {
            pieces.Sort((a, b) => Extent(positions, b).CompareTo(Extent(positions, a)));
            int keep = Math.Max(1, (int)(pieces.Count * level.TwigShare));
            pieces.RemoveRange(keep, pieces.Count - keep);
        }

        for (int i = 0; i < pieces.Count; i++)
        {
            if (leaves && level.KeepEveryLeaf > 1 && i % level.KeepEveryLeaf != 0)
                continue;
            int count = pieces[i].Count / 3;
            int target = leaves
                ? Math.Max(level.LeafMin, (int)Math.Round(count * level.LeafRatio))
                : Math.Max(level.TwigMin, (int)Math.Round(count * level.TwigRatio));
            List<int> light = target < count ? Simplify(positions, pieces[i], target) : pieces[i];
            if (leaves && level.LeafGrow != 1f)
                Grow(positions, light, level.LeafGrow, moved);
            result.AddRange(light);
        }
        return result;
    }

    // ---------------------------------------------------------------
    // Separate pieces: triangles joined through vertices at one place.
    // ---------------------------------------------------------------
    static List<List<int>> Split(Vector3[] positions, int[] triangles)
    {
        var parent = new int[positions.Length];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        var atPlace = new Dictionary<Vector3, int>();
        foreach (int v in triangles)
        {
            if (atPlace.TryGetValue(positions[v], out int first)) Join(parent, first, v);
            else atPlace[positions[v]] = v;
        }
        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            Join(parent, triangles[t], triangles[t + 1]);
            Join(parent, triangles[t], triangles[t + 2]);
        }
        var pieces = new List<List<int>>();
        var pieceOf = new Dictionary<int, int>();
        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            int root = Root(parent, triangles[t]);
            if (!pieceOf.TryGetValue(root, out int p))
            {
                pieceOf[root] = p = pieces.Count;
                pieces.Add(new List<int>());
            }
            pieces[p].Add(triangles[t]);
            pieces[p].Add(triangles[t + 1]);
            pieces[p].Add(triangles[t + 2]);
        }
        return pieces;
    }

    static int Root(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }
        return i;
    }

    static void Join(int[] parent, int a, int b)
    {
        int ra = Root(parent, a), rb = Root(parent, b);
        if (ra != rb) parent[rb] = ra;
    }

    static float Extent(Vector3[] positions, List<int> piece)
    {
        Vector3 min = positions[piece[0]], max = min;
        foreach (int v in piece)
        {
            Vector3 p = positions[v];
            min = new Vector3(Math.Min(min.x, p.x), Math.Min(min.y, p.y), Math.Min(min.z, p.z));
            max = new Vector3(Math.Max(max.x, p.x), Math.Max(max.y, p.y), Math.Max(max.z, p.z));
        }
        return Vector3.Distance(min, max);
    }

    // A leaf grows from the middle of its own vertices
    static void Grow(Vector3[] positions, List<int> piece, float grow, Dictionary<int, Vector3> moved)
    {
        var own = new HashSet<int>(piece);
        double x = 0, y = 0, z = 0;
        foreach (int v in own) { x += positions[v].x; y += positions[v].y; z += positions[v].z; }
        var middle = new Vector3((float)(x / own.Count), (float)(y / own.Count), (float)(z / own.Count));
        foreach (int v in own)
        {
            Vector3 p = positions[v];
            moved[v] = new Vector3(middle.x + (p.x - middle.x) * grow, middle.y + (p.y - middle.y) * grow, middle.z + (p.z - middle.z) * grow);
        }
    }

    // ---------------------------------------------------------------
    // One piece down to the target number of triangles.
    // ---------------------------------------------------------------
    static List<int> Simplify(Vector3[] positions, List<int> piece, int target)
    {
        // Own numbering of the piece's vertices
        var local = new Dictionary<int, int>();
        var source = new List<int>();
        var tri = new int[piece.Count];
        for (int i = 0; i < piece.Count; i++)
        {
            if (!local.TryGetValue(piece[i], out int l))
            {
                local[piece[i]] = l = source.Count;
                source.Add(piece[i]);
            }
            tri[i] = l;
        }
        int n = source.Count, alive = tri.Length / 3;
        var px = new double[n]; var py = new double[n]; var pz = new double[n];
        double big = 0;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = positions[source[i]], o = positions[source[0]];
            px[i] = p.x - (double)o.x; py[i] = p.y - (double)o.y; pz[i] = p.z - (double)o.z;
            big = Math.Max(big, Math.Max(Math.Abs(px[i]), Math.Max(Math.Abs(py[i]), Math.Abs(pz[i]))));
        }
        if (big <= 0) return piece;
        for (int i = 0; i < n; i++) { px[i] /= big; py[i] /= big; pz[i] /= big; }

        // Surface error of every vertex: planes of its triangles + walls along open edges
        var q = new double[n * 10];
        var around = new List<int>[n];
        for (int i = 0; i < n; i++) around[i] = new List<int>();
        var edgeUse = new Dictionary<long, int>();
        for (int t = 0; t < tri.Length; t += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                around[tri[t + k]].Add(t);
                long key = Key(tri[t + k], tri[t + (k + 1) % 3]);
                edgeUse.TryGetValue(key, out int used);
                edgeUse[key] = used + 1;
            }
            Normal(px, py, pz, tri[t], tri[t + 1], tri[t + 2], out double nx, out double ny, out double nz, out double area);
            if (area <= 0) continue;
            double d = -(nx * px[tri[t]] + ny * py[tri[t]] + nz * pz[tri[t]]);
            for (int k = 0; k < 3; k++) AddPlane(q, tri[t + k], nx, ny, nz, d, area);
        }
        for (int t = 0; t < tri.Length; t += 3)
        {
            Normal(px, py, pz, tri[t], tri[t + 1], tri[t + 2], out double nx, out double ny, out double nz, out double area);
            if (area <= 0) continue;
            for (int k = 0; k < 3; k++)
            {
                int a = tri[t + k], b = tri[t + (k + 1) % 3];
                if (edgeUse[Key(a, b)] != 1) continue;
                double ex = px[b] - px[a], ey = py[b] - py[a], ez = pz[b] - pz[a];
                double wx = ey * nz - ez * ny, wy = ez * nx - ex * nz, wz = ex * ny - ey * nx;
                double length = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                if (length <= 0) continue;
                wx /= length; wy /= length; wz /= length;
                double d = -(wx * px[a] + wy * py[a] + wz * pz[a]);
                double weight = 3 * (ex * ex + ey * ey + ez * ez);
                AddPlane(q, a, wx, wy, wz, d, weight);
                AddPlane(q, b, wx, wy, wz, d, weight);
            }
        }

        // The cheapest move of every vertex into a neighbour; only the
        // neighbourhood of a removed vertex is counted again
        var best = new double[n];
        var into = new int[n];
        for (int v = 0; v < n; v++) Choose(v, px, py, pz, q, tri, around, best, into);

        while (alive > target)
        {
            int u = -1;
            double lowest = double.MaxValue;
            for (int v = 0; v < n; v++)
                if (best[v] < lowest) { lowest = best[v]; u = v; }
            if (u < 0) break;                       // nothing can be removed without breaking the shape

            int w = into[u];
            var touched = new HashSet<int>();
            foreach (int t in around[u])
            {
                if (tri[t] < 0) continue;
                for (int k = 0; k < 3; k++) touched.Add(tri[t + k]);
                if (tri[t] == w || tri[t + 1] == w || tri[t + 2] == w)
                {
                    tri[t] = tri[t + 1] = tri[t + 2] = -1;
                    alive--;
                    continue;
                }
                for (int k = 0; k < 3; k++)
                    if (tri[t + k] == u) tri[t + k] = w;
                around[w].Add(t);
            }
            for (int k = 0; k < 10; k++) q[w * 10 + k] += q[u * 10 + k];
            around[u].Clear();
            best[u] = double.MaxValue;
            around[w].RemoveAll(t => tri[t] < 0);
            foreach (int t in around[w])
                for (int k = 0; k < 3; k++) touched.Add(tri[t + k]);
            touched.Remove(u);
            foreach (int v in touched)
            {
                around[v].RemoveAll(t => tri[t] < 0);
                Choose(v, px, py, pz, q, tri, around, best, into);
            }
        }

        var light = new List<int>();
        for (int i = 0; i < tri.Length; i++)
            if (tri[i] >= 0) light.Add(source[tri[i]]);
        return light;
    }

    static void Choose(int u, double[] px, double[] py, double[] pz, double[] q, int[] tri, List<int>[] around, double[] best, int[] into)
    {
        best[u] = double.MaxValue;
        into[u] = -1;
        foreach (int t in around[u])
        {
            if (tri[t] < 0) continue;
            for (int k = 0; k < 3; k++)
            {
                int v = tri[t + k];
                if (v == u) continue;
                double dx = px[v] - px[u], dy = py[v] - py[u], dz = pz[v] - pz[u];
                double cost = Error(q, u, px[v], py[v], pz[v]) + Error(q, v, px[v], py[v], pz[v])
                            + 1e-7 * (dx * dx + dy * dy + dz * dz);     // equal cost - the shorter way
                if (cost < best[u] && !Flips(u, v, px, py, pz, tri, around))
                {
                    best[u] = cost;
                    into[u] = v;
                }
            }
        }
    }

    // Would a triangle turn over or shrink to a line if u moved into v?
    static bool Flips(int u, int v, double[] px, double[] py, double[] pz, int[] tri, List<int>[] around)
    {
        int left = 0;
        foreach (int t in around[u])
        {
            if (tri[t] < 0) continue;
            int a = tri[t], b = tri[t + 1], c = tri[t + 2];
            if (a == v || b == v || c == v) continue;
            left++;
            Normal(px, py, pz, a, b, c, out double nx, out double ny, out double nz, out double before);
            Normal(px, py, pz, a == u ? v : a, b == u ? v : b, c == u ? v : c, out double mx, out double my, out double mz, out double after);
            if (after <= before * 1e-4) return true;
            if (before > 0 && nx * mx + ny * my + nz * mz < 0.2) return true;
        }
        return left == 0 && around[v].Count <= around[u].Count;     // the last triangles of a piece stay
    }

    static void Normal(double[] px, double[] py, double[] pz, int a, int b, int c, out double nx, out double ny, out double nz, out double area)
    {
        double ax = px[b] - px[a], ay = py[b] - py[a], az = pz[b] - pz[a];
        double bx = px[c] - px[a], by = py[c] - py[a], bz = pz[c] - pz[a];
        nx = ay * bz - az * by; ny = az * bx - ax * bz; nz = ax * by - ay * bx;
        double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        area = length * 0.5;
        if (length > 0) { nx /= length; ny /= length; nz /= length; }
    }

    static void AddPlane(double[] q, int v, double a, double b, double c, double d, double w)
    {
        int i = v * 10;
        q[i] += w * a * a; q[i + 1] += w * a * b; q[i + 2] += w * a * c; q[i + 3] += w * a * d;
        q[i + 4] += w * b * b; q[i + 5] += w * b * c; q[i + 6] += w * b * d;
        q[i + 7] += w * c * c; q[i + 8] += w * c * d; q[i + 9] += w * d * d;
    }

    static double Error(double[] q, int v, double x, double y, double z)
    {
        int i = v * 10;
        return q[i] * x * x + 2 * q[i + 1] * x * y + 2 * q[i + 2] * x * z + 2 * q[i + 3] * x
             + q[i + 4] * y * y + 2 * q[i + 5] * y * z + 2 * q[i + 6] * y
             + q[i + 7] * z * z + 2 * q[i + 8] * z + q[i + 9];
    }

    static long Key(int a, int b)
    {
        return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
    }
}
