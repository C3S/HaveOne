// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Phase 1: team selection.
//
// The screen (depth space, 512 x 424) is split into thirds:
//   left third   - area of player 1
//   middle third - the logos of all assemblies float around here, in a frame that leaves
//                  out the top (headline) and bottom (instructions) eighth, where hands
//                  are hard to track
//   right third  - area of player 2
// People become player 1 by raising the left arm, player 2 by raising the right arm, and
// leave by raising both; stretching both arms out sideways changes the player's color. Everyone else is a spectator.
// A player grabs a logo in the middle and drags it into their own third. There the
// info text of the assembly is shown, with a signpost to it below (see Floorplan), and, at the outer edge, a "Team wählen" zone
// appears. Let go elsewhere in the area, the logo snaps to a place beside the zone and
// stays there for a while for reading, then drifts back to the middle.
// Dropping the logo on the zone (or holding it there for a moment) makes
// the player a member of that team: the info and the signpost remain and the logo stays in the
// player's area with a check mark. Picking the chosen logo up again gives up the
// choice, as long as not both players have chosen. Players only act for themselves: in
// the other player's area a logo shows no info, cannot be chosen and drifts back to the
// middle as soon as it is let go. When both players have chosen,
// a banner shows the pairing, then the calibration of the court (phase 2, see
// CalibrationPhase) and the game (phase 3, see PongPhase) follow. The players stay bound to their slots here; if one of them leaves or
// is gone for too long, it goes back to the team selection.
// While a player area is free, spectators may grab logos in the middle, too, but not take them
// out of it: the info of the logo is shown in a free player area, the one on the spectator's side
// of the screen if both are free.
// After a game, the players stay players, unless somebody is watching: then both slots are
// freed, and first the spectators, then the former players are asked to play (see Invitation).
//
// Tournament (see Tournament): the more matches a team has played in this round, the smaller its
// floating logo. As soon as a player has chosen a team, all teams that have not played against it
// in this round beg for being chosen by the other player: their logos grow and shiver now and then.
// While nobody is a player (there are only spectators, or nobody at all), something is faded in
// after PauseMs, by turns: the ranking for RankingMs, as soon as there has been a match in this
// round (until then the ranking of the test matches with simulated players, if there is one), and
// three rallies of two bots (see DemoRally). Without a ranking, there are only the rallies. As soon as
// somebody raises an arm during the rallies, the start screen is back at once, without fading.
//
// At the bottom of the frame with the logos, two buttons open the guide and the privacy statement
// (see InfoPages); while one of them is shown, nobody can grab logos, and no ranking or rally comes.
//
// Look: retro vector graphics, glowing lines on black (see Neon). Each player's
// color is also the color of their wire frame.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;

    internal sealed class TeamSelectionPhase
    {
        // --- sizes in depth space units ---
        private const double FloatSize = 26;      // logo floating in the middle, of a team without a match in this round
        private const double AreaSize = 56;       // logo held or lying in a player area
        private const double SelectedSize = 80;   // chosen team logo

        // --- logos of teams that have not played against the chosen one yet ---
        private const double BegScale = 1.25;
        private const long BegEveryMs = 2200;     // each logo shivers once in this time
        private const long BegShiverMs = 700;
        private const double BegAngle = 7;        // largest rotation, degrees

        // --- ranking and rally of two bots on the start screen, by turns ---
        private const long PauseMs = 37000;       // between them
        private const long RankingMs = 8000;
        private const long DemoMaxMs = 90000;     // for rallies that do not end

        // --- motion of the floating logos ---
        private const double DriftMinSpeed = 6;   // units per second
        private const double DriftMaxSpeed = 16;
        private const double WallRange = 12;      // walls of the middle third push logos away within this distance
        private const double WallForce = 100;     // units/s² at the wall
        private const double LogoRange = 5;       // extra distance between logo edges within which they push each other
        private const double LogoForce = 60;      // units/s² at contact
        private const double Spacing = 1.12;      // logos keep apart like circles slightly larger than their edge length, so corners rarely touch
        private const double ReturnSpeed = 60;    // free logo in a player area drifting back to the middle
        private const long ReturnDelayMs = 8000;  // ... after it has been lying there this long (time to read the info)
        private const double SnapRate = 8;        // how fast a logo let go in the own area snaps to its place beside the zone, 1/s

        // --- selection ---
        private const double DwellToSelectSeconds = 1.0;
        private const long PlayerAbsentResetMs = 5000;  // a chosen team is given up when the player is gone this long
        private const long TakeOverMs = 1000;           // somebody else may take over a lost player's slot after this
        private const long GestureHoldMs = 600;         // arms have to be up (or stretched out) this long
        private const long GestureRestMs = 200;         // arms have to be at rest this long before the next gesture
        private const double ReacquireRange = 60;       // a lost player is recognized again within this distance
        private const long ReadyDurationMs = 4000;      // how long the pairing is shown

        private const long LeaveHoldInGameMs = 2500;    // both arms up to leave during the game, where hands go up for high balls, too

        // --- asking people to play after a game ---
        private const long SpectatorMs = 1000;          // somebody seen for a shorter time may be a mistake of the sensor
        private const double InvitationTop = 0.54;      // position of the question, as parts of the screen height
        private const double InvitationBottom = 0.85;
        private const double InvitationMargin = 10;     // left and right of the dark background of the question

        /// <summary>
        /// Wire frames of spectators
        /// </summary>
        public static readonly Color NeutralColor = Neon.WithAlpha(Neon.Idle, 140);

        private enum State { Selecting, Ready, Done }

        private enum Show { None, Ranking, Demo }

        [Flags]
        private enum Arms { None = 0, Left = 1, Right = 2, Both = 3, Out = 4 }

        private sealed class GestureTrack
        {
            public long FirstSeenMs;
            public Arms Arms;
            public long SinceMs;
            public bool Armed;   // the arms have been at rest since the last gesture that had an effect
        }

        private readonly List<HabitatAssembly> assemblies;
        private readonly double width;
        private readonly double height;
        private readonly double third;
        private readonly double middleTop;      // frame of the floating logos
        private readonly double middleBottom;
        private readonly double textTop;        // of the instructions below the frame, with the buttons of the info pages above them
        private readonly InfoPages info;
        private readonly Floorplan floorplan = Floorplan.Load();
        private readonly Random random = new Random();

        private readonly HabitatAssembly[] selection = new HabitatAssembly[2];
        private readonly long[] lastSeenMs = new long[2];
        private readonly Color[] playerColors = { Neon.Idle, Neon.Idle };
        private readonly Color[] chosenColors = { Neon.Idle, Neon.Idle };   // kept while the player is lost for a moment
        private readonly bool[] playerPresent = new bool[2];
        private readonly ulong[] playerIds = new ulong[2];   // TrackingId bound to each player, 0 = free
        private readonly double[] lastX = new double[2];
        private readonly Dictionary<ulong, GestureTrack> gestures = new Dictionary<ulong, GestureTrack>();
        private readonly Invitation invitation = new Invitation();
        private State state = State.Selecting;
        private readonly DashStyle zoneDash = new DashStyle(new double[] { 3, 2 }, 0);
        private long readySinceMs;
        private long quietSinceMs;               // since then, nobody has been playing or asked to play, and nothing has been shown
        private Show show = Show.None;           // what is shown, or fading in or out
        private bool showWanted;                 // false while it fades out
        private long showSinceMs;
        private double showPart;                 // 0 = start screen, 1 = what is shown, in between while one fades into the other
        private bool demoNext;
        private bool armRaised;                  // by anybody in this frame, also before it counts as a gesture
        private readonly Dictionary<ulong, double> personX = new Dictionary<ulong, double>();   // where people stand on the screen
        private readonly Dictionary<ulong, Point> personHead = new Dictionary<ulong, Point>();  // where their heads are on the screen, if seen

        public TeamSelectionPhase(List<HabitatAssembly> assemblies, Tournament tournament, double width, double height)
        {
            this.assemblies = assemblies;
            this.Tournament = tournament;
            this.width = width;
            this.height = height;
            this.third = width / 3;
            this.middleTop = height / 8;
            this.textTop = height * 7 / 8;
            this.middleBottom = this.textTop - InfoPages.ButtonStripHeight;
            this.info = new InfoPages(width, height, new Rect(this.third, this.middleBottom, this.third, InfoPages.ButtonStripHeight));
            this.zoneDash.Freeze();

            // start on a loose grid in the middle third, so the logos do not begin in a heap
            int columns = Math.Max(1, (int)(this.third / (FloatSize * 1.35)));
            int rows = (assemblies.Count + columns - 1) / columns;
            double cellW = this.third / columns, cellH = (this.middleBottom - this.middleTop) / Math.Max(1, rows);
            for (int i = 0; i < assemblies.Count; i++)
            {
                HabitatAssembly a = assemblies[i];
                a.Size = a.TargetSize = this.FloatSizeOf(a);
                a.Center = new Point(this.third + (i % columns + 0.5) * cellW + (this.random.NextDouble() - 0.5) * 4,
                                     this.middleTop + (i / columns + 0.5) * cellH + (this.random.NextDouble() - 0.5) * 4);
                a.Velocity = this.RandomDrift();
            }
        }

        /// <summary>
        /// Raised when both players have chosen a team; arguments: team of player 1, team of player 2
        /// </summary>
        public event Action<HabitatAssembly, HabitatAssembly> MatchReady;

        /// <summary>
        /// Determines the sizes of the logos and the ranking
        /// </summary>
        public Tournament Tournament { get; set; }

        /// <summary>
        /// Matches with simulated players; their ranking is shown as long as there is no other one
        /// </summary>
        public Tournament TestTournament { get; set; }

        public IList<HabitatAssembly> Assemblies
        {
            get { return this.assemblies; }
        }

        /// <summary>
        /// Whether a hand of this body may pick up (or keep holding) this logo right now
        /// </summary>
        public bool CanGrab(HabitatAssembly a, ulong trackingId)
        {
            if (this.info.IsShown)
                return false;
            if (this.PlayerOf(trackingId) < 0)
                return this.MayBrowse(trackingId) && !a.IsSelected && this.PlayerAt(a.Center.X) < 0;

            // a chosen team logo may be picked up again to change one's mind, as long as not
            // both players have chosen (state Ready), but only by the player who chose it
            return this.state == State.Selecting && (!a.IsSelected || a.SelectedBy == this.PlayerOf(trackingId));
        }

        /// <summary>
        /// Whether a spectator may grab logos in the middle, to read their info in a free player area:
        /// while a player area is free and the start screen can be seen
        /// </summary>
        public bool MayBrowse(ulong trackingId)
        {
            return this.state == State.Selecting && this.PlayerOf(trackingId) < 0 && this.FreePlaces > 0 && this.show == Show.None && !this.info.IsShown;
        }

        /// <summary>
        /// Whether somebody may use the buttons of the guide and the privacy statement: on the start screen,
        /// players always, spectators while a player area is free (they must not hide the screen from players)
        /// </summary>
        public bool MayUseInfo(ulong trackingId)
        {
            return this.state == State.Selecting && this.show == Show.None && (this.PlayerOf(trackingId) >= 0 || this.FreePlaces > 0);
        }

        /// <summary>
        /// An open hand of somebody who may use the info buttons, see MayUseInfo; lights up the button under it
        /// </summary>
        public void InfoHandAt(Point hand)
        {
            this.info.HandAt(hand);
        }

        /// <summary>
        /// A fist of somebody who may use the info buttons: opens, switches or closes a page
        /// </summary>
        /// <returns>whether it was on a button</returns>
        public bool PressInfo(Point hand, long nowMs)
        {
            return this.info.Press(hand, nowMs);
        }

        /// <summary>
        /// Called when a hand lets go of a logo
        /// </summary>
        public void OnReleased(HabitatAssembly a, long nowMs)
        {
            a.ReleasedMs = nowMs;
            a.DwellSeconds = 0;

            if (this.IsOnOwnZone(a))
            {
                this.Select(a.Holder, a, nowMs);
                return;
            }

            if (a.Velocity.Length < DriftMinSpeed)
                a.Velocity = this.RandomDrift();
        }

        /// <summary>
        /// Assigns tracked bodies to the two player slots, once per frame before the hands are
        /// processed. People choose their slot with a gesture, held for GestureHoldMs:
        /// left arm up = player 1, right arm up = player 2, both arms up = leave the game,
        /// both arms stretched out = next player color (once per gesture).
        /// A slot is bound to one TrackingId and keeps it while that body is tracked, wherever
        /// it walks; an occupied slot cannot be taken. A player raising one arm stays the same
        /// player (it is just reaching up), and gestures with both arms do not count while holding a logo.
        /// If the slot's body is lost, the slot goes grey. A body newly tracked near that place
        /// takes it over without a gesture (the same person with a new id); anyone else may
        /// take it with the gesture after TakeOverMs; it is freed after PlayerAbsentResetMs.
        /// </summary>
        public void UpdatePlayers(long nowMs, IList<TrackedPerson> people)
        {
            this.armRaised = false;
            this.personX.Clear();
            this.personHead.Clear();
            foreach (var person in people)
            {
                this.armRaised |= person.LeftArmUp || person.RightArmUp;
                this.personX[person.TrackingId] = person.X;
                if (person.Head.HasValue)
                    this.personHead[person.TrackingId] = person.Head.Value;
            }

            this.UpdateGestures(nowMs, people);
            this.info.BeginFrame(nowMs, people.Count > 0, this.armRaised);

            for (int p = 0; p < 2; p++)
            {
                this.playerPresent[p] = false;
                this.playerColors[p] = Neon.Idle;
                if (this.playerIds[p] == 0)
                    continue;

                TrackedPerson player = null;
                foreach (var person in people)
                {
                    if (person.TrackingId == this.playerIds[p])
                        player = person;
                }

                // lost: the same person may be back with a new id
                for (int i = 0; i < people.Count && player == null; i++)
                {
                    if (this.PlayerOf(people[i].TrackingId) < 0
                        && this.gestures[people[i].TrackingId].FirstSeenMs > this.lastSeenMs[p]
                        && Math.Abs(people[i].X - this.lastX[p]) < ReacquireRange)
                        player = people[i];
                }

                if (player != null)
                    this.Bind(p, player, nowMs);
                else if (nowMs - this.lastSeenMs[p] > PlayerAbsentResetMs && !this.CeremonyRunning)
                    this.Leave(p, nowMs);
            }

            if (this.CeremonyRunning)
                return;

            foreach (var person in people)
            {
                GestureTrack track = this.gestures[person.TrackingId];
                if (!track.Armed || track.Arms == Arms.None || nowMs - track.SinceMs < GestureHoldMs)
                    continue;

                int player = this.PlayerOf(person.TrackingId);
                if (track.Arms == Arms.Both)
                {
                    if (player >= 0 && !this.IsHolding(person.TrackingId)
                        && (!this.GameRunning || nowMs - track.SinceMs >= LeaveHoldInGameMs))
                    {
                        this.Leave(player, nowMs);
                        track.Armed = false;
                    }
                }
                else if (track.Arms == Arms.Out)
                {
                    // later on, outstretched arms are used for the calibration
                    if (this.IsSelecting && player >= 0 && !this.IsHolding(person.TrackingId))
                    {
                        this.chosenColors[player] = this.playerColors[player] = this.NextColor(player);
                        track.Armed = false;
                    }
                }
                else if (player < 0 && this.invitation.MayJoin(person))
                {
                    int slot = track.Arms == Arms.Left ? 0 : 1;
                    if (this.invitation.IsActive && !person.IsSimulated && !this.IsFree(slot) && this.IsFree(1 - slot))
                        slot = 1 - slot;   // they were asked to raise any arm
                    if (this.playerIds[slot] == 0 || (!this.playerPresent[slot] && nowMs - this.lastSeenMs[slot] > TakeOverMs))
                    {
                        // a new player does not inherit the choice of the previous one
                        if (this.state == State.Selecting)
                            this.ClearPlayer(slot, nowMs);
                        this.chosenColors[slot] = person.Color;
                        if (this.playerIds[1 - slot] != 0 && this.chosenColors[1 - slot] == person.Color)
                            this.chosenColors[slot] = this.NextColor(slot);
                        this.Bind(slot, person, nowMs);
                        track.Armed = false;
                    }
                }
            }

            this.UpdateInvitation(nowMs, people);
        }

        /// <summary>
        /// Whether a simulated player may raise its arm: real people are asked first after a game
        /// </summary>
        public bool MaySimulatedJoin(long nowMs)
        {
            return this.invitation.MaySimulatedJoin(nowMs);
        }

        private int FreePlaces
        {
            get { return (this.IsFree(0) ? 1 : 0) + (this.IsFree(1) ? 1 : 0); }
        }

        private void UpdateInvitation(long nowMs, IList<TrackedPerson> people)
        {
            this.invitation.Update(nowMs, people, this.FreePlaces, person => this.IsSpectator(person, nowMs), id => this.PlayerOf(id) >= 0);
        }

        /// <summary>
        /// Whether somebody is a real person without a place
        /// </summary>
        private bool IsSpectator(TrackedPerson person, long nowMs)
        {
            GestureTrack track;
            return !person.IsSimulated && this.PlayerOf(person.TrackingId) < 0
                && this.gestures.TryGetValue(person.TrackingId, out track) && nowMs - track.FirstSeenMs >= SpectatorMs;
        }

        /// <summary>
        /// Keeps track of how long each person has been holding up which arms
        /// </summary>
        private void UpdateGestures(long nowMs, IList<TrackedPerson> people)
        {
            var gone = new List<ulong>(this.gestures.Keys);
            foreach (var person in people)
            {
                gone.Remove(person.TrackingId);

                GestureTrack track;
                if (!this.gestures.TryGetValue(person.TrackingId, out track))
                {
                    track = new GestureTrack { FirstSeenMs = nowMs, SinceMs = nowMs };
                    this.gestures[person.TrackingId] = track;
                }

                Arms arms = (person.LeftArmUp ? Arms.Left : Arms.None) | (person.RightArmUp ? Arms.Right : Arms.None);
                if (arms == Arms.None && person.ArmsOut)
                    arms = Arms.Out;
                if (arms != track.Arms)
                {
                    track.Arms = arms;
                    track.SinceMs = nowMs;
                }

                if (arms == Arms.None && nowMs - track.SinceMs >= GestureRestMs)
                    track.Armed = true;
            }

            foreach (ulong id in gone)
                this.gestures.Remove(id);
        }

        private void Bind(int player, TrackedPerson person, long nowMs)
        {
            this.playerIds[player] = person.TrackingId;
            this.playerPresent[player] = true;
            this.playerColors[player] = this.chosenColors[player];
            this.lastSeenMs[player] = nowMs;
            this.lastX[player] = person.X;
        }

        /// <summary>
        /// The color after the player's current one, skipping that of the other player
        /// </summary>
        private Color NextColor(int player)
        {
            Color[] colors = Neon.BodyColors;
            int next = Array.IndexOf(colors, this.chosenColors[player]) + 1;
            if (this.playerIds[1 - player] != 0 && colors[next % colors.Length] == this.chosenColors[1 - player])
                next++;
            return colors[next % colors.Length];
        }

        /// <summary>
        /// A player leaves the game; if both teams were already chosen, the match is off
        /// </summary>
        private void Leave(int player, long nowMs)
        {
            this.state = State.Selecting;
            this.ClearPlayer(player, nowMs);
            this.playerIds[player] = 0;
            this.playerPresent[player] = false;
            this.playerColors[player] = Neon.Idle;
        }

        /// <summary>
        /// Gives up the player's team and sends the logos lying in the area back to the middle
        /// </summary>
        private void ClearPlayer(int player, long nowMs)
        {
            this.Unselect(player, nowMs);
            foreach (var a in this.assemblies)
            {
                if (a.Holder == player && a.GrabbedBy == null)
                    a.Holder = -1;
            }
        }

        private bool IsHolding(ulong trackingId)
        {
            foreach (var a in this.assemblies)
            {
                if (a.GrabbedBy != null && a.GrabbedBy.TrackingId == trackingId)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether nobody is bound to this player slot
        /// </summary>
        public bool IsFree(int player)
        {
            return this.playerIds[player] == 0;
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
        /// True when the pairing has been shown and the next phase is on
        /// </summary>
        public bool IsDone
        {
            get { return this.state == State.Done; }
        }

        /// <summary>
        /// Set while the players are playing: leaving takes a longer gesture then
        /// </summary>
        public bool GameRunning { get; set; }

        /// <summary>
        /// Set while the winner and the ranking are shown: nobody can leave or join then. Winners raise
        /// both arms for joy, and whoever gets their phone to scan a badge may be out of sight for a while.
        /// </summary>
        public bool CeremonyRunning { get; set; }

        /// <summary>
        /// Back to the team selection after a game. The players stay players if nobody else is
        /// there; otherwise they make room, and people are asked to play, spectators first.
        /// </summary>
        public void Restart(long nowMs, IList<TrackedPerson> people)
        {
            this.Unselect(0, nowMs);
            this.Unselect(1, nowMs);
            this.state = State.Selecting;

            // the ranking has just been shown after the game: fade out from there; the rally comes next
            this.show = Show.Ranking;
            this.showPart = 1;
            this.showWanted = false;
            this.quietSinceMs = nowMs;
            this.demoNext = true;

            bool watched = false;
            foreach (var person in people)
                watched |= this.IsSpectator(person, nowMs);
            if (!watched)
                return;

            this.invitation.Start(this.playerIds);
            for (int p = 0; p < 2; p++)
            {
                // an arm still raised from the game does not count as a wish to play again
                GestureTrack track;
                if (this.gestures.TryGetValue(this.playerIds[p], out track))
                    track.Armed = false;
                this.Leave(p, nowMs);
            }

            this.UpdateInvitation(nowMs, people);
        }

        /// <summary>
        /// TrackingId of the body bound to a player slot, 0 if the slot is free
        /// </summary>
        public ulong TrackingIdOf(int player)
        {
            return this.playerIds[player];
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
            else if (this.state == State.Ready && nowMs - this.readySinceMs > ReadyDurationMs)
            {
                this.state = State.Done;
            }

            if (this.state != State.Selecting)
                this.info.Close();
            this.info.Update(dt);
            this.UpdateShow(nowMs, dt);

            foreach (var a in this.assemblies)
            {
                if (a.GrabbedBy != null)
                {
                    int holder = this.PlayerOf(a.GrabbedBy.TrackingId);
                    if (holder >= 0)
                        a.Holder = holder;
                    else
                        this.KeepInMiddle(a);   // held by a spectator
                }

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
                    Point slot = this.AreaSlot(a.SelectedBy);
                    a.Center += (slot - a.Center) * Math.Min(1, dt * 5);
                    a.TargetSize = SelectedSize;
                }
                else if (a.GrabbedBy != null)
                {
                    a.TargetSize = this.IsInOwnArea(a) ? AreaSize : this.FloatSizeOf(a);
                    this.UpdateDwell(a, dt, nowMs);
                }
                else
                {
                    int p = this.PlayerAt(a.Center.X);
                    if (p < 0)
                    {
                        a.Holder = -1;
                        a.TargetSize = this.FloatSizeOf(a);
                        this.Drift(a, dt);
                    }
                    else
                    {
                        a.TargetSize = this.IsInOwnArea(a) ? AreaSize : this.FloatSizeOf(a);
                        if (this.MayRest(a) && nowMs - a.ReleasedMs <= ReturnDelayMs)
                            a.Center += (this.RestSlot(p) - a.Center) * Math.Min(1, dt * SnapRate);
                        else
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

        /// <summary>
        /// Starts and ends the ranking and the rally of the bots, and fades them in and out
        /// </summary>
        private void UpdateShow(long nowMs, double dt)
        {
            // whoever wants to play right now does not have to wait for the rally
            if (this.show == Show.Demo && this.armRaised)
            {
                this.show = Show.None;
                this.showPart = 0;
                this.showWanted = false;
                this.quietSinceMs = nowMs;
            }

            // a single player is enough to keep them away; spectators do not matter, unless they read about a team
            if (this.state != State.Selecting || this.FreePlaces < 2 || this.invitation.IsActive || this.Browsed(0) != null || this.Browsed(1) != null
                || this.info.IsShown)
            {
                this.showWanted = false;
                this.quietSinceMs = nowMs;
            }
            else if (!this.showWanted && this.showPart == 0 && nowMs - this.quietSinceMs >= PauseMs)
            {
                Tournament unused;
                this.show = this.demoNext || this.RankingToShow(out unused) == null ? Show.Demo : Show.Ranking;
                this.demoNext = this.show == Show.Ranking;
                this.showWanted = true;
                this.showSinceMs = nowMs;
            }
            else if (this.showWanted && (this.show == Show.Ranking ? nowMs - this.showSinceMs >= RankingMs
                                                                   : this.DemoOver || nowMs - this.showSinceMs >= DemoMaxMs))
            {
                this.showWanted = false;
                this.quietSinceMs = nowMs;
            }

            this.showPart = Math.Max(0, Math.Min(1, this.showPart + (this.showWanted ? dt : -dt) / RankingTable.FadeSeconds));
            if (this.showPart == 0 && !this.showWanted)
                this.show = Show.None;
        }

        /// <summary>
        /// Size of a logo floating in the middle: smaller for teams that have played often, larger
        /// for those that beg for being chosen
        /// </summary>
        private double FloatSizeOf(HabitatAssembly a)
        {
            return FloatSize * this.Tournament.LogoScale(a.Id) * (this.IsBegging(a) ? BegScale : 1);
        }

        /// <summary>
        /// Whether a player has chosen a team this one has not played against in this round
        /// </summary>
        private bool IsBegging(HabitatAssembly a)
        {
            if (this.state != State.Selecting || a.IsSelected)
                return false;

            foreach (HabitatAssembly team in this.selection)
            {
                if (team != null && this.Tournament.MatchesBetween(team.Id, a.Id) == 0)
                    return true;
            }

            return false;
        }

        private void UpdateDwell(HabitatAssembly a, double dt, long nowMs)
        {
            if (!this.IsOnOwnZone(a))
            {
                a.DwellSeconds = 0;
                return;
            }

            a.DwellSeconds += dt;
            if (a.DwellSeconds >= DwellToSelectSeconds)
                this.Select(a.Holder, a, nowMs);
        }

        /// <summary>
        /// Whether the logo is in the area of the player who holds it or held it last
        /// </summary>
        private bool IsInOwnArea(HabitatAssembly a)
        {
            return a.Holder >= 0 && this.PlayerAt(a.Center.X) == a.Holder;
        }

        /// <summary>
        /// Whether the logo is on the visible selection zone of the player who holds it or
        /// held it last; nobody can choose a team for the other player
        /// </summary>
        private bool IsOnOwnZone(HabitatAssembly a)
        {
            return this.IsInOwnArea(a) && this.ZoneVisible(a.Holder) && this.SelectZone(a.Holder).Contains(a.Center);
        }

        /// <summary>
        /// Whether a free logo may stay in a player area for reading: only in the area of the
        /// player who put it there, while that player has no team yet, and only the latest one
        /// (there is room for one logo beside the zone)
        /// </summary>
        private bool MayRest(HabitatAssembly a)
        {
            if (!this.IsInOwnArea(a) || this.selection[a.Holder] != null)
                return false;

            foreach (var b in this.assemblies)
            {
                if (b != a && b.GrabbedBy == null && !b.IsSelected && b.Holder == a.Holder
                    && this.IsInOwnArea(b) && b.ReleasedMs > a.ReleasedMs)
                    return false;
            }

            return true;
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
        /// the walls of the middle frame and from other logos, bouncing as a last resort;
        /// let go outside the frame, it glides in
        /// </summary>
        /// <summary>
        /// Logos held by spectators stay in the frame in the middle
        /// </summary>
        private void KeepInMiddle(HabitatAssembly a)
        {
            double r = a.Size / 2;
            a.Center = new Point(Math.Max(this.third + r, Math.Min(2 * this.third - r, a.Center.X)),
                                 Math.Max(this.middleTop + r, Math.Min(this.middleBottom - r, a.Center.Y)));
        }

        /// <summary>
        /// The logo held by a spectator whose info is shown in a free player area, null if none. Each
        /// spectator's logo goes to the free area on their side of the screen, or else to the other
        /// free one; if two want the same area, the second one goes to the other one, if it is free.
        /// </summary>
        private HabitatAssembly Browsed(int player)
        {
            var result = new HabitatAssembly[2];
            var waiting = new List<HabitatAssembly>();
            foreach (var a in this.assemblies)
            {
                if (a.GrabbedBy == null || this.PlayerOf(a.GrabbedBy.TrackingId) >= 0)
                    continue;

                double x;
                int side = this.personX.TryGetValue(a.GrabbedBy.TrackingId, out x) && x < this.width / 2 ? 0 : 1;
                int area = this.IsFree(side) ? side : 1 - side;
                if (!this.IsFree(area))
                    continue;
                if (result[area] == null)
                    result[area] = a;
                else
                    waiting.Add(a);
            }

            foreach (var a in waiting)
            {
                for (int p = 0; p < 2; p++)
                {
                    if (this.IsFree(p) && result[p] == null)
                    {
                        result[p] = a;
                        break;
                    }
                }
            }

            return result[player];
        }

        private void Drift(HabitatAssembly a, double dt)
        {
            Vector v = a.Velocity;
            double r = a.Size / 2;
            double minX = this.third + r, maxX = 2 * this.third - r;
            double minY = this.middleTop + r, maxY = this.middleBottom - r;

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
            double glide = ReturnSpeed * dt;
            if (c.X < minX) { c.X = Math.Min(minX, a.Center.X + glide); v.X = Math.Abs(v.X); }
            if (c.X > maxX) { c.X = Math.Max(maxX, a.Center.X - glide); v.X = -Math.Abs(v.X); }
            if (c.Y < minY) { c.Y = Math.Min(minY, a.Center.Y + glide); v.Y = Math.Abs(v.Y); }
            if (c.Y > maxY) { c.Y = Math.Max(maxY, a.Center.Y - glide); v.Y = -Math.Abs(v.Y); }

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

        /// <summary>
        /// Place of the signpost: below the logo and the selection zone, above the label of the area
        /// </summary>
        private Rect SignpostPanel(int player)
        {
            double top = this.height * 0.735;
            return new Rect(this.AreaLeft(player) + 10, top, this.third - 20, this.height - 28 - top);
        }

        public Rect SelectZone(int player)
        {
            double w = 60, top = this.height * 0.40, h = this.height * 0.32;
            return player == 0 ? new Rect(8, top, w, h) : new Rect(this.width - 8 - w, top, w, h);
        }

        /// <summary>
        /// Place of a logo lying in a player area for reading: centered in the free space
        /// between the selection zone and the inner edge of the area
        /// </summary>
        private Point RestSlot(int player)
        {
            Rect zone = this.SelectZone(player);
            double x = player == 0 ? (zone.Right + this.third) / 2 : (2 * this.third + zone.Left) / 2;
            return new Point(x, this.AreaSlot(player).Y);
        }

        /// <summary>
        /// Center of a player area, where the chosen logo is
        /// </summary>
        private Point AreaSlot(int player)
        {
            return new Point(this.AreaLeft(player) + this.third / 2, this.height * 0.52);
        }

        /// <summary>
        /// The selection zone of a player is shown while the player has no team yet and
        /// a logo the player brought there is (held or lying) in the player's area
        /// </summary>
        private bool ZoneVisible(int player)
        {
            return this.state == State.Selecting && this.selection[player] == null && this.InfoCandidate(player) != null;
        }

        /// <summary>
        /// The logo whose info is shown in a player's area: a held one first, otherwise the
        /// one let go most recently; only logos brought there by the player themselves count
        /// </summary>
        private HabitatAssembly InfoCandidate(int player)
        {
            if (this.state != State.Selecting || this.selection[player] != null)
                return null;

            HabitatAssembly best = null;
            foreach (var a in this.assemblies)
            {
                if (a.IsSelected || a.Holder != player || !this.IsInOwnArea(a))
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

        /// <summary>
        /// Whether the latest picture shows the way to a team, and with it the place of HaveOne
        /// </summary>
        public bool ShowsSignpost { get; private set; }

        /// <summary>
        /// TrackingIds of those who are asked whether they want to play
        /// </summary>
        public IList<ulong> Addressed
        {
            get { return this.invitation.Addressed; }
        }

        public void Draw(DrawingContext dc, long nowMs)
        {
            this.ShowsSignpost = false;

            // nothing can be seen behind a page of the guide or the privacy statement
            if (this.info.Cover >= 1)
            {
                this.info.Draw(dc);
                return;
            }

            // nothing can be seen behind the complete ranking or rally (the rally is drawn by Scene, see DemoOpacity)
            if (this.showPart >= 1 && (this.show == Show.Demo || this.show == Show.Ranking && this.DrawRanking(dc)))
                return;

            this.DrawStartScreen(dc, nowMs);
            if (this.show == Show.Ranking && this.showPart > 0)
            {
                dc.PushOpacity(RankingTable.Opacity(this.showPart));
                this.DrawRanking(dc);
                dc.Pop();
            }
        }

        /// <summary>
        /// The rally of the bots is to be shown, or fading in or out
        /// </summary>
        public bool ShowsDemo
        {
            get { return this.show == Show.Demo; }
        }

        /// <summary>
        /// Opacity of the rallies of the bots, over everything else of the phase
        /// </summary>
        public double DemoOpacity
        {
            get { return this.show == Show.Demo ? RankingTable.Opacity(this.showPart) : 0; }
        }

        /// <summary>
        /// Set when the rallies of the bots are over
        /// </summary>
        public bool DemoOver { get; set; }

        /// <summary>
        /// The ranking of this round, or else that of the test matches; null if there has not been any match
        /// </summary>
        private List<Standing> RankingToShow(out Tournament shown)
        {
            shown = this.Tournament;
            List<Standing> standings = shown.Standings(this.assemblies);
            if (standings.Count == 0 && this.TestTournament != null)
            {
                shown = this.TestTournament;
                standings = shown.Standings(this.assemblies);
            }

            return standings.Count > 0 ? standings : null;
        }

        /// <returns>false if there has not been any match in this round</returns>
        private bool DrawRanking(DrawingContext dc)
        {
            Tournament shown;
            List<Standing> standings = this.RankingToShow(out shown);
            if (standings == null)
                return false;

            RankingTable.Draw(dc, this.width, this.height, standings, shown.CurrentRound, null, shown == this.TestTournament,
                              Lang.Pair("Spiel mit: linken Arm heben = Spieler 1, rechten Arm heben = Spieler 2",
                                        "Join in: raise your left arm = player 1, your right arm = player 2"));
            return true;
        }

        private void DrawStartScreen(DrawingContext dc, long nowMs)
        {
            this.DrawGrid(dc);
            this.DrawTexts(dc);

            for (int p = 0; p < 2; p++)
                this.DrawPlayerArea(dc, p, nowMs);

            // logos: free ones first, held ones on top
            foreach (var a in this.assemblies)
                if (a.GrabbedBy == null)
                    this.DrawLogo(dc, a, nowMs);
            foreach (var a in this.assemblies)
                if (a.GrabbedBy != null)
                    this.DrawLogo(dc, a, nowMs);

            for (int p = 0; p < 2; p++)
                if (this.selection[p] != null)
                    this.DrawCheck(dc, this.selection[p]);

            if (this.state == State.Ready)
                this.DrawReadyBanner(dc, nowMs);
            else
                this.info.Draw(dc);

            // dark background for the question whether somebody wants to play, behind the wire frames;
            // narrower than the screen, so the frames of the player areas stay visible
            if (this.invitation.IsActive && this.FreePlaces == 2 && !this.invitation.UsesBubbles(this.personHead))
            {
                dc.DrawRectangle(Neon.Brush(Colors.Black, 225), null,
                                 new Rect(InvitationMargin, this.height * InvitationTop - 4, this.width - 2 * InvitationMargin,
                                          this.height * (InvitationBottom - InvitationTop) + 4));
            }
        }

        /// <summary>
        /// Color of a spectator's wire frame: grey, flashing white while asked to play
        /// </summary>
        public Color SpectatorColor(ulong trackingId, long nowMs)
        {
            return Neon.Mix(NeutralColor, Neon.White, this.invitation.FlashOf(trackingId, nowMs));
        }

        /// <summary>
        /// The question whether somebody wants to play, on top of everything: in a speech bubble at the
        /// head of whoever is meant (see Invitation.Bubbles), or else in large letters. When the
        /// first one has joined, the large letters move to the area of the free player, because the logos are needed.
        /// </summary>
        public void DrawInvitation(DrawingContext dc, long nowMs)
        {
            if (this.info.Cover >= 1)
                return;
            dc.PushOpacity(1 - this.info.Cover);
            this.DrawQuestion(dc, nowMs);
            dc.Pop();
        }

        private void DrawQuestion(DrawingContext dc, long nowMs)
        {
            double top = this.height * InvitationTop;
            if (this.invitation.UsesBubbles(this.personHead))
                this.invitation.DrawBubbles(dc, this.personHead, new Rect(0, 0, this.width, this.height), nowMs);
            else if (this.FreePlaces == 2)
                this.invitation.Draw(dc, new Rect(InvitationMargin, top, this.width - 2 * InvitationMargin, 0), true, nowMs);
            else if (this.FreePlaces == 1)
                this.invitation.Draw(dc, new Rect(this.AreaLeft(this.IsFree(0) ? 0 : 1) + 8, top, this.third - 16, 0), false, nowMs);
        }

        /// <summary>
        /// Faint vector grid with a frame, where the logos float
        /// </summary>
        private void DrawGrid(DrawingContext dc)
        {
            Pen grid = Neon.Pen(Neon.White, 0.5, 22);
            double step = this.third / 6;
            for (double x = this.third + step; x < 2 * this.third - 1; x += step)
                dc.DrawLine(grid, new Point(x, this.middleTop), new Point(x, this.middleBottom));
            for (double y = this.middleTop + step; y < this.middleBottom - 1; y += step)
                dc.DrawLine(grid, new Point(this.third, y), new Point(2 * this.third, y));
            dc.DrawRectangle(null, Neon.Pen(Neon.White, 0.8, 90),
                             new Rect(this.third + 1, this.middleTop, this.third - 2, this.textTop - this.middleTop));
        }

        /// <summary>
        /// Headline above and instructions below the middle frame
        /// </summary>
        private void DrawTexts(DrawingContext dc)
        {
            double left = this.third + 4, w = this.third - 8;
            var head = Neon.Text(Lang.Pair("Mach mit beim 3D-Pong-Turnier des Bits&Bäume/\u200Babout:freedom-Habitats!",
                                           "Join the 3D Pong tournament of the Bits&Bäume/\u200Babout:freedom habitat!"),
                                 Neon.Heading, 9, Neon.Green, w, TextAlignment.Center);
            Neon.DrawText(dc, head, new Point(left, (this.middleTop - head.Height) / 2), Neon.Green);

            var help = Neon.Text(Lang.Pair("Linken Arm heben: Spieler 1 werden\nRechten Arm heben: Spieler 2 werden\nBeide Arme heben: aussteigen\nArme ausstrecken: Spielerfarbe wechseln",
                                           "Raise your left arm: become player 1\nRaise your right arm: become player 2\nRaise both arms: leave\nStretch your arms out: change color"),
                                 Neon.Body, 7.5, Neon.White, w, TextAlignment.Center);
            Neon.DrawText(dc, help, new Point(left, this.textTop + 3), Neon.White, false);
        }

        private void DrawPlayerArea(DrawingContext dc, int p, long nowMs)
        {
            double left = this.AreaLeft(p);
            Color color = this.playerColors[p];

            // frame of the area
            Neon.Rectangle(dc, new Rect(left + 3, 3, this.third - 6, this.height - 6), color, this.playerPresent[p] ? 1.2 : 0.6);

            // label at the bottom
            var label = Neon.Text(Lang.Concat(Lang.Pair("SPIELER ", "PLAYER "), p + 1), Neon.Heading, 11, color, this.third, TextAlignment.Center);
            Neon.DrawText(dc, label, new Point(left, this.height - 24), color);

            HabitatAssembly team = this.selection[p];
            if (team != null)
            {
                this.DrawInfo(dc, p, team, color);
                this.DrawSignpost(dc, p, team, color, nowMs);
            }

            if (this.state != State.Selecting)
                return;

            if (team != null)
            {
                double y = this.AreaSlot(p).Y + SelectedSize / 2 + 5;
                var title = Neon.Text(Lang.Pair("DEIN TEAM", "YOUR TEAM"), Neon.Heading, 8, color, this.third, TextAlignment.Center);
                Neon.DrawText(dc, title, new Point(left, y), color);
                var name = Neon.Text(team.ShortName.ToUpperInvariant(), Neon.Heading, 10, Neon.White, this.third - 12, TextAlignment.Center);
                Neon.DrawText(dc, name, new Point(left + 6, y + title.Height + 2), color);

                var change = Neon.Text(Lang.Pair("Doch ein anderes Team? Logo greifen und zurück in die Mitte ziehen.",
                                                 "Another team after all? Grab the logo and drag it back to the middle."),
                                       Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), this.third - 24, TextAlignment.Center);
                Neon.DrawText(dc, change, new Point(left + 12, this.SignpostPanel(p).Y - 1 - change.Height), color, false);
                return;
            }

            HabitatAssembly candidate = this.InfoCandidate(p);
            HabitatAssembly browsed = this.IsFree(p) ? this.Browsed(p) : null;
            if (browsed != null)
            {
                // a spectator reads about a team; they may become this player right away
                this.DrawInfo(dc, p, browsed, Neon.White);
                if (!this.invitation.IsActive)   // the question whether somebody wants to play needs the space
                    this.DrawSignpost(dc, p, browsed, Neon.White, nowMs);
            }

            if (candidate == null)
            {
                // blinking prompt, like an arcade attract screen
                bool on = (nowMs / 700) % 2 == 0;
                string prompt = !this.IsFree(p) ? Lang.Pair("SCHNAPP DIR EIN LOGO AUS DER MITTE UND ZIEH ES HIERHER", "GRAB A LOGO FROM THE MIDDLE AND DRAG IT HERE")
                              : p == 0 ? Lang.Pair("HEB DEN LINKEN ARM, UM SPIELER\u00A01 ZU WERDEN", "RAISE YOUR LEFT ARM TO BECOME PLAYER\u00A01")
                              : Lang.Pair("HEB DEN RECHTEN ARM, UM SPIELER\u00A02 ZU WERDEN", "RAISE YOUR RIGHT ARM TO BECOME PLAYER\u00A02");
                var hint = Neon.Text(prompt, Neon.Heading, 8,
                                     Neon.WithAlpha(this.IsFree(p) ? Neon.White : color, on ? (byte)230 : (byte)110), this.third - 30, TextAlignment.Center);
                Neon.DrawText(dc, hint, new Point(left + 15, this.height * 0.44), color, on);

                if (!this.IsFree(p))
                {
                    var leave = Neon.Text(Lang.Pair("Wenn du doch nicht spielen möchtest, hebe beide Arme.",
                                                    "If you don't want to play after all, raise both arms."),
                                          Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), this.third - 30, TextAlignment.Center);
                    Neon.DrawText(dc, leave, new Point(left + 15, this.height * 0.44 + hint.Height + 10), color, false);
                }

                return;
            }

            this.DrawInfo(dc, p, candidate, color);
            this.DrawSignpost(dc, p, candidate, color, nowMs);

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

            var zoneText = Neon.Text(Lang.Pair("TEAM\nWÄHLEN", "CHOOSE\nTEAM"), Neon.Heading, 8, Neon.Green, zone.Width, TextAlignment.Center);
            Neon.DrawText(dc, zoneText, new Point(zone.X, zone.Y + (zone.Height - zoneText.Height) / 2), Neon.Green);
        }

        /// <summary>
        /// Name and info text of a team at the top of a player area, without a frame
        /// </summary>
        private void DrawInfo(DrawingContext dc, int p, HabitatAssembly team, Color color)
        {
            Rect panel = this.InfoPanel(p);
            var head = Neon.Text(team.Name.ToUpperInvariant(), Neon.Heading, 8, color, panel.Width, TextAlignment.Left, 30);
            Neon.DrawText(dc, head, panel.TopLeft, color);

            string infoText = string.IsNullOrEmpty(team.Info) ? Lang.Pair("(Infotext folgt)", "(info to follow)")
                            : string.IsNullOrEmpty(team.InfoEnglish) ? team.Info : Lang.SlowPair(team.Info, team.InfoEnglish);
            var info = Neon.Text(infoText, Neon.Body, 7.5, Neon.White, panel.Width, TextAlignment.Left,
                                 Math.Max(10, panel.Height - head.Height - 6), TextTrimming.WordEllipsis);
            Neon.DrawText(dc, info, new Point(panel.X, panel.Y + head.Height + 5), Neon.White, false);
        }

        /// <summary>
        /// The way to a team, if its place in the habitat is known
        /// </summary>
        private void DrawSignpost(DrawingContext dc, int p, HabitatAssembly team, Color color, long nowMs)
        {
            if (!this.floorplan.Shows(team))
                return;
            this.floorplan.Draw(dc, this.SignpostPanel(p), team, color, nowMs);
            this.ShowsSignpost = true;
        }

        private void DrawLogo(DrawingContext dc, HabitatAssembly a, long nowMs)
        {
            var rect = new Rect(a.Center.X - a.Size / 2, a.Center.Y - a.Size / 2, a.Size, a.Size);

            // only drawn shivering, its position stays the same; one after the other, not all at once
            long phase = (nowMs + this.assemblies.IndexOf(a) * BegEveryMs * 7 / this.assemblies.Count) % BegEveryMs;
            bool shivers = phase < BegShiverMs && a.GrabbedBy == null && this.PlayerAt(a.Center.X) < 0 && this.IsBegging(a);
            if (shivers)
            {
                double strength = Math.Sin(Math.PI * phase / BegShiverMs);
                var turn = new RotateTransform(BegAngle * strength * Math.Sin(phase * 2 * Math.PI / 140), a.Center.X, a.Center.Y);
                turn.Freeze();
                dc.PushTransform(turn);
            }

            dc.DrawImage(a.Logo, rect);
            if (shivers)
                dc.Pop();

            if (a.IsSelected)
            {
                Neon.Rectangle(dc, rect, this.playerColors[a.SelectedBy], 1.5);
            }
            else if (a.GrabbedBy != null)
            {
                Neon.Rectangle(dc, rect, this.IsInOwnArea(a) ? this.playerColors[a.Holder] : Neon.White, 1);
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
            var note = Neon.Text(Lang.Concat(Lang.Pair("Gleich wird das Spielfeld eingerichtet: ", "Setting up the court in "), rest, " s"),
                                 Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), box.Width - 8, TextAlignment.Center);
            Neon.DrawText(dc, note, new Point(box.X + 4, y), Neon.White, false);
        }
    }
}
