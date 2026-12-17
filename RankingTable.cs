//------------------------------------------------------------------------------
// The ranking of the teams in the current round, as a table over the whole screen. Shown after
// each match and now and then on the start screen.
//------------------------------------------------------------------------------

namespace Microsoft.Samples.Kinect.DiscreteGestureBasics
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;

    internal static class RankingTable
    {
        private const double Top = 46;            // first row
        private const double Bottom = 34;         // space below the last row
        private const double MaxRowHeight = 24;
        private const double MinRowHeight = 11;   // more teams than fit in at this height are left out

        /// <param name="width">width of the screen (depth space)</param>
        /// <param name="height">height of the screen (depth space)</param>
        /// <param name="standings">the teams to show, the best one first</param>
        /// <param name="round">day of the round</param>
        /// <param name="highlights">colors of teams to point out, by id; may be null</param>
        /// <param name="footer">line of text at the bottom</param>
        public static void Draw(DrawingContext dc, double width, double height, IList<Standing> standings, DateTime round,
                                IDictionary<string, Color> highlights, string footer)
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
            Neon.Rectangle(dc, new Rect(3, 3, width - 6, height - 6), Neon.Green, 1.2);

            string title = "RANGLISTE VOM " + round.ToString("d. MMMM", CultureInfo.GetCultureInfo("de-DE")).ToUpperInvariant();
            var head = Neon.Text(title, Neon.Heading, 14, Neon.Green, width, TextAlignment.Center);
            Neon.DrawText(dc, head, new Point(0, 11), Neon.Green);

            double rowHeight = Math.Max(MinRowHeight, Math.Min(MaxRowHeight, (height - Top - Bottom) / Math.Max(1, standings.Count)));
            int rows = Math.Min(standings.Count, (int)((height - Top - Bottom) / rowHeight + 0.001));
            double size = Math.Min(11, rowHeight * 0.62);

            // columns
            const double RankX = 40, RankWidth = 34, LogoX = 84, NumberWidth = 62;
            double matchesX = width - 40 - NumberWidth, pointsX = matchesX - NumberWidth - 6;
            Color dim = Neon.WithAlpha(Neon.White, 170);
            DrawCell(dc, "PUNKTE", 7, dim, pointsX, Top - 14, NumberWidth, TextAlignment.Right);
            DrawCell(dc, "SPIELE", 7, dim, matchesX, Top - 14, NumberWidth, TextAlignment.Right);

            for (int i = 0; i < rows; i++)
            {
                Standing s = standings[i];
                double y = Top + i * rowHeight;
                Color color;
                bool highlight = highlights != null && highlights.TryGetValue(s.Team.Id, out color);
                color = highlight ? highlights[s.Team.Id] : s.Rank == 1 ? Neon.Green : Neon.White;
                if (highlight)
                    dc.DrawRectangle(Neon.Brush(color, 50), null, new Rect(RankX - 6, y, width - 2 * RankX + 12, rowHeight - 1));

                double logo = rowHeight - 2, nameX = LogoX + logo + 8;
                dc.DrawImage(s.Team.Logo, new Rect(LogoX, y + 0.5, logo, logo));

                CultureInfo ci = CultureInfo.InvariantCulture;
                double textY = y + (rowHeight - 1 - size * 1.25) / 2;
                DrawCell(dc, s.Rank.ToString(ci) + ".", size, color, RankX, textY, RankWidth, TextAlignment.Right);
                DrawCell(dc, s.Team.ShortName.ToUpperInvariant(), size, color, nameX, textY, pointsX - nameX, TextAlignment.Left);
                DrawCell(dc, s.Points.ToString(ci), size, color, pointsX, textY, NumberWidth, TextAlignment.Right);
                DrawCell(dc, s.Matches.ToString(ci), size, Neon.WithAlpha(color, 170), matchesX, textY, NumberWidth, TextAlignment.Right);
            }

            var foot = Neon.Text(footer, Neon.Body, 8, dim, width, TextAlignment.Center);
            Neon.DrawText(dc, foot, new Point(0, height - 26), Neon.White, false);
        }

        private static void DrawCell(DrawingContext dc, string s, double size, Color color, double x, double y, double width, TextAlignment align)
        {
            var text = Neon.Text(s, Neon.Heading, size, color, width, align, size * 1.6);
            Neon.DrawText(dc, text, new Point(x, y), color, false);
        }
    }
}
