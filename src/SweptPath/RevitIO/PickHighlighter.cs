using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Pnyx.SweptPath.Core;

namespace Pnyx.SweptPath.RevitIO
{
    /// <summary>
    /// Draws thick coloured copies of the picked CAD lines (orange = outline, blue = centreline) so the user can
    /// see what is picked. Everything it makes is meant to live inside a TransactionGroup that is rolled back when
    /// picking ends, so nothing stays in the model or in the undo list. Drawing is best effort: if Revit refuses,
    /// picking still works without the highlight.
    /// </summary>
    internal sealed class PickHighlighter
    {
        private const string OutlineStyle = "Pnyx Swept Path - picked outline";
        private const string CentrelineStyle = "Pnyx Swept Path - picked centreline";

        private readonly Document _doc;
        private readonly Dictionary<string, List<ElementId>> _drawn = new Dictionary<string, List<ElementId>>();
        private GraphicsStyle? _outline;
        private GraphicsStyle? _centreline;
        private bool _broken;

        public PickHighlighter(Document doc)
        {
            _doc = doc;
        }

        /// <summary>Draws a picked piece at height <paramref name="z"/> (feet) under <paramref name="key"/>.</summary>
        public void Add(string key, IReadOnlyList<Vec2> points, bool closed, double z)
        {
            if (_broken || _drawn.ContainsKey(key))
            {
                return;
            }
            Run("Show picked line", () =>
            {
                GraphicsStyle style = closed ? (_outline ??= StyleOf(OutlineStyle, new Color(255, 120, 0)))
                                             : (_centreline ??= StyleOf(CentrelineStyle, new Color(0, 110, 255)));
                SketchPlane plane = SketchPlane.Create(_doc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, z)));
                double shortest = _doc.Application.ShortCurveTolerance;
                var ids = new List<ElementId>();
                XYZ? last = null;
                foreach (Vec2 p in points)
                {
                    var next = new XYZ(p.X, p.Y, z);
                    if (last != null && last.DistanceTo(next) > shortest)
                    {
                        ModelCurve curve = _doc.Create.NewModelCurve(Line.CreateBound(last, next), plane);
                        curve.LineStyle = style;
                        ids.Add(curve.Id);
                    }
                    if (last == null || last.DistanceTo(next) > shortest)
                    {
                        last = next;
                    }
                }
                _drawn[key] = ids;
            });
        }

        /// <summary>Removes the drawing of a piece that was picked again.</summary>
        public void Remove(string key)
        {
            if (_broken || !_drawn.TryGetValue(key, out List<ElementId>? ids))
            {
                return;
            }
            _drawn.Remove(key);
            if (ids.Count > 0)
            {
                Run("Remove picked line", () => _doc.Delete(ids));
            }
        }

        private void Run(string name, Action action)
        {
            using (var transaction = new Transaction(_doc, name))
            {
                try
                {
                    transaction.Start();
                    action();
                    transaction.Commit();
                }
                catch (Exception)
                {
                    if (transaction.HasStarted() && !transaction.HasEnded())
                    {
                        transaction.RollBack();
                    }
                    _broken = true; // carry on picking without highlights
                }
            }
        }

        /// <summary>A thick, coloured line style (sub-category of Lines), made for this pick session.</summary>
        private GraphicsStyle StyleOf(string name, Color color)
        {
            Category lines = _doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
            Category sub = lines.SubCategories.Contains(name)
                ? lines.SubCategories.get_Item(name)
                : _doc.Settings.Categories.NewSubcategory(lines, name);
            sub.LineColor = color;
            sub.SetLineWeight(10, GraphicsStyleType.Projection);
            return sub.GetGraphicsStyle(GraphicsStyleType.Projection);
        }
    }
}
