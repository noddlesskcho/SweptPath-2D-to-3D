using System;
using System.Collections.Generic;

namespace Pnyx.SweptPath.Core
{
    public sealed class HeightOptions
    {
        /// <summary>Elevation of the chosen level. The tracking starts on the floor nearest to it.</summary>
        public double StartElevation { get; set; }
        /// <summary>The starting floor must be within this distance of the level.</summary>
        public double StartTolerance { get; set; }
        /// <summary>Steepest slope followed, as rise over run (0.33 = 1:3).</summary>
        public double MaxGrade { get; set; }
        /// <summary>Extra height step allowed between neighbouring points (kerbs, joints, rounding).</summary>
        public double StepAllowance { get; set; }
        /// <summary>Floors stacked closer than this (finish on structure) count as one; the highest wins.</summary>
        public double StackTolerance { get; set; }
    }

    public sealed class HeightResult
    {
        public HeightResult(double[] z, bool[] filled, bool found)
        {
            Z = z;
            Filled = filled;
            Found = found;
        }

        /// <summary>Floor height under each vertex.</summary>
        public double[] Z { get; }
        /// <summary>True where no suitable floor was found and the height was carried over from a neighbour.</summary>
        public bool[] Filled { get; }
        /// <summary>False when no floor was found near the starting level at all.</summary>
        public bool Found { get; }

        public int FilledCount
        {
            get
            {
                int count = 0;
                foreach (bool f in Filled)
                {
                    if (f)
                    {
                        count++;
                    }
                }
                return count;
            }
        }
    }

    /// <summary>
    /// Chooses one floor height per vertex from the candidate heights found under it (every upward floor or ramp
    /// face). Starts at a vertex whose floor is near the level, then spreads to neighbours, each taking the highest
    /// candidate it can reach from its neighbour's height. That follows a ramp up or down a storey instead of jumping
    /// to the slab above or below; a candidate needing a steeper step than MaxGrade allows is refused. Vertices with
    /// no reachable floor keep the neighbour's height and are counted as filled.
    /// </summary>
    public static class HeightResolver
    {
        /// <summary>How many different starting points are tried; the result with the fewest gaps wins.</summary>
        private const int MaxSeeds = 8;

        public static HeightResult Resolve(PlanMesh mesh, IReadOnlyList<IReadOnlyList<double>> candidates, HeightOptions options)
        {
            int n = mesh.Vertices.Count;

            // Every vertex with a floor near the level can start the tracking. Where the plan overlaps two storeys
            // (an upper slab over the lower part of the path) some starts lead the wrong way and leave gaps at the
            // ramp, so several starts spread along the path are tried.
            var starts = new List<(int Vertex, double Z, double Diff)>();
            for (int v = 0; v < n; v++)
            {
                double bestDiff = double.MaxValue;
                double bestZ = 0;
                foreach (double c in candidates[v])
                {
                    double diff = Math.Abs(c - options.StartElevation);
                    if (diff <= options.StartTolerance && diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestZ = c;
                    }
                }
                if (bestDiff < double.MaxValue)
                {
                    starts.Add((v, bestZ, bestDiff));
                }
            }
            if (starts.Count == 0)
            {
                return new HeightResult(new double[n], new bool[n], false);
            }

            var tried = new List<(int Vertex, double Z, double Diff)>();
            (int Vertex, double Z, double Diff) nearest = starts[0];
            foreach (var s in starts)
            {
                if (s.Diff < nearest.Diff)
                {
                    nearest = s;
                }
            }
            tried.Add(nearest);
            int stride = Math.Max(1, starts.Count / (MaxSeeds - 1));
            for (int i = 0; i < starts.Count && tried.Count < MaxSeeds; i += stride)
            {
                if (starts[i].Vertex != nearest.Vertex)
                {
                    tried.Add(starts[i]);
                }
            }

            List<int>[] adjacency = mesh.BuildAdjacency();
            HeightResult? best = null;
            double bestSeedDiff = 0;
            foreach (var s in tried)
            {
                HeightResult result = Spread(mesh, adjacency, candidates, options, s.Vertex, s.Z);
                if (best == null || result.FilledCount < best.FilledCount ||
                    (result.FilledCount == best.FilledCount && s.Diff < bestSeedDiff))
                {
                    best = result;
                    bestSeedDiff = s.Diff;
                }
                if (best.FilledCount == 0 && bestSeedDiff == nearest.Diff)
                {
                    break;
                }
            }
            return best!;
        }

        private static HeightResult Spread(PlanMesh mesh, List<int>[] adjacency, IReadOnlyList<IReadOnlyList<double>> candidates,
            HeightOptions options, int seed, double seedZ)
        {
            int n = mesh.Vertices.Count;
            var z = new double[n];
            var filled = new bool[n];
            var done = new bool[n];
            var queue = new Queue<int>();
            z[seed] = Highest(candidates[seed], seedZ, options.StackTolerance);
            done[seed] = true;
            queue.Enqueue(seed);

            // Several separate pieces (rare) each need their own start; spread from the first one found.
            int nextUnvisited = 0;
            while (true)
            {
                while (queue.Count > 0)
                {
                    int v = queue.Dequeue();
                    foreach (int u in adjacency[v])
                    {
                        if (done[u])
                        {
                            continue;
                        }
                        double reference = z[v];
                        double allowed = Vec2.Distance(mesh.Vertices[u], mesh.Vertices[v]) * options.MaxGrade + options.StepAllowance;
                        if (TryHighestWithin(candidates[u], reference, allowed, out double chosen))
                        {
                            z[u] = chosen;
                        }
                        else
                        {
                            z[u] = reference;
                            filled[u] = true;
                        }
                        done[u] = true;
                        queue.Enqueue(u);
                    }
                }
                while (nextUnvisited < n && done[nextUnvisited])
                {
                    nextUnvisited++;
                }
                if (nextUnvisited >= n)
                {
                    break;
                }
                int start = nextUnvisited;
                if (TryNearest(candidates[start], options.StartElevation, options.StartTolerance, out double startZ))
                {
                    z[start] = Highest(candidates[start], startZ, options.StackTolerance);
                }
                else
                {
                    z[start] = options.StartElevation;
                    filled[start] = true;
                }
                done[start] = true;
                queue.Enqueue(start);
            }
            return new HeightResult(z, filled, true);
        }

        /// <summary>
        /// The highest candidate a vehicle can reach from the reference height. Where a ramp starts on a slab
        /// both are within reach, and the vehicle is on the ramp (it cannot pass under it there).
        /// </summary>
        private static bool TryHighestWithin(IReadOnlyList<double> values, double reference, double allowed, out double chosen)
        {
            chosen = double.MinValue;
            foreach (double c in values)
            {
                if (Math.Abs(c - reference) <= allowed && c > chosen)
                {
                    chosen = c;
                }
            }
            return chosen > double.MinValue;
        }

        private static bool TryNearest(IReadOnlyList<double> values, double reference, double allowed, out double chosen)
        {
            chosen = 0;
            double best = double.MaxValue;
            foreach (double c in values)
            {
                double diff = Math.Abs(c - reference);
                if (diff <= allowed && diff < best)
                {
                    best = diff;
                    chosen = c;
                }
            }
            return best < double.MaxValue;
        }

        /// <summary>The highest candidate within the stack tolerance above the chosen one (top of finish).</summary>
        private static double Highest(IReadOnlyList<double> values, double chosen, double tolerance)
        {
            double top = chosen;
            foreach (double c in values)
            {
                if (c > top && c - chosen <= tolerance)
                {
                    top = c;
                }
            }
            return top;
        }
    }

    /// <summary>Turns a plan mesh plus floor heights into a closed triangle solid: top, bottom and side walls.</summary>
    public static class SolidMesher
    {
        public static List<(Vec3 A, Vec3 B, Vec3 C)> Build(PlanMesh mesh, IReadOnlyList<double> floorZ, double height)
        {
            var tris = new List<(Vec3, Vec3, Vec3)>(mesh.Triangles.Count * 2 + 64);
            Vec3 Bottom(int i) => new Vec3(mesh.Vertices[i].X, mesh.Vertices[i].Y, floorZ[i]);
            Vec3 Top(int i) => new Vec3(mesh.Vertices[i].X, mesh.Vertices[i].Y, floorZ[i] + height);

            foreach ((int a, int b, int c) in mesh.Triangles)
            {
                tris.Add((Top(a), Top(b), Top(c)));          // faces up
                tris.Add((Bottom(a), Bottom(c), Bottom(b)));  // faces down
            }
            foreach ((int from, int to) in mesh.BoundaryEdges())
            {
                // Mesh is on the left of from->to, so this winding faces outwards.
                tris.Add((Bottom(from), Bottom(to), Top(to)));
                tris.Add((Bottom(from), Top(to), Top(from)));
            }
            return tris;
        }
    }
}
