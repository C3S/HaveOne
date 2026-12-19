// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Retro vector look: glowing neon strokes on black, and the fonts used for it.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Imaging;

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

        /// <param name="part">0 = a, 1 = b</param>
        public static Color Mix(Color a, Color b, double part)
        {
            Func<byte, byte, byte> mix = (x, y) => (byte)Math.Round(x + (y - x) * part);
            return Color.FromArgb(mix(a.A, b.A), mix(a.R, b.R), mix(a.G, b.G), mix(a.B, b.B));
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

        // ---------------------------------------------------------------------
        // Text. Laying out text and above all building the outlines of its letters for the glow
        // is expensive: done for every text in every frame, it took most of the time between
        // two frames of the sensor, and drawing the outlines kept WPF's render thread busy. So
        // everything is kept and only made once per text, the glow as a bitmap.
        // ---------------------------------------------------------------------

        private const int MaxKeptTexts = 400;   // texts with changing numbers or colors pile up
        private const int MaxKeptGlows = 150;

        private static readonly Dictionary<Tuple<NeonText.Shape, Color>, NeonText> texts = new Dictionary<Tuple<NeonText.Shape, Color>, NeonText>();
        private static readonly Dictionary<Tuple<NeonText.Shape, Color>, ImageDrawing> glows = new Dictionary<Tuple<NeonText.Shape, Color>, ImageDrawing>();

        /// <summary>
        /// Text in one of the retro fonts
        /// </summary>
        /// <param name="maxHeight">a longer text is cut off with an ellipsis; 0 = no limit</param>
        public static NeonText Text(string text, Typeface face, double size, Color c, double maxWidth, TextAlignment align = TextAlignment.Left,
                                    double maxHeight = 0, TextTrimming trimming = TextTrimming.CharacterEllipsis)
        {
            var shape = new NeonText.Shape
            {
                Text = text, Face = face, Size = size, MaxWidth = Math.Max(1, maxWidth), Align = align, MaxHeight = maxHeight, Trimming = trimming
            };
            Tuple<NeonText.Shape, Color> key = Tuple.Create(shape, c);
            NeonText result;
            if (!texts.TryGetValue(key, out result))
            {
                if (texts.Count >= MaxKeptTexts)
                    texts.Clear();

                // German and English (see Lang): both parts, faded into each other when drawn
                result = Lang.IsPair(text)
                    ? new NeonText(shape, Text(Lang.German(text), face, size, c, maxWidth, align, maxHeight, trimming),
                                   Text(Lang.English(text), face, size, c, maxWidth, align, maxHeight, trimming), Lang.IsSlow(text))
                    : new NeonText(shape, c);
                texts[key] = result;
            }

            return result;
        }

        /// <summary>
        /// Draws text with a soft glow around the glyphs
        /// </summary>
        public static void DrawText(DrawingContext dc, NeonText t, Point origin, Color c, bool glow = true)
        {
            if (t.German != null)
            {
                double english = Lang.EnglishPart(t.IsSlow);
                if (english < 1)
                    DrawPart(dc, t.German, origin, c, glow, 1 - english);
                if (english > 0)
                    DrawPart(dc, t.English, origin, c, glow, english);
                return;
            }

            var move = new TranslateTransform(origin.X, origin.Y);
            move.Freeze();
            dc.PushTransform(move);
            if (glow)
            {
                Tuple<NeonText.Shape, Color> key = Tuple.Create(t.Key, c);
                ImageDrawing image;
                if (!glows.TryGetValue(key, out image))
                {
                    if (glows.Count >= MaxKeptGlows)
                        glows.Clear();
                    image = t.BuildGlow(Pen(c, 1.4, 45));
                    glows[key] = image;
                }

                dc.DrawDrawing(image);
            }

            dc.DrawDrawing(t.Glyphs);
            dc.Pop();
        }

        private static void DrawPart(DrawingContext dc, NeonText part, Point origin, Color c, bool glow, double opacity)
        {
            if (opacity < 1)
                dc.PushOpacity(opacity);
            DrawText(dc, part, origin, c, glow);
            if (opacity < 1)
                dc.Pop();
        }
    }

    /// <summary>
    /// A text that has been laid out, see Neon.Text
    /// </summary>
    internal sealed class NeonText
    {
        /// <summary>
        /// Everything that determines a text except the color
        /// </summary>
        internal struct Shape : IEquatable<Shape>
        {
            public string Text;
            public Typeface Face;
            public double Size, MaxWidth, MaxHeight;
            public TextAlignment Align;
            public TextTrimming Trimming;

            public bool Equals(Shape other)
            {
                return this.Text == other.Text && ReferenceEquals(this.Face, other.Face) && this.Size == other.Size && this.MaxWidth == other.MaxWidth
                    && this.MaxHeight == other.MaxHeight && this.Align == other.Align && this.Trimming == other.Trimming;
            }

            public override bool Equals(object other)
            {
                return other is Shape && this.Equals((Shape)other);
            }

            public override int GetHashCode()
            {
                return this.Text.GetHashCode() ^ this.Size.GetHashCode() ^ (this.MaxWidth.GetHashCode() * 31);
            }
        }

        private readonly FormattedText text;

        public NeonText(Shape shape, Color c)
        {
            this.Key = shape;
            var brush = new SolidColorBrush(c);   // keeps the alpha of c
            brush.Freeze();
            this.text = new FormattedText(shape.Text, CultureInfo.GetCultureInfo("de-DE"), FlowDirection.LeftToRight, shape.Face, shape.Size, brush, 1.0);
            this.text.MaxTextWidth = shape.MaxWidth;
            this.text.TextAlignment = shape.Align;
            if (shape.MaxHeight > 0)
            {
                this.text.MaxTextHeight = shape.MaxHeight;
                this.text.Trimming = shape.Trimming;
            }

            this.Height = this.text.Height;
            var glyphs = new DrawingGroup();
            using (DrawingContext dc = glyphs.Open())
                dc.DrawText(this.text, new Point());
            glyphs.Freeze();
            this.Glyphs = glyphs;
        }

        /// <summary>
        /// A text in German and English, see Lang; as high as the higher of the two
        /// </summary>
        public NeonText(Shape shape, NeonText german, NeonText english, bool slow)
        {
            this.Key = shape;
            this.German = german;
            this.English = english;
            this.IsSlow = slow;
            this.Height = Math.Max(german.Height, english.Height);
        }

        /// <summary> Both parts of a text in German and English, null for other texts </summary>
        public NeonText German { get; private set; }

        public NeonText English { get; private set; }

        public bool IsSlow { get; private set; }

        public Shape Key { get; private set; }

        public double Height { get; private set; }

        /// <summary>
        /// The finished text with its upper left corner at 0, 0
        /// </summary>
        public Drawing Glyphs { get; private set; }

        /// <summary>
        /// Picture of the outlines of the letters, to be drawn behind the text
        /// </summary>
        public ImageDrawing BuildGlow(Pen pen)
        {
            if (this.text == null)
                throw new InvalidOperationException("a text in two languages has a glow for each of them");

            const double PixelsPerUnit = 3;   // the scene is 424 units high; faint and soft, so enough for large screens, too
            var result = new ImageDrawing();
            Geometry outline = this.text.BuildGeometry(new Point());
            Rect bounds = outline.Bounds;
            if (!bounds.IsEmpty)
            {
                bounds.Inflate(pen.Thickness, pen.Thickness);
                int w = (int)Math.Ceiling(bounds.Width * PixelsPerUnit), h = (int)Math.Ceiling(bounds.Height * PixelsPerUnit);
                var visual = new DrawingVisual();
                using (DrawingContext dc = visual.RenderOpen())
                {
                    dc.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
                    dc.DrawGeometry(null, pen, outline);
                    dc.Pop();
                }

                var bitmap = new RenderTargetBitmap(w, h, 96 * PixelsPerUnit, 96 * PixelsPerUnit, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                bitmap.Freeze();
                result.ImageSource = bitmap;
                result.Rect = new Rect(bounds.X, bounds.Y, w / PixelsPerUnit, h / PixelsPerUnit);
            }

            result.Freeze();
            return result;
        }
    }
}
