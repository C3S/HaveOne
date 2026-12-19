//------------------------------------------------------------------------------
// <copyright file="KinectBodyView.cs" company="Microsoft">
//     Copyright (c) Microsoft Corporation.  All rights reserved.
// </copyright>
//------------------------------------------------------------------------------

namespace Microsoft.Samples.Kinect.DiscreteGestureBasics
{
    using Microsoft.Kinect;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Security.Policy;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Imaging;
    using System.Windows.Media.Media3D;
    using System.Xml.Linq;

    /// <summary>
    /// Visualizes the Kinect Body stream for display in the UI
    /// </summary>
    public sealed class KinectBodyView
    {

        /// <summary>
        /// Radius of drawn hand circles
        /// </summary>
        private const double HandSize = 16;

        /// <summary>
        /// Thickness of drawn joint lines
        /// </summary>
        private const double JointThickness = 3;

        /// <summary>
        /// Constant for clamping Z values of camera space points from being negative
        /// </summary>
        private const float InferredZPositionClamp = 0.1f;





        /// <summary>
        /// Drawing group for body rendering output
        /// </summary>
        private DrawingGroup drawingGroup;

        /// <summary>
        /// Drawing image that we will display
        /// </summary>
        private DrawingImage imageSource;

        /// <summary>
        /// Coordinate mapper to map one type of point to another
        /// </summary>
        private CoordinateMapper coordinateMapper = null;

        /// <summary>
        /// definition of bones
        /// </summary>
        private List<Tuple<JointType, JointType>> bones;

        /// <summary>
        /// Width of display (depth space)
        /// </summary>
        private int displayWidth;

        /// <summary>
        /// Height of display (depth space)
        /// </summary>
        private int displayHeight;

        /// <summary>
        /// List of colors for each body tracked
        /// </summary>
        private List<Color> bodyColors;

        /// <summary>
        /// Arm stretched out sideways: least horizontal distance and largest vertical distance
        /// between shoulder and hand, in torso lengths
        /// </summary>
        private const double ArmOutLength = 0.75;
        private const double ArmOutHeight = 0.3;

        /// <summary>
        /// Initializes a new instance of the KinectBodyView class
        /// </summary>
        /// <param name="kinectSensor">Active instance of the KinectSensor</param>
        public KinectBodyView(KinectSensor kinectSensor)
        {
            if (kinectSensor == null)
            {
                throw new ArgumentNullException("kinectSensor");
            }

            // get the coordinate mapper
            this.coordinateMapper = kinectSensor.CoordinateMapper;

            // get the depth (display) extents
            FrameDescription frameDescription = kinectSensor.DepthFrameSource.FrameDescription;

            // get size of joint space
            this.displayWidth = frameDescription.Width;
            this.displayHeight = frameDescription.Height;

            // a bone defined as a line between two joints
            this.bones = new List<Tuple<JointType, JointType>>();

            // Torso
            this.bones.Add(new Tuple<JointType, JointType>(JointType.Head, JointType.Neck));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.Neck, JointType.SpineShoulder));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.SpineShoulder, JointType.SpineMid));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.SpineMid, JointType.SpineBase));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.SpineShoulder, JointType.ShoulderRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.SpineShoulder, JointType.ShoulderLeft));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.SpineBase, JointType.HipRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.SpineBase, JointType.HipLeft));

            // Right Arm
            this.bones.Add(new Tuple<JointType, JointType>(JointType.ShoulderRight, JointType.ElbowRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.ElbowRight, JointType.WristRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.WristRight, JointType.HandRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.HandRight, JointType.HandTipRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.WristRight, JointType.ThumbRight));

            // Left Arm
            this.bones.Add(new Tuple<JointType, JointType>(JointType.ShoulderLeft, JointType.ElbowLeft));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.ElbowLeft, JointType.WristLeft));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.WristLeft, JointType.HandLeft));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.HandLeft, JointType.HandTipLeft));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.WristLeft, JointType.ThumbLeft));

            // Right Leg
            this.bones.Add(new Tuple<JointType, JointType>(JointType.HipRight, JointType.KneeRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.KneeRight, JointType.AnkleRight));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.AnkleRight, JointType.FootRight));

            // Left Leg
            this.bones.Add(new Tuple<JointType, JointType>(JointType.HipLeft, JointType.KneeLeft));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.KneeLeft, JointType.AnkleLeft));
            this.bones.Add(new Tuple<JointType, JointType>(JointType.AnkleLeft, JointType.FootLeft));

            // populate body colors, one for each BodyIndex
            this.bodyColors = new List<Color>(Neon.BodyColors);

            this.tournament = new Tournament(Path.Combine(Tournament.Folder, "matches.csv"));
            this.testTournament = new Tournament(Path.Combine(Tournament.Folder, "matches-test.csv"));
            this.phase = new TeamSelectionPhase(HabitatAssembly.LoadAll(), this.tournament, this.displayWidth, this.displayHeight) { TestTournament = this.testTournament };
            this.calibration = new CalibrationPhase(this.displayWidth, this.displayHeight, this.Project);
            this.pong = new PongPhase(this.displayWidth, this.displayHeight, this.Project, new Badges(Path.Combine(Tournament.Folder, "badges")));
            this.demo = new DemoRally(this.displayWidth, this.displayHeight);
            this.Simulations = new[] { new SimulatedPlayer(0, this.displayWidth, this.displayHeight), new SimulatedPlayer(1, this.displayWidth, this.displayHeight) };
            this.OpenGrabLog();

            // Create the drawing group we'll use for drawing
            this.drawingGroup = new DrawingGroup();

            // Create an image source that we can use in our image control
            this.imageSource = new DrawingImage(this.drawingGroup);
        }

        /// <summary>
        /// Gets the bitmap to display
        /// </summary>
        public ImageSource ImageSource
        {
            get
            {
                return this.imageSource;
            }
        }

        /// <summary>
        /// Phase 1: team selection (owns the assemblies and their logos)
        /// </summary>
        private TeamSelectionPhase phase;

        /// <summary>
        /// Phase 2: calibration of the virtual court, runs when the team selection is done
        /// </summary>
        private CalibrationPhase calibration;

        /// <summary>
        /// Phase 3: the game, runs when the court is calibrated
        /// </summary>
        private PongPhase pong;

        /// <summary>
        /// Results of all matches between real people
        /// </summary>
        private readonly Tournament tournament;

        /// <summary>
        /// Results of matches with simulated players: kept apart, so that testing does not
        /// change the tournament. Also shown instead of it while a simulated player is there, and its
        /// ranking as long as there is no other one.
        /// </summary>
        private readonly Tournament testTournament;

        /// <summary>
        /// Rally of two bots on the start screen, now and then
        /// </summary>
        private DemoRally demo;

        private const long SaveRetryMs = 10000;
        private long lastSaveMs;

        // ---------------------------------------------------------------------
        // View: the players hardly ever stand in the middle of the sensor's picture and at the
        // same distance from it. Once the court is calibrated, the scene (players and court
        // alike) is drawn as seen from behind the court, looking towards the sensor. This only affects
        // drawing; gestures and grabbing keep using the positions in the sensor's picture.
        // ---------------------------------------------------------------------

        private const double ViewMoveSeconds = 1.0;

        private double viewPart = 0;    // 0 = picture of the sensor, 1 = from behind the court

        /// <summary>
        /// The same, but starting and stopping softly
        /// </summary>
        private double ViewProgress
        {
            get { return this.viewPart * this.viewPart * (3 - 2 * this.viewPart); }
        }

        /// <summary>
        /// Turns the players towards each other on the court
        /// </summary>
        private readonly PlayerTurn[] turns = { new PlayerTurn(), new PlayerTurn() };

        /// <summary>
        /// Time of the previous body frame, for the phase's frame time
        /// </summary>
        private long lastFrameMs = -1;

        /// <summary>
        /// Catch radius around a logo's edge for starting a grab
        /// </summary>
        private const double GrabTolerance = 6;

        // ---------------------------------------------------------------------
        // Grab inertia. The Kinect often reports Unknown (low confidence) for a
        // few frames in the middle of a closed-hand drag (mostly 2-4 frames,
        // 90-180 ms). Opening the hand usually shows up as a longer Unknown phase,
        // often without any Open frame at all. Open/Lasso never appeared in the
        // middle of a drag. See logs/grab-*.csv for analysis.
        // ---------------------------------------------------------------------

        /// <summary>
        /// Consecutive Open/Lasso frames (any confidence) needed to release a grab
        /// </summary>
        private const int ReleaseFrames = 1;

        /// <summary>
        /// A grab is released if no Closed state was seen for this long (opening hand
        /// reported as Unknown, hand lost, body lost)
        /// </summary>
        private const long ReleaseTimeoutMs = 500;

        /// <summary>
        /// After a drop-out, the logo moves this fraction of the remaining way to the hand
        /// per frame instead of jumping (0.4: about 90 % after 4-5 frames, ~150 ms)
        /// </summary>
        private const double CatchUpFactor = 0.4;

        /// <summary>
        /// Gap between two Closed frames from which on the logo catches up smoothly;
        /// regular frames come every ~33 ms
        /// </summary>
        private const long CatchUpGapMs = 50;


        /// <summary>
        /// Grab state per (TrackingId, left hand?)
        /// </summary>
        private readonly Dictionary<Tuple<ulong, bool>, HandGrab> handGrabs = new Dictionary<Tuple<ulong, bool>, HandGrab>();

        /// <summary>
        /// Clock for grab timeouts and log timestamps
        /// </summary>
        private readonly Stopwatch clock = Stopwatch.StartNew();

        /// <summary>
        /// Updates the body array with new information from the sensor
        /// Should be called whenever a new BodyFrameArrivedEvent occurs
        /// </summary>
        /// <param name="bodies">Array of bodies to update</param>
        /// <param name="floor">floor plane of the frame, all 0 if unknown</param>
        public void UpdateBodyFrame(Body[] bodies, Vector4 floor)
        {
            this.frameNumber++;
            if ((this.grabLog != null || this.frameLog != null) && !TelemetryAllowed)
                this.CloseGrabLog();

            if (bodies == null)
            {
                this.LogFrame(null, floor, "bodies == null");
                return;
            }

            try
            {
                this.DrawBodyFrame(bodies, floor);
                this.LogFrame(bodies, floor, null);
            }
            catch (Exception ex)
            {
                this.LogFrame(bodies, floor, ex.ToString());
                throw;
            }
        }

        /// <summary>
        /// Updates hands, grabs and the phase for one body frame, then draws the scene:
        /// phase (areas, info, logos) first, skeletons and hands on top
        /// </summary>
        private void DrawBodyFrame(Body[] bodies, Vector4 floor)
        {
            long now = this.clock.ElapsedMilliseconds;
            double dt = this.lastFrameMs < 0 ? 0 : (now - this.lastFrameMs) / 1000.0;
            this.lastFrameMs = now;

            // --- update ---
            Vector3D up = CalibrationPhase.UpFrom(floor);
            var tracked = new List<Tuple<Body, Dictionary<JointType, Point>>>();
            var people = new List<TrackedPerson>();
            for (int i = 0; i < bodies.Length; i++)
            {
                Body body = bodies[i];
                if (!body.IsTracked)
                    continue;

                Dictionary<JointType, Point> jointPoints = this.MapJoints(body.Joints);
                tracked.Add(Tuple.Create(body, jointPoints));
                people.Add(new TrackedPerson
                {
                    TrackingId = body.TrackingId,
                    X = jointPoints[JointType.SpineMid].X,
                    Color = this.bodyColors[i],
                    LeftArmUp = IsArmUp(body, jointPoints, JointType.ShoulderLeft, JointType.ElbowLeft, JointType.HandLeft),
                    RightArmUp = IsArmUp(body, jointPoints, JointType.ShoulderRight, JointType.ElbowRight, JointType.HandRight),
                    ArmsOut = AreArmsOut(body, jointPoints),
                    Head = body.Joints[JointType.Head].TrackingState == TrackingState.NotTracked ? (Point?)null : jointPoints[JointType.Head]
                });
            }

            // test aid: simulated players 1 (F1) and 2 (F2), fed in like tracked bodies
            var simJoints = new Dictionary<JointType, Point>[2];      // null = not active
            var simJoints3D = new Dictionary<JointType, Joint>[2];    // null = not on the court
            if (this.phase.IsDone && this.calibration.Court == null)
                this.LevelSimulations(tracked, up, dt);
            for (int i = 0; i < 2; i++)
            {
                SimulatedPlayer simulation = this.Simulations[i];
                if (!simulation.Active)
                    continue;

                simulation.Update(now, dt, this.phase);
                if (this.phase.IsDone)
                {
                    simJoints3D[i] = simulation.CourtJoints(dt, this.pong.IsRunning ? this.pong : null, this.phase.PlayerOf(simulation.Id));
                    simJoints[i] = this.MapJoints(simJoints3D[i]);
                }
                else
                {
                    simJoints[i] = simulation.Joints();
                }

                bool armUp = simulation.IsArmRaised || simJoints[i][simulation.HandJoint].Y < simJoints[i][JointType.Head].Y;
                people.Add(new TrackedPerson
                {
                    TrackingId = simulation.Id,
                    X = simJoints[i][JointType.SpineMid].X,
                    Color = SimulatedPlayer.BodyColor,
                    IsSimulated = true,
                    LeftArmUp = armUp && simulation.HandJoint == JointType.HandLeft,
                    RightArmUp = armUp && simulation.HandJoint == JointType.HandRight,
                    Head = simJoints[i][JointType.Head]
                });
            }

            this.phase.Tournament = this.Simulations[0].Active || this.Simulations[1].Active ? this.testTournament : this.tournament;
            if (now - this.lastSaveMs >= SaveRetryMs)
            {
                // only does something if it did not work before
                this.lastSaveMs = now;
                this.tournament.Save();
                this.testTournament.Save();
            }

            // who is player 1 / 2 (chosen by raising an arm, fixed per TrackingId); players can grab logos,
            // spectators only while a player area is free, to read about a team
            this.phase.UpdatePlayers(now, people);

            foreach (var t in tracked)
            {
                Body body = t.Item1;
                bool mayGrab = this.MayGrab(body.TrackingId);
                this.UpdateHand(body.TrackingId, body.HandLeftState, body.HandLeftConfidence, true, t.Item2[JointType.HandLeft], mayGrab, now);
                this.LogHand(body, true, t.Item2[JointType.HandLeft]);
                this.UpdateHand(body.TrackingId, body.HandRightState, body.HandRightConfidence, false, t.Item2[JointType.HandRight], mayGrab, now);
                this.LogHand(body, false, t.Item2[JointType.HandRight]);
            }

            foreach (SimulatedPlayer simulation in this.Simulations)
            {
                if (simulation.Active)
                {
                    this.UpdateHand(simulation.Id, simulation.HandState, simulation.Confidence, simulation.HandJoint == JointType.HandLeft,
                                    simulation.Hand, this.MayGrab(simulation.Id), now);
                }
            }

            this.ReleaseTimedOutGrabs(now);
            this.phase.DemoOver = this.demo.IsOver;
            this.phase.Update(now, dt);
            if (!this.phase.ShowsDemo)
                this.demo.Stop();
            else if (!this.demo.IsRunning)
                this.demo.Start();
            else
                this.demo.Update(dt);
            this.DropUngrabbable();

            PlayerPose[] players = null;
            if (this.phase.IsDone)
            {
                players = this.PlayerPoses(tracked, simJoints3D);
                for (int p = 0; p < 2; p++)
                {
                    if (this.calibration.Court == null)
                        this.turns[p].Reset();
                    else if (players[p].Joints != null)
                        players[p].Joints = this.turns[p].Apply(p, players[p], this.calibration.Court, this.ViewProgress, dt);
                }

                if (this.pong.IsRunning)
                {
                    for (int p = 0; p < 2; p++)
                        this.pong.SetAtSideEdge(p, AtSideEdge(tracked, players[p].TrackingId));
                    this.pong.Update(dt, players);
                    if (this.pong.IsFinished)
                        this.phase.Restart(now, people);
                }
                else
                {
                    this.calibration.Update(dt, players, up);
                    if (this.calibration.IsFinished)
                    {
                        bool isTest = this.IsSimulated(players[0]) || this.IsSimulated(players[1]);
                        this.pong.Start(this.calibration.Court, this.phase.SelectionOf(0), this.phase.SelectionOf(1),
                                        isTest ? this.testTournament : this.tournament, this.phase.Assemblies, isTest);
                    }
                }
            }

            if (!this.phase.IsDone)
            {
                players = null;
                this.calibration.Reset();
                this.pong.Stop();
            }

            this.phase.GameRunning = this.pong.IsRunning && !this.pong.IsOver;
            this.phase.CeremonyRunning = this.pong.IsOver;
            this.UpdateView(dt);

            // --- draw ---
            using (DrawingContext dc = this.drawingGroup.Open())
            {
                // Draw a background to set the render size
                dc.DrawRectangle(Brushes.Black, null, new Rect(0.0, 0.0, this.displayWidth, this.displayHeight));

                if (players != null && this.pong.IsRunning)
                    this.pong.Draw(dc, players);
                else if (players != null)
                    this.calibration.Draw(dc, players);
                else
                    this.phase.Draw(dc, now);

                if (players == null && this.phase.DemoOpacity > 0)
                {
                    dc.PushOpacity(this.phase.DemoOpacity);
                    this.demo.Draw(dc, this.DrawDemoFigure);
                    dc.Pop();
                }

                // spectators first, as dim grey wire frames without hand symbols; players on top in their color
                foreach (var t in tracked)
                {
                    if (this.phase.PlayerOf(t.Item1.TrackingId) >= 0)
                        continue;

                    Color color = this.phase.SpectatorColor(t.Item1.TrackingId, now);
                    Dictionary<JointType, Point> points = this.OnScreen(t.Item1.Joints, t.Item2);
                    this.DrawBody(Tracked(t.Item1), points, dc, color);

                    // hands only while they can grab a logo or press a button
                    if (players == null && (this.phase.MayBrowse(t.Item1.TrackingId) || this.phase.MayUseInfo(t.Item1.TrackingId)))
                    {
                        this.DrawHand(t.Item1.TrackingId, t.Item1.HandLeftState, true, points[JointType.HandLeft], color, dc);
                        this.DrawHand(t.Item1.TrackingId, t.Item1.HandRightState, false, points[JointType.HandRight], color, dc);
                    }
                }

                foreach (var t in tracked)
                {
                    int player = this.phase.PlayerOf(t.Item1.TrackingId);
                    if (player < 0)
                        continue;
                    Color color = this.phase.PlayerColor(player);
                    Dictionary<JointType, Point> points = this.OnScreen(JointsOnCourt(players, player) ?? t.Item1.Joints, t.Item2);
                    this.DrawBody(Tracked(t.Item1), points, dc, color);
                    this.DrawHand(t.Item1.TrackingId, t.Item1.HandLeftState, true, points[JointType.HandLeft], color, dc);
                    this.DrawHand(t.Item1.TrackingId, t.Item1.HandRightState, false, points[JointType.HandRight], color, dc);
                }

                for (int i = 0; i < 2; i++)
                {
                    if (simJoints[i] != null)
                        this.DrawSimulation(this.Simulations[i], this.OnScreen(JointsOnCourt(players, this.phase.PlayerOf(this.Simulations[i].Id)) ?? simJoints3D[i], simJoints[i]), dc, now);
                }

                if (players == null)
                    this.phase.DrawInvitation(dc, now);

                if (players != null && this.pong.IsRunning)
                    this.pong.DrawTexts(dc, players);

                this.DrawNote(dc);
                this.DrawNoSensorMessage(dc, now);

                // prevent drawing outside of our render area
                this.drawingGroup.ClipGeometry = new RectangleGeometry(new Rect(0.0, 0.0, this.displayWidth, this.displayHeight));
            }
        }

        /// <summary>
        /// Whether an arm is raised: hand above the head. A hand the sensor only guesses (e.g.
        /// above the field of view) counts if the elbow is seen above the shoulder.
        /// </summary>
        private static bool IsArmUp(Body body, IDictionary<JointType, Point> points, JointType shoulder, JointType elbow, JointType hand)
        {
            Func<JointType, bool> tracked = Tracked(body);
            if (!tracked(JointType.Head) || !IsValid(points[hand]) || points[hand].Y >= points[JointType.Head].Y)
                return false;
            return tracked(hand) || (tracked(elbow) && points[elbow].Y < points[shoulder].Y);
        }

        /// <summary>
        /// Whether both arms are stretched out sideways: each hand about at shoulder height and
        /// far out on its own side, measured by the length of the torso
        /// </summary>
        private static bool AreArmsOut(Body body, IDictionary<JointType, Point> points)
        {
            Func<JointType, bool> tracked = Tracked(body);
            if (!tracked(JointType.SpineShoulder) || !tracked(JointType.SpineMid))
                return false;

            // SpineShoulder to SpineMid is about half the torso; hips may be out of view
            double torso = 2 * (points[JointType.SpineMid] - points[JointType.SpineShoulder]).Length;
            Vector left, right;
            return IsArmOut(tracked, points, JointType.ShoulderLeft, JointType.ElbowLeft, JointType.HandLeft, torso, out left)
                && IsArmOut(tracked, points, JointType.ShoulderRight, JointType.ElbowRight, JointType.HandRight, torso, out right)
                && left.X * right.X < 0;
        }

        private static bool IsArmOut(Func<JointType, bool> tracked, IDictionary<JointType, Point> points,
                                     JointType shoulder, JointType elbow, JointType hand, double torso, out Vector arm)
        {
            arm = points[hand] - points[shoulder];
            return IsValid(points[hand]) && (tracked(hand) || tracked(elbow))
                && Math.Abs(arm.X) > ArmOutLength * torso && Math.Abs(arm.Y) < ArmOutHeight * torso;
        }

        /// <summary>
        /// Simulated players 1 and 2 for testing without other people
        /// </summary>
        internal SimulatedPlayer[] Simulations { get; private set; }

        /// <summary>
        /// Switches a simulated player Off / Bot / Mouse; F1 and F2 in the main window
        /// </summary>
        public void CycleSimulation(int player)
        {
            this.Simulations[player].CycleMode(this.Simulations[1 - player].Mode != SimulatedPlayer.SimMode.Mouse);
        }

        /// <summary>
        /// Lets the simulated players stand as high as a real one. Always both, also one that is
        /// not active: they keep the level when they play against each other later on.
        /// </summary>
        private void LevelSimulations(List<Tuple<Body, Dictionary<JointType, Point>>> tracked, Vector3D up, double dt)
        {
            foreach (PlayerPose pose in this.PlayerPoses(tracked, new Dictionary<JointType, Joint>[2]))
            {
                if (pose.Joints == null)
                    continue;

                double knees = this.calibration.KneeLevel(this.phase.PlayerOf(pose.TrackingId), pose, up);
                foreach (SimulatedPlayer simulation in this.Simulations)
                    simulation.StandOnLevel(knees, up, dt);
            }
        }

        /// <summary>
        /// Draws a simulated body like a real one
        /// </summary>
        private void DrawSimulation(SimulatedPlayer simulation, Dictionary<JointType, Point> joints, DrawingContext dc, long now)
        {
            int player = this.phase.PlayerOf(simulation.Id);
            Color color = player >= 0 ? this.phase.PlayerColor(player) : this.phase.SpectatorColor(simulation.Id, now);
            this.DrawBody(jt => true, joints, dc, color);
            if (player >= 0)
                this.DrawHand(simulation.Id, simulation.HandState, simulation.HandJoint == JointType.HandLeft, joints[simulation.HandJoint], color, dc);

            // in the game, the bot uses both hands
            if (player >= 0 && this.pong.IsRunning && simulation.Mode == SimulatedPlayer.SimMode.Bot)
            {
                bool left = simulation.HandJoint != JointType.HandLeft;
                this.DrawHand(simulation.Id, simulation.HandState, left, joints[left ? JointType.HandLeft : JointType.HandRight], color, dc);
            }
        }

        /// <summary>
        /// Draws a bot of the rally on the start screen like a simulated player in a game
        /// </summary>
        private void DrawDemoFigure(DrawingContext dc, SimulatedPlayer bot, Dictionary<JointType, Point> joints, Color color)
        {
            this.DrawBody(jt => true, joints, dc, color);
            this.DrawHand(bot.Id, bot.HandState, true, joints[JointType.HandLeft], color, dc);
            this.DrawHand(bot.Id, bot.HandState, false, joints[JointType.HandRight], color, dc);
        }

        /// <summary>
        /// Whether a body may grab logos: players, and spectators while a player area is free
        /// </summary>
        private bool MayGrab(ulong trackingId)
        {
            return this.phase.PlayerOf(trackingId) >= 0 || this.phase.MayBrowse(trackingId);
        }

        /// <summary>
        /// Whether a body is cut off at the left or right edge of the sensor's picture; then it loses
        /// a hand easily. False for simulated players.
        /// </summary>
        private static bool AtSideEdge(List<Tuple<Body, Dictionary<JointType, Point>>> tracked, ulong trackingId)
        {
            foreach (var t in tracked)
            {
                if (t.Item1.TrackingId == trackingId)
                    return (t.Item1.ClippedEdges & (FrameEdges.Left | FrameEdges.Right)) != 0;
            }

            return false;
        }

        private bool IsSimulated(PlayerPose player)
        {
            return player.TrackingId == this.Simulations[0].Id || player.TrackingId == this.Simulations[1].Id;
        }

        /// <summary>
        /// Note which simulations are running and what is wrong with the tournament file
        /// </summary>
        private void DrawNote(DrawingContext dc)
        {
            string label = "";
            for (int i = 0; i < 2; i++)
            {
                if (this.Simulations[i].Active)
                {
                    label = Lang.Concat(label, label.Length == 0 ? Lang.Pair("SIMULATION (TEST-TURNIER): ", "SIMULATION (TEST TOURNAMENT): ") : ", ",
                                        Lang.Pair("SPIELER ", "PLAYER "), i + 1,
                                        this.Simulations[i].Mode == SimulatedPlayer.SimMode.Bot ? " BOT" : Lang.Pair(" MAUS", " MOUSE"), " [F", i + 1, "]");
                }
            }

            string problem = this.tournament.Problem ?? this.testTournament.Problem;
            if (problem != null)
                label = Lang.Concat(label, label.Length == 0 ? "" : " | ", problem);

            if (label.Length == 0)
                return;
            var text = Neon.Text(label, Neon.Body, 7, Neon.WithAlpha(SimulatedPlayer.BodyColor, 200), this.displayWidth, TextAlignment.Center);
            Neon.DrawText(dc, text, new Point(0, this.displayHeight - 11), SimulatedPlayer.BodyColor, false);
        }

        // ---------------------------------------------------------------------
        // No sensor: on developer machines, or to try the software out without a Kinect. The main
        // window then feeds empty frames, and a message in the middle says so for a few seconds.
        // ---------------------------------------------------------------------

        private const string NoSensorTitle = "KEINE KINECT V2 GEFUNDEN\nNO KINECT V2 FOUND";

        private const string NoSensorHint = "F1 / F2: Spieler 1 / 2 als Bot (automatisch) oder mit der Maus\n"
                                          + "F1 / F2: player 1 / 2 as a bot (automatic) or with the mouse";

        private const long NoSensorFadeMs = 600;

        private long noSensorMessageUntilMs = -1;

        /// <summary>
        /// Shows the message that there is no sensor, with the hint at the simulated players
        /// </summary>
        public void ShowNoSensorMessage(double seconds)
        {
            this.noSensorMessageUntilMs = this.clock.ElapsedMilliseconds + (long)(seconds * 1000);
        }

        private void DrawNoSensorMessage(DrawingContext dc, long now)
        {
            long left = this.noSensorMessageUntilMs - now;
            if (left <= 0)
                return;

            double width = this.displayWidth - 80;
            var title = Neon.Text(NoSensorTitle, Neon.Heading, 11, Neon.White, width, TextAlignment.Center);
            var hint = Neon.Text(NoSensorHint, Neon.Body, 7.5, SimulatedPlayer.BodyColor, width, TextAlignment.Center);
            const double Gap = 8, Padding = 10;
            double height = title.Height + Gap + hint.Height;
            double top = (this.displayHeight - height) / 2;

            dc.PushOpacity(Math.Min(1.0, left / (double)NoSensorFadeMs));
            var box = new Rect(40 - Padding, top - Padding, width + 2 * Padding, height + 2 * Padding);
            dc.DrawRectangle(Neon.Brush(Colors.Black, 220), null, box);
            Neon.Rectangle(dc, box, Neon.Idle, 1);
            Neon.DrawText(dc, title, new Point(40, top), Neon.White);
            Neon.DrawText(dc, hint, new Point(40, top + title.Height + Gap), SimulatedPlayer.BodyColor, false);
            dc.Pop();
        }

        /// <summary>
        /// The two players with their joints in camera space, for the phases after the team selection
        /// </summary>
        private PlayerPose[] PlayerPoses(List<Tuple<Body, Dictionary<JointType, Point>>> tracked, Dictionary<JointType, Joint>[] simulated)
        {
            var players = new PlayerPose[2];
            for (int p = 0; p < 2; p++)
            {
                players[p] = new PlayerPose { TrackingId = this.phase.TrackingIdOf(p), Color = this.phase.PlayerColor(p) };
                for (int i = 0; i < 2; i++)
                {
                    if (players[p].TrackingId == this.Simulations[i].Id)
                        players[p].Joints = simulated[i];
                }

                foreach (var t in tracked)
                {
                    if (t.Item1.TrackingId == players[p].TrackingId)
                        players[p].Joints = t.Item1.Joints;
                }
            }

            return players;
        }

        /// <summary>
        /// Moves the view behind the court when it has been calibrated, and back to the
        /// sensor's picture when there is none any more
        /// </summary>
        private void UpdateView(double dt)
        {
            this.viewPart = this.calibration.Court == null ? 0 : Math.Min(1, this.viewPart + Math.Max(0, dt) / ViewMoveSeconds);
        }

        /// <summary>
        /// Maps a point in camera space to the screen
        /// </summary>
        private Point Project(Point3D p)
        {
            Court court = this.calibration.Court;
            if (court == null || this.viewPart <= 0)
                return this.ProjectToDepth(p);

            // between the headline or score and the line of text at the bottom
            Point behind = court.FromBehind(p, new Rect(8, 48, this.displayWidth - 16, this.displayHeight - 48 - 30));
            if (this.viewPart >= 1)
                return behind;

            Point sensor = this.ProjectToDepth(p);
            return sensor + (behind - sensor) * this.ViewProgress;
        }

        /// <summary>
        /// Joints of a player as moved to the court, see PlayerTurn; null for spectators and during the team selection
        /// </summary>
        private static IReadOnlyDictionary<JointType, Joint> JointsOnCourt(PlayerPose[] players, int player)
        {
            return players == null || player < 0 ? null : players[player].Joints;
        }

        /// <summary>
        /// Positions of a body's joints on the screen
        /// </summary>
        /// <param name="inDepthSpace">positions in the picture of the sensor</param>
        private Dictionary<JointType, Point> OnScreen(IReadOnlyDictionary<JointType, Joint> joints, Dictionary<JointType, Point> inDepthSpace)
        {
            if (this.viewPart <= 0)
                return inDepthSpace;

            var points = new Dictionary<JointType, Point>();
            foreach (var entry in joints)
            {
                CameraSpacePoint p = entry.Value.Position;
                points[entry.Key] = this.Project(new Point3D(p.X, p.Y, Math.Max(InferredZPositionClamp, p.Z)));
            }

            return points;
        }

        /// <summary>
        /// Maps a point in camera space to the picture of the sensor (depth space)
        /// </summary>
        private Point ProjectToDepth(Point3D p)
        {
            return this.ToDepth(new CameraSpacePoint { X = (float)p.X, Y = (float)p.Y, Z = (float)p.Z });
        }

        // Kinect v2 depth camera as a pinhole, for when there is no sensor: the SDK's coordinate mapper
        // only knows the lens of a connected sensor and returns -Infinity without one
        private const double DepthFocalLength = 365.5;

        /// <summary>
        /// Maps a point in camera space to the picture of the sensor (depth space); without a sensor
        /// (simulated players only) with the typical lens of a Kinect v2
        /// </summary>
        private Point ToDepth(CameraSpacePoint p)
        {
            DepthSpacePoint d = this.coordinateMapper.MapCameraPointToDepthSpace(p);
            if (!float.IsInfinity(d.X) && !float.IsInfinity(d.Y) || p.Z <= 0)
                return new Point(d.X, d.Y);

            return new Point(this.displayWidth / 2.0 + DepthFocalLength * p.X / p.Z,
                             this.displayHeight / 2.0 - DepthFocalLength * p.Y / p.Z);
        }

        /// <summary>
        /// Converts the joint positions of a body to depth (display) space
        /// </summary>
        private Dictionary<JointType, Point> MapJoints(IReadOnlyDictionary<JointType, Joint> joints)
        {
            var jointPoints = new Dictionary<JointType, Point>();
            foreach (var entry in joints)
            {
                // sometimes the depth(Z) of an inferred joint may show as negative
                // clamp down to 0.1f to prevent coordinatemapper from returning (-Infinity, -Infinity)
                CameraSpacePoint position = entry.Value.Position;
                if (position.Z < 0)
                {
                    position.Z = InferredZPositionClamp;
                }

                jointPoints[entry.Key] = this.ToDepth(position);
            }

            return jointPoints;
        }

        /// <summary>
        /// Draws a body
        /// </summary>
        /// <param name="joints">joints to draw</param>
        /// <param name="jointPoints">translated positions of joints to draw</param>
        /// <param name="drawingContext">drawing context to draw to</param>
        /// <param name="drawingPen">specifies color to draw a specific body</param>
        private void DrawBody(Func<JointType, bool> isTracked, IDictionary<JointType, Point> jointPoints, DrawingContext drawingContext, Color color)
        {
            // Draw the bones
            foreach (var bone in this.bones)
            {
                if (bone.Item1 != JointType.Head && bone.Item2 != JointType.Head)
                    this.DrawBone(isTracked, jointPoints, bone.Item1, bone.Item2, drawingContext, color);
                else if (isTracked(JointType.Head) && isTracked(JointType.Neck))
                {
                    // Draw head
                    int headSize = (int)Math.Sqrt(Math.Pow(jointPoints[JointType.Head].X - jointPoints[JointType.Neck].X, 2)
                                                + Math.Pow(jointPoints[JointType.Head].Y - jointPoints[JointType.Neck].Y, 2));
                    Neon.Circle(drawingContext, jointPoints[JointType.Head], headSize, color, 1.8);
                }
            }
 
            // Draw the joints; inferred joints are only guesses of the sensor and often far off, so skip them
            foreach (JointType jointType in jointPoints.Keys)
            {
                if (jointType != JointType.Head && isTracked(jointType))
                    drawingContext.DrawEllipse(Neon.Brush(color), null, jointPoints[jointType], JointThickness, JointThickness);
            }
        }

        /// <summary>
        /// Tracking test for the joints of a real body: only joints the sensor actually sees
        /// </summary>
        private static Func<JointType, bool> Tracked(Body body)
        {
            var joints = body.Joints;
            return jt => joints[jt].TrackingState == TrackingState.Tracked;
        }

        /// <summary>
        /// Draws one bone of a body (joint to joint)
        /// </summary>
        /// <param name="joints">joints to draw</param>
        /// <param name="jointPoints">translated positions of joints to draw</param>
        /// <param name="jointType0">first joint of bone to draw</param>
        /// <param name="jointType1">second joint of bone to draw</param>
        /// <param name="drawingContext">drawing context to draw to</param>
        /// /// <param name="drawingPen">specifies color to draw a specific bone</param>
        private void DrawBone(Func<JointType, bool> isTracked, IDictionary<JointType, Point> jointPoints, JointType jointType0, JointType jointType1, DrawingContext drawingContext, Color color)
        {
            // Only draw bones the sensor actually sees: inferred joints (hidden or out of view)
            // are guesses and produce lines into nowhere
            if (!isTracked(jointType0) || !isTracked(jointType1))
            {
                return;
            }

            Neon.Line(drawingContext, jointPoints[jointType0], jointPoints[jointType1], color, 1.8);
        }

        /// <summary>
        /// Updates the grab state of one hand.
        ///
        /// Grab start: hand Closed (high confidence) near a logo the phase lets go of.
        /// While holding: the logo follows the hand with a fixed offset in Closed frames
        /// (no distance check). In Unknown/NotTracked frames the grab is kept, but the logo
        /// stays where it was at the last Closed frame, so it does not stick to an opening
        /// hand; when Closed returns, it glides back to the hand (CatchUpFactor).
        /// Release: ReleaseFrames Open/Lasso frames (any confidence), or no Closed frame
        /// for ReleaseTimeoutMs (see ReleaseTimedOutGrabs). The logo then stays at its
        /// position from the last Closed frame.
        /// </summary>
        private void UpdateHand(ulong trackingId, HandState handState, TrackingConfidence confidence, bool leftHand, Point handPosition, bool mayGrab, long now)
        {
            if (!IsValid(handPosition))
                return;

            var key = Tuple.Create(trackingId, leftHand);
            HandGrab grab;
            if (!this.handGrabs.TryGetValue(key, out grab))
            {
                grab = new HandGrab { TrackingId = trackingId, LeftHand = leftHand };
                this.handGrabs[key] = grab;
            }

            bool closed = handState == HandState.Closed;
            bool open = handState == HandState.Open || handState == HandState.Lasso;

            grab.LastSeenMs = now;
            if (grab.Target == null)
            {
                if (closed)
                    grab.LastClosedMs = now;
                if (grab.MustOpen && (open || now - grab.LastClosedMs > ReleaseTimeoutMs))
                    grab.MustOpen = false;
            }

            // buttons of the guide and the privacy statement: a fist presses, an open hand lights them up;
            // the hand has to open before it presses again
            if (grab.Target == null && this.phase.MayUseInfo(trackingId))
            {
                if (!closed)
                {
                    this.phase.InfoHandAt(handPosition);
                }
                else if (confidence == TrackingConfidence.High && !grab.MustOpen && this.phase.PressInfo(handPosition, now))
                {
                    grab.MustOpen = true;
                    return;
                }
            }

            // a body that may no longer grab lets go
            if (!mayGrab)
            {
                if (grab.Target != null)
                    this.Release(grab, now);
                return;
            }

            if (grab.Target != null)
            {
                if (closed)
                {
                    Point goal = handPosition - grab.Offset;
                    if (now - grab.LastClosedMs > CatchUpGapMs)
                        grab.CatchingUp = true;

                    if (grab.CatchingUp)
                    {
                        Vector rest = goal - grab.Target.Center;
                        if (rest.Length < 1.0)
                        {
                            grab.Target.Center = goal;
                            grab.CatchingUp = false;
                        }
                        else
                        {
                            grab.Target.Center += rest * CatchUpFactor;
                        }
                    }
                    else
                    {
                        grab.Target.Center = goal;
                    }

                    grab.LastClosedMs = now;
                    grab.ReleaseCount = 0;
                }
                else if (open)
                {
                    if (++grab.ReleaseCount >= ReleaseFrames)
                        this.Release(grab, now);
                }
                // Unknown / NotTracked: no information, keep holding but leave the logo where it is
            }
            else if (closed && confidence == TrackingConfidence.High && !grab.MustOpen)
            {
                HabitatAssembly nearest = null;
                double nearestDist = double.MaxValue;
                foreach (var assembly in this.phase.Assemblies)
                {
                    if (assembly.GrabbedBy != null || !this.phase.CanGrab(assembly, trackingId))
                        continue;
                    double dist = (assembly.Center - handPosition).Length;
                    if (dist < assembly.Size / 2 + GrabTolerance && dist < nearestDist)
                    {
                        nearest = assembly;
                        nearestDist = dist;
                    }
                }

                if (nearest != null)
                {
                    grab.Target = nearest;
                    grab.Offset = handPosition - nearest.Center;
                    grab.LastClosedMs = now;
                    grab.ReleaseCount = 0;
                    grab.CatchingUp = false;
                    nearest.GrabbedBy = grab;
                }
            }
        }

        /// <summary>
        /// Draws the hand symbol: red circle = closed or holding a logo, blue circle = open/lasso
        /// </summary>
        private void DrawHand(ulong trackingId, HandState handState, bool leftHand, Point handPosition, Color color, DrawingContext drawingContext)
        {
            if (!IsValid(handPosition))
                return;

            HandGrab grab;
            bool holding = this.handGrabs.TryGetValue(Tuple.Create(trackingId, leftHand), out grab) && grab.Target != null;

            // vector style: closed or holding = small bright ring with a filled core ("gripping"),
            // open = wide thin ring
            if (holding || handState == HandState.Closed)
            {
                Neon.Circle(drawingContext, handPosition, HandSize * 0.6, color, 2);
                drawingContext.DrawEllipse(Neon.Brush(color, 160), null, handPosition, HandSize * 0.3, HandSize * 0.3);
            }
            else if (handState == HandState.Open || handState == HandState.Lasso)
            {
                Neon.Circle(drawingContext, handPosition, HandSize, color, 0.8);
            }
        }

        private static bool IsValid(Point p)
        {
            return !double.IsNaN(p.X) && !double.IsNaN(p.Y) && !double.IsInfinity(p.X) && !double.IsInfinity(p.Y);
        }

        /// <summary>
        /// Releases a grab and tells the phase; the logo stays where it is (it has not
        /// followed the hand since the last Closed frame)
        /// </summary>
        private void Release(HandGrab grab, long now)
        {
            HabitatAssembly target = grab.Target;
            if (target != null)
            {
                target.GrabbedBy = null;
                grab.Target = null;
                this.phase.OnReleased(target, now);
            }

            grab.ReleaseCount = 0;
            grab.CatchingUp = false;
        }

        /// <summary>
        /// Lets go of logos the phase does not allow to be held any more (e.g. just chosen
        /// as team), without reporting a release
        /// </summary>
        private void DropUngrabbable()
        {
            foreach (HandGrab grab in this.handGrabs.Values)
            {
                if (grab.Target != null && !this.phase.CanGrab(grab.Target, grab.TrackingId))
                {
                    grab.Target.GrabbedBy = null;
                    grab.Target = null;
                    grab.ReleaseCount = 0;
                    grab.CatchingUp = false;
                }
            }
        }

        /// <summary>
        /// Releases grabs whose hand has not been seen Closed for ReleaseTimeoutMs,
        /// including hands of bodies that are no longer tracked, and forgets idle hands.
        /// </summary>
        private void ReleaseTimedOutGrabs(long now)
        {
            var idle = new List<Tuple<ulong, bool>>();
            foreach (var entry in this.handGrabs)
            {
                HandGrab grab = entry.Value;
                if (grab.Target != null && now - grab.LastClosedMs > ReleaseTimeoutMs)
                    this.Release(grab, now);
                if (grab.Target == null && (!grab.MustOpen || now - grab.LastSeenMs > 2000))
                    idle.Add(entry.Key);
            }

            foreach (var key in idle)
                this.handGrabs.Remove(key);
        }

        // ---------------------------------------------------------------------
        // Grab diagnostics: one CSV line per tracked hand per body frame,
        // written after DrawHand so it shows the resulting assembly state.
        // ---------------------------------------------------------------------

        private StreamWriter grabLog = null;
        private StreamWriter frameLog = null;

        /// <summary>
        /// The logs record the wire frames of everybody in front of the sensor. They are a tool for
        /// developing the app and are written no more from the first day of the congress on: then
        /// the sensor is only used to recognize gestures and to control the game, see the privacy
        /// statement in InfoPages. A log that is open at midnight is closed then.
        /// </summary>
        private static readonly DateTime TelemetryEnds = new DateTime(2026, 12, 27);

        private static bool TelemetryAllowed
        {
            get { return DateTime.Now < TelemetryEnds; }
        }
        private long frameNumber = 0;

        /// <summary>
        /// Writes one line per call of UpdateBodyFrame, also when nobody is tracked,
        /// plus the full exception text if drawing the frame failed.
        /// </summary>
        private void LogFrame(Body[] bodies, Vector4 floor, string error)
        {
            if (this.frameLog == null)
                return;

            CultureInfo ci = CultureInfo.InvariantCulture;
            int tracked = 0;
            var ids = new List<string>();
            if (bodies != null)
            {
                foreach (Body body in bodies)
                {
                    if (body != null && body.IsTracked)
                    {
                        tracked++;
                        ids.Add(body.TrackingId.ToString(ci));
                    }
                }
            }

            string errorField = error == null ? "" : "\"" + error.Replace("\"", "'").Replace("\r", " ").Replace("\n", " | ") + "\"";

            try
            {
                this.frameLog.WriteLine(string.Join(",", new[]
                {
                    this.clock.ElapsedMilliseconds.ToString(ci),
                    this.frameNumber.ToString(ci),
                    bodies == null ? "" : bodies.Length.ToString(ci),
                    tracked.ToString(ci),
                    string.Join(" ", ids),
                    floor.X.ToString("F3", ci),
                    floor.Y.ToString("F3", ci),
                    floor.Z.ToString("F3", ci),
                    floor.W.ToString("F3", ci),
                    this.turns[0].Angle.ToString("F0", ci),
                    this.turns[1].Angle.ToString("F0", ci),
                    errorField
                }));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Frame log write failed: " + ex.Message);
                this.frameLog = null;
            }
        }

        /// <summary>
        /// Full path of the current grab log file (null if it could not be opened)
        /// </summary>
        public string GrabLogPath { get; private set; }

        private void OpenGrabLog()
        {
            if (!TelemetryAllowed)
                return;

            try
            {
                // beside the tournament: the program folder may not be writable once installed
                string dir = Path.Combine(Tournament.Folder, "logs");
                Directory.CreateDirectory(dir);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                this.GrabLogPath = Path.Combine(dir, "grab-" + stamp + ".csv");
                this.grabLog = new StreamWriter(this.GrabLogPath, false) { AutoFlush = true };

                this.frameLog = new StreamWriter(Path.Combine(dir, "frames-" + stamp + ".csv"), false) { AutoFlush = true };
                this.frameLog.WriteLine("t_ms,frame,bodyCount,tracked,trackedIds,floorX,floorY,floorZ,floorW,turn1,turn2,error");

                this.grabLog.WriteLine("t_ms,frame,trackingId,hand,state,confidence,handX,handY,grabTarget,msSinceClosed,releaseCount,targetX,targetY,targetSize,cameraX,cameraY,cameraZ");
                Debug.WriteLine("Grab log: " + this.GrabLogPath);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Could not open grab log: " + ex.Message);
                this.grabLog = null;
            }
        }

        private void LogHand(Body body, bool leftHand, Point handPosition)
        {
            if (this.grabLog == null)
                return;

            CultureInfo ci = CultureInfo.InvariantCulture;
            var cols = new List<string>
            {
                this.clock.ElapsedMilliseconds.ToString(ci),
                this.frameNumber.ToString(ci),
                body.TrackingId.ToString(ci),
                leftHand ? "L" : "R",
                (leftHand ? body.HandLeftState : body.HandRightState).ToString(),
                (leftHand ? body.HandLeftConfidence : body.HandRightConfidence).ToString(),
                handPosition.X.ToString("F1", ci),
                handPosition.Y.ToString("F1", ci)
            };

            HandGrab grab;
            if (this.handGrabs.TryGetValue(Tuple.Create(body.TrackingId, leftHand), out grab) && grab.Target != null)
            {
                cols.Add(grab.Target.Id);
                cols.Add((this.clock.ElapsedMilliseconds - grab.LastClosedMs).ToString(ci));
                cols.Add(grab.ReleaseCount.ToString(ci));
                cols.Add(grab.Target.Center.X.ToString("F1", ci));
                cols.Add(grab.Target.Center.Y.ToString("F1", ci));
                cols.Add(grab.Target.Size.ToString("F1", ci));
            }
            else
            {
                cols.AddRange(new[] { "", "", "", "", "", "" });
            }

            CameraSpacePoint p = body.Joints[leftHand ? JointType.HandLeft : JointType.HandRight].Position;
            cols.Add(p.X.ToString("F2", ci));
            cols.Add(p.Y.ToString("F2", ci));
            cols.Add(p.Z.ToString("F2", ci));

            try
            {
                this.grabLog.WriteLine(string.Join(",", cols));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Grab log write failed: " + ex.Message);
                this.grabLog = null;
            }
        }

        /// <summary>
        /// Closes the grab log file
        /// </summary>
        public void CloseGrabLog()
        {
            if (this.grabLog != null)
            {
                this.grabLog.Dispose();
                this.grabLog = null;
            }

            if (this.frameLog != null)
            {
                this.frameLog.Dispose();
                this.frameLog = null;
            }
        }

    }
}
