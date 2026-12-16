using System;
using System.Collections.Generic;

namespace Pnyx.SweptPath.Core
{
    /// <summary>A point or vector on plan (X, Y). Units are whatever the caller uses (Revit feet in the add-in).</summary>
    public readonly struct Vec2
    {
        public readonly double X;
        public readonly double Y;

        public Vec2(double x, double y)
        {
            X = x;
            Y = y;
        }

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        public static Vec2 operator *(Vec2 a, double s) => new Vec2(a.X * s, a.Y * s);

        public double Length => Math.Sqrt(X * X + Y * Y);
        public double LengthSquared => X * X + Y * Y;

        public Vec2 Normalized()
        {
            double len = Length;
            return len < 1e-12 ? new Vec2(0, 0) : new Vec2(X / len, Y / len);
        }

        /// <summary>Left-hand perpendicular (rotated 90 degrees counter-clockwise).</summary>
        public Vec2 Left => new Vec2(-Y, X);

        public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
        public static double Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
        public static double Distance(Vec2 a, Vec2 b) => (a - b).Length;

        public override string ToString() => "(" + X.ToString("0.###") + ", " + Y.ToString("0.###") + ")";
    }

    /// <summary>A point in 3D (X, Y on plan, Z up).</summary>
    public readonly struct Vec3
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    public static class Polygon
    {
        /// <summary>Signed area: positive when the ring runs counter-clockwise. The ring is not repeated at the end.</summary>
        public static double SignedArea(IReadOnlyList<Vec2> ring)
        {
            double sum = 0;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                sum += Vec2.Cross(ring[j], ring[i]);
            }
            return sum / 2;
        }

        /// <summary>Even-odd point-in-polygon test.</summary>
        public static bool Contains(IReadOnlyList<Vec2> ring, Vec2 p)
        {
            bool inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                Vec2 a = ring[i];
                Vec2 b = ring[j];
                if ((a.Y > p.Y) != (b.Y > p.Y))
                {
                    double x = a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                    if (p.X < x)
                    {
                        inside = !inside;
                    }
                }
            }
            return inside;
        }

        public static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double len2 = ab.LengthSquared;
            double t = len2 < 1e-24 ? 0 : Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / len2));
            return Vec2.Distance(p, a + ab * t);
        }

        /// <summary>True when two non-adjacent edges of the ring cross.</summary>
        public static bool SelfIntersects(IReadOnlyList<Vec2> ring)
        {
            int n = ring.Count;
            for (int i = 0; i < n; i++)
            {
                Vec2 a = ring[i];
                Vec2 b = ring[(i + 1) % n];
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1)
                    {
                        continue; // neighbours through the closing edge
                    }
                    if (SegmentsCross(a, b, ring[j], ring[(j + 1) % n]))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool SegmentsCross(Vec2 a, Vec2 b, Vec2 c, Vec2 d)
        {
            double d1 = Vec2.Cross(b - a, c - a);
            double d2 = Vec2.Cross(b - a, d - a);
            double d3 = Vec2.Cross(d - c, a - c);
            double d4 = Vec2.Cross(d - c, b - c);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }

        public static double Length(IReadOnlyList<Vec2> points, bool closed)
        {
            double sum = 0;
            for (int i = 1; i < points.Count; i++)
            {
                sum += Vec2.Distance(points[i - 1], points[i]);
            }
            if (closed && points.Count > 1)
            {
                sum += Vec2.Distance(points[points.Count - 1], points[0]);
            }
            return sum;
        }
    }
}
