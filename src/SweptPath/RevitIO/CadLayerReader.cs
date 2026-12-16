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

        /// <summary>DWG file name as shown in Revit (the CAD link type name).</summary>
        public static string CadName(Document doc, ImportInstance cad) =>
            doc.GetElement(cad.GetTypeId())?.Name ?? cad.Name;

        /// <summary>Every line, arc, spline and polyline on the layer (also inside blocks) as plan point lists.</summary>
        public static List<List<Vec2>> ReadLayer(Document doc, ImportInstance cad, string layer)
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
                Walk(doc, root, layer, names, result);
            }
            return result;
        }

        private static void Walk(Document doc, GeometryElement element, string layer, Dictionary<ElementId, string?> names, List<List<Vec2>> result)
        {
            foreach (GeometryObject obj in element)
            {
                if (obj is GeometryInstance instance)
                {
                    GeometryElement? inner = instance.GetInstanceGeometry();
                    if (inner != null)
                    {
                        Walk(doc, inner, layer, names, result);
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
