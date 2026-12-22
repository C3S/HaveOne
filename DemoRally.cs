// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Demonstration on the start screen: two bots (see SimulatedPlayer) play three rallies, each until
// one of them misses the ball. Nothing else of a match: no teams, no score, nothing is recorded, no
// winner. In the middle, people are asked to raise an arm; as soon as anybody does, the start
// screen is back at once. When it is shown, see TeamSelectionPhase.
//
// The court is measured once, as in a real calibration, with the bots standing on their places.
// The scene is drawn from behind the court, like a real game.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Kinect;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Media3D;

    internal sealed class DemoRally
    {
        private const double FrameSeconds = 1 / 30.0;     // of the calibration in advance
        private const double MaxCalibrationSeconds = 20;

        private static readonly Color[] Colors = { Neon.BodyColors[4], Neon.BodyColors[0] };   // orange, cyan

        private readonly double width;
        private readonly double height;
        private readonly Rect area;
        private readonly PongPhase pong;
        private readonly SimulatedPlayer[] bots = new SimulatedPlayer[2];
        private readonly PlayerTurn[] turns = { new PlayerTurn(), new PlayerTurn() };
        private readonly PlayerPose[] players = new PlayerPose[2];
        private Court court;
        private bool calibrationFailed;

        /// <param name="width">width of the screen (depth space)</param>
        /// <param name="height">height of the screen (depth space)</param>
        public DemoRally(double width, double height)
        {
            this.width = width;
            this.height = height;
            this.area = new Rect(8, 48, width - 16, height - 48 - 30);   // as in a real game
            this.pong = new PongPhase(width, height, this.Project, null);
        }

        public bool IsRunning { get; private set; }

        /// <summary>
        /// True when the last rally is over and the missed ball has been seen for a moment, or when there is
        /// nothing to show
        /// </summary>
        public bool IsOver
        {
            get { return this.IsRunning && (this.court == null || this.pong.IsDemoOver); }
        }

        /// <summary>
        /// Where the ball would be in the room, null if there is none; see PongPhase.BallInRoom
        /// </summary>
        public Point3D? BallInRoom(double lead)
        {
            return this.IsRunning && this.court != null ? this.pong.BallInRoom(lead) : (Point3D?)null;
        }

        /// <summary>
        /// Maps camera space to the screen, as seen from behind the court
        /// </summary>
        public Point Project(Point3D p)
        {
            return this.court == null ? new Point(double.NaN, double.NaN) : this.court.FromBehind(p, this.area);
        }

        public void Start()
        {
            this.IsRunning = true;
            for (int p = 0; p < 2; p++)
            {
                this.bots[p] = new SimulatedPlayer(p, this.width, this.height);
                this.bots[p].CycleMode(false);   // off -> bot
                this.turns[p].Reset();
            }

            if (this.court == null && !this.calibrationFailed)
                this.Calibrate();
            if (this.court == null)
                return;

            this.pong.StartDemo(this.court);
            this.Update(0);
        }

        public void Stop()
        {
            this.IsRunning = false;
            this.pong.Stop();
        }

        public void Update(double dt)
        {
            if (!this.IsRunning || this.court == null)
                return;

            for (int p = 0; p < 2; p++)
            {
                var pose = this.Pose(p, this.bots[p].CourtJoints(dt, this.pong, p));
                pose.Joints = this.turns[p].Apply(p, pose, this.court, 1, dt);
                this.players[p] = pose;
            }

            this.pong.Update(dt, this.players);
        }

        /// <summary>
        /// Draws the rally over the whole screen
        /// </summary>
        /// <param name="drawFigure">draws the wire frame of a bot: context, bot, its joints on the screen, color</param>
        public void Draw(DrawingContext dc, Action<DrawingContext, SimulatedPlayer, Dictionary<JointType, Point>, Color> drawFigure)
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, this.width, this.height));
            if (!this.IsRunning || this.court == null || this.players[0] == null)
                return;

            this.pong.Draw(dc, this.players);
            for (int p = 0; p < 2; p++)
            {
                var points = new Dictionary<JointType, Point>();
                foreach (var entry in this.players[p].Joints)
                    points[entry.Key] = this.Project(this.players[p][entry.Key]);
                drawFigure(dc, this.bots[p], points, Colors[p]);
            }

            this.pong.DrawTexts(dc, this.players);
        }

        private PlayerPose Pose(int p, IReadOnlyDictionary<JointType, Joint> joints)
        {
            return new PlayerPose { TrackingId = this.bots[p].Id, Color = Colors[p], Joints = joints };
        }

        /// <summary>
        /// Measures the court with the bots, as in phase 2, in advance
        /// </summary>
        private void Calibrate()
        {
            var calibration = new CalibrationPhase(this.width, this.height, p => new Point(double.NaN, double.NaN));
            var up = new Vector3D(0, 1, 0);
            var poses = new PlayerPose[2];
            for (double t = 0; t < MaxCalibrationSeconds && calibration.Court == null; t += FrameSeconds)
            {
                for (int p = 0; p < 2; p++)
                    poses[p] = this.Pose(p, this.bots[p].CourtJoints(FrameSeconds, null, p));
                calibration.Update(FrameSeconds, poses, up);
            }

            this.court = calibration.Court;
            this.calibrationFailed = this.court == null;
        }
    }
}
