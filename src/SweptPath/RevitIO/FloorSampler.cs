using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Pnyx.SweptPath.Core;

namespace Pnyx.SweptPath.RevitIO
{
    /// <summary>
    /// Finds the heights of all upward-facing floor and ramp surfaces under a plan point, in the host model and in
    /// loaded Revit links, by casting a ray straight down through a temporary 3D view.
    /// </summary>
    internal sealed class FloorSampler
    {
        private static readonly XYZ Down = new XYZ(0, 0, -1);

        private readonly Document _doc;
        private readonly ReferenceIntersector _intersector;
        private readonly double _rayTop;
        private readonly Dictionary<string, bool> _planarFaceUp = new Dictionary<string, bool>();
        private readonly Dictionary<ElementId, (Document Doc, Transform Transform)> _links = new Dictionary<ElementId, (Document, Transform)>();

        public FloorSampler(Document doc, View3D view, double rayTop)
        {
            _doc = doc;
            _rayTop = rayTop;
            var categories = new List<BuiltInCategory> { BuiltInCategory.OST_Floors, BuiltInCategory.OST_Ramps };
            _intersector = new ReferenceIntersector(new ElementMulticategoryFilter(categories), FindReferenceTarget.Face, view)
            {
                FindReferencesInRevitLinks = true
            };
        }

        /// <summary>Number of hits whose face could not be read (kept as candidates).</summary>
        public int UnreadableFaces { get; private set; }

        public IReadOnlyList<double> Sample(Vec2 point)
        {
            IList<ReferenceWithContext> hits = _intersector.Find(new XYZ(point.X, point.Y, _rayTop), Down);
            var heights = new List<double>(hits.Count);
            foreach (ReferenceWithContext hit in hits)
            {
                Reference reference = hit.GetReference();
                XYZ global = reference.GlobalPoint;
                if (global != null && FacesUp(reference, global))
                {
                    heights.Add(global.Z);
                }
            }
            return heights;
        }

        /// <summary>
        /// The temporary 3D view the rays need: no template, floors, ramps and links shown, and a section box
        /// around the swept path so Revit only tests the floors near it.
        /// </summary>
        public static View3D CreateView(Document doc, BoundingBoxXYZ sectionBox)
        {
            ViewFamilyType type = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewFamilyType))
                .Cast<ViewFamilyType>()
                .First(t => t.ViewFamily == ViewFamily.ThreeDimensional);
            View3D view = View3D.CreateIsometric(doc, type.Id);
            view.ViewTemplateId = ElementId.InvalidElementId;
            view.SetSectionBox(sectionBox);
            foreach (BuiltInCategory category in new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_Ramps, BuiltInCategory.OST_RvtLinks })
            {
                var id = new ElementId(category);
                if (view.CanCategoryBeHidden(id))
                {
                    view.SetCategoryHidden(id, false);
                }
            }
            try
            {
                view.Name = "Pnyx Swept Path (temporary) " + Guid.NewGuid().ToString("N").Substring(0, 8);
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
                // keep Revit's default name
            }
            return view;
        }

        private bool FacesUp(Reference reference, XYZ global)
        {
            string? key = null;
            try
            {
                key = reference.ConvertToStableRepresentation(_doc);
                if (_planarFaceUp.TryGetValue(key, out bool cached))
                {
                    return cached;
                }

                Face? face;
                Transform transform;
                if (reference.LinkedElementId != ElementId.InvalidElementId)
                {
                    (Document linkDoc, Transform linkTransform) = Link(reference.ElementId);
                    transform = linkTransform;
                    Element? linked = linkDoc.GetElement(reference.LinkedElementId);
                    face = linked?.GetGeometryObjectFromReference(reference.CreateReferenceInLink()) as Face;
                }
                else
                {
                    transform = Transform.Identity;
                    face = _doc.GetElement(reference.ElementId)?.GetGeometryObjectFromReference(reference) as Face;
                }
                if (face == null)
                {
                    UnreadableFaces++;
                    return true;
                }

                if (face is PlanarFace planar)
                {
                    bool up = transform.OfVector(planar.FaceNormal).Z > 0.2;
                    _planarFaceUp[key] = up;
                    return up;
                }
                IntersectionResult? projected = face.Project(transform.Inverse.OfPoint(global));
                if (projected == null)
                {
                    UnreadableFaces++;
                    return true;
                }
                return transform.OfVector(face.ComputeNormal(projected.UVPoint)).Z > 0.2;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                UnreadableFaces++;
                return true;
            }
        }

        private (Document Doc, Transform Transform) Link(ElementId instanceId)
        {
            if (!_links.TryGetValue(instanceId, out var link))
            {
                var instance = (RevitLinkInstance)_doc.GetElement(instanceId);
                link = (instance.GetLinkDocument(), instance.GetTotalTransform());
                _links[instanceId] = link;
            }
            return link;
        }
    }
}
