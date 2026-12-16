using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Pnyx.SweptPath.UI
{
    public partial class AboutWindow : Window
    {
        private readonly string _revitVersion;

        internal AboutWindow(string revitVersion)
        {
            InitializeComponent();
            _revitVersion = revitVersion;
            Logo.Source = Icons.SweptPath(96);
            VersionText.Text = PluginInfo.Version;
            BuiltText.Text = PluginInfo.BuildDate ?? "unknown";
            HostText.Text = "Revit " + revitVersion + "  ·  " + Environment.Version;
            FolderText.Text = PluginInfo.InstallFolder;
            EmailRun.Text = PluginInfo.SupportEmail;
        }

        private string Diagnostics =>
            $"{PluginInfo.ProductName} {PluginInfo.Version} (built {PluginInfo.BuildDate})\r\n" +
            $"Revit {_revitVersion}, .NET {Environment.Version}, {Environment.OSVersion}\r\n" +
            $"Installed in: {PluginInfo.InstallFolder}\r\n" +
            $"Last report: {PluginInfo.LastRunReport}";

        private void OnEmail(object sender, RoutedEventArgs e) =>
            Open("mailto:" + PluginInfo.SupportEmail + "?subject=" + Uri.EscapeDataString(PluginInfo.ProductName + " " + PluginInfo.Version) +
                 "&body=" + Uri.EscapeDataString(Diagnostics + "\r\n\r\n"));

        private void OnCopyDiagnostics(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(Diagnostics);
                CopiedText.Visibility = Visibility.Visible;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                CopiedText.Text = "The clipboard is busy; please try again.";
                CopiedText.Visibility = Visibility.Visible;
            }
        }

        private void OnOpenReports(object sender, RoutedEventArgs e)
        {
            string folder = Path.GetDirectoryName(PluginInfo.LastRunReport)!;
            Directory.CreateDirectory(folder);
            Open(folder);
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();

        private static void Open(string target)
        {
            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open " + target + ":\n" + ex.Message, PluginInfo.ProductName);
            }
        }
    }
}
