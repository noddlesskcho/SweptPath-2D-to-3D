using System;
using System.Collections.Generic;
using System.Linq;
using Pnyx.SweptPath.Core;
using Xunit;

namespace Pnyx.SweptPath.Tests
{
    public class ChainerTests
    {
        private static readonly ChainOptions Options = new ChainOptions
        {
            JoinTolerance = 0.001,
            MinLength = 0.3,
            MinArea = 0.1,
            NearlyClosedGap = 0.5
        };

        private static Vec2 P(double x, double y) => new Vec2(x, y);

        [Fact]
        public void LoosePiecesOfARectangleJoinIntoOneEnvelope()
        {
            var pieces = new List<IReadOnlyList<Vec2>>
            {
                new[] { P(0, 0), P(10, 0) },
                new[] { P(10, 3), P(0, 3) },
                new[] { P(10, 0), P(10, 3) },
                new[] { P(0, 3.0004), P(0, 0) }, // within join tolerance
                new[] { P(10, 0), P(0, 0) },     // duplicate, reversed
            };
            ChainResult result = CurveChainer.Build(pieces, Options);
            PathChain chain = Assert.Single(result.Chains);
            Assert.Equal(ChainKind.Envelope, chain.Kind);
            Assert.Equal(4, chain.Points.Count);
            Assert.True(Polygon.SignedArea(chain.Points) > 0, "envelope runs counter-clockwise");
            Assert.Equal(30, chain.Area, 2);
            Assert.Equal(1, result.DuplicateSegments);
        }

        [Fact]
        public void OpenLineIsCentrelineAndCollinearPointsAreDropped()
        {
            var pieces = new List<IReadOnlyList<Vec2>>
            {
                new[] { P(0, 0), P(5, 0) },
                new[] { P(5, 0), P(10, 0), P(15, 5) },
            };
            ChainResult result = CurveChainer.Build(pieces, Options);
            PathChain chain = Assert.Single(result.Chains);
            Assert.Equal(ChainKind.Centreline, chain.Kind);
            Assert.Equal(3, chain.Points.Count);
            Assert.Null(chain.Note);
        }

        [Fact]
        public void NearlyClosedOutlineIsCentrelineWithNote()
        {
            var pieces = new List<IReadOnlyList<Vec2>> { new[] { P(0, 0), P(10, 0), P(10, 3), P(0, 3), P(0, 0.2) } };
            PathChain chain = Assert.Single(CurveChainer.Build(pieces, Options).Chains);
            Assert.Equal(ChainKind.Centreline, chain.Kind);
            Assert.NotNull(chain.Note);
            Assert.Equal(0.2, chain.EndGap, 6);
        }

        [Fact]
        public void TinyBitsAreIgnoredAndMixedLayerGivesBothKinds()
        {
            var pieces = new List<IReadOnlyList<Vec2>>
            {
                new[] { P(0, 0), P(10, 0), P(10, 3), P(0, 3), P(0, 0) },
                new[] { P(20, 0), P(40, 0) },
                new[] { P(50, 0), P(50.1, 0) },
            };
            ChainResult result = CurveChainer.Build(pieces, Options);
            Assert.Single(result.Envelopes);
            Assert.Single(result.Centrelines);
            Assert.Single(result.Ignored);
        }

        [Fact]
        public void ClosedOutlineStaysWholeWhenOtherLinesTouchIt()
        {
            // An outer outline, an inner outline sharing a corner, and short marks touching the outer line.
            var outer = new[] { P(0, 0), P(20, 0), P(20, 6), P(0, 6), P(0, 0) };
            var inner = new[] { P(0, 0), P(10, 1), P(10, 5), P(1, 5), P(0, 0) };
            var pieces = new List<IReadOnlyList<Vec2>>
            {
                outer,
                inner,
                new[] { P(5, 0), P(5, 2) },
                new[] { P(5, 2), P(5, 0) },  // same mark drawn twice
                new[] { P(15, 6), P(15, 3) },
            };
            ChainResult result = CurveChainer.Build(pieces, Options);
            Assert.Equal(2, result.Envelopes.Count());
            Assert.Contains(result.Envelopes, e => Math.Abs(e.Area - 120) < 1e-6);
            Assert.Equal(2, result.Centrelines.Count());
            Assert.Equal(1, result.DuplicateSegments);
        }
    }

    public class PieceMatcherTests
    {
        private static Vec2 P(double x, double y) => new Vec2(x, y);

        [Fact]
        public void ClickFindsTheNearestLineAndPrefersTheClickedOneWhenLinesOverlap()
        {
            var pieces = new List<IReadOnlyList<Vec2>>
            {
                new[] { P(0, 0), P(10, 0) },
                new[] { P(0, 0), P(5, 0), P(10, 0), P(10, 4) }, // lies on top of the first along y = 0
                new[] { P(0, 3), P(10, 3) },
            };
            Assert.Equal(2, PieceMatcher.Nearest(pieces, P(4, 2.9), -1, 0.001));
            Assert.Equal(0, PieceMatcher.Nearest(pieces, P(4, 0), 2, 0.001));
            Assert.Equal(1, PieceMatcher.Nearest(pieces, P(4, 0), 4, 0.001));
            Assert.Equal(-1, PieceMatcher.Nearest(new List<IReadOnlyList<Vec2>>(), P(0, 0), -1, 0.001));
        }

        [Fact]
        public void FingerprintIsStableAndTellsPathsApart()
        {
            var a = new[] { P(0, 0), P(10, 0), P(10, 3) };
            var b = new[] { P(0, 0), P(10, 0), P(10, 3.1) };
            Assert.Equal(PieceMatcher.Fingerprint(a, false), PieceMatcher.Fingerprint(a.ToArray(), false));
            Assert.NotEqual(PieceMatcher.Fingerprint(a, false), PieceMatcher.Fingerprint(b, false));
            Assert.NotEqual(PieceMatcher.Fingerprint(a, false), PieceMatcher.Fingerprint(a, true));
        }
    }

    public class MesherTests
    {
        private static Vec2 P(double x, double y) => new Vec2(x, y);

        [Fact]
        public void EnvelopeMeshCoversTheOutlineAndIsWatertight()
        {
            // L-shaped outline, 30 m x 20 m overall, 6 m wide legs.
            var outline = new List<Vec2> { P(0, 0), P(30, 0), P(30, 6), P(6, 6), P(6, 20), P(0, 20) };
            double area = Polygon.SignedArea(outline);
            PlanMesh mesh = PlanMesher.Envelope(outline, 0.3);

            Assert.Equal(area, mesh.Area(), 1);
            Assert.All(mesh.Triangles, t =>
                Assert.True(Vec2.Cross(mesh.Vertices[t.B] - mesh.Vertices[t.A], mesh.Vertices[t.C] - mesh.Vertices[t.A]) > 0));
            AssertSingleBoundaryLoop(mesh);
            double maxEdge = mesh.Triangles.SelectMany(t => new[]
            {
                Vec2.Distance(mesh.Vertices[t.A], mesh.Vertices[t.B]),
                Vec2.Distance(mesh.Vertices[t.B], mesh.Vertices[t.C]),
                Vec2.Distance(mesh.Vertices[t.C], mesh.Vertices[t.A])
            }).Max();
            Assert.True(maxEdge < 0.3 * 1.6, "edges stay near the spacing, was " + maxEdge);
        }

        [Fact]
        public void CurvedEnvelopeMeshIsWatertight()
        {
            // Quarter-ring 6 m wide, like a turning envelope.
            var outline = new List<Vec2>();
            for (int i = 0; i <= 40; i++)
            {
                double a = Math.PI / 2 * i / 40;
                outline.Add(P(14 * Math.Cos(a), 14 * Math.Sin(a)));
            }
            for (int i = 40; i >= 0; i--)
            {
                double a = Math.PI / 2 * i / 40;
                outline.Add(P(8 * Math.Cos(a), 8 * Math.Sin(a)));
            }
            PlanMesh mesh = PlanMesher.Envelope(outline, 0.25);
            Assert.Equal(Polygon.SignedArea(outline), mesh.Area(), 1);
            AssertSingleBoundaryLoop(mesh);
        }

        public static IEnumerable<object[]> AwkwardOutlines()
        {
            // Units: feet, like the add-in. 50 mm and 300 mm spacing.
            foreach (double spacing in new[] { 50 / 304.8, 300 / 304.8 })
            {
                yield return new object[] { "arrow head", spacing, new List<Vec2> { P(0, 0), P(1.2, 0.3), P(0, 0.6) } };
                yield return new object[] { "thin strip", spacing, new List<Vec2> { P(0, 0), P(10, 0), P(10, 0.15), P(0, 0.15) } };
                yield return new object[] { "bow tie", spacing, new List<Vec2> { P(0, 0), P(4, 3), P(4, 0), P(0, 3) } };
                yield return new object[] { "far from origin", spacing, new List<Vec2> { P(370, 970), P(390, 970.3), P(390.2, 980), P(370.1, 979.8) } };
                var notch = new List<Vec2> { P(0, 0), P(10, 0), P(10, 5), P(5.02, 5), P(5.01, 1), P(5, 5), P(0, 5) };
                yield return new object[] { "needle notch", spacing, notch };
            }
        }

        [Theory]
        [MemberData(nameof(AwkwardOutlines))]
        public void AwkwardOutlinesGiveCleanTriangles(string name, double spacing, List<Vec2> outline)
        {
            if (Polygon.SignedArea(outline) < 0)
            {
                outline.Reverse();
            }
            PlanMesh mesh = PlanMesher.Envelope(outline, spacing);
            Assert.NotEmpty(mesh.Triangles);
            foreach ((int a, int b, int c) in mesh.Triangles)
            {
                Vec2 pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
                double area = Vec2.Cross(pb - pa, pc - pa) / 2;
                double longest = Math.Max(Vec2.Distance(pa, pb), Math.Max(Vec2.Distance(pb, pc), Vec2.Distance(pc, pa)));
                // Height of the triangle over its longest side must not collapse to nothing.
                Assert.True(2 * area / longest > spacing * 0.01, $"{name}: sliver triangle {pa} {pb} {pc}");
            }
            Assert.Equal(mesh.Vertices.Count, mesh.Vertices.Distinct().Count());
            if (name == "bow tie")
            {
                return; // two pieces touching at one point: cannot be one closed solid; Revit falls back to a mesh
            }
            var z = mesh.Vertices.Select(_ => 0.0).ToList();
            List<(Vec3 A, Vec3 B, Vec3 C)> solid = SolidMesher.Build(mesh, z, 7);
            var count = new Dictionary<(Vec3, Vec3), int>();
            foreach ((Vec3 a, Vec3 b, Vec3 c) in solid)
            {
                foreach ((Vec3, Vec3) e in new[] { (a, b), (b, c), (c, a) })
                {
                    count[e] = count.TryGetValue(e, out int k) ? k + 1 : 1;
                }
            }
            Assert.All(count, kv => Assert.True(kv.Value == 1 && count.ContainsKey((kv.Key.Item2, kv.Key.Item1)), name + ": open or doubled edge"));
        }

        [Fact]
        public void StripHasTheRequestedWidth()
        {
            var line = new List<Vec2> { P(0, 0), P(20, 0), P(20, 20) };
            PlanMesh mesh = PlanMesher.Strip(line, 3, 0.3);
            Assert.InRange(mesh.Area(), 3 * 40 - 1, 3 * 40 + 3);
            AssertSingleBoundaryLoop(mesh);
            Assert.Equal(-1.5, mesh.Vertices.Min(v => v.Y), 6);
        }

        private static void AssertSingleBoundaryLoop(PlanMesh mesh)
        {
            List<(int From, int To)> edges = mesh.BoundaryEdges();
            var next = new Dictionary<int, int>();
            foreach ((int from, int to) in edges)
            {
                Assert.False(next.ContainsKey(from), "boundary vertex used twice (pinch) at " + mesh.Vertices[from]);
                next[from] = to;
            }
            int start = edges[0].From;
            int v = start;
            int steps = 0;
            do
            {
                v = next[v];
                steps++;
            } while (v != start && steps <= edges.Count);
            Assert.Equal(edges.Count, steps);
        }
    }

    public class HeightTests
    {
        private static Vec2 P(double x, double y) => new Vec2(x, y);

        private static HeightOptions Options(double start) => new HeightOptions
        {
            StartElevation = start,
            StartTolerance = 1.5,
            MaxGrade = 0.34,
            StepAllowance = 0.05,
            StackTolerance = 0.1
        };

        /// <summary>
        /// Two storeys 3.2 m apart with a 1:6 ramp from x=10 to x=29.2 between them. The lower slab (with a 50 mm
        /// finish) runs everywhere, also under the ramp and under the upper slab; the upper slab has an opening
        /// over the ramp.
        /// </summary>
        private static IReadOnlyList<double> Floors(Vec2 p)
        {
            var list = new List<double> { 0.0, 0.05 };
            if (p.X > 10 && p.X < 29.2)
            {
                list.Add((p.X - 10) / 6);
            }
            else
            {
                list.Add(3.2);
            }
            return list;
        }

        [Fact]
        public void FollowsTheRampFromLowerToUpperStorey()
        {
            var line = new List<Vec2> { P(0, 0), P(40, 0) };
            PlanMesh mesh = PlanMesher.Strip(line, 2.5, 0.3);
            HeightResult result = HeightResolver.Resolve(mesh, mesh.Vertices.Select(Floors).ToList(), Options(0));

            Assert.True(result.Found);
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                double x = mesh.Vertices[i].X;
                double expected = x <= 10 ? 0.05 : x >= 29.2 ? 3.2 : Math.Max(0.05, (x - 10) / 6);
                Assert.True(Math.Abs(result.Z[i] - expected) < 0.06, $"x={x:0.00}: z={result.Z[i]:0.000}, expected {expected:0.000}");
            }
            Assert.Equal(0, result.FilledCount);
        }

        [Fact]
        public void StartingFromTheUpperLevelStaysUpThenGoesDown()
        {
            var line = new List<Vec2> { P(40, 0), P(0, 0) };
            PlanMesh mesh = PlanMesher.Strip(line, 2.5, 0.3);
            HeightResult result = HeightResolver.Resolve(mesh, mesh.Vertices.Select(Floors).ToList(), Options(3.2));
            int left = Enumerable.Range(0, mesh.Vertices.Count).OrderBy(i => mesh.Vertices[i].X).First();
            int right = Enumerable.Range(0, mesh.Vertices.Count).OrderBy(i => -mesh.Vertices[i].X).First();
            Assert.Equal(3.2, result.Z[right], 3);
            Assert.Equal(0.05, result.Z[left], 3);
        }

        [Fact]
        public void OpeningIsBridgedAndReported()
        {
            var line = new List<Vec2> { P(0, 0), P(20, 0) };
            PlanMesh mesh = PlanMesher.Strip(line, 2, 0.3);
            List<IReadOnlyList<double>> cands = mesh.Vertices
                .Select(v => v.X > 8 && v.X < 10 ? (IReadOnlyList<double>)new double[0] : new[] { 0.0 })
                .ToList();
            HeightResult result = HeightResolver.Resolve(mesh, cands, Options(0));
            Assert.True(result.FilledCount > 0);
            Assert.All(result.Z, z => Assert.Equal(0, z, 6));
        }

        [Fact]
        public void NoFloorNearTheLevelIsNotFound()
        {
            var line = new List<Vec2> { P(0, 0), P(5, 0) };
            PlanMesh mesh = PlanMesher.Strip(line, 2, 0.5);
            List<IReadOnlyList<double>> cands = mesh.Vertices.Select(v => (IReadOnlyList<double>)new[] { 9.0 }).ToList();
            Assert.False(HeightResolver.Resolve(mesh, cands, Options(0)).Found);
        }

        [Fact]
        public void SolidIsClosed()
        {
            var outline = new List<Vec2> { P(0, 0), P(5, 0), P(5, 3), P(0, 3) };
            PlanMesh mesh = PlanMesher.Envelope(outline, 0.5);
            var z = mesh.Vertices.Select(v => v.X / 6).ToList();
            List<(Vec3 A, Vec3 B, Vec3 C)> tris = SolidMesher.Build(mesh, z, 2.1);

            // Every directed edge must be matched by its reverse exactly once (closed, consistently oriented).
            var count = new Dictionary<(Vec3, Vec3), int>();
            foreach ((Vec3 a, Vec3 b, Vec3 c) in tris)
            {
                foreach ((Vec3, Vec3) e in new[] { (a, b), (b, c), (c, a) })
                {
                    count[e] = count.TryGetValue(e, out int k) ? k + 1 : 1;
                }
            }
            Assert.All(count, kv =>
            {
                Assert.Equal(1, kv.Value);
                Assert.True(count.ContainsKey((kv.Key.Item2, kv.Key.Item1)));
            });

            // Signed volume = area x height (the floor slope does not change it).
            double volume = tris.Sum(t =>
                (t.A.X * (t.B.Y * t.C.Z - t.B.Z * t.C.Y) - t.A.Y * (t.B.X * t.C.Z - t.B.Z * t.C.X) + t.A.Z * (t.B.X * t.C.Y - t.B.Y * t.C.X)) / 6);
            Assert.Equal(15 * 2.1, volume, 3);
        }
    }
}
