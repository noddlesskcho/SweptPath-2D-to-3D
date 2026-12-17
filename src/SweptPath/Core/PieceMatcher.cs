using System;
using System.Collections.Generic;
using System.Globalization;

namespace Pnyx.SweptPath.Core
{
    /// <summary>Finds which CAD piece the user clicked, and gives each path a stable key.</summary>
    public static class PieceMatcher
    {
        /// <summary>
        /// Index of the piece nearest to the clicked point, or -1 when there are none. When pieces lie on top of
        /// each other (within <paramref name="tieTolerance"/>), the one with <paramref name="pointCount"/> points
        /// (the clicked object's own count, -1 when unknown) wins.
        /// </summary>
        public static int Nearest(IReadOnlyList<IReadOnlyList<Vec2>> pieces, Vec2 clicked, int pointCount, double tieTolerance)
        {
            int best = -1;
            double bestDistance = double.MaxValue;
            bool bestCountMatches = false;
            for (int i = 0; i < pieces.Count; i++)
            {
                double d = Distance(pieces[i], clicked);
                bool countMatches = pointCount > 0 && pieces[i].Count == pointCount;
                bool better = best < 0 ||
                              d < bestDistance - tieTolerance ||
                              (Math.Abs(d - bestDistance) <= tieTolerance && countMatches && !bestCountMatches);
                if (better)
                {
                    best = i;
                    bestDistance = d;
                    bestCountMatches = countMatches;
                }
            }
            return best;
        }

        /// <summary>Plan distance from a point to a piece (polyline through its points).</summary>
        public static double Distance(IReadOnlyList<Vec2> piece, Vec2 p)
        {
            if (piece.Count == 1)
            {
                return Vec2.Distance(piece[0], p);
            }
            double d = double.MaxValue;
            for (int i = 1; i < piece.Count; i++)
            {
                d = Math.Min(d, Polygon.DistanceToSegment(p, piece[i - 1], piece[i]));
            }
            return d;
        }

        /// <summary>
        /// Short text that stays the same for the same path on every run (points rounded to 10 mm, given in feet),
        /// used to replace a path's earlier solid when the same line is picked again.
        /// </summary>
        public static string Fingerprint(IReadOnlyList<Vec2> points, bool closed)
        {
            const double MmPerFoot = 304.8;
            ulong hash = 14695981039346656037UL;
            void Add(long value)
            {
                for (int b = 0; b < 8; b++)
                {
                    hash ^= (byte)(value >> (8 * b));
                    hash *= 1099511628211UL;
                }
            }
            Add(closed ? 1 : 0);
            Add(points.Count);
            foreach (Vec2 p in points)
            {
                Add((long)Math.Round(p.X * MmPerFoot / 10));
                Add((long)Math.Round(p.Y * MmPerFoot / 10));
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }
    }
}
