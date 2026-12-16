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
            public Outcome(DirectShape shape, bool solid)
            {
                Shape = shape;
                IsSolid = solid;
            }

            public DirectShape Shape { get; }
            /// <summary>False when Revit could only build a mesh (not a closed solid).</summary>
            public bool IsSolid { get; }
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

        public static Outcome? Create(Document doc, List<(Vec3 A, Vec3 B, Vec3 C)> triangles, ElementId materialId,
            string dataId, string name, string comment)
        {
            var builder = new TessellatedShapeBuilder
            {
                Target = TessellatedShapeBuilderTarget.Solid,
                Fallback = TessellatedShapeBuilderFallback.Mesh
            };
            builder.OpenConnectedFaceSet(true);
            foreach ((Vec3 a, Vec3 b, Vec3 c) in triangles)
            {
                XYZ pa = ToXyz(a), pb = ToXyz(b), pc = ToXyz(c);
                if (pa.DistanceTo(pb) < MinEdge || pb.DistanceTo(pc) < MinEdge || pc.DistanceTo(pa) < MinEdge)
                {
                    continue;
                }
                builder.AddFace(new TessellatedFace(new List<XYZ> { pa, pb, pc }, materialId));
            }
            builder.CloseConnectedFaceSet();
            builder.Build();
            TessellatedShapeBuilderResult result = builder.GetBuildResult();
            if (result.Outcome == TessellatedShapeBuilderOutcome.Nothing)
            {
                return null;
            }
            IList<GeometryObject> geometry = result.GetGeometricalObjects();

            DirectShape shape = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
            shape.ApplicationId = ApplicationId;
            shape.ApplicationDataId = dataId;
            shape.SetShape(geometry);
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
            return new Outcome(shape, result.Outcome == TessellatedShapeBuilderOutcome.Solid);
        }

        private static XYZ ToXyz(Vec3 v) => new XYZ(v.X, v.Y, v.Z);
    }
}
