using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Pnyx.SweptPath.Core;

namespace Pnyx.SweptPath.RevitIO
{
    /// <summary>Creates the swept-path solids as Generic Model DirectShapes, and finds earlier ones to replace.</summary>
    internal static class ShapeWriter
    {
        /// <summary>Stored in DirectShape.ApplicationId to recognise our elements.</summary>
        public const string ApplicationId = "Pnyx.SweptPath2Dto3D";
        public const string MaterialName = "Pnyx Swept Path";

        /// <summary>Smallest triangle side kept; Revit rejects shorter edges.</summary>
        private const double MinEdge = 1.5 / 304.8;

        public sealed class Outcome
        {
            public Outcome(DirectShape shape, bool solid, string? solidProblem)
            {
                Shape = shape;
                IsSolid = solid;
                SolidProblem = solidProblem;
            }

            public DirectShape Shape { get; }
            /// <summary>False when Revit could only build a mesh (not a closed solid).</summary>
            public bool IsSolid { get; }
            /// <summary>Why Revit would not make a solid (its own words), when <see cref="IsSolid"/> is false.</summary>
            public string? SolidProblem { get; }
        }

        /// <summary>Deletes the solids made earlier from the same DWG link and layer. Returns how many.</summary>
        public static int DeleteEarlier(Document doc, string sourceKey)
        {
            List<ElementId> ids = new FilteredElementCollector(doc)
                .OfClass(typeof(DirectShape))
                .Cast<DirectShape>()
                .Where(d => d.ApplicationId == ApplicationId &&
                            d.ApplicationDataId != null &&
                            d.ApplicationDataId.StartsWith(sourceKey + "|", StringComparison.Ordinal))
                .Select(d => d.Id)
                .ToList();
            if (ids.Count > 0)
            {
                doc.Delete(ids);
            }
            return ids.Count;
        }

        public static ElementId GetOrCreateMaterial(Document doc)
        {
            Material? existing = new FilteredElementCollector(doc)
                .OfClass(typeof(Material))
                .Cast<Material>()
                .FirstOrDefault(m => m.Name == MaterialName);
            if (existing != null)
            {
                return existing.Id;
            }
            ElementId id = Material.Create(doc, MaterialName);
            var material = (Material)doc.GetElement(id);
            material.Color = new Color(255, 140, 0);
            material.Transparency = 60;
            material.MaterialClass = "Generic";
            return id;
        }

        /// <summary>
        /// Builds the shape: first as a closed solid (falling back to a mesh), and if Revit's builder fails on that
        /// (it throws "An internal error has occurred" on some degenerate input), again as a plain mesh.
        /// Returns null with <paramref name="error"/> set when neither works.
        /// </summary>
        public static Outcome? Create(Document doc, List<(Vec3 A, Vec3 B, Vec3 C)> triangles, ElementId materialId,
            string dataId, string name, string comment, out string? error)
        {
            error = null;
            var faces = new List<List<XYZ>>(triangles.Count);
            int skipped = 0;
            foreach ((Vec3 a, Vec3 b, Vec3 c) in triangles)
            {
                XYZ pa = ToXyz(a), pb = ToXyz(b), pc = ToXyz(c);
                if (pa.DistanceTo(pb) < MinEdge || pb.DistanceTo(pc) < MinEdge || pc.DistanceTo(pa) < MinEdge ||
                    (pb - pa).CrossProduct(pc - pa).GetLength() < MinEdge * MinEdge)
                {
                    skipped++;
                    continue;
                }
                faces.Add(new List<XYZ> { pa, pb, pc });
            }

            TessellatedShapeBuilderResult? result = null;
            string? solidProblem = null;
            foreach ((TessellatedShapeBuilderTarget target, TessellatedShapeBuilderFallback fallback) in new[]
            {
                (TessellatedShapeBuilderTarget.Solid, TessellatedShapeBuilderFallback.Mesh),
                (TessellatedShapeBuilderTarget.Mesh, TessellatedShapeBuilderFallback.Salvage)
            })
            {
                try
                {
                    var builder = new TessellatedShapeBuilder { Target = target, Fallback = fallback };
                    builder.OpenConnectedFaceSet(target == TessellatedShapeBuilderTarget.Solid);
                    foreach (List<XYZ> face in faces)
                    {
                        builder.AddFace(new TessellatedFace(face, materialId));
                    }
                    builder.CloseConnectedFaceSet();
                    builder.Build();
                    result = builder.GetBuildResult();
                    if (target == TessellatedShapeBuilderTarget.Solid && result.Outcome != TessellatedShapeBuilderOutcome.Solid)
                    {
                        solidProblem = IssuesOf(result);
                    }
                    if (result.Outcome != TessellatedShapeBuilderOutcome.Nothing)
                    {
                        break;
                    }
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException ex)
                {
                    error = ex.Message;
                    if (target == TessellatedShapeBuilderTarget.Solid)
                    {
                        solidProblem = ex.Message;
                    }
                    result = null;
                }
            }
            if (result == null || result.Outcome == TessellatedShapeBuilderOutcome.Nothing)
            {
                error ??= "Revit's shape builder returned nothing";
                return null;
            }
            IList<GeometryObject> geometry = result.GetGeometricalObjects();

            DirectShape shape = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
            shape.ApplicationId = ApplicationId;
            shape.ApplicationDataId = dataId;
            try
            {
                shape.SetShape(geometry);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex)
            {
                doc.Delete(shape.Id);
                error = ex.Message;
                return null;
            }
            try
            {
                shape.SetName(name);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // name is cosmetic
            }
            Parameter? comments = shape.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (comments != null && !comments.IsReadOnly)
            {
                comments.Set(comment);
            }
            bool solid = result.Outcome == TessellatedShapeBuilderOutcome.Solid;
            if (!solid && skipped > 0)
            {
                solidProblem = (solidProblem ?? "no reason given") + "; " + skipped + " very small triangles were left out";
            }
            return new Outcome(shape, solid, solid ? null : solidProblem ?? "no reason given");
        }

        /// <summary>Revit's own description of what was wrong with the faces, or null when it gives none.</summary>
        private static string? IssuesOf(TessellatedShapeBuilderResult result)
        {
            var issues = new List<string>();
            for (int set = 0; set < result.GetNumberOfFaceSets(); set++)
            {
                foreach (TessellatedBuildIssue issue in result.GetIssuesForFaceSet(set))
                {
                    issues.Add(issue.GetIssueDescription() + " (" + issue.NumberEncountered + " times)");
                }
            }
            return issues.Count == 0 ? null : string.Join("; ", issues.Distinct());
        }

        private static XYZ ToXyz(Vec3 v) => new XYZ(v.X, v.Y, v.Z);
    }
}
