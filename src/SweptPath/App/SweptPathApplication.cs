using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;
using Pnyx.SweptPath.UI;

namespace Pnyx.SweptPath
{
    internal static class PluginInfo
    {
        public const string ProductName = "Swept Path 2D to 3D";
        /// <summary>Shared tab for all Pnyx add-ins; each tool adds its own panel.</summary>
        public const string RibbonTabName = "Pnyx Tools";
        public const string RibbonPanelName = "Vehicle";
        public const string SupportEmail = "pynxsg@gmail.com";

        public static readonly string SettingsFolder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pnyx", "SweptPath2Dto3D");
        public static readonly string LastRunReport = Path.Combine(SettingsFolder, "last-run.txt");
        /// <summary>Raw lines read from the picked DWG layer on the last run (mm), for diagnosing a drawing.</summary>
        public static readonly string LastLayerDump = Path.Combine(SettingsFolder, "last-layer.txt");

        /// <summary>InformationalVersion is "1.0.0 build 2026-12-16 18:15+commit".</summary>
        private static string Informational =>
            typeof(PluginInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? typeof(PluginInfo).Assembly.GetName().Version?.ToString()
            ?? "unknown";

        public static string Version
        {
            get
            {
                string text = Informational;
                int build = text.IndexOf(" build ", StringComparison.Ordinal);
                return build > 0 ? text.Substring(0, build) : text;
            }
        }

        public static string? BuildDate
        {
            get
            {
                string text = Informational;
                int build = text.IndexOf(" build ", StringComparison.Ordinal);
                return build > 0 ? text.Substring(build + 7) : null;
            }
        }

        public static string InstallFolder => Path.GetDirectoryName(typeof(PluginInfo).Assembly.Location) ?? string.Empty;
    }

    /// <summary>Revit entry point (FullClassName in the manifest).</summary>
    public sealed class SweptPathApplication : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                RibbonPanel panel = CreatePanel(application);
                string assembly = typeof(SweptPathApplication).Assembly.Location;

                panel.AddItem(new PushButtonData(
                    "PNYX_SweptPath_Create", "Swept Path\n2D to 3D", assembly, typeof(Commands.CreateSweptPathCommand).FullName)
                {
                    ToolTip = "Turn a vehicle swept path drawn in a linked DWG into 3D solids that sit on the floors and ramps " +
                              "and follow their slope.",
                    LongDescription =
                        "Pick one line of the swept path in the linked DWG. Every line on that layer is read: closed outlines " +
                        "become envelopes (you give the vehicle height), open lines become centrelines (you give width and " +
                        "height). Floors and ramps in this model and in loaded Revit links are found automatically, starting " +
                        "from the DWG's level. Running it again on the same layer replaces the earlier solids." +
                        Environment.NewLine + Environment.NewLine + "Version " + PluginInfo.Version +
                        (PluginInfo.BuildDate == null ? string.Empty : " (built " + PluginInfo.BuildDate + ")"),
                    AvailabilityClassName = typeof(Commands.ProjectAvailability).FullName,
                    LargeImage = Icons.SweptPath(32),
                    Image = Icons.SweptPath(16)
                });

                panel.AddItem(new PushButtonData(
                    "PNYX_SweptPath_About", "About", assembly, typeof(Commands.AboutCommand).FullName)
                {
                    ToolTip = "About " + PluginInfo.ProductName + ": version, how to use, and support (" + PluginInfo.SupportEmail + ").",
                    AvailabilityClassName = typeof(Commands.AlwaysAvailable).FullName,
                    LargeImage = Icons.About(32),
                    Image = Icons.About(16)
                });
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show(PluginInfo.ProductName, "The ribbon buttons could not be created: " + ex.Message);
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication application) => Result.Succeeded;

        private static RibbonPanel CreatePanel(UIControlledApplication application)
        {
            try
            {
                application.CreateRibbonTab(PluginInfo.RibbonTabName);
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
                // Tab already exists (created by another Pnyx add-in): reuse it.
            }
            catch (Exception)
            {
                return application.CreateRibbonPanel(PluginInfo.RibbonPanelName); // too many tabs: Add-Ins tab
            }
            foreach (RibbonPanel existing in application.GetRibbonPanels(PluginInfo.RibbonTabName))
            {
                if (existing.Name == PluginInfo.RibbonPanelName)
                {
                    return existing;
                }
            }
            return application.CreateRibbonPanel(PluginInfo.RibbonTabName, PluginInfo.RibbonPanelName);
        }
    }
}
