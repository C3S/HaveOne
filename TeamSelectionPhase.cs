//------------------------------------------------------------------------------
// Phase 1: team selection.
//
// The screen (depth space, 512 x 424) is split into thirds:
//   left third   - area of player 1
//   middle third - the logos of all assemblies float around here
//   right third  - area of player 2
// A player grabs a logo in the middle and drags it into their own third. There the
// info text of the assembly is shown and, at the outer edge, a "Team wählen" zone
// appears. Dropping the logo on that zone (or holding it there for a moment) makes
// the player a member of that team: the info disappears and the logo stays in the
// player's area with a check mark. Picking the chosen logo up again gives up the
// choice, as long as not both players have chosen. When both players have chosen,
// the match starts (phase 2, not implemented yet: a placeholder banner is shown,
// then it starts over).
//
// Look: retro vector graphics, glowing lines on black (see Neon). Each player's
// color is the color of the wire frame of the person standing on that side.
//------------------------------------------------------------------------------

namespace Microsoft.Samples.Kinect.DiscreteGestureBasics
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;

    internal sealed class TeamSelectionPhase
    {
        // --- sizes in depth space units ---
        private const double FloatSize = 26;      // logo floating in the middle
        private const double AreaSize = 56;       // logo held or lying in a player area
        private const double SelectedSize = 80;   // chosen team logo

        // --- motion of the floating logos ---
        private const double DriftMinSpeed = 6;   // units per second
        private const double DriftMaxSpeed = 16;
        private const double WallRange = 12;      // walls of the middle third push logos away within this distance
        private const double WallForce = 100;     // units/s² at the wall
        private const double LogoRange = 5;       // extra distance between logo edges within which they push each other
        private const double LogoForce = 60;      // units/s² at contact
        private const double Spacing = 1.12;      // logos keep apart like circles slightly larger than their edge length, so corners rarely touch
        private const double ReturnSpeed = 60;    // free logo in a player area drifting back to the middle
        private const long ReturnDelayMs = 4000;  // ... after it has been lying there this long

        // --- selection ---
        private const double DwellToSelectSeconds = 1.0;
        private const long PlayerAbsentResetMs = 5000;  // a chosen team is given up when the player is gone this long
        private const long TakeOverMs = 1000;           // another body may take over a lost player's slot after this
        private const long ReadyDurationMs = 10000;     // placeholder for phase 2

        private enum State { Selecting, Ready }

        private readonly List<HabitatAssembly> assemblies;
        private readonly double width;
        private readonly double height;
        private readonly double third;
        private readonly Random random = new Random();

        private readonly HabitatAssembly[] selection = new HabitatAssembly[2];
        private readonly long[] lastSeenMs = new long[2];
        private readonly Color[] playerColors = { Neon.Idle, Neon.Idle };
        private readonly bool[] playerPresent = new bool[2];
        private readonly ulong[] playerIds = new ulong[2];   // TrackingId bound to each player, 0 = free
        private State state = State.Selecting;
        private readonly DashStyle zoneDash = new DashStyle(new double[] { 3, 2 }, 0);
        private long readySinceMs;

        public TeamSelectionPhase(List<HabitatAssembly> assemblies, double width, double height)
        {
            this.assemblies = assemblies;
            this.width = width;
            this.height = height;
            this.third = width / 3;
            this.zoneDash.Freeze();

            // start on a loose grid in the middle third, so the logos do not begin in a heap
            int columns = Math.Max(1, (int)(this.third / (FloatSize * 1.35)));
            int rows = (assemblies.Count + columns - 1) / columns;
            double cellW = this.third / columns, cellH = this.height / Math.Max(1, rows);
            for (int i = 0; i < assemblies.Count; i++)
            {
                HabitatAssembly a = assemblies[i];
                a.Size = a.TargetSize = FloatSize;
                a.Center = new Point(this.third + (i % columns + 0.5) * cellW + (this.random.NextDouble() - 0.5) * 4,
                                     (i / columns + 0.5) * cellH + (this.random.NextDouble() - 0.5) * 4);
                a.Velocity = this.RandomDrift();
            }
        }

        /// <summary>
        /// Raised when both players have chosen a team; arguments: team of player 1, team of player 2
        /// </summary>
        public event Action<HabitatAssembly, HabitatAssembly> MatchReady;

        public IList<HabitatAssembly> Assemblies
        {
            get { return this.assemblies; }
        }

        /// <summary>
        /// Whether a hand may pick up this logo right now
        /// </summary>
        public bool CanGrab(HabitatAssembly a)
        {
            // a chosen team logo may be picked up again to change one's mind,
            // as long as not both players have chosen (state Ready)
            return this.state == State.Selecting;
        }

        /// <summary>
        /// Called when a hand lets go of a logo
        /// </summary>
        public void OnReleased(HabitatAssembly a, long nowMs)
        {
            a.ReleasedMs = nowMs;
            a.DwellSeconds = 0;

            for (int p = 0; p < 2; p++)
            {
                if (this.ZoneVisible(p) && this.SelectZone(p).Contains(a.Center))
                {
                    this.Select(p, a, nowMs);
                    return;
                }
            }

            if (a.Velocity.Length < DriftMinSpeed)
                a.Velocity = this.RandomDrift();
        }

        /// <summary>
        /// Assigns tracked bodies to the two player slots, once per frame before the hands are
        /// processed. A slot is bound to one TrackingId and keeps it while that body is tracked,
        /// wherever it walks; the two slots never share a body, so each player has exactly one
        /// wire frame and the two players always have different colors (the colors of their
        /// bodies, which differ by body index).
        /// A free slot takes the unassigned body on its side (left/right half) that stands
        /// nearest to the middle of the player area. If the slot's body is lost, the slot goes
        /// grey; another body on that side takes it over at once (e.g. the same person tracked
        /// again with a new id), otherwise it is freed after PlayerAbsentResetMs.
        /// </summary>
        /// <param name="bodies">TrackingId, horizontal position (depth space) and wire frame color of each tracked body</param>
        public void UpdatePlayers(long nowMs, IList<Tuple<ulong, double, Color>> bodies)
        {
            for (int p = 0; p < 2; p++)
            {
                this.playerPresent[p] = false;
                if (this.playerIds[p] == 0)
                    continue;
                foreach (var b in bodies)
                {
                    if (b.Item1 == this.playerIds[p])
                    {
                        this.playerPresent[p] = true;
                        this.lastSeenMs[p] = nowMs;
                        this.playerColors[p] = b.Item3;
                    }
                }
            }

            for (int p = 0; p < 2; p++)
            {
                if (this.playerPresent[p])
                    continue;

                // the player's body was lost only a moment ago: wait for it, so a spectator
                // on this side does not snatch the slot during a short tracking drop-out
                if (this.playerIds[p] != 0 && nowMs - this.lastSeenMs[p] < TakeOverMs)
                {
                    this.playerColors[p] = Neon.Idle;
                    continue;
                }

                // take over: the nearest unassigned body on this side
                double areaMid = this.AreaLeft(p) + this.third / 2, best = double.MaxValue;
                Tuple<ulong, double, Color> candidate = null;
                foreach (var b in bodies)
                {
                    if (b.Item1 == this.playerIds[0] || b.Item1 == this.playerIds[1])
                        continue;
                    if ((b.Item2 < this.width / 2 ? 0 : 1) != p)
                        continue;
                    if (Math.Abs(b.Item2 - areaMid) < best)
                    {
                        best = Math.Abs(b.Item2 - areaMid);
                        candidate = b;
                    }
                }

                if (candidate != null)
                {
                    this.playerIds[p] = candidate.Item1;
                    this.playerPresent[p] = true;
                    this.lastSeenMs[p] = nowMs;
                    this.playerColors[p] = candidate.Item3;
                }
                else
                {
                    this.playerColors[p] = Neon.Idle;
                    if (this.playerIds[p] != 0 && nowMs - this.lastSeenMs[p] > PlayerAbsentResetMs)
                        this.playerIds[p] = 0;
                }
            }
        }

        /// <summary>
        /// Player (0, 1) a body is assigned to, or -1 for spectators
        /// </summary>
        public int PlayerOf(ulong trackingId)
        {
            if (trackingId == 0) return -1;
            if (trackingId == this.playerIds[0]) return 0;
            if (trackingId == this.playerIds[1]) return 1;
            return -1;
        }

        public Color PlayerColor(int player)
        {
            return this.playerColors[player];
        }

        /// <summary>
        /// True while the players are choosing (not both have chosen yet)
        /// </summary>
        public bool IsSelecting
        {
            get { return this.state == State.Selecting; }
        }

        /// <summary>
        /// Team chosen by a player, null if none yet
        /// </summary>
        public HabitatAssembly SelectionOf(int player)
        {
            return this.selection[player];
        }

        /// <summary>
        /// Advances the phase by one frame
        /// </summary>
        /// <param name="nowMs">current time</param>
        /// <param name="dt">seconds since the last frame</param>
        public void Update(long nowMs, double dt)
        {
            dt = Math.Max(0, Math.Min(0.1, dt));

            if (this.state == State.Selecting)
            {
                for (int p = 0; p < 2; p++)
                {
                    if (this.selection[p] != null && nowMs - this.lastSeenMs[p] > PlayerAbsentResetMs)
                        this.Unselect(p, nowMs);
                }
            }
            else if (nowMs - this.readySinceMs > ReadyDurationMs)
            {
                // phase 2 is not implemented yet: start over
                this.Unselect(0, nowMs);
                this.Unselect(1, nowMs);
                this.state = State.Selecting;
            }

            foreach (var a in this.assemblies)
            {
                if (this.state == State.Selecting && a.IsSelected && a.GrabbedBy != null)
                {
                    // "Hmm, lieber doch ein anderes Team": picking up the chosen logo gives up
                    // the choice; it is a normal held logo again (info and zone come back)
                    this.selection[a.SelectedBy] = null;
                    a.SelectedBy = -1;
                    a.DwellSeconds = 0;
                }

                if (a.IsSelected)
                {
                    Point slot = this.SelectedSlot(a.SelectedBy);
                    a.Center += (slot - a.Center) * Math.Min(1, dt * 5);
                    a.TargetSize = SelectedSize;
                }
                else if (a.GrabbedBy != null)
                {
                    a.TargetSize = this.PlayerAt(a.Center.X) >= 0 ? AreaSize : FloatSize;
                    this.UpdateDwell(a, dt, nowMs);
                }
                else
                {
                    int p = this.PlayerAt(a.Center.X);
                    if (p < 0)
                    {
                        a.TargetSize = FloatSize;
                        this.Drift(a, dt);
                    }
                    else
                    {
                        a.TargetSize = AreaSize;
                        if (nowMs - a.ReleasedMs > ReturnDelayMs)
                            a.Center = new Point(a.Center.X + (p == 0 ? 1 : -1) * ReturnSpeed * dt, a.Center.Y);
                    }
                }

                a.Size += (a.TargetSize - a.Size) * Math.Min(1, dt * 6);
            }

            this.Separate();
        }

        // ---------------------------------------------------------------------
        // logic
        // ---------------------------------------------------------------------

        private void UpdateDwell(HabitatAssembly a, double dt, long nowMs)
        {
            for (int p = 0; p < 2; p++)
            {
                if (this.ZoneVisible(p) && this.SelectZone(p).Contains(a.Center))
                {
                    a.DwellSeconds += dt;
                    if (a.DwellSeconds >= DwellToSelectSeconds)
                        this.Select(p, a, nowMs);
                    return;
                }
            }

            a.DwellSeconds = 0;
        }

        private void Select(int player, HabitatAssembly a, long nowMs)
        {
            // chosen while held (dwell): take the logo out of the hand, which has to open
            // before it may grab again; otherwise holding on would undo the choice at once
            if (a.GrabbedBy != null)
            {
                a.GrabbedBy.Target = null;
                a.GrabbedBy.MustOpen = true;
                a.GrabbedBy = null;
            }

            a.SelectedBy = player;
            a.DwellSeconds = 0;
            this.selection[player] = a;
            this.lastSeenMs[player] = nowMs;

            if (this.selection[0] != null && this.selection[1] != null)
            {
                this.state = State.Ready;
                this.readySinceMs = nowMs;
                var handler = this.MatchReady;
                if (handler != null)
                    handler(this.selection[0], this.selection[1]);
            }
        }

        private void Unselect(int player, long nowMs)
        {
            HabitatAssembly a = this.selection[player];
            if (a == null)
                return;

            a.SelectedBy = -1;
            a.ReleasedMs = nowMs - ReturnDelayMs;   // drift back to the middle right away
            a.Velocity = this.RandomDrift();
            this.selection[player] = null;
        }

        /// <summary>
        /// Moves a free logo in the middle third: slow wandering, softly pushed away from
        /// the walls of the middle third and from other logos, bouncing as a last resort
        /// </summary>
        private void Drift(HabitatAssembly a, double dt)
        {
            Vector v = a.Velocity;
            double r = a.Size / 2;
            double minX = this.third + r, maxX = 2 * this.third - r;
            double minY = r, maxY = this.height - r;

            // soft walls
            Vector acc = new Vector(
                Push(a.Center.X - minX) - Push(maxX - a.Center.X),
                Push(a.Center.Y - minY) - Push(maxY - a.Center.Y));

            // soft repulsion between logos (from held and chosen ones, too)
            foreach (var b in this.assemblies)
            {
                if (b == a)
                    continue;
                Vector d = a.Center - b.Center;
                double dist = d.Length;
                double range = (a.Size + b.Size) / 2 * Spacing + LogoRange;
                if (dist >= range)
                    continue;
                Vector dir = dist > 0.001 ? d / dist : new Vector(this.random.NextDouble() - 0.5, this.random.NextDouble() - 0.5);
                acc += dir * LogoForce * (range - dist) / range;
            }

            // slowly change direction
            double turn = (this.random.NextDouble() - 0.5) * 1.5 * dt;
            double cos = Math.Cos(turn), sin = Math.Sin(turn);
            v = new Vector(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos) + acc * dt;

            // keep a calm cruising speed: brake when too fast, nudge when too slow
            double speed = v.Length;
            if (speed > DriftMaxSpeed)
                v *= Math.Max(DriftMaxSpeed / speed, 1 - 2.5 * dt);
            else if (speed < DriftMinSpeed)
                v = speed > 0.001 ? v * (1 + 2 * dt) : this.RandomDrift();

            Point c = a.Center + v * dt;
            if (c.X < minX) { c.X = minX; v.X = Math.Abs(v.X); }
            if (c.X > maxX) { c.X = maxX; v.X = -Math.Abs(v.X); }
            if (c.Y < minY) { c.Y = minY; v.Y = Math.Abs(v.Y); }
            if (c.Y > maxY) { c.Y = maxY; v.Y = -Math.Abs(v.Y); }

            a.Center = c;
            a.Velocity = v;
        }

        /// <summary>
        /// Wall force for a logo this far inside the wall (0 beyond WallRange)
        /// </summary>
        private static double Push(double distance)
        {
            if (distance >= WallRange)
                return 0;
            return WallForce * (WallRange - Math.Max(0, distance)) / WallRange;
        }

        private Vector RandomDrift()
        {
            double angle = this.random.NextDouble() * 2 * Math.PI;
            double speed = DriftMinSpeed + this.random.NextDouble() * (DriftMaxSpeed - DriftMinSpeed);
            return new Vector(Math.Cos(angle) * speed, Math.Sin(angle) * speed);
        }

        /// <summary>
        /// Hard constraint against overlapping (logos as circles). Held and chosen logos stay
        /// put and push the others away; two movable (or two fixed) logos give way by half each.
        /// </summary>
        private void Separate()
        {
            for (int pass = 0; pass < 4; pass++)
            {
                bool moved = false;
                for (int i = 0; i < this.assemblies.Count; i++)
                {
                    for (int j = i + 1; j < this.assemblies.Count; j++)
                    {
                        HabitatAssembly a = this.assemblies[i];
                        HabitatAssembly b = this.assemblies[j];

                        Vector delta = b.Center - a.Center;
                        double dist = delta.Length;
                        double minDist = (a.Size + b.Size) / 2 * Spacing;
                        if (dist >= minDist)
                            continue;

                        Vector dir = dist > 0.001 ? delta / dist : new Vector(1, 0);
                        double overlap = minDist - dist;

                        bool aFixed = a.GrabbedBy != null || a.IsSelected;
                        bool bFixed = b.GrabbedBy != null || b.IsSelected;
                        double shareA = aFixed == bFixed ? 0.5 : (aFixed ? 0.0 : 1.0);

                        a.Center -= dir * overlap * shareA;
                        b.Center += dir * overlap * (1.0 - shareA);
                        moved = true;
                    }
                }

                foreach (var a in this.assemblies)
                {
                    double r = a.Size / 2;
                    a.Center = new Point(Math.Max(r, Math.Min(this.width - r, a.Center.X)),
                                         Math.Max(r, Math.Min(this.height - r, a.Center.Y)));
                }

                if (!moved)
                    break;
            }
        }

        // ---------------------------------------------------------------------
        // layout
        // ---------------------------------------------------------------------

        /// <summary>
        /// Player whose area contains this x position: 0 = left, 1 = right, -1 = middle
        /// </summary>
        private int PlayerAt(double x)
        {
            if (x < this.third) return 0;
            if (x > 2 * this.third) return 1;
            return -1;
        }

        private double AreaLeft(int player)
        {
            return player == 0 ? 0 : 2 * this.third;
        }

        private Rect InfoPanel(int player)
        {
            return new Rect(this.AreaLeft(player) + 10, 10, this.third - 20, this.height * 0.40 - 16);
        }

        public Rect SelectZone(int player)
        {
            double w = 60, top = this.height * 0.40, h = this.height * 0.32;
            return player == 0 ? new Rect(8, top, w, h) : new Rect(this.width - 8 - w, top, w, h);
        }

        private Point SelectedSlot(int player)
        {
            return new Point(this.AreaLeft(player) + this.third / 2, this.height * 0.52);
        }

        /// <summary>
        /// The selection zone of a player is shown while the player has no team yet and
        /// a logo is (held or lying) in the player's area
        /// </summary>
        private bool ZoneVisible(int player)
        {
            return this.state == State.Selecting && this.selection[player] == null && this.InfoCandidate(player) != null;
        }

        /// <summary>
        /// The logo whose info is shown in a player's area: a held one first,
        /// otherwise the one let go most recently
        /// </summary>
        private HabitatAssembly InfoCandidate(int player)
        {
            if (this.state != State.Selecting || this.selection[player] != null)
                return null;

            HabitatAssembly best = null;
            foreach (var a in this.assemblies)
            {
                if (a.IsSelected || this.PlayerAt(a.Center.X) != player)
                    continue;
                if (best == null
                    || (a.GrabbedBy != null && best.GrabbedBy == null)
                    || (a.GrabbedBy != null) == (best.GrabbedBy != null) && a.ReleasedMs > best.ReleasedMs)
                    best = a;
            }

            return best;
        }

        // ---------------------------------------------------------------------
        // drawing
        // ---------------------------------------------------------------------

        public void Draw(DrawingContext dc, long nowMs)
        {
            this.DrawGrid(dc);

            for (int p = 0; p < 2; p++)
                this.DrawPlayerArea(dc, p, nowMs);

            // logos: free ones first, held ones on top
            foreach (var a in this.assemblies)
                if (a.GrabbedBy == null)
                    this.DrawLogo(dc, a);
            foreach (var a in this.assemblies)
                if (a.GrabbedBy != null)
                    this.DrawLogo(dc, a);

            for (int p = 0; p < 2; p++)
                if (this.selection[p] != null)
                    this.DrawCheck(dc, this.selection[p]);

            if (this.state == State.Ready)
                this.DrawReadyBanner(dc, nowMs);
        }

        /// <summary>
        /// Faint vector grid in the middle third
        /// </summary>
        private void DrawGrid(DrawingContext dc)
        {
            Pen grid = Neon.Pen(Neon.White, 0.5, 22);
            double step = this.third / 6;
            for (double x = this.third + step; x < 2 * this.third - 1; x += step)
                dc.DrawLine(grid, new Point(x, 0), new Point(x, this.height));
            for (double y = step; y < this.height; y += step)
                dc.DrawLine(grid, new Point(this.third, y), new Point(2 * this.third, y));
        }

        private void DrawPlayerArea(DrawingContext dc, int p, long nowMs)
        {
            double left = this.AreaLeft(p);
            Color color = this.playerColors[p];

            // frame of the area
            Neon.Rectangle(dc, new Rect(left + 3, 3, this.third - 6, this.height - 6), color, this.playerPresent[p] ? 1.2 : 0.6);

            // label at the bottom
            var label = Neon.Text("SPIELER " + (p + 1), Neon.Heading, 11, color, this.third, TextAlignment.Center);
            Neon.DrawText(dc, label, new Point(left, this.height - 24), color);

            if (this.state != State.Selecting)
                return;

            HabitatAssembly team = this.selection[p];
            if (team != null)
            {
                double y = this.SelectedSlot(p).Y + SelectedSize / 2 + 10;
                var title = Neon.Text("DEIN TEAM", Neon.Heading, 8, color, this.third, TextAlignment.Center);
                Neon.DrawText(dc, title, new Point(left, y), color);
                var name = Neon.Text(team.ShortName.ToUpperInvariant(), Neon.Heading, 10, Neon.White, this.third - 12, TextAlignment.Center);
                Neon.DrawText(dc, name, new Point(left + 6, y + title.Height + 2), color);

                var change = Neon.Text("Doch ein anderes Team? Logo greifen und zurück in die Mitte ziehen.",
                                       Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), this.third - 24, TextAlignment.Center);
                Neon.DrawText(dc, change, new Point(left + 12, y + title.Height + name.Height + 12), color, false);
                return;
            }

            HabitatAssembly candidate = this.InfoCandidate(p);
            if (candidate == null)
            {
                // blinking prompt, like an arcade attract screen
                bool on = (nowMs / 700) % 2 == 0;
                var hint = Neon.Text("SCHNAPP DIR EIN LOGO AUS DER MITTE UND ZIEH ES HIERHER", Neon.Heading, 8,
                                     Neon.WithAlpha(color, on ? (byte)230 : (byte)110), this.third - 30, TextAlignment.Center);
                Neon.DrawText(dc, hint, new Point(left + 15, this.height * 0.44), color, on);
                return;
            }

            // info text, without a frame
            Rect panel = this.InfoPanel(p);
            var head = Neon.Text(candidate.Name.ToUpperInvariant(), Neon.Heading, 8, color, panel.Width);
            head.MaxTextHeight = 30;
            head.Trimming = TextTrimming.CharacterEllipsis;
            Neon.DrawText(dc, head, panel.TopLeft, color);

            string infoText = string.IsNullOrEmpty(candidate.Info) ? "(Infotext folgt)" : candidate.Info;
            var info = Neon.Text(infoText, Neon.Body, 7.5, Neon.White, panel.Width);
            info.MaxTextHeight = Math.Max(10, panel.Height - head.Height - 6);
            info.Trimming = TextTrimming.WordEllipsis;
            Neon.DrawText(dc, info, new Point(panel.X, panel.Y + head.Height + 5), Neon.White, false);

            // selection zone at the outer edge; scan lines fill it while a logo rests on it
            Rect zone = this.SelectZone(p);
            double progress = 0;
            foreach (var a in this.assemblies)
                if (a.GrabbedBy != null && zone.Contains(a.Center))
                    progress = Math.Max(progress, a.DwellSeconds / DwellToSelectSeconds);

            Neon.Rectangle(dc, zone, Neon.Green, 1.2, this.zoneDash);
            if (progress > 0)
            {
                Pen scan = Neon.Pen(Neon.Green, 1, 150);
                double top = zone.Bottom - zone.Height * Math.Min(1, progress);
                for (double y = zone.Bottom - 2; y > top; y -= 3)
                    dc.DrawLine(scan, new Point(zone.X + 2, y), new Point(zone.Right - 2, y));
            }

            var zoneText = Neon.Text("TEAM\nWÄHLEN", Neon.Heading, 8, Neon.Green, zone.Width, TextAlignment.Center);
            Neon.DrawText(dc, zoneText, new Point(zone.X, zone.Y + (zone.Height - zoneText.Height) / 2), Neon.Green);
        }

        private void DrawLogo(DrawingContext dc, HabitatAssembly a)
        {
            var rect = new Rect(a.Center.X - a.Size / 2, a.Center.Y - a.Size / 2, a.Size, a.Size);
            dc.DrawImage(a.Logo, rect);

            if (a.IsSelected)
            {
                Neon.Rectangle(dc, rect, this.playerColors[a.SelectedBy], 1.5);
            }
            else if (a.GrabbedBy != null)
            {
                int p = this.PlayerAt(a.Center.X);
                Neon.Rectangle(dc, rect, p >= 0 ? this.playerColors[p] : Neon.White, 1);
            }
        }

        private void DrawCheck(DrawingContext dc, HabitatAssembly a)
        {
            var c = new Point(a.Center.X + a.Size / 2 + 2, a.Center.Y + a.Size / 2 - 4);
            var tick = new StreamGeometry();
            using (var g = tick.Open())
            {
                g.BeginFigure(new Point(c.X - 9, c.Y - 2), false, false);
                g.LineTo(new Point(c.X - 3, c.Y + 6), true, true);
                g.LineTo(new Point(c.X + 10, c.Y - 12), true, true);
            }

            tick.Freeze();
            dc.DrawRectangle(Brushes.Black, null, new Rect(c.X - 12, c.Y - 15, 25, 24));
            Neon.Stroke(dc, tick, Neon.Green, 2.5);
        }

        private void DrawReadyBanner(DrawingContext dc, long nowMs)
        {
            var box = new Rect(this.third + 6, this.height * 0.28, this.third - 12, this.height * 0.44);
            dc.DrawRectangle(Brushes.Black, null, box);
            Neon.Rectangle(dc, box, Neon.White, 1.2);

            double y = box.Y + 14;
            var a = Neon.Text(this.selection[0].ShortName.ToUpperInvariant(), Neon.Heading, 10, this.playerColors[0], box.Width - 8, TextAlignment.Center);
            Neon.DrawText(dc, a, new Point(box.X + 4, y), this.playerColors[0]);
            y += a.Height + 6;
            var vs = Neon.Text("VS", Neon.Heading, 14, Neon.White, box.Width - 8, TextAlignment.Center);
            Neon.DrawText(dc, vs, new Point(box.X + 4, y), Neon.White);
            y += vs.Height + 6;
            var b = Neon.Text(this.selection[1].ShortName.ToUpperInvariant(), Neon.Heading, 10, this.playerColors[1], box.Width - 8, TextAlignment.Center);
            Neon.DrawText(dc, b, new Point(box.X + 4, y), this.playerColors[1]);
            y += b.Height + 16;

            long rest = Math.Max(0, (ReadyDurationMs - (nowMs - this.readySinceMs) + 999) / 1000);
            var start = Neon.Text("GET READY!", Neon.Heading, 9, Neon.Green, box.Width - 8, TextAlignment.Center);
            Neon.DrawText(dc, start, new Point(box.X + 4, y), Neon.Green, (nowMs / 400) % 2 == 0);
            y += start.Height + 6;
            var note = Neon.Text("Phase 2 folgt – Neustart in " + rest.ToString(CultureInfo.InvariantCulture) + " s",
                                 Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), box.Width - 8, TextAlignment.Center);
            Neon.DrawText(dc, note, new Point(box.X + 4, y), Neon.White, false);
        }
    }
}
