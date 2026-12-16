using System;
using System.Collections.Generic;
using System.Linq;

namespace Pnyx.SweptPath.Core
{
    public enum ChainKind
    {
        Envelope,
        Centreline,
        Ignored
    }

    /// <summary>One joined run of CAD segments: a closed outline (envelope) or an open line (centreline).</summary>
    public sealed class PathChain
    {
        public PathChain(List<Vec2> points, bool closed)
        {
            Points = points;
            Closed = closed;
            Length = Polygon.Length(points, closed);
            Area = closed ? Math.Abs(Polygon.SignedArea(points)) : 0;
            EndGap = closed || points.Count < 2 ? 0 : Vec2.Distance(points[0], points[points.Count - 1]);
        }

        /// <summary>Plan points. A closed chain does not repeat its first point and runs counter-clockwise.</summary>
        public List<Vec2> Points { get; }
        public bool Closed { get; }
        public double Length { get; }
        public double Area { get; }
        /// <summary>Distance between the two ends of an open chain (0 when closed).</summary>
        public double EndGap { get; }
        public ChainKind Kind { get; set; }
        /// <summary>Warning shown to the user for this chain, or null.</summary>
        public string? Note { get; set; }
    }

    public sealed class ChainResult
    {
        public List<PathChain> Chains { get; } = new List<PathChain>();
        /// <summary>Points where three or more segments meet; chains are split there.</summary>
        public int Junctions { get; set; }
        public int DuplicateSegments { get; set; }

        public IEnumerable<PathChain> Envelopes => Chains.Where(c => c.Kind == ChainKind.Envelope);
        public IEnumerable<PathChain> Centrelines => Chains.Where(c => c.Kind == ChainKind.Centreline);
        public IEnumerable<PathChain> Ignored => Chains.Where(c => c.Kind == ChainKind.Ignored);
    }

    public sealed class ChainOptions
    {
        /// <summary>Ends closer than this are joined.</summary>
        public double JoinTolerance { get; set; }
        /// <summary>Open chains shorter than this are ignored (hatch and text noise).</summary>
        public double MinLength { get; set; }
        /// <summary>Closed chains with less area than this are ignored.</summary>
        public double MinArea { get; set; }
        /// <summary>Open chains whose ends are closer than this get a "nearly closed" note.</summary>
        public double NearlyClosedGap { get; set; }
    }

    /// <summary>
    /// Joins loose CAD segments (lines, arc pieces, polyline pieces) into chains and sorts them:
    /// closed = envelope, open = centreline. Duplicate segments are dropped first; points where three or more
    /// segments meet split the chains.
    /// </summary>
    public static class CurveChainer
    {
        public static ChainResult Build(IEnumerable<IReadOnlyList<Vec2>> polylines, ChainOptions options)
        {
            double tol = options.JoinTolerance;
            var nodes = new List<Vec2>();
            var grid = new Dictionary<(long, long), List<int>>();

            int NodeOf(Vec2 p)
            {
                long cx = (long)Math.Floor(p.X / tol);
                long cy = (long)Math.Floor(p.Y / tol);
                for (long dx = -1; dx <= 1; dx++)
                {
                    for (long dy = -1; dy <= 1; dy++)
                    {
                        if (grid.TryGetValue((cx + dx, cy + dy), out List<int>? cell))
                        {
                            foreach (int id in cell)
                            {
                                if (Vec2.Distance(nodes[id], p) <= tol)
                                {
                                    return id;
                                }
                            }
                        }
                    }
                }
                int created = nodes.Count;
                nodes.Add(p);
                if (!grid.TryGetValue((cx, cy), out List<int>? own))
                {
                    own = new List<int>();
                    grid[(cx, cy)] = own;
                }
                own.Add(created);
                return created;
            }

            var result = new ChainResult();
            var edges = new List<(int A, int B)>();
            var seen = new HashSet<(int, int)>();
            foreach (IReadOnlyList<Vec2> line in polylines)
            {
                for (int i = 1; i < line.Count; i++)
                {
                    int a = NodeOf(line[i - 1]);
                    int b = NodeOf(line[i]);
                    if (a == b)
                    {
                        continue;
                    }
                    if (!seen.Add((Math.Min(a, b), Math.Max(a, b))))
                    {
                        result.DuplicateSegments++;
                        continue;
                    }
                    edges.Add((a, b));
                }
            }

            var incident = new List<int>[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                incident[i] = new List<int>();
            }
            for (int e = 0; e < edges.Count; e++)
            {
                incident[edges[e].A].Add(e);
                incident[edges[e].B].Add(e);
            }
            result.Junctions = incident.Count(list => list.Count > 2);

            var used = new bool[edges.Count];
            int Other(int edge, int node) => edges[edge].A == node ? edges[edge].B : edges[edge].A;

            // Open runs: start at every node that is not a simple pass-through (ends and junctions).
            for (int n = 0; n < nodes.Count; n++)
            {
                if (incident[n].Count == 2)
                {
                    continue;
                }
                foreach (int startEdge in incident[n])
                {
                    if (used[startEdge])
                    {
                        continue;
                    }
                    var ids = new List<int> { n };
                    int node = n;
                    int edge = startEdge;
                    while (true)
                    {
                        used[edge] = true;
                        node = Other(edge, node);
                        ids.Add(node);
                        if (incident[node].Count != 2)
                        {
                            break;
                        }
                        int next = incident[node][0] == edge ? incident[node][1] : incident[node][0];
                        if (used[next])
                        {
                            break;
                        }
                        edge = next;
                    }
                    bool closed = ids.Count > 3 && ids[0] == ids[ids.Count - 1];
                    if (closed)
                    {
                        ids.RemoveAt(ids.Count - 1);
                    }
                    result.Chains.Add(MakeChain(ids.Select(i => nodes[i]).ToList(), closed, tol));
                }
            }

            // What is left are rings where every node has exactly two segments.
            for (int e = 0; e < edges.Count; e++)
            {
                if (used[e])
                {
                    continue;
                }
                int start = edges[e].A;
                var ids = new List<int> { start };
                int node = start;
                int edge = e;
                while (true)
                {
                    used[edge] = true;
                    node = Other(edge, node);
                    if (node == start)
                    {
                        break;
                    }
                    ids.Add(node);
                    int next = incident[node][0] == edge ? incident[node][1] : incident[node][0];
                    if (used[next])
                    {
                        break;
                    }
                    edge = next;
                }
                bool closed = node == start && ids.Count >= 3;
                result.Chains.Add(MakeChain(ids.Select(i => nodes[i]).ToList(), closed, tol));
            }

            foreach (PathChain chain in result.Chains)
            {
                Classify(chain, options);
            }
            return result;
        }

        private static PathChain MakeChain(List<Vec2> points, bool closed, double tol)
        {
            points = Simplify(points, closed, tol / 2);
            if (closed && Polygon.SignedArea(points) < 0)
            {
                points.Reverse();
            }
            return new PathChain(points, closed);
        }

        private static void Classify(PathChain chain, ChainOptions options)
        {
            if (chain.Closed)
            {
                if (chain.Area < options.MinArea)
                {
                    chain.Kind = ChainKind.Ignored;
                    chain.Note = "Closed outline too small";
                    return;
                }
                chain.Kind = ChainKind.Envelope;
                if (Polygon.SelfIntersects(chain.Points))
                {
                    chain.Note = "Outline crosses itself; check the CAD";
                }
                return;
            }
            if (chain.Length < options.MinLength)
            {
                chain.Kind = ChainKind.Ignored;
                chain.Note = "Line too short";
                return;
            }
            chain.Kind = ChainKind.Centreline;
            if (chain.EndGap <= options.NearlyClosedGap)
            {
                chain.Note = "Nearly closed; treated as centreline";
            }
        }

        /// <summary>Drops points that lie on the straight line between their neighbours.</summary>
        private static List<Vec2> Simplify(List<Vec2> points, bool closed, double tol)
        {
            if (points.Count < 3)
            {
                return points;
            }
            var kept = new List<Vec2>(points.Count);
            int n = points.Count;
            for (int i = 0; i < n; i++)
            {
                bool isEnd = !closed && (i == 0 || i == n - 1);
                if (!isEnd)
                {
                    Vec2 prev = kept.Count > 0 ? kept[kept.Count - 1] : points[(i - 1 + n) % n];
                    Vec2 next = points[(i + 1) % n];
                    if (Polygon.DistanceToSegment(points[i], prev, next) < tol &&
                        Vec2.Dot(points[i] - prev, next - points[i]) > 0)
                    {
                        continue;
                    }
                }
                kept.Add(points[i]);
            }
            return kept.Count >= (closed ? 3 : 2) ? kept : points;
        }
    }
}
