using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Pnyx.SweptPath.Core;

namespace Pnyx.SweptPath.RevitIO
{
    /// <summary>Reads the lines on one layer of a linked or imported DWG, in model coordinates, flattened to plan.</summary>
    internal static class CadLayerReader
    {
        /// <summary>Layer name of the CAD line the user picked, or null when it has none.</summary>
        public static string? LayerOf(Document doc, ImportInstance cad, Reference picked)
        {
            GeometryObject? geometry = cad.GetGeometryObjectFromReference(picked);
            if (geometry == null || geometry.GraphicsStyleId == ElementId.InvalidElementId)
            {
                return null;
            }
            return (doc.GetElement(geometry.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
        }

        /// <summary>Number of points of the picked CAD object (to tell overlapping lines apart), or -1 when unknown.</summary>
        public static int PointCount(ImportInstance cad, Reference picked) =>
            cad.GetGeometryObjectFromReference(picked) switch
            {
                PolyLine poly => poly.NumberOfCoordinates,
                Curve curve when curve.IsBound => curve.Tessellate().Count,
                _ => -1
            };

        /// <summary>DWG file name as shown in Revit (the CAD link type name).</summary>
        public static string CadName(Document doc, ImportInstance cad) =>
            doc.GetElement(cad.GetTypeId())?.Name ?? cad.Name;

        /// <summary>Every line, arc, spline and polyline on the layer (also inside blocks) as plan point lists.</summary>
        /// <param name="dump">
        /// When given, receives every object found on the layer (type, block depth, points in mm) and every object
        /// on the layer that could not be read, for diagnosing how a DWG is drawn.
        /// </param>
        public static List<List<Vec2>> ReadLayer(Document doc, ImportInstance cad, string layer, System.Text.StringBuilder? dump = null)
        {
            var options = new Options { ComputeReferences = false, IncludeNonVisibleObjects = false };
            if (cad.ViewSpecific && doc.GetElement(cad.OwnerViewId) is View owner)
            {
                options.View = owner; // "Current view only" links have geometry only in their view
            }
            var result = new List<List<Vec2>>();
            var names = new Dictionary<ElementId, string?>();
            GeometryElement? root = cad.get_Geometry(options);
            if (root != null)
            {
                Walk(doc, root, layer, names, result, dump, 0);
            }
            return result;
        }

        private static void Walk(Document doc, GeometryElement element, string layer, Dictionary<ElementId, string?> names,
            List<List<Vec2>> result, System.Text.StringBuilder? dump, int depth)
        {
            foreach (GeometryObject obj in element)
            {
                if (obj is GeometryInstance instance)
                {
                    GeometryElement? inner = instance.GetInstanceGeometry();
                    if (inner != null)
                    {
                        Walk(doc, inner, layer, names, result, dump, depth + 1);
                    }
                    continue;
                }
                if (!OnLayer(doc, obj, layer, names))
                {
                    continue;
                }
                IList<XYZ>? points = obj switch
                {
                    PolyLine poly => poly.GetCoordinates(),
                    Curve curve when curve.IsBound => curve.Tessellate(),
                    _ => null
                };
                if (points != null && points.Count >= 2)
                {
                    result.Add(points.Select(p => new Vec2(p.X, p.Y)).ToList());
                }
                if (dump != null)
                {
                    dump.Append("# ").Append(obj.GetType().Name).Append(" depth=").Append(depth)
                        .Append(" points=").Append(points?.Count ?? 0)
                        .AppendLine(points == null ? " NOT READ" : string.Empty);
                    if (points != null)
                    {
                        foreach (XYZ p in points)
                        {
                            dump.Append((p.X * 304.8).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(' ')
                                .AppendLine((p.Y * 304.8).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                        }
                    }
                }
            }
        }

        private static bool OnLayer(Document doc, GeometryObject obj, string layer, Dictionary<ElementId, string?> names)
        {
            ElementId styleId = obj.GraphicsStyleId;
            if (styleId == ElementId.InvalidElementId)
            {
                return false;
            }
            if (!names.TryGetValue(styleId, out string? name))
            {
                name = (doc.GetElement(styleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name;
                names[styleId] = name;
            }
            return name == layer;
        }

        /// <summary>
        /// The level the DWG is linked to: the plan view's level for "Current view only" links, otherwise the
        /// link's own level or base level. Null when it has none.
        /// </summary>
        public static Level? DetectLevel(Document doc, ImportInstance cad)
        {
            if (cad.ViewSpecific && doc.GetElement(cad.OwnerViewId) is ViewPlan plan && plan.GenLevel != null)
            {
                return plan.GenLevel;
            }
            if (cad.LevelId != ElementId.InvalidElementId && doc.GetElement(cad.LevelId) is Level own)
            {
                return own;
            }
            Parameter? baseLevel = cad.get_Parameter(BuiltInParameter.IMPORT_BASE_LEVEL);
            if (baseLevel != null && baseLevel.StorageType == StorageType.ElementId &&
                doc.GetElement(baseLevel.AsElementId()) is Level byParameter)
            {
                return byParameter;
            }
            return null;
        }
    }
}
