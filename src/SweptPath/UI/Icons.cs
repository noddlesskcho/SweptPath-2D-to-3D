using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pnyx.SweptPath.UI
{
    /// <summary>Icons drawn at runtime, so no image files need to ship with the add-in.</summary>
    internal static class Icons
    {
        private static readonly Color Orange = Color.FromRgb(0xE8, 0x6A, 0x00);

        /// <summary>Orange tile with a white curved path band and its centreline.</summary>
        public static ImageSource SweptPath(int size) => Render(size, dc =>
        {
            double r = size * 0.18;
            dc.DrawRoundedRectangle(new SolidColorBrush(Orange), null, new Rect(0, 0, size, size), r, r);
            var path = new StreamGeometry();
            using (StreamGeometryContext g = path.Open())
            {
                g.BeginFigure(new Point(size * 0.18, size * 0.95), false, false);
                g.BezierTo(new Point(size * 0.18, size * 0.40), new Point(size * 0.45, size * 0.22), new Point(size * 0.98, size * 0.22), true, false);
            }
            path.Freeze();
            dc.DrawGeometry(null, new Pen(Brushes.White, size * 0.30), path);
            var centre = new Pen(new SolidColorBrush(Orange), System.Math.Max(1, size * 0.06))
            {
                DashStyle = new DashStyle(new double[] { 2, 1.5 }, 0)
            };
            dc.DrawGeometry(null, centre, path);
        });

        /// <summary>Grey circle with "i" (About button).</summary>
        public static ImageSource About(int size) => Render(size, dc =>
        {
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x5F, 0x6B, 0x7A)), null, new Point(size / 2.0, size / 2.0), size / 2.0 - 0.5, size / 2.0 - 0.5);
            var text = new FormattedText("i", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                size * 0.66, Brushes.White, 1.0);
            dc.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
        });

        private static ImageSource Render(int size, System.Action<DrawingContext> draw)
        {
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                draw(dc);
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
