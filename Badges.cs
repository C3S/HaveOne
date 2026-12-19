// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// The two badges of the congress that players can collect by scanning a QR code: one for having
// taken part, shown after every match, and a hidden one for having won, a surprise only shown after
// the first match of two teams in a round. The pictures are read from the folder "badges" beside the
// tournament file (see Tournament.Folder), not from the application: whoever has the codes can
// collect the badges, so they should not get into the public repository.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Imaging;

    internal sealed class Badges
    {
        private const string ParticipantFile = "teilgenommen.png";
        private const string WinnerFile = "gewinner.png";

        private readonly ImageSource participant;
        private readonly ImageSource winner;

        /// <param name="folder">folder with the pictures of the QR codes</param>
        public Badges(string folder)
        {
            this.participant = Load(Path.Combine(folder, ParticipantFile));
            this.winner = Load(Path.Combine(folder, WinnerFile));
        }

        public bool HasParticipant
        {
            get { return this.participant != null; }
        }

        public bool HasWinner
        {
            get { return this.winner != null; }
        }

        private static ImageSource Load(string path)
        {
            if (!File.Exists(path))
                return null;

            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;   // do not keep the file open
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is UnauthorizedAccessException || ex is FileFormatException)
            {
                Debug.WriteLine("Badge " + path + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Draws one badge in the middle or both side by side, with their captions below. Instead of
        /// a missing picture, it shows the name of the file.
        /// </summary>
        public void Draw(DrawingContext dc, Rect area, bool showParticipant, bool showWinner, int winningPlayer, Color winnerColor)
        {
            double width = showParticipant && showWinner ? area.Width / 2 : area.Width;
            if (showParticipant)
                DrawOne(dc, this.participant, ParticipantFile, Lang.Pair("TEILGENOMMEN", "TOOK PART"), Lang.Pair("für beide", "for both"), Neon.White, new Rect(area.X, area.Y, width, area.Height));
            if (showWinner)
            {
                DrawOne(dc, this.winner, WinnerFile, Lang.Pair("GEWONNEN", "WON"), Lang.Concat(Lang.Pair("nur für Spieler ", "only for player "), winningPlayer + 1), winnerColor,
                        new Rect(area.Right - width, area.Y, width, area.Height));
            }
        }

        private static void DrawOne(DrawingContext dc, ImageSource image, string file, string title, string note, Color color, Rect area)
        {
            const double CaptionHeight = 24, Border = 5;   // scanners need a white border around the code
            double size = Math.Min(area.Width, area.Height - CaptionHeight);
            var frame = new Rect(area.X + (area.Width - size) / 2, area.Y, size, size);
            if (image != null)
            {
                dc.DrawRectangle(Brushes.White, null, frame);
                double scale = (size - 2 * Border) / Math.Max(image.Width, image.Height), w = image.Width * scale, h = image.Height * scale;
                dc.DrawImage(image, new Rect(frame.X + (size - w) / 2, frame.Y + (size - h) / 2, w, h));
            }
            else
            {
                Neon.Rectangle(dc, frame, Neon.Idle, 1);
                var missing = Neon.Text(Lang.Concat(Lang.Pair("QR-Code fehlt:", "QR code missing:"), "\nbadges\\", file), Neon.Body, 8, Neon.Idle, size, TextAlignment.Center);
                Neon.DrawText(dc, missing, new Point(frame.X, frame.Y + (size - missing.Height) / 2), Neon.Idle, false);
            }

            var head = Neon.Text(title, Neon.Heading, 9, color, area.Width, TextAlignment.Center);
            Neon.DrawText(dc, head, new Point(area.X, frame.Bottom + 3), color);
            var who = Neon.Text(note, Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), area.Width, TextAlignment.Center);
            Neon.DrawText(dc, who, new Point(area.X, frame.Bottom + 14), Neon.White, false);
        }
    }
}
