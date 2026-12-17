using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;

namespace Pnyx.SweptPath.UI
{
    /// <summary>A level offered in the dropdown.</summary>
    internal sealed class LevelChoice
    {
        public LevelChoice(long id, string name, double elevationMm)
        {
            Id = id;
            Name = name;
            Label = name + "   (" + elevationMm.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " mm)";
        }

        public long Id { get; }
        public string Name { get; }
        public string Label { get; }
    }

    /// <summary>What the dialog shows and what the user chose.</summary>
    internal sealed class InputModel
    {
        public string CadName { get; set; } = string.Empty;
        public string Layer { get; set; } = string.Empty;
        public int Envelopes { get; set; }
        public int Centrelines { get; set; }
        public int Ignored { get; set; }
        public List<string> Notes { get; } = new List<string>();
        public int EarlierSolids { get; set; }
        public List<LevelChoice> Levels { get; } = new List<LevelChoice>();
        public long? DetectedLevelId { get; set; }

        public long LevelId { get; set; }
        public double HeightMm { get; set; }
        public double WidthMm { get; set; }
        public double SpacingMm { get; set; }
    }

    /// <summary>Last values typed, kept in %APPDATA%\Pnyx\SweptPath2Dto3D\settings.txt as Key=value lines.</summary>
    internal static class UserSettings
    {
        private static readonly string FilePath = Path.Combine(PluginInfo.SettingsFolder, "settings.txt");

        public static void Load(InputModel model)
        {
            model.HeightMm = 2100;
            model.WidthMm = 2500;
            model.SpacingMm = 300;
            try
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0 || !double.TryParse(line.Substring(eq + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value <= 0)
                    {
                        continue;
                    }
                    switch (line.Substring(0, eq).Trim())
                    {
                        case "HeightMm": model.HeightMm = value; break;
                        case "WidthMm": model.WidthMm = value; break;
                        case "SpacingMm": model.SpacingMm = value; break;
                    }
                }
            }
            catch (IOException)
            {
                // defaults stay
            }
            catch (UnauthorizedAccessException)
            {
                // defaults stay
            }
        }

        public static void Save(InputModel model)
        {
            try
            {
                Directory.CreateDirectory(PluginInfo.SettingsFolder);
                File.WriteAllLines(FilePath, new[]
                {
                    "HeightMm=" + model.HeightMm.ToString(CultureInfo.InvariantCulture),
                    "WidthMm=" + model.WidthMm.ToString(CultureInfo.InvariantCulture),
                    "SpacingMm=" + model.SpacingMm.ToString(CultureInfo.InvariantCulture)
                });
            }
            catch (IOException)
            {
                // not remembered this time
            }
            catch (UnauthorizedAccessException)
            {
                // not remembered this time
            }
        }
    }

    public partial class InputWindow : Window
    {
        private readonly InputModel _model;

        internal InputWindow(InputModel model)
        {
            InitializeComponent();
            _model = model;
            Logo.Source = Icons.SweptPath(80);
            SourceText.Text = "DWG: " + model.CadName + "\nLayer: " + model.Layer;

            var counts = new List<string>();
            counts.Add(Count(model.Envelopes, "outline (closed line)", "outlines (closed lines)"));
            counts.Add(Count(model.Centrelines, "centreline (open line)", "centrelines (open lines)"));
            if (model.Ignored > 0)
            {
                counts.Add(Count(model.Ignored, "line too small, left out", "lines too small, left out"));
            }
            CountsText.Text = string.Join("\n", counts);
            if (model.Notes.Count > 0)
            {
                NotesText.Text = string.Join("\n", model.Notes.Select(n => "• " + n));
                NotesText.Visibility = Visibility.Visible;
            }

            LevelBox.ItemsSource = model.Levels;
            LevelChoice? detected = model.Levels.FirstOrDefault(l => l.Id == model.DetectedLevelId);
            if (detected != null)
            {
                LevelBox.SelectedItem = detected;
                LevelHint.Text = "Detected from the DWG link: " + detected.Name + ". Change it if this is not the level the swept path starts on.";
            }
            else
            {
                LevelHint.Text = "The DWG link has no level. Choose the level the swept path starts on.";
            }

            HeightBox.Text = Format(model.HeightMm);
            WidthBox.Text = Format(model.WidthMm);
            SpacingBox.Text = Format(model.SpacingMm);
            bool needsWidth = model.Centrelines > 0;
            WidthLabel.Visibility = WidthBox.Visibility = WidthUnit.Visibility = needsWidth ? Visibility.Visible : Visibility.Collapsed;

            if (model.EarlierSolids > 0)
            {
                ReplaceText.Text = Count(model.EarlierSolids, "swept path", "swept paths") + " made earlier from these lines will be replaced.";
                ReplaceText.Visibility = Visibility.Visible;
            }
        }

        private static string Count(int n, string one, string many) => n + " " + (n == 1 ? one : many);

        private static string Format(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

        private void OnCreate(object sender, RoutedEventArgs e)
        {
            var errors = new List<string>();
            if (!(LevelBox.SelectedItem is LevelChoice level))
            {
                errors.Add("Choose a level.");
                level = null!;
            }
            double height = Read(HeightBox.Text, "Vehicle height", 100, 20000, errors);
            double width = _model.Centrelines > 0 ? Read(WidthBox.Text, "Path width", 100, 50000, errors) : _model.WidthMm;
            double spacing = Read(SpacingBox.Text, "Point spacing", 100, 2000, errors);
            if (errors.Count > 0)
            {
                ErrorText.Text = string.Join("\n", errors);
                ErrorText.Visibility = Visibility.Visible;
                return;
            }
            _model.LevelId = level.Id;
            _model.HeightMm = height;
            _model.WidthMm = width;
            _model.SpacingMm = spacing;
            UserSettings.Save(_model);
            DialogResult = true;
        }

        private static double Read(string text, string label, double min, double max, List<string> errors)
        {
            if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) &&
                !double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value))
            {
                errors.Add(label + ": enter a number in millimetres.");
                return 0;
            }
            if (value < min || value > max)
            {
                errors.Add(label + ": enter a value from " + min + " to " + max + " mm.");
            }
            return value;
        }
    }
}
