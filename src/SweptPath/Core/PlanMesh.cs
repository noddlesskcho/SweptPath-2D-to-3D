using System;
using System.Collections.Generic;
using System.Linq;

namespace Pnyx.SweptPath.Core
{
    /// <summary>
    /// A triangulated plan footprint. Triangles run counter-clockwise seen from above.
    /// Every vertex later gets a floor height, so the vertex spacing sets how closely the solid follows the floor.
    /// </summary>
    public sealed class PlanMesh
    {
        public PlanMesh(List<Vec2> vertices, List<(int A, int B, int C)> triangles)
        {
            Vertices = vertices;
            Triangles = triangles;
        }

        public List<Vec2> Vertices { get; }
        public List<(int A, int B, int C)> Triangles { get; }

        /// <summary>Neighbouring vertices through triangle edges.</summary>
        public List<int>[] BuildAdjacency()
        {
            var sets = new HashSet<int>[Vertices.Count];
            for (int i = 0; i < sets.Length; i++)
            {
                sets[i] = new HashSet<int>();
            }
            foreach ((int a, int b, int c) in Triangles)
            {
                sets[a].Add(b); sets[a].Add(c);
                sets[b].Add(a); sets[b].Add(c);
                sets[c].Add(a); sets[c].Add(b);
            }
            return sets.Select(s => s.ToList()).ToArray();
        }

        /// <summary>
        /// Directed edges on the outside of the mesh (used by one triangle only), in the triangle's
        /// counter-clockwise direction, so the mesh lies on the left of each edge.
        /// </summary>
        public List<(int From, int To)> BoundaryEdges()
        {
            var directed = new HashSet<(int, int)>();
            foreach ((int a, int b, int c) in Triangles)
            {
                directed.Add((a, b));
                directed.Add((b, c));
                directed.Add((c, a));
            }
            var boundary = new List<(int, int)>();
            foreach ((int from, int to) in directed)
            {
                if (!directed.Contains((to, from)))
                {
                    boundary.Add((from, to));
                }
            }
            return boundary;
        }

        public double Area()
        {
            double sum = 0;
            foreach ((int a, int b, int c) in Triangles)
            {
                sum += Vec2.Cross(Vertices[b] - Vertices[a], Vertices[c] - Vertices[a]) / 2;
            }
            return sum;
        }
    }

    public static class PlanMesher
    {
        /// <summary>
        /// Fills a closed outline (counter-clockwise, not repeated at the end) with triangles about
        /// <paramref name="spacing"/> apart: boundary points every spacing, a slightly jittered grid inside,
        /// Delaunay triangulation, then triangles outside the outline removed.
        /// </summary>
        public static PlanMesh Envelope(IReadOnlyList<Vec2> outline, double spacing)
        {
            outline = SplitAtCrossings(RemoveClosePoints(outline, spacing / 20, true));
            var points = new List<Vec2>();
            int n = outline.Count;
            for (int i = 0; i < n; i++)
            {
                Vec2 a = outline[i];
                Vec2 b = outline[(i + 1) % n];
                int parts = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(a, b) / spacing));
                for (int k = 0; k < parts; k++)
                {
                    points.Add(a + (b - a) * ((double)k / parts));
                }
            }

            double minX = outline.Min(p => p.X), maxX = outline.Max(p => p.X);
            double minY = outline.Min(p => p.Y), maxY = outline.Max(p => p.Y);
            int cols = (int)Math.Ceiling((maxX - minX) / spacing);
            int rows = (int)Math.Ceiling((maxY - minY) / spacing);
            double clearance = spacing * 0.5;
            for (int r = 1; r < rows; r++)
            {
                // Snake order keeps consecutive points close together, which keeps the Delaunay walk short.
                for (int k = 1; k < cols; k++)
                {
                    int c = r % 2 == 1 ? k : cols - k;
                    var p = new Vec2(
                        minX + c * spacing + Jitter(r, c, 1) * spacing,
                        minY + r * spacing + Jitter(r, c, 2) * spacing);
                    if (!Polygon.Contains(outline, p) || NearBoundary(outline, p, clearance))
                    {
                        continue;
                    }
                    points.Add(p);
                }
            }

            points = RemoveDuplicates(points, spacing / 100);
            List<(int A, int B, int C)> triangles = Delaunay.Triangulate(points);
            var kept = new List<(int, int, int)>();
            foreach ((int a, int b, int c) in triangles)
            {
                Vec2 centroid = (points[a] + points[b] + points[c]) * (1.0 / 3);
                if (Polygon.Contains(outline, centroid) && !IsSliver(points[a], points[b], points[c], spacing * 0.01))
                {
                    kept.Add((a, b, c));
                }
            }
            return Compact(points, kept);
        }

        /// <summary>Keeps the first of any points closer together than <paramref name="tolerance"/> (Delaunay needs distinct points).</summary>
        private static List<Vec2> RemoveDuplicates(List<Vec2> points, double tolerance)
        {
            var grid = new HashSet<(long, long)>();
            var kept = new List<Vec2>(points.Count);
            foreach (Vec2 p in points)
            {
                long cx = (long)Math.Floor(p.X / tolerance), cy = (long)Math.Floor(p.Y / tolerance);
                bool clash = false;
                for (long dx = -1; dx <= 1 && !clash; dx++)
                {
                    for (long dy = -1; dy <= 1 && !clash; dy++)
                    {
                        clash = grid.Contains((cx + dx, cy + dy));
                    }
                }
                if (!clash)
                {
                    grid.Add((cx, cy));
                    kept.Add(p);
                }
            }
            return kept;
        }

        /// <summary>True when the triangle's height over its longest side is below <paramref name="minHeight"/>.</summary>
        private static bool IsSliver(Vec2 a, Vec2 b, Vec2 c, double minHeight)
        {
            double twiceArea = Math.Abs(Vec2.Cross(b - a, c - a));
            double longest = Math.Max(Vec2.Distance(a, b), Math.Max(Vec2.Distance(b, c), Vec2.Distance(c, a)));
            return longest <= 0 || twiceArea / longest < minHeight;
        }

        /// <summary>
        /// Adds a vertex wherever two edges of the ring cross, so a self-crossing outline (a "bow tie") is meshed
        /// as touching pieces instead of producing flat triangles along the crossing.
        /// </summary>
        public static List<Vec2> SplitAtCrossings(IReadOnlyList<Vec2> ring)
        {
            int n = ring.Count;
            var extra = new List<(double T, Vec2 P)>[n];
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                Vec2 a = ring[i], b = ring[(i + 1) % n];
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1)
                    {
                        continue;
                    }
                    Vec2 c = ring[j], d = ring[(j + 1) % n];
                    double denom = Vec2.Cross(b - a, d - c);
                    if (Math.Abs(denom) < 1e-12)
                    {
                        continue;
                    }
                    double t = Vec2.Cross(c - a, d - c) / denom;
                    double u = Vec2.Cross(c - a, b - a) / denom;
                    if (t <= 1e-9 || t >= 1 - 1e-9 || u <= 1e-9 || u >= 1 - 1e-9)
                    {
                        continue;
                    }
                    Vec2 p = a + (b - a) * t;
                    (extra[i] ??= new List<(double, Vec2)>()).Add((t, p));
                    (extra[j] ??= new List<(double, Vec2)>()).Add((u, p));
                    any = true;
                }
            }
            if (!any)
            {
                return new List<Vec2>(ring);
            }
            var result = new List<Vec2>(n + 8);
            for (int i = 0; i < n; i++)
            {
                result.Add(ring[i]);
                if (extra[i] != null)
                {
                    result.AddRange(extra[i].OrderBy(e => e.T).Select(e => e.P));
                }
            }
            return result;
        }

        /// <summary>
        /// A strip of the given width centred on an open line, with stations at every original vertex and
        /// at most <paramref name="spacing"/> apart, and rows across the width at most spacing apart.
        /// </summary>
        public static PlanMesh Strip(IReadOnlyList<Vec2> line, double width, double spacing)
        {
            line = RemoveClosePoints(line, spacing / 20, false);
            var stations = new List<Vec2>();
            for (int i = 0; i + 1 < line.Count; i++)
            {
                Vec2 a = line[i];
                Vec2 b = line[i + 1];
                int parts = Math.Max(1, (int)Math.Ceiling(Vec2.Distance(a, b) / spacing));
                for (int k = 0; k < parts; k++)
                {
                    stations.Add(a + (b - a) * ((double)k / parts));
                }
            }
            stations.Add(line[line.Count - 1]);

            // Offset direction at each station: the mitre of the two neighbouring segments, limited at sharp corners.
            var offsets = new Vec2[stations.Count];
            for (int i = 0; i < stations.Count; i++)
            {
                Vec2 back = i > 0 ? (stations[i] - stations[i - 1]).Normalized() : (stations[i + 1] - stations[i]).Normalized();
                Vec2 ahead = i + 1 < stations.Count ? (stations[i + 1] - stations[i]).Normalized() : back;
                Vec2 tangent = (back + ahead).Normalized();
                if (tangent.LengthSquared < 0.5)
                {
                    tangent = ahead; // line doubles back on itself
                }
                double cos = Math.Max(0.5, Vec2.Dot(tangent, ahead)); // mitre stretch at most 2x
                offsets[i] = tangent.Left * (1.0 / cos);
            }

            int across = Math.Max(1, (int)Math.Ceiling(width / spacing));
            var vertices = new List<Vec2>(stations.Count * (across + 1));
            for (int i = 0; i < stations.Count; i++)
            {
                for (int j = 0; j <= across; j++)
                {
                    double off = -width / 2 + width * j / across;
                    vertices.Add(stations[i] + offsets[i] * off);
                }
            }
            var triangles = new List<(int, int, int)>();
            int Id(int i, int j) => i * (across + 1) + j;
            for (int i = 0; i + 1 < stations.Count; i++)
            {
                for (int j = 0; j < across; j++)
                {
                    triangles.Add((Id(i, j), Id(i + 1, j), Id(i + 1, j + 1)));
                    triangles.Add((Id(i, j), Id(i + 1, j + 1), Id(i, j + 1)));
                }
            }
            return new PlanMesh(vertices, triangles);
        }

        /// <summary>
        /// Drops points closer than <paramref name="gap"/> to the previous kept point (tessellated arcs can be very
        /// dense, and Revit rejects very short edges). Line ends are always kept.
        /// </summary>
        public static List<Vec2> RemoveClosePoints(IReadOnlyList<Vec2> points, double gap, bool closed)
        {
            var kept = new List<Vec2>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                bool lastOfLine = !closed && i == points.Count - 1;
                if (kept.Count > 0 && Vec2.Distance(kept[kept.Count - 1], points[i]) < gap)
                {
                    if (lastOfLine)
                    {
                        kept[kept.Count - 1] = points[i];
                    }
                    continue;
                }
                kept.Add(points[i]);
            }
            if (closed)
            {
                while (kept.Count > 3 && Vec2.Distance(kept[kept.Count - 1], kept[0]) < gap)
                {
                    kept.RemoveAt(kept.Count - 1);
                }
            }
            if (kept.Count < 2 || (!closed && kept.Count == 1))
            {
                return new List<Vec2>(points);
            }
            return kept;
        }

        private static bool NearBoundary(IReadOnlyList<Vec2> outline, Vec2 p, double distance)
        {
            for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
            {
                if (Polygon.DistanceToSegment(p, outline[j], outline[i]) < distance)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Repeatable offset in [-0.05, 0.05) so grid points are never exactly on one circle.</summary>
        private static double Jitter(int r, int c, int salt)
        {
            unchecked
            {
                uint h = (uint)(r * 73856093) ^ (uint)(c * 19349663) ^ (uint)(salt * 83492791);
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return (h % 10000) / 100000.0 - 0.05;
            }
        }

        private static PlanMesh Compact(List<Vec2> points, List<(int A, int B, int C)> triangles)
        {
            var map = new int[points.Count];
            for (int i = 0; i < map.Length; i++)
            {
                map[i] = -1;
            }
            var vertices = new List<Vec2>();
            int Map(int i)
            {
                if (map[i] < 0)
                {
                    map[i] = vertices.Count;
                    vertices.Add(points[i]);
                }
                return map[i];
            }
            var remapped = triangles.Select(t => (Map(t.A), Map(t.B), Map(t.C))).ToList();
            return new PlanMesh(vertices, remapped);
        }
    }

    /// <summary>Bowyer-Watson Delaunay triangulation with neighbour links and a walking point search.</summary>
    internal static class Delaunay
    {
        public static List<(int A, int B, int C)> Triangulate(IReadOnlyList<Vec2> input)
        {
            int n = input.Count;
            var pts = new List<Vec2>(input);
            double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
            double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
            double size = Math.Max(maxX - minX, maxY - minY) + 1;
            double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
            pts.Add(new Vec2(cx - 20 * size, cy - 10 * size));
            pts.Add(new Vec2(cx + 20 * size, cy - 10 * size));
            pts.Add(new Vec2(cx, cy + 20 * size));

            var tris = new List<Tri> { new Tri(n, n + 1, n + 2, pts) };
            int last = 0;
            var bad = new List<int>();
            var stack = new Stack<int>();
            var boundary = new List<(int A, int B, int Outside)>();
            var mark = new List<int>(); // insertion number that marked each triangle bad
            mark.Add(-1);

            for (int ip = 0; ip < n; ip++)
            {
                Vec2 p = pts[ip];
                int start = Locate(tris, pts, p, last);

                bad.Clear();
                boundary.Clear();
                stack.Push(start);
                mark[start] = ip;
                while (stack.Count > 0)
                {
                    int t = stack.Pop();
                    bad.Add(t);
                    for (int e = 0; e < 3; e++)
                    {
                        int nb = tris[t].N[e];
                        if (nb >= 0 && mark[nb] != ip && tris[nb].InCircle(p))
                        {
                            mark[nb] = ip;
                            stack.Push(nb);
                        }
                    }
                }
                foreach (int t in bad)
                {
                    for (int e = 0; e < 3; e++)
                    {
                        int nb = tris[t].N[e];
                        if (nb < 0 || mark[nb] != ip)
                        {
                            boundary.Add((tris[t].V[e], tris[t].V[(e + 1) % 3], nb));
                        }
                    }
                    tris[t].Alive = false;
                }

                var byStart = new Dictionary<int, int>();
                var byEnd = new Dictionary<int, int>();
                foreach ((int a, int b, int outside) in boundary)
                {
                    int id = tris.Count;
                    var tri = new Tri(a, b, ip, pts);
                    tri.N[0] = outside;
                    tris.Add(tri);
                    mark.Add(-1);
                    byStart[a] = id;
                    byEnd[b] = id;
                    if (outside >= 0)
                    {
                        Tri o = tris[outside];
                        for (int e = 0; e < 3; e++)
                        {
                            if (o.V[e] == b && o.V[(e + 1) % 3] == a)
                            {
                                o.N[e] = id;
                            }
                        }
                    }
                    last = id;
                }
                foreach (int id in byStart.Values)
                {
                    Tri tri = tris[id];
                    // Edge b->p meets the new triangle that starts at b; edge p->a meets the one that ends at a.
                    tri.N[1] = byStart.TryGetValue(tri.V[1], out int n1) ? n1 : -1;
                    tri.N[2] = byEnd.TryGetValue(tri.V[0], out int n2) ? n2 : -1;
                }
            }

            var result = new List<(int, int, int)>();
            foreach (Tri t in tris)
            {
                if (t.Alive && t.V[0] < n && t.V[1] < n && t.V[2] < n)
                {
                    result.Add((t.V[0], t.V[1], t.V[2]));
                }
            }
            return result;
        }

        private static int Locate(List<Tri> tris, List<Vec2> pts, Vec2 p, int from)
        {
            int t = from;
            if (!tris[t].Alive)
            {
                t = tris.FindLastIndex(x => x.Alive);
            }
            for (int steps = 0; steps < tris.Count + 10; steps++)
            {
                Tri tri = tris[t];
                int next = -1;
                for (int e = 0; e < 3; e++)
                {
                    Vec2 a = pts[tri.V[e]];
                    Vec2 b = pts[tri.V[(e + 1) % 3]];
                    if (Vec2.Cross(b - a, p - a) < 0)
                    {
                        next = tri.N[e];
                        break;
                    }
                }
                if (next < 0)
                {
                    return t;
                }
                t = next;
            }
            // Walk got stuck (should not happen): fall back to a full search.
            for (int i = tris.Count - 1; i >= 0; i--)
            {
                if (!tris[i].Alive)
                {
                    continue;
                }
                bool inside = true;
                for (int e = 0; e < 3 && inside; e++)
                {
                    Vec2 a = pts[tris[i].V[e]];
                    Vec2 b = pts[tris[i].V[(e + 1) % 3]];
                    inside = Vec2.Cross(b - a, p - a) >= 0;
                }
                if (inside)
                {
                    return i;
                }
            }
            throw new InvalidOperationException("Triangulation failed: point outside the mesh.");
        }

        private sealed class Tri
        {
            public readonly int[] V;
            public readonly int[] N = { -1, -1, -1 };
            public bool Alive = true;
            private readonly double _cx, _cy, _r2;

            public Tri(int a, int b, int c, List<Vec2> pts)
            {
                V = new[] { a, b, c };
                Vec2 pa = pts[a], pb = pts[b], pc = pts[c];
                double d = 2 * (pa.X * (pb.Y - pc.Y) + pb.X * (pc.Y - pa.Y) + pc.X * (pa.Y - pb.Y));
                if (Math.Abs(d) < 1e-30)
                {
                    _cx = (pa.X + pb.X + pc.X) / 3;
                    _cy = (pa.Y + pb.Y + pc.Y) / 3;
                    _r2 = double.MaxValue;
                    return;
                }
                double a2 = pa.LengthSquared, b2 = pb.LengthSquared, c2 = pc.LengthSquared;
                _cx = (a2 * (pb.Y - pc.Y) + b2 * (pc.Y - pa.Y) + c2 * (pa.Y - pb.Y)) / d;
                _cy = (a2 * (pc.X - pb.X) + b2 * (pa.X - pc.X) + c2 * (pb.X - pa.X)) / d;
                double dx = pa.X - _cx, dy = pa.Y - _cy;
                _r2 = dx * dx + dy * dy;
            }

            public bool InCircle(Vec2 p)
            {
                double dx = p.X - _cx, dy = p.Y - _cy;
                return dx * dx + dy * dy < _r2 * (1 - 1e-12);
            }
        }
    }
}
