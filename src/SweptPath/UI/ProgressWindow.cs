using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pnyx.SweptPath.UI
{
    /// <summary>
    /// Small progress window with a Cancel button, shown while the floors are sampled. The work runs on Revit's
    /// thread, so the window is refreshed by letting WPF process pending messages at each update.
    /// </summary>
    internal sealed class ProgressWindow : Window
    {
        private readonly TextBlock _title = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        private readonly ProgressBar _bar = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1 };
        private readonly TextBlock _detail = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0x5F, 0x6B, 0x7A)), Margin = new Thickness(0, 6, 0, 0) };
        private readonly Stopwatch _sinceRefresh = Stopwatch.StartNew();
        private readonly Stopwatch _total = Stopwatch.StartNew();

        public ProgressWindow(IntPtr owner, int totalSamples)
        {
            TotalSamples = Math.Max(1, totalSamples);
            Title = PluginInfo.ProductName;
            Width = 440;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            var cancel = new Button { Content = "Cancel", Width = 90, Height = 26, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            cancel.Click += (s, e) =>
            {
                Cancelled = true;
                _detail.Text = "Cancelling…";
            };
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(_title);
            panel.Children.Add(_bar);
            panel.Children.Add(_detail);
            panel.Children.Add(cancel);
            Content = panel;
            Closing += (s, e) => Cancelled = true;
            new WindowInteropHelper(this).Owner = owner;
        }

        public int TotalSamples { get; }
        public int DoneSamples { get; private set; }
        public bool Cancelled { get; private set; }

        /// <summary>Counts one floor sample; refreshes the window a few times a second.</summary>
        public void Step(string task)
        {
            DoneSamples++;
            if (_sinceRefresh.ElapsedMilliseconds < 200 && DoneSamples < TotalSamples)
            {
                return;
            }
            _sinceRefresh.Restart();
            Update(task);
        }

        public void Update(string task)
        {
            _title.Text = task;
            double share = (double)DoneSamples / TotalSamples;
            _bar.Value = share;
            if (!Cancelled)
            {
                string text = DoneSamples.ToString("N0") + " of " + TotalSamples.ToString("N0") + " floor samples";
                if (DoneSamples > 200 && share < 1)
                {
                    double left = _total.Elapsed.TotalSeconds / share * (1 - share);
                    text += "  ·  about " + (left < 90 ? Math.Ceiling(left) + " s" : Math.Ceiling(left / 60) + " min") + " left";
                }
                _detail.Text = text;
            }
            Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
        }
    }
}
