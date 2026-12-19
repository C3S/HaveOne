// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// The ranking of the teams in the current round, as a table over the whole screen. Shown after
// each match and now and then on the start screen.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;

    internal static class RankingTable
    {
        /// <summary>
        /// Time in which the table appears on top of what was there before, and disappears again
        /// </summary>
        public const double FadeSeconds = 0.8;

        private const double Top = 46;            // first row
        private const double Bottom = 38;         // space below the last row
        private const double MaxRowHeight = 24;
        private const double MinRowHeight = 11;   // more teams than fit in at this height are left out

        /// <summary>
        /// Opacity of the table while it appears or disappears, starting and stopping softly
        /// </summary>
        /// <param name="part">0 = not there yet, 1 = there</param>
        public static double Opacity(double part)
        {
            part = Math.Max(0, Math.Min(1, part));
            return part * part * (3 - 2 * part);
        }

        /// <param name="width">width of the screen (depth space)</param>
        /// <param name="height">height of the screen (depth space)</param>
        /// <param name="standings">the teams to show, the best one first</param>
        /// <param name="round">day of the round</param>
        /// <param name="highlights">colors of teams to point out, by id; may be null</param>
        /// <param name="isTest">ranking of the matches with simulated players: says so</param>
        /// <param name="footer">line of text at the bottom</param>
        public static void Draw(DrawingContext dc, double width, double height, IList<Standing> standings, DateTime round,
                                IDictionary<string, Color> highlights, bool isTest, string footer)
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
            Color frame = isTest ? SimulatedPlayer.BodyColor : Neon.Green;
            Neon.Rectangle(dc, new Rect(3, 3, width - 6, height - 6), frame, 1.2);

            string title = Lang.Pair((isTest ? "TEST-RANGLISTE VOM " : "RANGLISTE VOM ") + round.ToString("d. MMMM", CultureInfo.GetCultureInfo("de-DE")),
                                     (isTest ? "TEST RANKING OF " : "RANKING OF ") + round.ToString("MMMM d", CultureInfo.GetCultureInfo("en-GB"))).ToUpperInvariant();
            var head = Neon.Text(title, Neon.Heading, 14, frame, width, TextAlignment.Center);
            Neon.DrawText(dc, head, new Point(0, 11), frame);

            double rowHeight = Math.Max(MinRowHeight, Math.Min(MaxRowHeight, (height - Top - Bottom) / Math.Max(1, standings.Count)));
            int rows = Math.Min(standings.Count, (int)((height - Top - Bottom) / rowHeight + 0.001));
            double size = Math.Min(11, rowHeight * 0.62);

            // columns
            const double RankX = 40, RankWidth = 34, LogoX = 84, NumberWidth = 62;
            double matchesX = width - 40 - NumberWidth, pointsX = matchesX - NumberWidth - 6;
            Color dim = Neon.WithAlpha(Neon.White, 170);
            DrawCell(dc, Lang.Pair("PUNKTE", "POINTS"), 7, dim, pointsX, Top - 14, NumberWidth, TextAlignment.Right);
            DrawCell(dc, Lang.Pair("SPIELE", "MATCHES"), 7, dim, matchesX, Top - 14, NumberWidth, TextAlignment.Right);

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

            if (isTest)
            {
                var note = Neon.Text(Lang.Pair("Nur Testspiele mit Bots, sie zählen nicht für das Turnier", "Only test matches with bots, they do not count for the tournament"), Neon.Body, 8, frame, width, TextAlignment.Center);
                Neon.DrawText(dc, note, new Point(0, height - 36), frame, false);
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
