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
    /// Turns the picked CAD pieces (polylines, lines, arcs) into chains and sorts them: closed = envelope,
    /// open = centreline. A piece that is closed by itself stays whole, whatever else touches it. Open pieces are
    /// joined end to end only (never at points along a piece), so lines crossing or touching an outline cannot
    /// split it. Identical pieces are counted once.
    /// </summary>
    public static class CurveChainer
    {
        public static ChainResult Build(IEnumerable<IReadOnlyList<Vec2>> polylines, ChainOptions options)
        {
            double tol = options.JoinTolerance;
            var result = new ChainResult();
            var seen = new HashSet<string>();
            var open = new List<List<Vec2>>();

            foreach (IReadOnlyList<Vec2> piece in polylines)
            {
                List<Vec2> points = DropRepeats(piece, tol);
                if (points.Count < 2)
                {
                    continue;
                }
                if (!seen.Add(Signature(points, tol)))
                {
                    result.DuplicateSegments++;
                    continue;
                }
                if (points.Count >= 4 && Vec2.Distance(points[0], points[points.Count - 1]) <= tol)
                {
                    points.RemoveAt(points.Count - 1);
                    result.Chains.Add(MakeChain(points, true, tol));
                }
                else
                {
                    open.Add(points);
                }
            }

            // Join open pieces end to end. An end that could join two or more others is a junction: it is joined
            // to the nearest one and counted, so the dialog can say the drawing is ambiguous there.
            bool joined = true;
            while (joined)
            {
                joined = false;
                for (int i = 0; i < open.Count && !joined; i++)
                {
                    for (int end = 0; end < 2 && !joined; end++)
                    {
                        Vec2 p = end == 0 ? open[i][0] : open[i][open[i].Count - 1];
                        int best = -1;
                        bool bestAtStart = false;
                        double bestDistance = double.MaxValue;
                        int matches = 0;
                        for (int j = 0; j < open.Count; j++)
                        {
                            if (j == i)
                            {
                                continue;
                            }
                            double ds = Vec2.Distance(p, open[j][0]);
                            double de = Vec2.Distance(p, open[j][open[j].Count - 1]);
                            if (ds <= tol || de <= tol)
                            {
                                matches++;
                                double d = Math.Min(ds, de);
                                if (d < bestDistance)
                                {
                                    bestDistance = d;
                                    best = j;
                                    bestAtStart = ds <= de;
                                }
                            }
                        }
                        if (best < 0)
                        {
                            continue;
                        }
                        if (matches > 1)
                        {
                            result.Junctions++;
                        }
                        // Orient both so that the joint is open[i]'s end and other's start.
                        List<Vec2> mine = open[i];
                        List<Vec2> other = open[best];
                        if (end == 0)
                        {
                            mine.Reverse();
                        }
                        if (!bestAtStart)
                        {
                            other.Reverse();
                        }
                        mine.AddRange(other.Skip(1));
                        open.RemoveAt(best);
                        joined = true;
                    }
                }
            }

            foreach (List<Vec2> chain in open)
            {
                bool closed = chain.Count >= 4 && Vec2.Distance(chain[0], chain[chain.Count - 1]) <= tol;
                if (closed)
                {
                    chain.RemoveAt(chain.Count - 1);
                }
                result.Chains.Add(MakeChain(chain, closed, tol));
            }

            foreach (PathChain chain in result.Chains)
            {
                Classify(chain, options);
            }
            return result;
        }

        private static List<Vec2> DropRepeats(IReadOnlyList<Vec2> points, double tol)
        {
            var kept = new List<Vec2>(points.Count);
            foreach (Vec2 p in points)
            {
                if (kept.Count == 0 || Vec2.Distance(kept[kept.Count - 1], p) > tol)
                {
                    kept.Add(p);
                }
            }
            return kept;
        }

        /// <summary>Same text for the same piece in either direction (points rounded to the tolerance).</summary>
        private static string Signature(List<Vec2> points, double tol)
        {
            IEnumerable<string> Keys(IEnumerable<Vec2> seq) =>
                seq.Select(p => Math.Round(p.X / tol).ToString(System.Globalization.CultureInfo.InvariantCulture) + "," +
                                Math.Round(p.Y / tol).ToString(System.Globalization.CultureInfo.InvariantCulture));
            string forward = string.Join(";", Keys(points));
            string backward = string.Join(";", Keys(Enumerable.Reverse(points)));
            return string.CompareOrdinal(forward, backward) <= 0 ? forward : backward;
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
                    chain.Note = "Too small to use";
                    return;
                }
                chain.Kind = ChainKind.Envelope;
                if (Polygon.SelfIntersects(chain.Points))
                {
                    chain.Note = "The line crosses itself. Check the drawing";
                }
                return;
            }
            if (chain.Length < options.MinLength)
            {
                chain.Kind = ChainKind.Ignored;
                chain.Note = "Too short to use";
                return;
            }
            chain.Kind = ChainKind.Centreline;
            if (chain.EndGap <= options.NearlyClosedGap)
            {
                chain.Note = "Almost closed but has a gap, so it is treated as a centreline";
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
