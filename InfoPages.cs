// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// The guide and the privacy statement, opened from the start screen.
//
// Two buttons sit at the bottom of the frame with the floating logos: "?" for the guide and a
// padlock for privacy. They are pressed the way logos are grabbed: a fist on the button. An open
// hand over a button lights it up and says so. The page fades in over the whole screen, German on
// the left and English on the right, since such texts are read for a while and should not change
// their language in between. The buttons stay where they were, on top of the page: a fist on the
// same button closes it again, on the other one fades over to the other page. A page also closes
// when somebody raises an arm (to play), when nobody has been seen for a while, and after a long time.
// Beside the buttons, both pages show where the source code is, with a QR code.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Windows;
    using System.Windows.Media;

    internal sealed class InfoPages
    {
        public enum Page { None, Guide, Privacy }

        public const double ButtonStripHeight = 30;   // at the bottom of the frame with the logos

        private const double FadeSeconds = 0.5;
        private const long OpenMaxMs = 300000;        // closes after this long without a press
        private const long NobodyMs = 5000;           // closes when nobody has been seen this long
        private const double ButtonHeight = 24;
        private const double Gap = 4;

        private static readonly Color GuideColor = Neon.Green;
        private static readonly Color PrivacyColor = Color.FromRgb(0, 200, 255);

        /// <summary>
        /// https://github.com/C3S/HaveOne as a QR code (version 2, error correction L), # = dark
        /// </summary>
        private static readonly string[] SourceQr =
        {
            "#######.###...#...#######",
            "#.....#...#.##..#.#.....#",
            "#.###.#..#.#.##...#.###.#",
            "#.###.#...#######.#.###.#",
            "#.###.#..#...##.#.#.###.#",
            "#.....#...##.##...#.....#",
            "#######.#.#.#.#.#.#######",
            "........#..#.#.#.........",
            "##.##.#..########.#.....#",
            "..###..#.##...##...#####.",
            "...##.###.##.###.#.#.#..#",
            "..#.##.#.###..##..##.####",
            "#.#####.##.##.#.#.##....#",
            "#..#.....#.#.#.#.#..#..#.",
            "####..##....#..####.#####",
            "#.#.#...#.##...##.##.##.#",
            "#.######.###...######.##.",
            "........###...#.#...#.##.",
            "#######...##..#.#.#.#...#",
            "#.....#..#..##.##...#....",
            "#.###.#.###.#..######..#.",
            "#.###.#.##.#.######....##",
            "#.###.#..#.###...#..#####",
            "#.....#.#.###.##.#.##.###",
            "#######.###.##..###..#..#"
        };

        private static readonly Geometry SourceCode = QrCode(SourceQr);

        private readonly double width;
        private readonly double height;
        private readonly Rect[] buttons = new Rect[2];   // guide, privacy
        private readonly List<Point> hands = new List<Point>();
        private readonly double[] opacity = new double[2];
        private Page wanted = Page.None;
        private long pressedMs;
        private long lastPersonMs;

        /// <param name="strip">bottom strip of the frame with the logos, where the buttons are</param>
        public InfoPages(double width, double height, Rect strip)
        {
            this.width = width;
            this.height = height;
            double w = (strip.Width - 3 * Gap) / 2, y = strip.Bottom - Gap - ButtonHeight;
            this.buttons[0] = new Rect(strip.X + Gap, y, w, ButtonHeight);
            this.buttons[1] = new Rect(strip.X + 2 * Gap + w, y, w, ButtonHeight);
        }

        /// <summary>
        /// The page that is open or opening, None while none is or all are closing
        /// </summary>
        public Page Wanted
        {
            get { return this.wanted; }
        }

        /// <summary>
        /// How much of the screen the pages cover: 0 = none can be seen, 1 = one covers the start screen
        /// </summary>
        public double Cover
        {
            get { return Math.Min(1, this.opacity[0] + this.opacity[1]); }
        }

        /// <summary>
        /// Whether a page is open or still fading in or out
        /// </summary>
        public bool IsShown
        {
            get { return this.wanted != Page.None || this.Cover > 0; }
        }

        /// <summary>
        /// Forgets the hands of the previous frame; call once per frame before HandAt
        /// </summary>
        public void BeginFrame(long nowMs, bool anybody, bool armRaised)
        {
            this.hands.Clear();
            if (anybody)
                this.lastPersonMs = nowMs;

            if (this.wanted != Page.None && (armRaised || nowMs - this.lastPersonMs > NobodyMs || nowMs - this.pressedMs > OpenMaxMs))
                this.wanted = Page.None;
        }

        /// <summary>
        /// An open hand of somebody who may use the buttons, on the screen
        /// </summary>
        public void HandAt(Point hand)
        {
            this.hands.Add(hand);
        }

        /// <summary>
        /// A fist on the screen: opens, switches or closes a page if it is on a button
        /// </summary>
        /// <returns>whether it was on a button</returns>
        public bool Press(Point hand, long nowMs)
        {
            for (int i = 0; i < 2; i++)
            {
                if (!this.buttons[i].Contains(hand))
                    continue;

                Page page = i == 0 ? Page.Guide : Page.Privacy;
                this.wanted = this.wanted == page ? Page.None : page;
                this.pressedMs = nowMs;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Closes the page at once, without fading (e.g. when the start screen is left)
        /// </summary>
        public void Close()
        {
            this.wanted = Page.None;
            this.opacity[0] = this.opacity[1] = 0;
        }

        public void Update(double dt)
        {
            double step = Math.Max(0, dt) / FadeSeconds;
            for (int i = 0; i < 2; i++)
            {
                bool on = this.wanted == (i == 0 ? Page.Guide : Page.Privacy);
                this.opacity[i] = Math.Max(0, Math.Min(1, this.opacity[i] + (on ? step : -step)));
            }
        }

        // ---------------------------------------------------------------------
        // drawing
        // ---------------------------------------------------------------------

        /// <summary>
        /// The pages, if any can be seen, and the buttons on top
        /// </summary>
        public void Draw(DrawingContext dc)
        {
            for (int i = 0; i < 2; i++)
            {
                if (this.opacity[i] <= 0)
                    continue;
                dc.PushOpacity(RankingTable.Opacity(this.opacity[i]));
                this.DrawPage(dc, i);
                dc.Pop();
            }

            for (int i = 0; i < 2; i++)
                this.DrawButton(dc, i);
        }

        private void DrawButton(DrawingContext dc, int i)
        {
            Rect r = this.buttons[i];
            Color color = i == 0 ? GuideColor : PrivacyColor;
            bool open = this.wanted == (i == 0 ? Page.Guide : Page.Privacy);
            bool hover = this.hands.Exists(r.Contains);

            dc.DrawRectangle(Neon.Brush(open ? color : Colors.Black, open ? (byte)70 : hover ? (byte)250 : (byte)200), null, r);
            Neon.Rectangle(dc, r, color, open || hover ? 1.4 : 0.8);

            var icon = new Point(r.X + 10, r.Y + r.Height / 2);
            if (i == 0)
                DrawQuestionMark(dc, icon, color);
            else
                DrawPadlock(dc, icon, color);

            string label = open ? Lang.Pair("SCHLIESSEN", "CLOSE")
                         : i == 0 ? Lang.Pair("ANLEITUNG", "HOW TO PLAY") : Lang.Pair("DATENSCHUTZ", "PRIVACY");
            var text = Neon.Text(label, Neon.Heading, 5.8, color, r.Width - 19, TextAlignment.Center);
            Neon.DrawText(dc, text, new Point(r.X + 18, r.Y + (r.Height - text.Height) / 2), color, open || hover);

            if (hover)
            {
                // how to press it, above the button
                var hint = Neon.Text(Lang.Pair("Faust machen!", "Make a fist!"), Neon.Heading, 7, Neon.White, 90, TextAlignment.Center);
                var box = new Rect(r.X + r.Width / 2 - 47, r.Y - hint.Height - 8, 94, hint.Height + 4);
                dc.DrawRectangle(Neon.Brush(Colors.Black, 230), null, box);
                Neon.Rectangle(dc, box, Neon.White, 0.8);
                Neon.DrawText(dc, hint, new Point(box.X + 2, box.Y + 2), Neon.White);
            }
        }

        private static void DrawQuestionMark(DrawingContext dc, Point c, Color color)
        {
            Neon.Circle(dc, c, 7, color, 1);
            var mark = Neon.Text("?", Neon.Heading, 9, color, 14, TextAlignment.Center);
            Neon.DrawText(dc, mark, new Point(c.X - 7, c.Y - mark.Height / 2), color, false);
        }

        private static void DrawPadlock(DrawingContext dc, Point c, Color color)
        {
            var body = new Rect(c.X - 5.5, c.Y - 1.5, 11, 8);
            var shackle = new StreamGeometry();
            using (StreamGeometryContext g = shackle.Open())
            {
                g.BeginFigure(new Point(c.X - 3.5, body.Top), false, false);
                g.LineTo(new Point(c.X - 3.5, c.Y - 4), true, true);
                g.ArcTo(new Point(c.X + 3.5, c.Y - 4), new Size(3.5, 3.5), 0, false, SweepDirection.Clockwise, true, true);
                g.LineTo(new Point(c.X + 3.5, body.Top), true, true);
            }

            shackle.Freeze();
            Neon.Stroke(dc, shackle, color, 1.2);
            dc.DrawRectangle(Neon.Brush(color, 200), null, body);
            dc.DrawEllipse(Brushes.Black, null, new Point(c.X, c.Y + 2), 1.2, 1.2);
        }

        private void DrawPage(DrawingContext dc, int i)
        {
            Color color = i == 0 ? GuideColor : PrivacyColor;
            dc.DrawRectangle(Neon.Brush(Colors.Black, 245), null, new Rect(0, 0, this.width, this.height));
            Neon.Rectangle(dc, new Rect(3, 3, this.width - 6, this.height - 6), color, 1.2);

            // two columns above the buttons, with a line between them
            const double Margin = 14, Top = 8, TextSize = 7;
            const double ParagraphGap = 4;   // less than an empty line, which WPF does not let shrink
            double bottom = this.buttons[0].Top - 5, column = (this.width - 3 * Margin) / 2;
            dc.DrawLine(Neon.Pen(color, 0.6, 90), new Point(this.width / 2, Top + 4), new Point(this.width / 2, bottom - 4));

            string[] text = i == 0 ? new[] { GuideTitleDe, GuideDe, GuideTitleEn, GuideEn } : new[] { PrivacyTitleDe, PrivacyDe, PrivacyTitleEn, PrivacyEn };
            for (int lang = 0; lang < 2; lang++)
            {
                double x = Margin + lang * (column + Margin);
                var title = Neon.Text(text[2 * lang], Neon.Heading, 12, color, column, TextAlignment.Left);
                Neon.DrawText(dc, title, new Point(x, Top), color);

                // paragraph by paragraph; what does not fit any more is cut off with an ellipsis
                double y = Top + title.Height + 6;
                foreach (string paragraph in text[2 * lang + 1].Split(new[] { "\n\n" }, StringSplitOptions.None))
                {
                    if (bottom - y < TextSize)
                        break;
                    var body = Neon.Text(paragraph, Neon.Body, TextSize, Neon.White, column, TextAlignment.Left,
                                         bottom - y, TextTrimming.WordEllipsis);
                    Neon.DrawText(dc, body, new Point(x, y), Neon.White, false);
                    y += body.Height + ParagraphGap;
                }
            }

            this.DrawSource(dc, new Point(Margin, bottom + 8), SourceTitleDe, SourceDe, color);
            this.DrawSource(dc, new Point(this.buttons[1].Right + 8, bottom + 8), SourceTitleEn, SourceEn, color);
        }

        /// <summary>
        /// QR code of the repository with a text beside it
        /// </summary>
        private void DrawSource(DrawingContext dc, Point corner, string title, string text, Color color)
        {
            const double Size = 64, Quiet = 4;   // the quiet zone in modules, as the standard wants it
            dc.DrawRectangle(Brushes.White, null, new Rect(corner.X, corner.Y, Size, Size));
            double module = Size / (SourceQr.Length + 2 * Quiet);
            var place = new MatrixTransform(module, 0, 0, module, corner.X + Quiet * module, corner.Y + Quiet * module);
            place.Freeze();
            dc.PushTransform(place);
            dc.DrawGeometry(Brushes.Black, null, SourceCode);
            dc.Pop();

            double x = corner.X + Size + 5;
            var head = Neon.Text(title, Neon.Heading, 7, color, 88);
            Neon.DrawText(dc, head, new Point(x, corner.Y), color);
            var body = Neon.Text(text, Neon.Body, 7, Neon.White, 88);
            Neon.DrawText(dc, body, new Point(x, corner.Y + head.Height + 3), Neon.White, false);
        }

        /// <summary>
        /// The dark modules of a QR code, each 1 x 1
        /// </summary>
        private static Geometry QrCode(string[] rows)
        {
            var result = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext g = result.Open())
            {
                for (int y = 0; y < rows.Length; y++)
                {
                    for (int x = 0; x < rows[y].Length; x++)
                    {
                        if (rows[y][x] != '#')
                            continue;
                        int end = x;
                        while (end < rows[y].Length && rows[y][end] == '#')
                            end++;

                        // slightly higher than a row, so no light lines show between the rows
                        g.BeginFigure(new Point(x, y), true, true);
                        g.LineTo(new Point(end, y), false, false);
                        g.LineTo(new Point(end, y + 1.03), false, false);
                        g.LineTo(new Point(x, y + 1.03), false, false);
                        x = end;
                    }
                }
            }

            result.Freeze();
            return result;
        }

        // ---------------------------------------------------------------------
        // texts
        // ---------------------------------------------------------------------

        private const string SourceTitleDe = "QUELLCODE";

        private const string SourceDe = "Freie Software,\nLizenz AGPL 3.0:\ngithub.com/C3S/HaveOne";

        private const string SourceTitleEn = "SOURCE CODE";

        private const string SourceEn = "Free software,\nlicense AGPL 3.0:\ngithub.com/C3S/HaveOne";

        private const string GuideTitleDe = "WORUM GEHT'S?";

        private const string GuideDe =
            "HaveOne – Habitat Augmented Virtuality Experiment One – ist ein 3D-Pong-Turnier für die Teams "
            + "des Bits&Bäume/about:freedom-Habitats. Ihr spielt für ein Team eurer Wahl und lernt dabei "
            + "die Assemblies des Habitats kennen. Als Besucher*in des Habitats bist du eingeladen, für das "
            + "Team einer Assembly zu spielen, das dir sympathisch ist. Mitglieder einer Assembly sind "
            + "natürlich gehalten, nur für das Team ihrer eigenen Assembly anzutreten.\n\n"
            + "SO GEHT'S\n"
            + "1. Linken Arm heben: Spieler 1 werden, rechten Arm heben: Spieler 2.\n"
            + "2. Mit der Faust ein Logo aus der Mitte greifen und in den eigenen Bereich ziehen. "
            + "Dort steht, was die entsprechende Organisation macht.\n"
            + "3. Das Logo auf „Team wählen“ legen. Haben beide gewählt, geht es los.\n"
            + "4. Stellt euch gegenüber auf und streckt die Arme aus: So wird das Spielfeld eingerichtet.\n"
            + "5. Trefft den Ball mit den Händen. Dabei helfen euch die Orientierungslinien des Balls. "
            + "Wer zuerst 5 Punkte hat, gewinnt.\n"
            + "Beide Arme heben: aussteigen. Arme ausstrecken: andere Spielerfarbe.\n\n"
            + "DAS TURNIER\n"
            + "Eine Runde dauert einen Tag, von 6 bis 6 Uhr. Jede Paarung zweier Teams ist pro Runde "
            + "10 Punkte wert, aufgeteilt nach gewonnenen Spielen. Teams (bzw. deren Logos), die gegen das "
            + "gewählte noch nicht gespielt haben, werden größer und zappeln: Sie wollen gewählt werden, "
            + "damit das Turnier ausgeglichen verlaufen kann. Wird für eine Paarung an einem Tag mehr als "
            + "ein Spiel absolviert, werden die Punkte entsprechend der gewonnenen Spiele aufgeteilt. Es ist "
            + "so praktisch möglich, eine „Revanche“ zu bekommen.\n\n"
            + "Nach jedem Spiel gibt es eine Badge fürs Mitmachen, beim ersten Sieg des Tages einer "
            + "bestimmten Paarung auch eine versteckte für die Gewinner. (Seid ehrlich und scannt nur die "
            + "Badge, die für euch bestimmt ist.)";

        private const string GuideTitleEn = "WHAT IS THIS?";

        private const string GuideEn =
            "HaveOne – Habitat Augmented Virtuality Experiment One – is a 3D Pong tournament for the teams "
            + "of the Bits&Bäume/about:freedom habitat. You play for a team of your choice and get to know "
            + "the assemblies of the habitat along the way. As a visitor to the habitat, you are invited to "
            + "play for the team of an assembly you like. Members of an assembly are of course expected to "
            + "play only for the team of their own assembly.\n\n"
            + "HOW TO PLAY\n"
            + "1. Raise your left arm to become player 1, your right arm for player 2.\n"
            + "2. Make a fist to grab a logo in the middle and drag it into your area. "
            + "There you can read what the organization does.\n"
            + "3. Put the logo on \"choose team\". When both have chosen, off you go.\n"
            + "4. Stand facing each other and stretch your arms out: this sets up the court.\n"
            + "5. Hit the ball with your hands. The guide lines of the ball help you with that. "
            + "Whoever has 5 points first wins.\n"
            + "Raise both arms: leave. Stretch your arms out: other player color.\n\n"
            + "THE TOURNAMENT\n"
            + "A round lasts one day, from 6 am to 6 am. Each pairing of two teams is worth 10 points "
            + "per round, shared according to the matches won. Teams (or rather their logos) that have not "
            + "yet played against the chosen one grow and wriggle: they want to be chosen, so that the "
            + "tournament stays balanced. If a pairing plays more than one match on a day, the points are "
            + "shared according to the matches won. So you can actually get a \"rematch\".\n\n"
            + "After every match there is a badge for taking part, and after the first win of the day in a "
            + "particular pairing a hidden one for the winners, too. (Be honest and only scan the badge "
            + "that is meant for you.)";

        private const string PrivacyTitleDe = "DATENSCHUTZ";

        private const string PrivacyDe =
            "GESPEICHERT WIRD NUR DAS TURNIER\n"
            + "Für jedes Spiel: wann es war, welche beiden Teams gespielt haben und wie es ausging. "
            + "Keine Namen, keine Bilder, nichts, was auf euch als Person schließen lässt.\n\n"
            + "DIE KAMERA IST NUR DAS STEUERGERÄT\n"
            + "Der Sensor (eine Kinect v2) erkennt eure Körperhaltung als Strichfigur. Daraus werden "
            + "Gesten und eure Bewegungen im Spiel berechnet und wohin der Scheinwerfer leuchtet – Bild "
            + "für Bild, danach wird es sofort verworfen. Es werden keine Kamerabilder, Videos, Tonaufnahmen oder Körperdaten "
            + "gespeichert, und es gibt keine Gesichtserkennung. Das Mikrofon wird nicht benutzt.\n\n"
            + "NICHTS VERLÄSST DIESEN RECHNER\n"
            + "HaveOne schickt nichts ins Netz, und dieser Rechner wird offline betrieben. Nach dem "
            + "Kongress wird seine Festplatte gelöscht.\n\n"
            + "HINWEIS ZU MICROSOFT\n"
            + "Wird HaveOne mit einem Kinect-for-Windows-v2-Sensor benutzt, erhebt Microsoft Telemetriedaten "
            + "(z. B. Betriebssystem, Anzahl der Prozessoren, Grafikchipsatz, Arbeitsspeicher, Gerätetyp, "
            + "Region, Uhrzeit), um seine Produkte und Dienste zu verbessern. Einzelne Personen werden damit "
            + "nicht identifiziert. Weil dieser Rechner offline ist, können auch diese Daten ihn nicht verlassen.\n\n"
            + "BADGES\n"
            + "Die QR-Codes sind feste Bilder. Die Badge holt ihr euch mit eurem eigenen Gerät beim "
            + "Badge-System des Congress; diese Installation bekommt davon nichts mit.";

        private const string PrivacyTitleEn = "PRIVACY";

        private const string PrivacyEn =
            "ONLY THE TOURNAMENT IS STORED\n"
            + "For each match: date and time, which two teams played and how it ended. No names, no "
            + "pictures, nothing that could tell who you are.\n\n"
            + "THE CAMERA IS JUST THE CONTROLLER\n"
            + "The sensor (a Kinect v2) recognizes your posture as a stick figure. From it, gestures and "
            + "your moves in the game are computed and where the spotlight points – frame by frame, and "
            + "then it is dropped at once. No "
            + "camera pictures, videos, sound recordings or body data are stored, and there is no face "
            + "recognition. The microphone is not used.\n\n"
            + "NOTHING LEAVES THIS COMPUTER\n"
            + "HaveOne sends nothing to the network, and this computer is operated offline. After the "
            + "congress, its disk will be erased.\n\n"
            + "NOTE ON MICROSOFT\n"   // the wording is prescribed by the license terms of the Kinect SDK 2.0
            + "When using HaveOne with a Kinect for Windows v2 sensor, Microsoft will collect telemetry data "
            + "(e.g., operating system, number of processors, graphic chipset, memory, device type, locale, "
            + "time) in order to improve Microsoft products and services. The data will not be used to identify "
            + "specific individuals. As this computer is offline, these data cannot leave it either.\n\n"
            + "BADGES\n"
            + "The QR codes are fixed pictures. You collect the badge with your own device from the "
            + "congress badge system; this installation does not learn anything about it.";
    }
}
