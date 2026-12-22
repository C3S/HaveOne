// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Phase 3: 3D-Pong on the calibrated court.
//
// The ball flies through the box between the two players and bounces off its floor, top
// and side walls. Each hand of a player moves a square paddle in the player's end of the
// box. The ball gets faster and the paddles get smaller with every return; where the ball
// hits the paddle determines where it flies. If a player misses it, the other one scores. Who scores PointsToWin first wins.
// The result is recorded in the tournament at once. Then the winner is shown together with the
// latest matches between the two teams and the badges of the congress (that for the winner only after
// the first match of the two teams in this round); then the ranking.
//
// The simulation works in court coordinates (meters):
//   X = along the court, negative on the side of player 1, positive on that of player 2
//   Y = height above the floor of the box
//   Z = across, 0 in the middle
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using Microsoft.Kinect;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Media3D;

    internal sealed class PongPhase
    {
        // --- rules ---
        private const int PointsToWin = 5;
        private const double CountdownSeconds = 3;
        private const double PointSeconds = 1.5;        // pause after a point
        private const double ServeSeconds = 1.5;        // how long the ball waits at the server's end
        private const double OverSeconds = 12;          // how long the winner is shown
        private const double OneBadgeSeconds = 20;      // ... with badges: time to get a phone and scan them
        private const double TwoBadgesSeconds = 30;
        private const double RankingSeconds = 8;
        private const int DemoRallies = 3;              // in the demonstration on the start screen
        private const int LastMatchCount = 5;           // matches between the two teams shown with the winner

        // --- ball and paddles, meters and seconds ---
        private const double BallRadius = 0.09;
        private const double LargePaddle = 0.2;         // half the edge length at StartSpeed
        private const double SmallPaddle = LargePaddle / 3;   // ... at MaxSpeed: a ninth of the area
        private const double StartSpeed = 1.3;
        private const double SpeedUp = 1.07;            // per return
        private const double MaxSpeed = 3.5;
        private const double Steering = 0.7;            // sideways direction for a hit at the edge of the paddle

        // --- hands ---
        private const double HandSmoothing = 0.5;       // part of the way to the new position per frame when the hand is almost still, against jitter
        private const double FastHand = 0.05;           // from this way per frame on, meters, the paddle follows at once
        private const double HandKeepSeconds = 0.4;     // a paddle stays this long when its hand is hidden

        // --- player at the left or right edge of the sensor's picture ---
        private const double EdgeSeconds = 0.3;         // has to be there this long before the hint comes, against flicker
        private const double EdgeHintSeconds = 1.5;     // the hint stays this long afterwards

        private enum State { Off, Countdown, Serve, Play, Point, Over, Ranking }

        private sealed class Paddle
        {
            public double Y, Z;
            public double UnseenSeconds = double.MaxValue;
            public double FlashSeconds;

            public bool IsActive
            {
                get { return this.UnseenSeconds <= HandKeepSeconds; }
            }
        }

        private readonly double width;
        private readonly double height;
        private readonly Func<Point3D, Point> project;
        private readonly Random random = new Random();

        private readonly Paddle[,] paddles = new Paddle[2, 2];   // player, hand
        private readonly HabitatAssembly[] teams = new HabitatAssembly[2];
        private readonly int[] score = new int[2];
        private readonly bool[] visible = new bool[2];
        private readonly bool[] atSideEdge = new bool[2];
        private readonly double[] atSideEdgeSeconds = new double[2];
        private readonly double[] edgeHintSeconds = new double[2];   // how long the hint is still shown
        private readonly Color[] colors = { Neon.Idle, Neon.Idle };   // kept when a player is not seen any more
        private readonly Badges badges;
        private Tournament tournament;
        private IList<HabitatAssembly> allTeams;
        private bool isTest;
        private bool isDemo;        // a few rallies of two bots on the start screen, see DemoRally

        // after the match
        private List<MatchResult> lastMatches = new List<MatchResult>();
        private List<Standing> standings = new List<Standing>();
        private bool showParticipantBadge;
        private bool showWinnerBadge;
        private Court court;
        private State state = State.Off;
        private double stateSeconds;
        private int server;         // by chance for the first ball, then alternating
        private int lastScorer;
        private Point3D ball;
        private Vector3D velocity;
        private double ballSpeed = StartSpeed;   // of the current rally, also while the ball rests after a point

        /// <param name="width">width of the screen (depth space)</param>
        /// <param name="height">height of the screen (depth space)</param>
        /// <param name="project">maps camera space to the screen</param>
        /// <param name="badges">shown together with the winner</param>
        public PongPhase(double width, double height, Func<Point3D, Point> project, Badges badges)
        {
            this.badges = badges;
            this.width = width;
            this.height = height;
            this.project = project;
        }

        public bool IsRunning
        {
            get { return this.state != State.Off; }
        }

        /// <summary>
        /// True when the match is over and the winner and the ranking have been shown long enough
        /// </summary>
        public bool IsFinished
        {
            get { return this.state == State.Ranking && this.stateSeconds > RankingSeconds; }
        }

        /// <summary>
        /// True when the match is over, while the winner and the ranking are shown
        /// </summary>
        public bool IsOver
        {
            get { return this.state == State.Over || this.state == State.Ranking; }
        }

        public int ScoreOf(int player)
        {
            return this.score[player];
        }

        /// <summary>
        /// Ball in court coordinates
        /// </summary>
        public Point3D Ball
        {
            get { return this.ball; }
        }

        public Vector3D Velocity
        {
            get { return this.velocity; }
        }

        /// <summary>
        /// The player who has won the match, as long as it is over
        /// </summary>
        public int Winner
        {
            get { return this.lastScorer; }
        }

        /// <summary>
        /// True while the winner is shown, before the ranking
        /// </summary>
        public bool ShowsWinner
        {
            get { return this.state == State.Over; }
        }

        /// <summary>
        /// Where the ball is in the room (see Court.InRoom) after a short time, for the moving head,
        /// which is always a bit late
        /// </summary>
        /// <param name="lead">seconds</param>
        public Point3D BallInRoom(double lead)
        {
            double limit = this.HalfLength - BallRadius, side = this.HalfWidth - BallRadius;
            Vector3D way = this.state == State.Play ? this.velocity * lead : new Vector3D();
            double x = Clamp(this.ball.X + way.X, -limit, limit);   // nobody knows yet where a player will return it to
            double z = this.ball.Z + way.Z, unused = 0;
            Reflect(ref z, ref unused, -side, side);
            return this.court.InRoom(x / this.HalfLength, z / this.HalfWidth, 0);
        }

        private double HalfLength
        {
            get { return this.court.Length / 2; }
        }

        private double HalfWidth
        {
            get { return this.court.Width / 2; }
        }

        /// <summary>
        /// Half the edge length of the paddles: they shrink as the ball gets faster
        /// </summary>
        private double PaddleHalf
        {
            get { return LargePaddle + (SmallPaddle - LargePaddle) * (this.ballSpeed - StartSpeed) / (MaxSpeed - StartSpeed); }
        }

        private double Bottom
        {
            get { return 0; }
        }

        private double Top
        {
            get { return this.court.Height; }
        }

        /// <param name="tournament">where the result is recorded</param>
        /// <param name="allTeams">for the ranking</param>
        /// <param name="isTest">with a simulated player: shows which pictures of badges are missing, and that the ranking is a test</param>
        public void Start(Court court, HabitatAssembly team1, HabitatAssembly team2, Tournament tournament, IList<HabitatAssembly> allTeams, bool isTest)
        {
            this.isDemo = false;
            this.tournament = tournament;
            this.allTeams = allTeams;
            this.isTest = isTest;
            this.court = court;
            this.teams[0] = team1;
            this.teams[1] = team2;
            this.score[0] = this.score[1] = 0;
            for (int p = 0; p < 2; p++)
                for (int hand = 0; hand < 2; hand++)
                    this.paddles[p, hand] = new Paddle();
            this.server = this.random.Next(2);
            this.PlaceBall();
            this.Enter(State.Countdown);
        }

        /// <summary>
        /// Starts DemoRallies rallies for the demonstration on the start screen: no teams, no score, nothing is recorded
        /// </summary>
        public void StartDemo(Court court)
        {
            this.isDemo = true;
            this.tournament = null;
            this.court = court;
            this.teams[0] = this.teams[1] = null;
            this.score[0] = this.score[1] = 0;
            for (int p = 0; p < 2; p++)
                for (int hand = 0; hand < 2; hand++)
                    this.paddles[p, hand] = new Paddle();
            this.server = this.random.Next(2);
            this.PlaceBall();
            this.Enter(State.Serve);
        }

        /// <summary>
        /// True when the last rally of the demonstration is over and the missed ball has been seen for a moment
        /// </summary>
        public bool IsDemoOver
        {
            get { return this.isDemo && this.state == State.Point && this.stateSeconds >= PointSeconds && this.score[0] + this.score[1] >= DemoRallies; }
        }

        /// <summary>
        /// Tells the game, once per frame, whether a player is cut off at the left or right edge of the
        /// sensor's picture: then a hint at their end asks them to move to the middle, as a hand
        /// there gets lost easily, and with it its paddle
        /// </summary>
        public void SetAtSideEdge(int player, bool atEdge)
        {
            this.atSideEdge[player] = atEdge;
        }

        public void Stop()
        {
            this.state = State.Off;
        }

        /// <summary>
        /// Advances the game by one frame
        /// </summary>
        public void Update(double dt, PlayerPose[] players)
        {
            if (this.state == State.Off)
                return;

            dt = Math.Max(0, Math.Min(0.1, dt));
            for (int p = 0; p < 2; p++)
            {
                this.visible[p] = players[p].Joints != null;
                if (this.visible[p])
                    this.colors[p] = players[p].Color;
                this.UpdatePaddle(this.paddles[p, 0], players[p], JointType.HandLeft, dt);
                this.UpdatePaddle(this.paddles[p, 1], players[p], JointType.HandRight, dt);

                this.atSideEdgeSeconds[p] = this.atSideEdge[p] && this.visible[p] ? this.atSideEdgeSeconds[p] + dt : 0;
                this.edgeHintSeconds[p] = this.atSideEdgeSeconds[p] >= EdgeSeconds ? EdgeHintSeconds : Math.Max(0, this.edgeHintSeconds[p] - dt);
            }

            // the game waits while a player is lost
            if (!this.IsOver && !(this.visible[0] && this.visible[1]))
                return;

            this.stateSeconds += dt;
            switch (this.state)
            {
                case State.Countdown:
                case State.Serve:
                    if (this.stateSeconds >= (this.state == State.Countdown ? CountdownSeconds : ServeSeconds))
                    {
                        this.Serve();
                        this.Enter(State.Play);
                    }

                    break;

                case State.Play:
                    this.MoveBall(dt);
                    break;

                case State.Point:
                    if (this.stateSeconds >= PointSeconds && !this.IsDemoOver)
                    {
                        this.PlaceBall();
                        this.Enter(State.Serve);
                    }

                    break;

                case State.Over:
                    if (this.stateSeconds >= this.CeremonySeconds)
                    {
                        this.standings = this.tournament.Standings(this.allTeams);
                        this.Enter(State.Ranking);
                    }

                    break;
            }
        }

        /// <summary>
        /// Where a player should hold a hand now (camera space, before the player is moved to the
        /// end of the court): where the ball will arrive, or the middle while it flies away. For
        /// the simulated player.
        /// </summary>
        public Point3D GoalFor(int player, out bool coming)
        {
            double end = player == 0 ? -this.HalfLength : this.HalfLength;
            coming = this.state == State.Play && this.velocity.X * end > 0;
            return (coming ? this.ToCamera(new Point3D(end, this.ball.Y, this.ball.Z))
                           : this.ToCamera(new Point3D(end, (this.Bottom + this.Top) / 2, 0))) - this.court.Shift[player];
        }

        /// <summary>
        /// Point in a player's end of the box (camera space, as for GoalFor); across and up: 0 to 1
        /// </summary>
        public Point3D PointInEnd(int player, double across, double up)
        {
            return this.ToCamera(new Point3D(player == 0 ? -this.HalfLength : this.HalfLength,
                                             this.Bottom + up * (this.Top - this.Bottom), (across * 2 - 1) * this.HalfWidth)) - this.court.Shift[player];
        }

        // ---------------------------------------------------------------------
        // game
        // ---------------------------------------------------------------------

        private void Enter(State next)
        {
            this.state = next;
            this.stateSeconds = 0;
        }

        private void UpdatePaddle(Paddle paddle, PlayerPose player, JointType hand, double dt)
        {
            paddle.FlashSeconds = Math.Max(0, paddle.FlashSeconds - dt);
            if (player.Joints == null || !player.IsTracked(hand))
            {
                paddle.UnseenSeconds += dt;
                return;
            }

            Vector3D d = player[hand] - this.court.BottomCenter;
            double y = Clamp(Vector3D.DotProduct(d, this.court.Up), this.Bottom, this.Top);
            double z = Clamp(Vector3D.DotProduct(d, this.court.Side), -this.HalfWidth, this.HalfWidth);
            double way = Math.Max(Math.Abs(y - paddle.Y), Math.Abs(z - paddle.Z));
            double part = paddle.IsActive ? Math.Min(1, HandSmoothing + (1 - HandSmoothing) * way / FastHand) : 1;
            paddle.Y += (y - paddle.Y) * part;
            paddle.Z += (z - paddle.Z) * part;
            paddle.UnseenSeconds = 0;
        }

        /// <summary>
        /// Puts the ball in front of the server's end
        /// </summary>
        private void PlaceBall()
        {
            double x = this.HalfLength - BallRadius;
            this.ball = new Point3D(this.server == 0 ? -x : x, (this.Bottom + this.Top) / 2, 0);
            this.ballSpeed = StartSpeed;
            this.velocity = new Vector3D();
        }

        private void Serve()
        {
            var direction = new Vector3D(this.server == 0 ? 1 : -1, (this.random.NextDouble() - 0.5) * 0.5, (this.random.NextDouble() - 0.5) * 0.7);
            direction.Normalize();
            this.velocity = direction * this.ballSpeed;
        }

        private void MoveBall(double dt)
        {
            double limit = this.HalfLength - BallRadius;
            Point3D next = this.ball + this.velocity * dt;

            if (Math.Abs(next.X) >= limit && next.X * this.velocity.X > 0)
            {
                // position when the ball reaches the end of the box
                int player = this.velocity.X < 0 ? 0 : 1;
                double end = player == 0 ? -limit : limit;
                double time = Clamp((end - this.ball.X) / this.velocity.X, 0, dt);
                Point3D hit = this.Bounce(this.ball + this.velocity * time);
                hit.X = end;

                Paddle paddle = this.PaddleAt(player, hit);
                if (paddle == null)
                {
                    this.ball = hit;
                    this.Score(1 - player);
                    return;
                }

                this.Return(player, paddle, hit);
                next = hit + this.velocity * (dt - time);
            }

            this.ball = this.Bounce(next);
        }

        /// <summary>
        /// Reflects the ball off the floor, the top and the side walls
        /// </summary>
        private Point3D Bounce(Point3D p)
        {
            double y = p.Y, z = p.Z, vy = this.velocity.Y, vz = this.velocity.Z;
            Reflect(ref y, ref vy, this.Bottom + BallRadius, this.Top - BallRadius);
            Reflect(ref z, ref vz, -this.HalfWidth + BallRadius, this.HalfWidth - BallRadius);
            this.velocity = new Vector3D(this.velocity.X, vy, vz);
            return new Point3D(p.X, y, z);
        }

        private static void Reflect(ref double position, ref double speed, double min, double max)
        {
            if (position < min)
            {
                position = Math.Min(max, 2 * min - position);
                speed = Math.Abs(speed);
            }
            else if (position > max)
            {
                position = Math.Max(min, 2 * max - position);
                speed = -Math.Abs(speed);
            }
        }

        /// <summary>
        /// The player's paddle that hits the ball, the nearer one if both do; null for a miss
        /// </summary>
        private Paddle PaddleAt(int player, Point3D p)
        {
            Paddle best = null;
            double bestDistance = this.PaddleHalf + BallRadius;   // touching with its edge counts
            for (int hand = 0; hand < 2; hand++)
            {
                Paddle paddle = this.paddles[player, hand];
                double distance = Math.Max(Math.Abs(p.Y - paddle.Y), Math.Abs(p.Z - paddle.Z));
                if (paddle.IsActive && distance <= bestDistance)
                {
                    best = paddle;
                    bestDistance = distance;
                }
            }

            return best;
        }

        private void Return(int player, Paddle paddle, Point3D hit)
        {
            double reach = this.PaddleHalf + BallRadius;
            Vector3D old = this.velocity;
            old.Normalize();
            var direction = new Vector3D(
                player == 0 ? 1 : -1,
                old.Y * 0.5 + (hit.Y - paddle.Y) / reach * Steering,
                old.Z * 0.5 + (hit.Z - paddle.Z) / reach * Steering);
            direction.Normalize();
            this.ballSpeed = Math.Min(MaxSpeed, this.ballSpeed * SpeedUp);
            this.velocity = direction * this.ballSpeed;
            paddle.FlashSeconds = 0.25;
        }

        private void Score(int player)
        {
            if (this.isDemo)
            {
                // only counts the rallies; nobody wins
                this.score[player]++;
                this.lastScorer = player;
                this.server = 1 - this.server;
                this.velocity = new Vector3D();
                this.Enter(State.Point);
                return;
            }

            this.score[player]++;
            this.lastScorer = player;
            this.server = 1 - this.server;
            this.velocity = new Vector3D();
            if (this.score[player] < PointsToWin)
            {
                this.Enter(State.Point);
                return;
            }

            string one = this.teams[0].Id, two = this.teams[1].Id;
            this.tournament.Record(one, two, this.score[0], this.score[1]);
            this.lastMatches = this.tournament.LastMatches(one, two, LastMatchCount);
            this.showParticipantBadge = this.badges.HasParticipant || this.isTest;
            this.showWinnerBadge = this.tournament.MatchesBetween(one, two) == 1 && (this.badges.HasWinner || this.isTest);
            this.Enter(State.Over);
        }

        private double CeremonySeconds
        {
            get { return this.showParticipantBadge && this.showWinnerBadge ? TwoBadgesSeconds : this.ShowsBadge ? OneBadgeSeconds : OverSeconds; }
        }

        private bool ShowsBadge
        {
            get { return this.showParticipantBadge || this.showWinnerBadge; }
        }

        private static double Clamp(double value, double min, double max)
        {
            return Math.Max(min, Math.Min(max, value));
        }

        private Point3D ToCamera(Point3D p)
        {
            return this.court.BottomCenter + this.court.Axis * p.X + this.court.Up * p.Y + this.court.Side * p.Z;
        }

        // ---------------------------------------------------------------------
        // drawing
        // ---------------------------------------------------------------------

        /// <summary>
        /// Draws the box, the paddles and the ball
        /// </summary>
        public void Draw(DrawingContext dc, PlayerPose[] players)
        {
            if (this.state == State.Off)
                return;

            this.DrawBox(dc, players);
            if (!this.IsOver)
            {
                this.DrawBallGuides(dc);
                for (int p = 0; p < 2; p++)
                    for (int hand = 0; hand < 2; hand++)
                        this.DrawPaddle(dc, p, this.paddles[p, hand], players[p].Color);
                for (int p = 0; p < 2; p++)
                {
                    this.DrawHandLine(dc, p, this.paddles[p, 0], players[p], JointType.HandLeft);
                    this.DrawHandLine(dc, p, this.paddles[p, 1], players[p], JointType.HandRight);
                }

                this.DrawBall(dc);
            }
        }

        /// <summary>
        /// Draws score and messages; after the players, so the wire frames do not cover them
        /// </summary>
        public void DrawTexts(DrawingContext dc, PlayerPose[] players)
        {
            if (this.state == State.Off)
                return;

            if (this.isDemo)
            {
                this.DrawDemoTexts(dc);
                return;
            }

            if (this.state == State.Ranking)
            {
                // fades in on top of the winner
                double opacity = RankingTable.Opacity(this.stateSeconds / RankingTable.FadeSeconds);
                if (opacity < 1)
                {
                    this.DrawScore(dc);
                    this.DrawWinner(dc);
                }

                var highlights = new Dictionary<string, Color> { { this.teams[0].Id, this.colors[0] }, { this.teams[1].Id, this.colors[1] } };
                dc.PushOpacity(opacity);
                RankingTable.Draw(dc, this.width, this.height, this.standings, this.tournament.CurrentRound, highlights, this.isTest,
                                  Lang.Concat(Lang.Pair("Neue Teamauswahl in ", "New team selection in "), Countdown(RankingSeconds - this.stateSeconds), " s"));
                dc.Pop();
                return;
            }

            this.DrawScore(dc);

            if (this.state == State.Over)
            {
                this.DrawWinner(dc);
                return;
            }

            if (!this.visible[0] || !this.visible[1])
            {
                int missing = this.visible[0] ? 2 : 1;
                string who = !this.visible[0] && !this.visible[1] ? Lang.Pair("Stellt euch vor die Kamera", "Step in front of the camera")
                           : Lang.Pair("Spieler " + missing + " ist nicht zu sehen", "Player " + missing + " cannot be seen");
                this.DrawCentered(dc, Lang.Concat("PAUSE\n", who), 14, Neon.White, this.height * 0.38);
            }
            else if (this.state == State.Countdown)
            {
                int rest = (int)Math.Ceiling(Math.Max(0.01, CountdownSeconds - this.stateSeconds));
                this.DrawCentered(dc, rest.ToString(CultureInfo.InvariantCulture), 60, Neon.Green, this.height * 0.3);
                this.DrawCentered(dc, Lang.Pair("Trefft den Ball mit den Händen!", "Hit the ball with your hands!"), 10, Neon.White, this.height * 0.3 + 80);
                this.DrawCentered(dc, Lang.Concat(Lang.Pair("Aufschlag: Spieler ", "Serve: player "), this.server + 1), 10, players[this.server].Color, this.height * 0.3 + 98);
            }
            else if (this.state == State.Serve)
            {
                this.DrawCentered(dc, Lang.Concat(Lang.Pair("AUFSCHLAG SPIELER ", "SERVE PLAYER "), this.server + 1), 16, players[this.server].Color, this.height * 0.42);
            }
            else if (this.state == State.Point)
            {
                this.DrawCentered(dc, Lang.Concat(Lang.Pair("PUNKT FÜR SPIELER ", "POINT FOR PLAYER "), this.lastScorer + 1), 16, players[this.lastScorer].Color, this.height * 0.42);
            }

            this.DrawEdgeHints(dc);

            var leave = Neon.Text(Lang.Pair("Erster mit " + PointsToWin + " Punkten gewinnt. Beide Arme länger heben: aussteigen",
                                            "First to " + PointsToWin + " points wins. Raise both arms for a while: leave"),
                                  Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), this.width, TextAlignment.Center);
            Neon.DrawText(dc, leave, new Point(0, this.height - 24), Neon.White, false);
        }

        private void DrawDemoTexts(DrawingContext dc)
        {
            this.DrawCentered(dc, Lang.Pair("SO GEHT 3D-PONG", "THIS IS 3D PONG"), 16, Neon.Green, 6);
            this.DrawCentered(dc, Lang.Pair("Trefft den Ball mit den Händen!", "Hit the ball with your hands!"), 9, Neon.White, 28);
            if (this.state == State.Point)
                this.DrawCentered(dc, Lang.Pair("DANEBEN!", "MISSED!"), 22, Neon.White, this.height * 0.24);
            this.DrawCentered(dc, Lang.Pair("HEB EINEN ARM, UM ZU SPIELEN!", "RAISE AN ARM TO PLAY!"), 16, Neon.Green, this.height * 0.46);

            var join = Neon.Text(Lang.Pair("Spiel mit: linken Arm heben = Spieler 1, rechten Arm heben = Spieler 2",
                                           "Join in: raise your left arm = player 1, your right arm = player 2"),
                                 Neon.Body, 8, Neon.WithAlpha(Neon.White, 200), this.width, TextAlignment.Center);
            Neon.DrawText(dc, join, new Point(0, this.height - 24), Neon.White, false);
        }

        private void DrawBox(DrawingContext dc, PlayerPose[] players)
        {
            double l = this.HalfLength, w = this.HalfWidth;
            double[] z = { -w, w, w, -w }, y = { this.Bottom, this.Bottom, this.Top, this.Top };
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                this.DrawLine(dc, new Point3D(-l, y[i], z[i]), new Point3D(l, y[i], z[i]), Neon.WithAlpha(Neon.White, 150), 0.8, false);
                for (int p = 0; p < 2; p++)
                {
                    // the end behind which a point was just scored blinks
                    double x = p == 0 ? -l : l;
                    bool dark = this.state == State.Point && this.lastScorer != p && (int)(this.stateSeconds * 6) % 2 == 0;
                    this.DrawLine(dc, new Point3D(x, y[i], z[i]), new Point3D(x, y[j], z[j]), dark ? Neon.White : players[p].Color, 1.2, true);
                }
            }
        }

        /// <summary>
        /// Helps to see where the ball is in the box: the cross section at the ball, the ball's
        /// shadow on the floor of the box and a thin vertical line between ball and shadow
        /// </summary>
        private void DrawBallGuides(DrawingContext dc)
        {
            double w = this.HalfWidth, x = this.ball.X;
            double[] z = { -w, w, w, -w }, y = { this.Bottom, this.Bottom, this.Top, this.Top };
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                this.DrawLine(dc, new Point3D(x, y[i], z[i]), new Point3D(x, y[j], z[j]), Neon.WithAlpha(Neon.Green, 110), 0.8, false);
            }

            this.DrawLine(dc, this.ball, new Point3D(x, this.Bottom, this.ball.Z), Neon.WithAlpha(Neon.White, 220), 1, false);
            var shadow = new StreamGeometry();
            using (var g = shadow.Open())
            {
                for (int i = 0; i <= 12; i++)
                {
                    double angle = i * Math.PI / 6;
                    Point p = this.project(this.ToCamera(new Point3D(x + BallRadius * Math.Cos(angle), this.Bottom, this.ball.Z + BallRadius * Math.Sin(angle))));
                    if (!IsFinite(p))
                        return;
                    if (i == 0)
                        g.BeginFigure(p, true, true);
                    else
                        g.LineTo(p, true, true);
                }
            }

            shadow.Freeze();
            dc.DrawGeometry(Neon.Brush(Neon.Green, 90), null, shadow);
        }

        private void DrawBall(DrawingContext dc)
        {
            Point3D center = this.ToCamera(this.ball);
            Point c = this.project(center), edge = this.project(center + this.court.Up * BallRadius);
            if (!IsFinite(c) || !IsFinite(edge))
                return;

            double radius = Math.Max(2, (edge - c).Length);
            dc.DrawEllipse(Neon.Brush(Neon.White), null, c, radius, radius);
            Neon.Circle(dc, c, radius, Neon.Green, 1.5);
        }

        private void DrawPaddle(DrawingContext dc, int player, Paddle paddle, Color color)
        {
            if (!paddle.IsActive)
                return;

            double x = player == 0 ? -this.HalfLength : this.HalfLength, half = this.PaddleHalf;
            var corners = new Point[4];
            for (int i = 0; i < 4; i++)
            {
                double y = paddle.Y + (i < 2 ? -half : half), z = paddle.Z + (i == 0 || i == 3 ? -half : half);
                corners[i] = this.project(this.ToCamera(new Point3D(x, y, z)));
                if (!IsFinite(corners[i]))
                    return;
            }

            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(corners[0], true, true);
                g.PolyLineTo(new[] { corners[1], corners[2], corners[3] }, true, true);
            }

            shape.Freeze();
            bool flash = paddle.FlashSeconds > 0;
            dc.DrawGeometry(Neon.Brush(flash ? Neon.White : color, flash ? (byte)200 : (byte)60), null, shape);
            Neon.Stroke(dc, shape, flash ? Neon.White : color, 1.6);
        }

        /// <summary>
        /// Thin line from a hand to the middle of its paddle: a hand stretched out towards the
        /// opponent is in front of its paddle and may cover the other one on the screen
        /// </summary>
        private void DrawHandLine(DrawingContext dc, int p, Paddle paddle, PlayerPose player, JointType hand)
        {
            if (!paddle.IsActive || player.Joints == null || !player.IsTracked(hand))
                return;

            Vector3D d = player[hand] - this.court.BottomCenter;
            var from = new Point3D(Vector3D.DotProduct(d, this.court.Axis), Vector3D.DotProduct(d, this.court.Up), Vector3D.DotProduct(d, this.court.Side));
            this.DrawLine(dc, from, new Point3D(p == 0 ? -this.HalfLength : this.HalfLength, paddle.Y, paddle.Z), Neon.WithAlpha(player.Color, 220), 1, false);
        }

        /// <summary>
        /// Player whose end is on the left of the screen
        /// </summary>
        private int LeftPlayer()
        {
            double one = this.project(this.ToCamera(new Point3D(-this.HalfLength, this.Bottom, 0))).X;
            double two = this.project(this.ToCamera(new Point3D(this.HalfLength, this.Bottom, 0))).X;
            return one <= two ? 0 : 1;
        }

        /// <summary>
        /// Score in the middle, team logo and name of each player on their side of the screen
        /// </summary>
        private void DrawScore(DrawingContext dc)
        {
            const double LogoSize = 34, ScoreWidth = 40;
            int left = this.LeftPlayer();
            double middle = this.width / 2;
            var colon = Neon.Text(":", Neon.Heading, 24, Neon.White, 20, TextAlignment.Center);
            Neon.DrawText(dc, colon, new Point(middle - 10, 4), Neon.White);

            for (int p = 0; p < 2; p++)
            {
                bool onLeft = p == left;
                var points = Neon.Text(this.score[p].ToString(CultureInfo.InvariantCulture), Neon.Heading, 24, this.colors[p], ScoreWidth, TextAlignment.Center);
                Neon.DrawText(dc, points, new Point(onLeft ? middle - 10 - ScoreWidth : middle + 10, 4), this.colors[p]);

                double logoX = onLeft ? 8 : this.width - 8 - LogoSize;
                dc.DrawImage(this.teams[p].Logo, new Rect(logoX, 6, LogoSize, LogoSize));
                double nameWidth = middle - 10 - ScoreWidth - LogoSize - 18;
                var name = Neon.Text(Lang.Concat(Lang.Pair("SPIELER ", "PLAYER "), p + 1, "\n", this.teams[p].ShortName.ToUpperInvariant()), Neon.Heading, 8, this.colors[p],
                                     nameWidth, onLeft ? TextAlignment.Left : TextAlignment.Right, LogoSize + 4);
                Neon.DrawText(dc, name, new Point(onLeft ? logoX + LogoSize + 6 : logoX - 6 - nameWidth, 8), this.colors[p]);
            }
        }

        /// <summary>
        /// Below the score, on the side of each player who is at the edge of the sensor's picture
        /// </summary>
        private void DrawEdgeHints(DrawingContext dc)
        {
            int left = this.LeftPlayer();
            double half = this.width / 2;
            for (int p = 0; p < 2; p++)
            {
                if (this.edgeHintSeconds[p] <= 0 || !this.visible[p])
                    continue;

                var hint = Neon.Text(Lang.Pair("SPIELER " + (p + 1) + ":\nGEH EIN STÜCK ZUR MITTE!", "PLAYER " + (p + 1) + ":\nMOVE A BIT TO THE MIDDLE!"), Neon.Heading, 10, this.colors[p], half - 24, TextAlignment.Center);
                Neon.DrawText(dc, hint, new Point(p == left ? 12 : half + 12, 54), this.colors[p]);
            }
        }

        private static string Countdown(double seconds)
        {
            return ((int)Math.Ceiling(Math.Max(0, seconds))).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The winner, the latest matches of the two teams and the badges
        /// </summary>
        private void DrawWinner(DrawingContext dc)
        {
            const double LogoSize = 90;
            int winner = this.lastScorer;
            Color color = this.colors[winner];
            var box = new Rect(24, this.ShowsBadge ? 46 : 100, this.width - 48, this.ShowsBadge ? 358 : 212);
            dc.DrawRectangle(Neon.Brush(Colors.Black, 235), null, box);
            Neon.Rectangle(dc, box, color, 1.6);

            this.DrawCentered(dc, Lang.Pair("SPIELER " + (winner + 1) + " GEWINNT!", "PLAYER " + (winner + 1) + " WINS!"), 16, color, box.Y + 11);

            double y = box.Y + 42;
            var left = new Rect(box.X + 14, y, 190, 0);
            dc.DrawImage(this.teams[winner].Logo, new Rect(left.X + (left.Width - LogoSize) / 2, y, LogoSize, LogoSize));
            var name = Neon.Text(this.teams[winner].Name.ToUpperInvariant(), Neon.Heading, 8, Neon.White, left.Width, TextAlignment.Center, 42);
            Neon.DrawText(dc, name, new Point(left.X, y + LogoSize + 8), Neon.White);

            this.DrawLastMatches(dc, new Rect(left.Right + 14, y, box.Right - 14 - left.Right - 14, 0));

            if (this.ShowsBadge)
            {
                var title = Neon.Text(this.showWinnerBadge ? Lang.Pair("SCANNT EURE 40C3-BADGES!", "SCAN YOUR 40C3 BADGES!")
                                                           : Lang.Pair("SCANNT EURE 40C3-BADGE!", "SCAN YOUR 40C3 BADGE!"), Neon.Heading, 10, Neon.Green, box.Width, TextAlignment.Center);
                Neon.DrawText(dc, title, new Point(box.X, y + 144), Neon.Green);
                this.badges.Draw(dc, new Rect(box.X + 40, y + 162, box.Width - 80, 136), this.showParticipantBadge, this.showWinnerBadge, winner, color);
            }

            var next = Neon.Text(Lang.Concat(Lang.Pair("Rangliste in ", "Ranking in "), Countdown(this.state == State.Over ? this.CeremonySeconds - this.stateSeconds : 0), " s"),
                                 Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), box.Width, TextAlignment.Center);
            Neon.DrawText(dc, next, new Point(box.X, box.Bottom - 13), Neon.White, false);
        }

        /// <summary>
        /// The latest matches of the two teams, the one just finished first, and the points
        /// both have got from their matches in this round. Columns like the score above.
        /// </summary>
        private void DrawLastMatches(DrawingContext dc, Rect area)
        {
            const double DateWidth = 62, RowHeight = 15;
            double scoreWidth = (area.Width - DateWidth) / 2, y = area.Y;
            int left = this.LeftPlayer();
            Color dim = Neon.WithAlpha(Neon.White, 170);

            var title = Neon.Text(Lang.Pair("LETZTE SPIELE DIESER TEAMS", "LATEST MATCHES OF THESE TEAMS"), Neon.Heading, 8, Neon.Green, area.Width, TextAlignment.Center);
            Neon.DrawText(dc, title, new Point(area.X, y), Neon.Green);
            y += 16;

            for (int i = 0; i < 2; i++)
            {
                int p = i == 0 ? left : 1 - left;
                double x = area.X + DateWidth + i * scoreWidth;
                var team = Neon.Text(this.teams[p].ShortName.ToUpperInvariant(), Neon.Heading, 7, this.colors[p], scoreWidth - 4, TextAlignment.Center, 12);
                Neon.DrawText(dc, team, new Point(x + 2, y), this.colors[p], false);

                for (int m = 0; m < this.lastMatches.Count; m++)
                {
                    MatchResult match = this.lastMatches[m];
                    int own = match.ScoreOf(this.teams[p].Id), other = match.ScoreOf(this.teams[1 - p].Id);
                    var score = Neon.Text(own.ToString(CultureInfo.InvariantCulture), Neon.Heading, 10, own > other ? this.colors[p] : dim, scoreWidth, TextAlignment.Center);
                    Neon.DrawText(dc, score, new Point(x, y + 13 + m * RowHeight), this.colors[p], false);
                }

                var points = Neon.Text(this.tournament.PointsAgainst(this.teams[p].Id, this.teams[1 - p].Id).ToString(CultureInfo.InvariantCulture),
                                       Neon.Heading, 10, Neon.White, scoreWidth, TextAlignment.Center);
                Neon.DrawText(dc, points, new Point(x, y + 19 + this.lastMatches.Count * RowHeight), Neon.White, false);
            }

            for (int m = 0; m < this.lastMatches.Count; m++)
            {
                var date = Neon.Text(this.lastMatches[m].Time.ToString("dd.MM. HH:mm", CultureInfo.InvariantCulture), Neon.Body, 8, dim, DateWidth);
                Neon.DrawText(dc, date, new Point(area.X, y + 15 + m * RowHeight), Neon.White, false);
            }

            double last = y + 16 + this.lastMatches.Count * RowHeight;
            dc.DrawLine(Neon.Pen(Neon.White, 0.6, 110), new Point(area.X, last), new Point(area.Right, last));
            var label = Neon.Text(Lang.Pair("Punkte heute", "Points today"), Neon.Body, 8, Neon.White, DateWidth);
            Neon.DrawText(dc, label, new Point(area.X, last + 5), Neon.White, false);
        }

        private void DrawCentered(DrawingContext dc, string s, double size, Color color, double y)
        {
            var text = Neon.Text(s, Neon.Heading, size, color, this.width - 40, TextAlignment.Center);
            Neon.DrawText(dc, text, new Point(20, y), color);
        }

        private void DrawLine(DrawingContext dc, Point3D from, Point3D to, Color color, double lineWidth, bool glow)
        {
            // cut off what is too close to the sensor (or behind it) to be projected
            const double NearPlane = 0.5;
            Point3D a = this.ToCamera(from), b = this.ToCamera(to);
            if (a.Z < NearPlane && b.Z < NearPlane)
                return;
            if (a.Z < NearPlane)
                a = b + (a - b) * ((b.Z - NearPlane) / (b.Z - a.Z));
            else if (b.Z < NearPlane)
                b = a + (b - a) * ((a.Z - NearPlane) / (a.Z - b.Z));

            Point p = this.project(a), q = this.project(b);
            if (!IsFinite(p) || !IsFinite(q))
                return;
            if (glow)
                Neon.Line(dc, p, q, color, lineWidth);
            else
                dc.DrawLine(Neon.Pen(color, lineWidth, color.A), p, q);
        }

        private static bool IsFinite(Point p)
        {
            return !double.IsNaN(p.X) && !double.IsInfinity(p.X) && !double.IsNaN(p.Y) && !double.IsInfinity(p.Y);
        }
    }
}
