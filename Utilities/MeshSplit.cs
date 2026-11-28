using System.Collections.Generic;
using UnityEngine;

namespace MonkeRip
{
    // One piece of a mesh: the triangles whose vertices mostly belong to a group, plus a cap over each cut.
    // Only plain vector maths, so it is checked outside the game.
    public sealed class SplitPiece
    {
        public int[] Vertices;          // indices into the source mesh, in the piece's order
        public int[][] Triangles;       // per submesh, indices into Vertices
        public Vector3[] CapVertices;
        public int[] CapTriangles;      // indices into CapVertices, both windings so the cap shows from either side
        public Vector3[] CapNormals;    // out of the piece
        public Vector2[] CapFlesh;      // x flesh (the rim is blood-soaked fur), y light reaching it (darker deeper in)

        public bool Empty => Vertices.Length == 0;
    }

    public static class MeshSplit
    {
        const float Weld = 1e-4f;   // UV seams duplicate vertices; welding by position joins them again
        public const int Gone = -2;  // a vertex of a part already gone: a triangle touching one is left out whole, not by majority

        // capOpenEdges: also cap the piece's own open edges (a limb modelled as a separate open shell has no shared cut edges).
        public static SplitPiece Build(Vector3[] positions, int[][] submeshes, int[] group, int wanted, bool capOpenEdges = false)
        {
            int[] weld;
            Dictionary<long, int> globalEdges;
            Shared(positions, submeshes, out weld, out globalEdges);
            var pieceEdges = new Dictionary<long, int>();
            var map = new Dictionary<int, int>();
            var order = new List<int>();
            var outTris = new int[submeshes.Length][];

            for (int s = 0; s < submeshes.Length; s++)
            {
                int[] t = submeshes[s];
                var kept = new List<int>();
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    if (group[a] == Gone || group[b] == Gone || group[c] == Gone || Majority(group[a], group[b], group[c]) != wanted) continue;
                    CountEdge(pieceEdges, weld[a], weld[b]); CountEdge(pieceEdges, weld[b], weld[c]); CountEdge(pieceEdges, weld[c], weld[a]);
                    kept.Add(Index(map, order, a)); kept.Add(Index(map, order, b)); kept.Add(Index(map, order, c));
                }
                outTris[s] = kept.ToArray();
            }

            var piece = new SplitPiece { Vertices = order.ToArray(), Triangles = outTris };
            Cap(piece, positions, weld, globalEdges, pieceEdges, capOpenEdges);
            return piece;
        }

        // Splits each cuttable triangle whose corners lie in two groups at the plane, with each new corner made once per side, so
        // a cut runs straight instead of along whole triangles: on the coarse body (5-10 cm triangles) teeth of skin stood up round
        // the cut face. A new corner takes its side's group, the nearer old corner's bone weights, and blended position,
        // normal and UV. The arrays grow; submeshes are replaced in place.
        public static void Clip(ref Vector3[] pos, ref Vector3[] nrm, ref Vector2[] uv, ref BoneWeight[] w, ref int[] group, int[][] submeshes,
            bool[] cuttable, Vector3 point, Vector3 normal)
        {
            var P = new List<Vector3>(pos); var N = new List<Vector3>(nrm); var U = new List<Vector2>(uv); var W = new List<BoneWeight>(w); var G = new List<int>(group);
            Vector3[] p0 = pos, n0 = nrm; Vector2[] u0 = uv; BoneWeight[] w0 = w; int[] g0 = group;
            var made = new Dictionary<long, int>();
            // The corner on edge a-b, on a's side.
            System.Func<int, int, int> corner = (from, to) =>
            {
                long key = ((long)from << 32) | (uint)to;
                int k;
                if (made.TryGetValue(key, out k)) return k;
                float df = Vector3.Dot(p0[from] - point, normal), dt = Vector3.Dot(p0[to] - point, normal);
                float f = Mathf.Abs(df - dt) > 1e-9f ? Mathf.Clamp01(df / (df - dt)) : 0.5f;
                made[key] = k = P.Count;
                P.Add(Vector3.Lerp(p0[from], p0[to], f));
                N.Add(Vector3.Lerp(n0[from], n0[to], f).normalized);
                U.Add(Vector2.Lerp(u0[from], u0[to], f));
                W.Add(f < 0.5f ? w0[from] : w0[to]);
                G.Add(g0[from]);
                return k;
            };
            for (int s = 0; s < submeshes.Length; s++)
            {
                int[] t = submeshes[s];
                var kept = new List<int>(t.Length);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2];
                    if (!cuttable[a] || !cuttable[b] || !cuttable[c] || (g0[a] == g0[b] && g0[b] == g0[c])) { kept.Add(a); kept.Add(b); kept.Add(c); continue; }
                    // Turned (winding kept) so a is the corner alone on its side.
                    if (g0[a] == g0[c]) { int x = a; a = b; b = c; c = x; }
                    else if (g0[a] == g0[b]) { int x = a; a = c; c = b; b = x; }
                    int ab = corner(a, b), ac = corner(a, c), ba = corner(b, a), ca = corner(c, a);
                    kept.Add(a); kept.Add(ab); kept.Add(ac);
                    kept.Add(ba); kept.Add(b); kept.Add(c);
                    kept.Add(ba); kept.Add(c); kept.Add(ca);
                }
                submeshes[s] = kept.ToArray();
            }
            pos = P.ToArray(); nrm = N.ToArray(); uv = U.ToArray(); w = W.ToArray(); group = G.ToArray();
        }

        // A cut edge is used once by the piece but also by a triangle outside it; the mesh's own open edges only if asked.
        static void Cap(SplitPiece piece, Vector3[] positions, int[] weld, Dictionary<long, int> globalEdges, Dictionary<long, int> pieceEdges, bool capOpenEdges)
        {
            var cut = new List<long>();
            foreach (var kv in pieceEdges)
            {
                int global;
                if (kv.Value == 1 && (capOpenEdges || (globalEdges.TryGetValue(kv.Key, out global) && global >= 2))) cut.Add(kv.Key);
            }

            // Welded id -> a position; then group cut edges into loops so each hole gets its own centre.
            var where = new Dictionary<int, Vector3>();
            for (int i = 0; i < positions.Length; i++) if (!where.ContainsKey(weld[i])) where[weld[i]] = positions[i];
            var parent = new Dictionary<int, int>();
            foreach (long e in cut) Union(parent, (int)(e >> 32), (int)(e & 0xffffffff));

            var sum = new Dictionary<int, Vector3>();
            var count = new Dictionary<int, int>();
            foreach (var id in new List<int>(parent.Keys))   // Find shortens paths, which edits parent
            {
                int root = Find(parent, id);
                Vector3 s; sum.TryGetValue(root, out s); sum[root] = s + where[id];
                int n; count.TryGetValue(root, out n); count[root] = n + 1;
            }

            // Each hole's facing (out of the piece) and size, so its cap can sink in and go lumpy instead of lying flat (GILLA).
            Vector3 mid = Vector3.zero;
            foreach (int v in piece.Vertices) mid += positions[v];
            if (piece.Vertices.Length > 0) mid /= piece.Vertices.Length;
            var centre = new Dictionary<int, Vector3>();
            var facing = new Dictionary<int, Vector3>();
            var size = new Dictionary<int, float>();
            foreach (var kv in sum) centre[kv.Key] = kv.Value / count[kv.Key];
            foreach (long e in cut)
            {
                int p = (int)(e >> 32), q = (int)(e & 0xffffffff), root = Find(parent, p);
                Vector3 c = centre[root], f; float s;
                facing.TryGetValue(root, out f); facing[root] = f + Vector3.Cross(where[p] - c, where[q] - c);
                size.TryGetValue(root, out s); size[root] = s + (where[p] - c).magnitude + (where[q] - c).magnitude;
            }
            foreach (var root in new List<int>(centre.Keys))
            {
                Vector3 f = facing[root];
                f = f.sqrMagnitude < 1e-12f ? Vector3.zero : f.normalized;
                if (Vector3.Dot(f, centre[root] - mid) < 0f) f = -f;
                facing[root] = f;
                size[root] /= 2 * count[root];
            }

            var verts = new List<Vector3>();
            var flesh = new List<Vector2>();
            var tris = new List<int>();
            var centreIndex = new Dictionary<int, int>();
            var rimIndex = new Dictionary<int, int>();
            var midIndex = new Dictionary<int, int>();
            foreach (var root in centre.Keys)
            {
                centreIndex[root] = verts.Count;
                verts.Add(Sink(centre[root], facing[root], size[root], 1f));
                flesh.Add(new Vector2(1f, 0.6f));
            }
            foreach (long e in cut)
            {
                int p = (int)(e >> 32), q = (int)(e & 0xffffffff), root = Find(parent, p);
                int c = centreIndex[root];
                int rp = Ring(rimIndex, p, where[p], verts, flesh, new Vector2(0.35f, 0.95f)), rq = Ring(rimIndex, q, where[q], verts, flesh, new Vector2(0.35f, 0.95f));
                int mp = Ring(midIndex, p, Sink(Vector3.Lerp(centre[root], where[p], 0.6f), facing[root], size[root], 0.75f), verts, flesh, new Vector2(1f, 0.8f));
                int mq = Ring(midIndex, q, Sink(Vector3.Lerp(centre[root], where[q], 0.6f), facing[root], size[root], 0.75f), verts, flesh, new Vector2(1f, 0.8f));
                foreach (int[] t in new[] { new[] { c, mp, mq }, new[] { mp, rp, rq }, new[] { mp, rq, mq } })
                {
                    tris.Add(t[0]); tris.Add(t[1]); tris.Add(t[2]);
                    tris.Add(t[0]); tris.Add(t[2]); tris.Add(t[1]);
                }
            }
            piece.CapVertices = verts.ToArray();
            piece.CapTriangles = tris.ToArray();
            piece.CapFlesh = flesh.ToArray();
            piece.CapNormals = Normals(piece.CapVertices, piece.CapTriangles, centreIndex, facing, parent, cut);
        }

        // Sunk into the piece by an eighth of the hole's size (`depth` of that), with lumps.
        static Vector3 Sink(Vector3 p, Vector3 facing, float size, float depth) =>
            p + facing * (size * (-0.12f * depth + 0.07f * Noise.Value(p * 40f, 11)));

        static int Ring(Dictionary<int, int> index, int id, Vector3 at, List<Vector3> verts, List<Vector2> flesh, Vector2 look)
        {
            int i;
            if (index.TryGetValue(id, out i)) return i;
            index[id] = i = verts.Count;
            verts.Add(at);
            flesh.Add(look);
            return i;
        }

        // From the triangles wound to face out of the piece (every other one); a flat cut keeps its facing.
        static Vector3[] Normals(Vector3[] v, int[] t, Dictionary<int, int> centreIndex, Dictionary<int, Vector3> facing, Dictionary<int, int> parent, List<long> cut)
        {
            var n = new Vector3[v.Length];
            var loopOf = new int[v.Length];
            foreach (var kv in centreIndex) loopOf[kv.Value] = kv.Key;
            for (int e = 0; e < cut.Count; e++)
            {
                int root = Find(parent, (int)(cut[e] >> 32));
                for (int k = 0; k < 18; k++) loopOf[t[e * 18 + k]] = root;
            }
            for (int i = 0; i + 2 < t.Length; i += 6)
            {
                Vector3 f = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                if (Vector3.Dot(f, facing[loopOf[t[i]]]) < 0f) f = -f;
                n[t[i]] += f; n[t[i + 1]] += f; n[t[i + 2]] += f;
            }
            for (int i = 0; i < n.Length; i++)
            {
                Vector3 f = facing[loopOf[i]];
                n[i] = n[i].sqrMagnitude > 1e-14f ? n[i].normalized : f != Vector3.zero ? f : Vector3.up;
            }
            return n;
        }

        // One tear builds up to eight pieces from the same baked mesh (a half's torso, head and arms, twice): its welds and edge counts
        // are worked out once, for the arrays given (never changed in place by callers).
        static Vector3[] sharedPositions;
        static int[][] sharedSubmeshes;
        static int[] sharedWeld;
        static Dictionary<long, int> sharedEdges;

        static void Shared(Vector3[] positions, int[][] submeshes, out int[] weld, out Dictionary<long, int> edges)
        {
            if (!ReferenceEquals(positions, sharedPositions) || !ReferenceEquals(submeshes, sharedSubmeshes))
            {
                sharedWeld = WeldIds(positions);
                sharedEdges = new Dictionary<long, int>();
                foreach (int[] t in submeshes)
                    for (int i = 0; i + 2 < t.Length; i += 3)
                    {
                        CountEdge(sharedEdges, sharedWeld[t[i]], sharedWeld[t[i + 1]]);
                        CountEdge(sharedEdges, sharedWeld[t[i + 1]], sharedWeld[t[i + 2]]);
                        CountEdge(sharedEdges, sharedWeld[t[i + 2]], sharedWeld[t[i]]);
                    }
                sharedPositions = positions;
                sharedSubmeshes = submeshes;
            }
            weld = sharedWeld;
            edges = sharedEdges;
        }

        static int[] WeldIds(Vector3[] positions)
        {
            var ids = new int[positions.Length];
            var seen = new Dictionary<long, int>();
            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 p = positions[i];
                long key = ((long)Mathf.RoundToInt(p.x / Weld) * 73856093L) ^ ((long)Mathf.RoundToInt(p.y / Weld) * 19349663L) ^ ((long)Mathf.RoundToInt(p.z / Weld) * 83492791L);
                int id;
                if (!seen.TryGetValue(key, out id)) { id = i; seen[key] = id; }
                ids[i] = id;
            }
            return ids;
        }

        static int Majority(int a, int b, int c) => a == b || a == c ? a : b == c ? b : a;

        static int Index(Dictionary<int, int> map, List<int> order, int v)
        {
            int i;
            if (map.TryGetValue(v, out i)) return i;
            i = order.Count; order.Add(v); map[v] = i;
            return i;
        }

        static void CountEdge(Dictionary<long, int> edges, int a, int b)
        {
            if (a == b) return;
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            int n; edges.TryGetValue(key, out n); edges[key] = n + 1;
        }

        static int Find(Dictionary<int, int> parent, int x)
        {
            int p;
            if (!parent.TryGetValue(x, out p)) { parent[x] = x; return x; }
            if (p == x) return x;
            int root = Find(parent, p);
            parent[x] = root;
            return root;
        }

        static void Union(Dictionary<int, int> parent, int a, int b)
        {
            int ra = Find(parent, a), rb = Find(parent, b);
            if (ra != rb) parent[ra] = rb;
        }
    }
}
