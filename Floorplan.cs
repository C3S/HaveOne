// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Signpost: a small floor plan of the habitat with the place of an assembly and the place
// of HaveOne ("you are here"). Drawn in layers from Floorplan.xml: the areas of the
// habitat, the furniture of any assembly on top, and the marker of the own place, so one
// plan can show more than one assembly.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;
    using System.Xml.Linq;

    internal sealed class Floorplan
    {
        private const double LegendSize = 6;
        private const double LabelSize = 4.2;     // names of the areas
        private const long PulseMs = 1600;        // ring around the own place

        /// <summary>
        /// Color of the own place; unlike all player colors, see Neon.BodyColors and SimulatedPlayer.BodyColor
        /// </summary>
        private static readonly Color HereColor = Color.FromRgb(255, 60, 60);

        private readonly Geometry areas;
        private readonly Dictionary<Point, string> labels = new Dictionary<Point, string>();
        private readonly Dictionary<string, Geometry> assemblies = new Dictionary<string, Geometry>();
        private readonly Point here;

        private Floorplan(XElement root)
        {
            var group = new GeometryGroup();
            foreach (XElement area in root.Elements("area"))
            {
                group.Children.Add(Polygon(area));
                if (area.Attribute("label") != null)
                    this.labels[Points(area, "at")[0]] = Lang.Pair((string)area.Attribute("label"), (string)area.Attribute("label-en"));
            }

            group.Freeze();
            this.areas = group;

            foreach (XElement assembly in root.Elements("assembly"))
            {
                var furniture = new GeometryGroup { FillRule = FillRule.Nonzero };
                foreach (XElement e in assembly.Elements("polygon"))
                    furniture.Children.Add(Polygon(e));
                foreach (XElement e in assembly.Elements("circle"))
                    furniture.Children.Add(new EllipseGeometry(Position(e), (double)e.Attribute("r"), (double)e.Attribute("r")));
                furniture.Freeze();
                this.assemblies[(string)assembly.Attribute("id")] = furniture;
            }

            this.here = Position(root.Element("here"));
        }

        /// <summary>
        /// Reads Floorplan.xml from the application resources
        /// </summary>
        public static Floorplan Load()
        {
            using (var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Floorplan.xml")).Stream)
                return new Floorplan(XDocument.Load(stream).Root);
        }

        /// <summary>
        /// Ring around the own place: 0 = small and bright, towards 1 = large and faint
        /// </summary>
        public static double Pulse(long nowMs)
        {
            return (nowMs % PulseMs) / (double)PulseMs;
        }

        /// <summary>
        /// Whether the place of this assembly is known
        /// </summary>
        public bool Shows(HabitatAssembly team)
        {
            return this.assemblies.ContainsKey(team.Id);
        }

        /// <summary>
        /// Draws the plan as large as it fits into a rectangle, in the middle of it
        /// </summary>
        /// <param name="color">color of the assembly</param>
        public void Draw(DrawingContext dc, Rect rect, HabitatAssembly team, Color color, long nowMs)
        {
            Rect bounds = this.areas.Bounds;
            double scale = Math.Min(rect.Width / bounds.Width, rect.Height / bounds.Height);   // screen units per meter
            double left = rect.X + (rect.Width - bounds.Width * scale) / 2;
            double top = rect.Y + (rect.Height - bounds.Height * scale) / 2;
            double bottom = top + bounds.Height * scale;

            var toScreen = new MatrixTransform(scale, 0, 0, scale, left - bounds.X * scale, top - bounds.Y * scale);
            toScreen.Freeze();

            // lines have the same width on the screen at any scale
            dc.PushTransform(toScreen);
            dc.DrawGeometry(Neon.Brush(Neon.White, 26), Neon.Pen(Neon.White, 0.6 / scale, 120), this.areas);
            Geometry furniture = this.assemblies[team.Id];
            dc.DrawGeometry(null, Neon.Pen(color, 4 / scale, 60), furniture);
            dc.DrawGeometry(Neon.Brush(color, 110), Neon.Pen(color, 0.6 / scale), furniture);   // darker inside, so the names stay readable
            dc.Pop();

            foreach (var label in this.labels)
            {
                const double LabelWidth = 40;
                Color grey = Neon.WithAlpha(Neon.White, 215);
                var text = Neon.Text(label.Value, Neon.Body, LabelSize, grey, LabelWidth, TextAlignment.Center);
                Point middle = toScreen.Transform(label.Key);
                Neon.DrawText(dc, text, new Point(middle.X - LabelWidth / 2, middle.Y - text.Height / 2), grey, false);
            }

            Point p = toScreen.Transform(this.here);
            double pulse = Pulse(nowMs);
            dc.DrawEllipse(null, Neon.Pen(HereColor, 1, (byte)(230 * (1 - pulse))), p, 2 + 6 * pulse, 2 + 6 * pulse);
            dc.DrawEllipse(Neon.Brush(HereColor), null, p, 2.2, 2.2);

            // legend in the lower left corner, where the plan is empty
            const double TextLeft = 8;
            double width = bounds.Width * scale * 0.6 - TextLeft;
            var name = Neon.Text(team.ShortName.ToUpperInvariant(), Neon.Heading, LegendSize, color, width, TextAlignment.Left, LegendSize * 1.5);
            double y = bottom - name.Height;
            Neon.DrawText(dc, name, new Point(left + TextLeft, y), color, false);
            dc.DrawRectangle(Neon.Brush(color), null, new Rect(left + 1, y + name.Height / 2 - 2, 4, 4));

            var own = Neon.Text(Lang.Pair("DU BIST HIER", "YOU ARE HERE"), Neon.Heading, LegendSize, HereColor, width);
            y -= own.Height;
            Neon.DrawText(dc, own, new Point(left + TextLeft, y), HereColor, false);
            dc.DrawEllipse(Neon.Brush(HereColor), null, new Point(left + 3, y + own.Height / 2), 2.2, 2.2);
        }

        private static Point Position(XElement e)
        {
            return new Point((double)e.Attribute("x"), (double)e.Attribute("y"));
        }

        private static Geometry Polygon(XElement e)
        {
            List<Point> points = Points(e, "points");
            var figure = new PathFigure(points[0], new[] { new PolyLineSegment(points.GetRange(1, points.Count - 1), true) }, true);
            return new PathGeometry(new[] { figure });
        }

        private static List<Point> Points(XElement e, string attribute)
        {
            var points = new List<Point>();
            foreach (string pair in ((string)e.Attribute(attribute)).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] xy = pair.Split(',');
                points.Add(new Point(double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture)));
            }

            return points;
        }
    }
}
