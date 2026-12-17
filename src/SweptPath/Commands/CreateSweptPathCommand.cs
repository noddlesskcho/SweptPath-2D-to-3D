using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Pnyx.SweptPath.Core;
using Pnyx.SweptPath.RevitIO;
using Pnyx.SweptPath.UI;

namespace Pnyx.SweptPath.Commands
{
    /// <summary>Enabled when a project (not a family) is open.</summary>
    public sealed class ProjectAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
        {
            Document? doc = applicationData?.ActiveUIDocument?.Document;
            return doc != null && !doc.IsFamilyDocument;
        }
    }

    public sealed class AlwaysAvailable : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories) => true;
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class AboutCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var window = new AboutWindow(commandData.Application.Application.VersionNumber);
            new WindowInteropHelper(window).Owner = commandData.Application.MainWindowHandle;
            window.ShowDialog();
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public sealed class CreateSweptPathCommand : IExternalCommand
    {
        private const double MmPerFoot = 304.8;
        private static double Ft(double mm) => mm / MmPerFoot;
        private static string Mm(double feet) => (feet * MmPerFoot).ToString("0", CultureInfo.InvariantCulture);

        /// <summary>Above this many floor samples, ask before running (each sample is one ray).</summary>
        private const int LargeSampleCount = 60000;

        private sealed class CadPickFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is ImportInstance;
            public bool AllowReference(Reference reference, XYZ position) => true;
        }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            // 1. Pick the swept path lines in the DWG. Only the picked lines are used.
            IList<Reference> picks;
            try
            {
                picks = uidoc.Selection.PickObjects(ObjectType.PointOnElement, new CadPickFilter(),
                    "Pick the swept path lines in the linked DWG, then click Finish (Esc to cancel)");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
            if (picks.Count == 0)
            {
                return Result.Cancelled;
            }
            if (!(doc.GetElement(picks[0]) is ImportInstance cad))
            {
                Show("Please pick lines inside a linked or imported DWG.");
                return Result.Cancelled;
            }
            string cadName = CadLayerReader.CadName(doc, cad);

            // 2. Find each picked line among the lines of its layer; closed = envelope, open = centreline.
            // Raw copy of what Revit gives for the layers, for diagnosing how a DWG is drawn.
            var dump = new StringBuilder();
            dump.AppendLine("# DWG: " + cadName + "  (model coordinates, mm)");
            var layerPieces = new Dictionary<string, List<List<Vec2>>>();
            var layers = new List<string>();
            var picked = new List<List<Vec2>>();
            var pickedKeys = new HashSet<(string, int)>();
            int otherDwg = 0, noLayer = 0;
            foreach (Reference pick in picks)
            {
                if (!(doc.GetElement(pick) is ImportInstance pickCad) || pickCad.Id != cad.Id)
                {
                    otherDwg++;
                    continue;
                }
                string? pickLayer = CadLayerReader.LayerOf(doc, cad, pick);
                if (string.IsNullOrEmpty(pickLayer) || pick.GlobalPoint == null)
                {
                    noLayer++;
                    continue;
                }
                if (!layerPieces.TryGetValue(pickLayer!, out List<List<Vec2>>? pieces))
                {
                    dump.AppendLine("# Layer: " + pickLayer);
                    pieces = CadLayerReader.ReadLayer(doc, cad, pickLayer!, dump);
                    layerPieces[pickLayer!] = pieces;
                    layers.Add(pickLayer!);
                }
                int index = PieceMatcher.Nearest(pieces, new Vec2(pick.GlobalPoint.X, pick.GlobalPoint.Y),
                    CadLayerReader.PointCount(cad, pick), Ft(1));
                if (index >= 0 && pickedKeys.Add((pickLayer!, index)))
                {
                    picked.Add(pieces[index]);
                }
            }
            WriteFile(PluginInfo.LastLayerDump, dump.ToString());
            string layer = string.Join(", ", layers);
            if (picked.Count == 0)
            {
                Show("None of the picked items is a line with a CAD layer. Pick the swept path lines themselves, not the DWG's outline.");
                return Result.Cancelled;
            }
            ChainResult chains = CurveChainer.Build(picked, new ChainOptions
            {
                JoinTolerance = Ft(1),
                MinLength = Ft(300),
                MinArea = Ft(300) * Ft(300),
                NearlyClosedGap = Ft(500)
            });
            List<PathChain> envelopes = chains.Envelopes.ToList();
            List<PathChain> centrelines = chains.Centrelines.ToList();
            if (envelopes.Count == 0 && centrelines.Count == 0)
            {
                Show("The picked lines are too short or too small to use.");
                return Result.Cancelled;
            }

            // 3. Level and sizes.
            // Each path has its own key, so picking the same line again replaces only its own solid.
            string KeyOf(PathChain chain) => cad.UniqueId + "|" + PieceMatcher.Fingerprint(chain.Points, chain.Closed);
            var model = new InputModel
            {
                CadName = cadName,
                Layer = layer,
                Envelopes = envelopes.Count,
                Centrelines = centrelines.Count,
                Ignored = chains.Ignored.Count(),
                EarlierSolids = envelopes.Concat(centrelines).Sum(c => CountEarlier(doc, KeyOf(c)))
            };
            AddNotes(model, envelopes, centrelines, chains);
            if (otherDwg > 0)
            {
                model.Notes.Add(otherDwg + " pick(s) in another DWG or element ignored; pick lines of one DWG per run.");
            }
            if (noLayer > 0)
            {
                model.Notes.Add(noLayer + " pick(s) without a CAD layer ignored.");
            }
            List<Level> levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .OrderBy(l => l.ProjectElevation).ToList();
            foreach (Level level in levels)
            {
                model.Levels.Add(new LevelChoice(level.Id.Value, level.Name, level.ProjectElevation * MmPerFoot));
            }
            model.DetectedLevelId = CadLayerReader.DetectLevel(doc, cad)?.Id.Value;
            UserSettings.Load(model);

            var window = new InputWindow(model);
            new WindowInteropHelper(window).Owner = commandData.Application.MainWindowHandle;
            if (window.ShowDialog() != true)
            {
                return Result.Cancelled;
            }
            Level startLevel = levels.First(l => l.Id.Value == model.LevelId);
            double spacing = Ft(model.SpacingMm);
            double height = Ft(model.HeightMm);
            double width = Ft(model.WidthMm);

            // 4. Plan meshes.
            var jobs = new List<(PathChain Chain, string Label, PlanMesh Mesh)>();
            for (int i = 0; i < envelopes.Count; i++)
            {
                jobs.Add((envelopes[i], "Envelope " + (i + 1), PlanMesher.Envelope(envelopes[i].Points, spacing)));
            }
            for (int i = 0; i < centrelines.Count; i++)
            {
                jobs.Add((centrelines[i], "Centreline " + (i + 1), PlanMesher.Strip(centrelines[i].Points, width, spacing)));
            }
            int samples = jobs.Sum(j => j.Mesh.Vertices.Count);
            if (samples > LargeSampleCount)
            {
                var ask = new TaskDialog(PluginInfo.ProductName)
                {
                    MainInstruction = "This needs " + samples.ToString("N0", CultureInfo.InvariantCulture) + " floor samples",
                    MainContent = "It may take several minutes. A larger point spacing is faster. Continue?",
                    CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No
                };
                if (ask.Show() != TaskDialogResult.Yes)
                {
                    return Result.Cancelled;
                }
            }

            // 5. Sample floors, track heights, build the solids. One transaction: one Ctrl+Z.
            var report = new StringBuilder();
            report.AppendLine(PluginInfo.ProductName + " " + PluginInfo.Version + "  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            report.AppendLine("Model: " + doc.Title);
            report.AppendLine("DWG: " + cadName + "   Layer: " + layer + "   Level: " + startLevel.Name);
            report.AppendLine("Height " + model.HeightMm + " mm, width " + model.WidthMm + " mm, spacing " + model.SpacingMm + " mm");
            report.AppendLine();

            var created = new List<ElementId>();
            var problems = new List<string>();
            int replaced = 0;
            bool cancelled = false;
            WriteReport(report.ToString());

            // Rays only need the floors near the path: a section box keeps Revit from testing the rest.
            double rayTop = startLevel.ProjectElevation + Ft(30000);
            var box = new BoundingBoxXYZ
            {
                Min = new XYZ(jobs.Min(j => j.Mesh.Vertices.Min(v => v.X)) - Ft(2000),
                              jobs.Min(j => j.Mesh.Vertices.Min(v => v.Y)) - Ft(2000),
                              startLevel.ProjectElevation - Ft(15000)),
                Max = new XYZ(jobs.Max(j => j.Mesh.Vertices.Max(v => v.X)) + Ft(2000),
                              jobs.Max(j => j.Mesh.Vertices.Max(v => v.Y)) + Ft(2000),
                              rayTop + Ft(1000))
            };

            var progress = new ProgressWindow(commandData.Application.MainWindowHandle, samples);
            progress.Show();
            using (var transaction = new Transaction(doc, "Swept Path 2D to 3D"))
            {
              try
              {
                transaction.Start();
                progress.Update("Preparing the floor search…");
                View3D view = FloorSampler.CreateView(doc, box);
                doc.Regenerate();
                var sampler = new FloorSampler(doc, view, rayTop);
                var heightOptions = new HeightOptions
                {
                    StartElevation = startLevel.ProjectElevation,
                    StartTolerance = Ft(1500),
                    MaxGrade = 0.34,
                    StepAllowance = Ft(50),
                    StackTolerance = Ft(100)
                };

                replaced = jobs.Sum(j => ShapeWriter.DeleteEarlier(doc, KeyOf(j.Chain)));
                ElementId material = ShapeWriter.GetOrCreateMaterial(doc);

                for (int i = 0; i < jobs.Count; i++)
                {
                    (PathChain chain, string label, PlanMesh mesh) = jobs[i];
                    string task = label + " (" + (i + 1) + " of " + jobs.Count + "): finding floors";
                    var candidates = new List<IReadOnlyList<double>>(mesh.Vertices.Count);
                    foreach (Vec2 vertex in mesh.Vertices)
                    {
                        candidates.Add(sampler.Sample(vertex));
                        progress.Step(task);
                        if (progress.Cancelled)
                        {
                            break;
                        }
                    }
                    if (progress.Cancelled)
                    {
                        cancelled = true;
                        break;
                    }
                    progress.Update(label + " (" + (i + 1) + " of " + jobs.Count + "): building the solid");
                    HeightResult heights = HeightResolver.Resolve(mesh, candidates, heightOptions);
                    if (!heights.Found)
                    {
                        string text = label + ": no floor or ramp found within 1.5 m of level " + startLevel.Name + " under it. Not created.";
                        problems.Add(text);
                        report.AppendLine(text);
                        continue;
                    }

                    List<(Vec3 A, Vec3 B, Vec3 C)> triangles = SolidMesher.Build(mesh, heights.Z, height);
                    bool envelope = chain.Kind == ChainKind.Envelope;
                    string comment = "Swept path " + (envelope ? "envelope" : "centreline") +
                                     " | H " + model.HeightMm + " mm" + (envelope ? string.Empty : " | W " + model.WidthMm + " mm") +
                                     " | Level " + startLevel.Name + " | " + cadName + " | Layer " + layer;
                    ShapeWriter.Outcome? outcome = ShapeWriter.Create(doc, triangles, material, KeyOf(chain) + "|0",
                        "Swept Path - " + label, comment, out string? buildError);
                    if (outcome == null)
                    {
                        string text = label + ": Revit could not build the shape (" + buildError + "). Not created." +
                                      (chain.Note != null ? " " + chain.Note + "." : string.Empty);
                        problems.Add(text);
                        report.AppendLine(text + "  [" + mesh.Vertices.Count + " points, " + triangles.Count + " triangles]");
                        WriteReport(report.ToString());
                        continue;
                    }
                    created.Add(outcome.Shape.Id);

                    double filledShare = heights.FilledCount / (double)mesh.Vertices.Count;
                    double minZ = heights.Z.Min(), maxZ = heights.Z.Max();
                    report.AppendLine(label + ": " + mesh.Vertices.Count + " points, floor from " +
                                      Mm(minZ - startLevel.ProjectElevation) + " to " + Mm(maxZ - startLevel.ProjectElevation) +
                                      " mm relative to " + startLevel.Name + (outcome.IsSolid ? ", solid" : ", mesh only") +
                                      (heights.FilledCount > 0 ? ", " + heights.FilledCount + " points without floor" : string.Empty));
                    if (heights.FilledCount > 0)
                    {
                        problems.Add(label + ": no floor under " + (filledShare * 100).ToString("0.#", CultureInfo.InvariantCulture) +
                                     "% of it (opening, edge of slab, or a floor not loaded). Height carried across there.");
                    }
                    if (!outcome.IsSolid)
                    {
                        problems.Add(label + ": created as a mesh, not a closed solid (the outline may cross itself).");
                    }
                    WriteReport(report.ToString());
                }

                doc.Delete(view.Id);
                if (sampler.UnreadableFaces > 0)
                {
                    report.AppendLine("Faces that could not be checked for direction: " + sampler.UnreadableFaces);
                }

                if (created.Count == 0 || cancelled)
                {
                    transaction.RollBack();
                }
                else
                {
                    transaction.Commit();
                }
              }
              catch (Exception ex)
              {
                if (transaction.HasStarted() && !transaction.HasEnded())
                {
                    transaction.RollBack();
                }
                progress.Close();
                report.AppendLine();
                report.AppendLine("FAILED: " + ex);
                WriteReport(report.ToString());
                var failed = new TaskDialog(PluginInfo.ProductName)
                {
                    MainInstruction = "The swept path could not be created",
                    MainContent = ex.Message + "\n\nNothing was changed in the model.",
                    FooterText = "Details: " + PluginInfo.LastRunReport,
                    MainIcon = TaskDialogIcon.TaskDialogIconWarning
                };
                failed.Show();
                return Result.Cancelled;
              }
            }
            progress.Close();

            if (cancelled)
            {
                report.AppendLine("Cancelled by the user; nothing was changed.");
                WriteReport(report.ToString());
                Show("Cancelled. Nothing was changed in the model.");
                return Result.Cancelled;
            }
            WriteReport(report.ToString());
            if (created.Count > 0)
            {
                uidoc.Selection.SetElementIds(created);
            }

            var summary = new TaskDialog(PluginInfo.ProductName)
            {
                MainInstruction = created.Count == 0
                    ? "No solids were created"
                    : created.Count + (created.Count == 1 ? " solid" : " solids") + " created" +
                      (replaced > 0 ? " (" + replaced + " earlier replaced)" : string.Empty),
                MainContent = problems.Count == 0
                    ? "Layer " + layer + " from level " + startLevel.Name + ". The new solids are selected."
                    : string.Join("\n\n", problems),
                FooterText = "Report: " + PluginInfo.LastRunReport,
                MainIcon = problems.Count == 0 ? TaskDialogIcon.TaskDialogIconNone : TaskDialogIcon.TaskDialogIconWarning
            };
            summary.Show();
            return created.Count > 0 ? Result.Succeeded : Result.Cancelled;
        }

        private static int CountEarlier(Document doc, string sourceKey) =>
            new FilteredElementCollector(doc)
                .OfClass(typeof(DirectShape))
                .Cast<DirectShape>()
                .Count(d => d.ApplicationId == ShapeWriter.ApplicationId &&
                            d.ApplicationDataId != null &&
                            d.ApplicationDataId.StartsWith(sourceKey + "|", StringComparison.Ordinal));

        private static void AddNotes(InputModel model, List<PathChain> envelopes, List<PathChain> centrelines, ChainResult chains)
        {
            for (int i = 0; i < envelopes.Count; i++)
            {
                if (envelopes[i].Note != null)
                {
                    model.Notes.Add("Envelope " + (i + 1) + ": " + envelopes[i].Note);
                }
            }
            for (int i = 0; i < centrelines.Count; i++)
            {
                if (centrelines[i].Note != null)
                {
                    model.Notes.Add("Centreline " + (i + 1) + ": " + centrelines[i].Note + " (gap " + Mm(centrelines[i].EndGap) + " mm)");
                }
            }
            if (chains.Junctions > 0)
            {
                model.Notes.Add(chains.Junctions + " point(s) where three or more picked lines meet; joined to the nearest.");
            }
        }

        private static void WriteReport(string text) => WriteFile(PluginInfo.LastRunReport, text);

        private static void WriteFile(string path, string text)
        {
            try
            {
                Directory.CreateDirectory(PluginInfo.SettingsFolder);
                File.WriteAllText(path, text);
            }
            catch (IOException)
            {
                // report is optional
            }
            catch (UnauthorizedAccessException)
            {
                // report is optional
            }
        }

        private static void Show(string text) => TaskDialog.Show(PluginInfo.ProductName, text);
    }
}
