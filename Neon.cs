//------------------------------------------------------------------------------
// Retro vector look: glowing neon strokes on black, and the fonts used for it.
//------------------------------------------------------------------------------

namespace Microsoft.Samples.Kinect.DiscreteGestureBasics
{
    using System;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;

    internal static class Neon
    {
        /// <summary>
        /// Headings and labels: Orbitron (SIL OFL, see Fonts/OFL-Orbitron.txt)
        /// </summary>
        public static readonly Typeface Heading = new Typeface(
            new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Orbitron"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        /// <summary>
        /// Body text: Share Tech Mono (SIL OFL, see Fonts/OFL-ShareTechMono.txt)
        /// </summary>
        public static readonly Typeface Body = new Typeface(
            new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Share Tech Mono"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        /// <summary>
        /// Colors of the bodies (wire frames), by body index; the players' colors are taken from these
        /// </summary>
        public static readonly Color[] BodyColors =
        {
            Color.FromRgb(0, 229, 255),    // cyan
            Color.FromRgb(255, 43, 214),   // magenta
            Color.FromRgb(255, 230, 0),    // yellow
            Color.FromRgb(57, 255, 20),    // green
            Color.FromRgb(255, 140, 0),    // orange
            Color.FromRgb(185, 103, 255),  // violet
        };

        public static readonly Color Green = Color.FromRgb(57, 255, 20);
        public static readonly Color White = Color.FromRgb(235, 245, 255);
        public static readonly Color Idle = Color.FromRgb(110, 120, 130);

        public static Color WithAlpha(Color c, byte alpha)
        {
            return Color.FromArgb(alpha, c.R, c.G, c.B);
        }

        public static Brush Brush(Color c, byte alpha = 255)
        {
            var b = new SolidColorBrush(WithAlpha(c, alpha));
            b.Freeze();
            return b;
        }

        public static Pen Pen(Color c, double width, byte alpha = 255, DashStyle dash = null)
        {
            var p = new Pen(Brush(c, alpha), width)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            if (dash != null)
                p.DashStyle = dash;
            p.Freeze();
            return p;
        }

        /// <summary>
        /// Draws a geometry as a glowing line: two wide, faint strokes and a thin bright core
        /// </summary>
        public static void Stroke(DrawingContext dc, Geometry g, Color c, double width, DashStyle dash = null)
        {
            dc.DrawGeometry(null, Pen(c, width * 5, 28, dash), g);
            dc.DrawGeometry(null, Pen(c, width * 2.5, 70, dash), g);
            dc.DrawGeometry(null, Pen(c, width, 255, dash), g);
        }

        public static void Line(DrawingContext dc, Point a, Point b, Color c, double width)
        {
            var g = new LineGeometry(a, b);
            g.Freeze();
            Stroke(dc, g, c, width);
        }

        public static void Rectangle(DrawingContext dc, Rect r, Color c, double width, DashStyle dash = null)
        {
            var g = new RectangleGeometry(r);
            g.Freeze();
            Stroke(dc, g, c, width, dash);
        }

        public static void Circle(DrawingContext dc, Point center, double radius, Color c, double width)
        {
            var g = new EllipseGeometry(center, radius, radius);
            g.Freeze();
            Stroke(dc, g, c, width);
        }

        /// <summary>
        /// Creates text in one of the retro fonts
        /// </summary>
        public static FormattedText Text(string text, Typeface face, double size, Color c, double maxWidth, TextAlignment align = TextAlignment.Left)
        {
            var brush = new SolidColorBrush(c);   // keeps the alpha of c
            brush.Freeze();
            var t = new FormattedText(text, CultureInfo.GetCultureInfo("de-DE"), FlowDirection.LeftToRight, face, size, brush, 1.0);
            t.MaxTextWidth = Math.Max(1, maxWidth);
            t.TextAlignment = align;
            return t;
        }

        /// <summary>
        /// Draws text with a soft glow around the glyphs
        /// </summary>
        public static void DrawText(DrawingContext dc, FormattedText t, Point origin, Color c, bool glow = true)
        {
            if (glow)
            {
                Geometry g = t.BuildGeometry(origin);
                g.Freeze();
                dc.DrawGeometry(null, Pen(c, 1.4, 45), g);
            }

            dc.DrawText(t, origin);
        }
    }
}
