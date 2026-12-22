// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Phase 2: calibration of the virtual court.
//
// The two players stand facing each other and stretch out their arms. This gives their
// arm spans and positions, from which the court is derived. Instructions on the screen
// correct the players until everything fits:
//   - closer together than MinDistance:                    move apart
//   - further apart than twice the larger arm span:        move together
//   - too close to the edge of the sensor's field of view: move to the middle / back / forward
// When everything has been right for HoldSeconds, the court is fixed (average over that time).
// The most common trouble (seen in the logs): the players stand too close to the screen and the
// sensor, so an outstretched arm sticks out of its field of view at the side, which is narrower
// near the sensor. If that goes on for a while, they are asked to step back from the screen.
//
// All measuring is done in camera space (meters). The players stand sideways to the
// sensor, so one arm may point towards the sensor and the other one away from it, hidden
// by the body; then the visible arm counts twice.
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

    /// <summary>
    /// One player as seen in the current frame
    /// </summary>
    internal sealed class PlayerPose
    {
        public ulong TrackingId;
        public Color Color;
        public IReadOnlyDictionary<JointType, Joint> Joints;   // null if the player is not tracked

        public Point3D this[JointType type]
        {
            get
            {
                CameraSpacePoint p = this.Joints[type].Position;
                return new Point3D(p.X, p.Y, p.Z);
            }
        }

        public bool IsTracked(JointType type)
        {
            return this.Joints[type].TrackingState == TrackingState.Tracked;
        }
    }

    /// <summary>
    /// The virtual court, a box in camera space (meters): it is as long as the players are apart,
    /// always parallel to the screen (the players are moved to its ends, see PlayerTurn),
    /// is as wide as the larger arm span and begins at the height of the players' knees
    /// </summary>
    internal sealed class Court
    {
        public Point3D BottomCenter;   // middle of the lower side
        public Vector3D Axis;     // unit vector from the end of player 1 to that of player 2, to the left or right as seen by the sensor
        public Vector3D Side;     // unit vector on the floor across
        public Vector3D Up;       // unit vector
        public double Length;
        public double Width;
        public double Height;

        /// <summary>
        /// For each player, the way from where they stood during the calibration to the middle of their end
        /// </summary>
        public Vector3D[] Shift;

        /// <summary>
        /// The players are drawn this far behind their ends (meters): they hold their hands about
        /// this far in front of the body, and the paddles are at the ends of the court
        /// </summary>
        private const double BehindEnd = 0.3;

        /// <summary>
        /// Way from where a player stood during the calibration to where they are drawn. Only along
        /// the court in addition to Shift, so it does not matter for the paddles.
        /// </summary>
        public Vector3D DrawnShift(int player)
        {
            return this.Shift[player] + this.Axis * (player == 0 ? -BehindEnd : BehindEnd);
        }

        /// <summary>
        /// Point of the court; along: -1 = end of player 1, 1 = end of player 2,
        /// across: -1 to 1 from wall to wall, height: 0 = bottom, 1 = top
        /// </summary>
        public Point3D At(double along, double across, double height)
        {
            return this.BottomCenter + this.Axis * (along * this.Length / 2) + this.Side * (across * this.Width / 2)
                 + this.Up * (height * this.Height);
        }

        /// <summary>
        /// The same point where it really is in the room: on the screen, the players are moved to
        /// the ends of the court, here the court goes from one player to the other
        /// </summary>
        public Point3D InRoom(double along, double across, double height)
        {
            return this.At(along, across, height) - (this.Shift[0] * (1 - along) + this.Shift[1] * (1 + along)) / 2;
        }

        /// <summary>
        /// Direction along the court that points to the right on the screen: everybody stays on the
        /// side where the sensor sees them
        /// </summary>
        public Vector3D ScreenRight
        {
            get { return this.Axis.X >= 0 ? this.Axis : -this.Axis; }
        }

        /// <summary>
        /// Direction across the court that points to the back of the picture: towards the sensor, see FromBehind
        /// </summary>
        public Vector3D ScreenBack
        {
            get { return Vector3D.CrossProduct(this.Up, this.ScreenRight); }
        }

        /// <summary>
        /// Picture of a point from a virtual camera straight in front of the middle of the long
        /// side of the court, as close as possible so that the court just fits into an area of the
        /// screen. Unlike in the picture of the sensor, the court is never tilted or seen from the side.
        /// The camera is on the far side from the sensor and looks towards it, as the players
        /// do when they look at the screen. The sensor's picture is a mirror image: there, the arm
        /// nearer to the screen is in front, so that a player's left arm looks like the right one.
        /// </summary>
        public Point FromBehind(Point3D p, Rect area)
        {
            const double FocalLength = 365;   // as the depth camera, pixels
            const double MinDepth = 0.2;      // for somebody walking past the virtual camera

            Vector3D right = this.ScreenRight, away = this.ScreenBack;
            double toFrontSide = FocalLength * Math.Max(this.Length / area.Width, this.Height / area.Height);

            Vector3D d = p - this.At(0, 0, 0.5);
            double depth = Math.Max(MinDepth, toFrontSide + this.Width / 2 + Vector3D.DotProduct(d, away));
            return new Point(area.X + area.Width / 2 + FocalLength * Vector3D.DotProduct(d, right) / depth,
                             area.Y + area.Height / 2 - FocalLength * Vector3D.DotProduct(d, this.Up) / depth);
        }
    }

    internal sealed class CalibrationPhase
    {
        private const double HoldSeconds = 2.0;          // everything has to be right this long
        private const double DoneSeconds = 4;            // how long the finished court is shown before the game starts
        private const double MinDistance = 1.5;          // smallest distance of the players, meters
        private const double MaxDistanceFactor = 2.0;    // largest distance of the players, in arm spans
        private const double DistanceTolerance = 0.05;   // meters, once the countdown is running

        // --- field of view of the depth camera (70.6° x 60°) and distances to its edges, meters ---
        private const double TanHalfWidth = 0.708;
        private const double TanHalfHeight = 0.577;
        private const double BodyMargin = 0.4;           // middle of the body to the left/right edge
        private const double HandMargin = 0.05;          // outstretched hand to the left/right edge
        private const double HeadMargin = 0.15;          // head to the upper edge
        private const double MinDepth = 1.5;             // distance from the sensor
        private const double MaxDepth = 4.0;

        // --- outstretched arm ---
        private const double StraightArm = 0.88;         // shoulder to wrist, as a part of the arm length
        private const double LevelArm = 0.35;            // largest rise or fall, as a part of the arm length

        // --- height of the court. It is measured at the players, not from the sensor's floor plane:
        // the sensor may take a table for the floor or not see the floor at all ---
        private const double MaxHeight = 1.5;            // meters; from the knees (0.5 m) to 2 m above the floor
        private const double MinHeight = 0.8;
        private const double ShoulderToKnee = 0.52;      // in arm spans, for hidden knees
        private const double HandReach = 0.35;           // raised hand above the shoulders, in arm spans
        private const double UsualSpan = 1.7;            // as long as the arm span is unknown

        private const double MessageDelay = 0.3;         // a new instruction has to be due this long, against flicker

        // --- hint to step back from the screen, when somebody keeps sticking out at the side ---
        private const double StepBackAfter = 4;          // seconds without success
        private const double StepBackAtSide = 1.5;       // ... in which somebody was at the left or right edge this long
        private const double StepBackRoom = 0.5;         // meters: only if they can still step back that far
        private static readonly string StepBackHint = Lang.Pair(
            "Versucht mal, ein bisschen weiter von der Anzeige wegzutreten – dann habt ihr mehr Platz, "
            + "ohne dass eure Arme aus dem Sichtfeld des Sensors ragen!",
            "Try to step back from the screen a bit – then you have more room "
            + "without your arms sticking out of the sensor's view!");

        private enum Edge { None, Left, Right, Near, Far }

        private readonly double width;
        private readonly double height;
        private readonly Func<Point3D, Point> project;

        private readonly ulong[] ids = new ulong[2];
        private readonly double[] spans = new double[2];        // arm spans, 0 = not measured yet
        private readonly bool[] spanFromPose = new bool[2];     // measured with outstretched arms (not only estimated)
        private readonly double[] screenX = new double[2];
        private double distance;

        private string message = "";
        private readonly string[] notes = { "", "" };
        private string pendingKey = "";
        private double pendingSeconds;

        private double heldSeconds;
        private double doneSeconds;

        private bool atSideEdge;            // in this frame, somebody is at the left or right edge and could step back
        private double tryingSeconds;       // without success
        private double atSideEdgeSeconds;
        private bool showStepBack;

        // sums over the samples taken while everything was right
        private int samples;
        private Vector3D sumPosition1, sumPosition2, sumUp;
        private double sumReach, sumSpan;

        /// <param name="width">width of the screen (depth space)</param>
        /// <param name="height">height of the screen (depth space)</param>
        /// <param name="project">maps camera space to the screen</param>
        public CalibrationPhase(double width, double height, Func<Point3D, Point> project)
        {
            this.width = width;
            this.height = height;
            this.project = project;
        }

        /// <summary>
        /// The calibrated court, null until the calibration has succeeded
        /// </summary>
        public Court Court { get; private set; }

        /// <summary>
        /// True when the calibrated court has been shown long enough
        /// </summary>
        public bool IsFinished
        {
            get { return this.Court != null && this.doneSeconds > DoneSeconds; }
        }

        /// <summary>
        /// The larger arm span of the two players, an estimate at first; the court gets this wide
        /// </summary>
        public double Span
        {
            get { return this.LargerSpan > 0 ? this.LargerSpan : UsualSpan; }
        }

        public string Message
        {
            get { return this.message; }
        }

        public string NoteOf(int player)
        {
            return this.notes[player];
        }

        public void Reset()
        {
            this.Court = null;
            this.ids[0] = this.ids[1] = 0;
            this.message = this.notes[0] = this.notes[1] = this.pendingKey = "";
            this.pendingSeconds = this.doneSeconds = this.distance = 0;
            this.tryingSeconds = this.atSideEdgeSeconds = 0;
            this.showStepBack = false;
            this.ClearSamples();
        }

        /// <summary>
        /// Advances the calibration by one frame
        /// </summary>
        /// <param name="players">the two players</param>
        /// <param name="up">unit vector, see UpFrom</param>
        public void Update(double dt, PlayerPose[] players, Vector3D up)
        {
            dt = Math.Max(0, Math.Min(0.1, dt));
            if (this.Court != null)
            {
                this.doneSeconds += dt;
                return;
            }

            string[] note = { "", "" };
            string main = this.Check(players, up, note);
            this.Show(main, note, dt);

            if (main != null)
            {
                this.tryingSeconds += dt;
                if (this.atSideEdge)
                    this.atSideEdgeSeconds += dt;
                this.showStepBack |= this.tryingSeconds >= StepBackAfter && this.atSideEdgeSeconds >= StepBackAtSide;

                // a short drop-out only costs some time
                this.heldSeconds -= 2 * dt;
                if (this.heldSeconds <= 0)
                    this.ClearSamples();
                return;
            }

            this.heldSeconds += dt;
            this.AddSample(players, up);
            if (this.heldSeconds >= HoldSeconds)
                this.Court = this.BuildCourt();
        }

        /// <summary>
        /// Upward direction in camera space from the floor plane of a body frame. Only the tilt
        /// up or down is taken from it: the sensor stands level from side to side, but the plane
        /// it reports is often off by some degrees, and the court would be crooked.
        /// </summary>
        /// <param name="floor">normal = up, all 0 if unknown</param>
        public static Vector3D UpFrom(Vector4 floor)
        {
            const double MinUpright = 0.8;   // a steeper plane is no floor: the sensor cannot be tilted that far
            var up = new Vector3D(0, floor.Y, floor.Z);
            if (up.Length < 0.5)
                return new Vector3D(0, 1, 0);
            up.Normalize();
            return up.Y < MinUpright ? new Vector3D(0, 1, 0) : up;
        }

        /// <summary>
        /// Height of a player's knees in camera space, along the upward direction; hidden knees
        /// are estimated from the shoulders
        /// </summary>
        public double KneeLevel(int p, PlayerPose pose, Vector3D up)
        {
            double level = double.MaxValue;
            foreach (JointType knee in new[] { JointType.KneeLeft, JointType.KneeRight })
            {
                // the lower one: the other may be raised
                if (pose.IsTracked(knee))
                    level = Math.Min(level, Vector3D.DotProduct((Vector3D)pose[knee], up));
            }

            if (level != double.MaxValue)
                return level;
            double span = this.spans[p] > 0 ? this.spans[p] : UsualSpan;
            return Vector3D.DotProduct((Vector3D)pose[JointType.SpineShoulder], up) - ShoulderToKnee * span;
        }

        // ---------------------------------------------------------------------
        // checks
        // ---------------------------------------------------------------------

        /// <summary>
        /// Finds out what the players have to correct
        /// </summary>
        /// <param name="note">receives an extra note per player</param>
        /// <returns>the most important instruction, null if everything is right</returns>
        private string Check(PlayerPose[] players, Vector3D up, string[] note)
        {
            this.atSideEdge = false;
            string missing = null;
            for (int p = 0; p < 2; p++)
            {
                if (players[p].Joints == null || players[p].Joints[JointType.SpineMid].TrackingState == TrackingState.NotTracked)
                    missing = missing == null ? Lang.Pair("Spieler " + (p + 1) + " ist nicht zu sehen", "Player " + (p + 1) + " cannot be seen")
                                              : Lang.Pair("Stellt euch vor die Kamera", "Step in front of the camera");
            }

            if (missing != null)
                return missing;

            var edges = new Edge[2];
            var stretched = new bool[2];
            for (int p = 0; p < 2; p++)
            {
                if (this.ids[p] != players[p].TrackingId)
                {
                    this.ids[p] = players[p].TrackingId;
                    this.spans[p] = 0;
                    this.spanFromPose[p] = false;
                    this.ClearSamples();
                }

                stretched[p] = this.MeasureArms(p, players[p], up);
                edges[p] = EdgeNear(players[p], stretched[p]);
                this.screenX[p] = this.project(players[p][JointType.SpineMid]).X;
            }

            Vector3D between = players[1][JointType.SpineMid] - players[0][JointType.SpineMid];
            between -= up * Vector3D.DotProduct(between, up);
            this.distance = between.Length;

            double span = this.LargerSpan, tolerance = this.samples > 0 ? DistanceTolerance : 0;
            bool tooClose = this.distance < MinDistance - tolerance;
            bool tooFar = span > 0 && this.distance > MaxDistanceFactor * span + tolerance;

            bool atSide = false;
            for (int p = 0; p < 2; p++)
            {
                bool side = edges[p] == Edge.Left || edges[p] == Edge.Right;
                atSide |= side;
                this.atSideEdge |= side && players[p][JointType.SpineMid].Z < MaxDepth - StepBackRoom;
            }

            for (int p = 0; p < 2; p++)
            {
                switch (edges[p])
                {
                    case Edge.Left:
                        note[p] = tooClose ? Lang.Pair("Zu nah am Rand", "Too close to the edge") : Lang.Pair("Zu nah am Rand:\nzur Mitte →", "Too close to the edge:\nto the middle →");
                        break;
                    case Edge.Right:
                        note[p] = tooClose ? Lang.Pair("Zu nah am Rand", "Too close to the edge") : Lang.Pair("Zu nah am Rand:\n← zur Mitte", "Too close to the edge:\n← to the middle");
                        break;
                    case Edge.Near:
                        note[p] = Lang.Pair("Zu nah an der Kamera:\ngeh zurück", "Too close to the camera:\nstep back");
                        break;
                    case Edge.Far:
                        note[p] = Lang.Pair("Zu weit von der Kamera:\nkomm nach vorn", "Too far from the camera:\ncome closer");
                        break;
                    default:
                        note[p] = stretched[p] ? "" : Lang.Pair("Arme ausstrecken", "Stretch your arms out");
                        break;
                }
            }

            // moving apart would lead out of the picture: it is wider further back
            if (tooClose && atSide)
                return Lang.Pair("Geht beide weiter von der Kamera weg und dann weiter auseinander", "Both step further back from the camera, then further apart");
            if (tooClose)
                return Lang.Pair("Geht weiter auseinander", "Step further apart");
            if (tooFar)
                return Lang.Pair("Kommt näher zusammen", "Come closer together");
            if (edges[0] != Edge.None || edges[1] != Edge.None)
                return Lang.Pair("Ihr müsst beide ganz im Bild sein", "You both have to be fully in the picture");
            if (!stretched[0] || !stretched[1])
                return Lang.Pair("Stellt euch gegenüber auf und streckt die Arme aus", "Stand facing each other and stretch your arms out");
            return null;
        }

        private double LargerSpan
        {
            get { return Math.Max(this.spans[0], this.spans[1]); }
        }

        /// <summary>
        /// Measures the arm span along the bones, so it works in any direction; returns whether
        /// the arms are stretched out. Before they have been, the span is an estimate.
        /// </summary>
        private bool MeasureArms(int p, PlayerPose pose, Vector3D up)
        {
            bool leftSeen, rightSeen, leftOut, rightOut;
            double left = MeasureArm(pose, up, JointType.ShoulderLeft, JointType.ElbowLeft, JointType.WristLeft, JointType.HandLeft, JointType.HandTipLeft, out leftSeen, out leftOut);
            double right = MeasureArm(pose, up, JointType.ShoulderRight, JointType.ElbowRight, JointType.WristRight, JointType.HandRight, JointType.HandTipRight, out rightSeen, out rightOut);
            if (!leftSeen && !rightSeen)
                return false;

            // an arm hidden by the body: the other one counts twice
            double span = leftSeen && rightSeen ? left + right : 2 * (leftSeen ? left : right);
            bool stretched = (!leftSeen || leftOut) && (!rightSeen || rightOut);

            if (stretched && !this.spanFromPose[p])
            {
                this.spanFromPose[p] = true;
                this.spans[p] = span;
            }
            else if (stretched || !this.spanFromPose[p])
            {
                this.spans[p] += (span - this.spans[p]) * (this.spans[p] == 0 ? 1 : 0.2);
            }

            return stretched;
        }

        /// <summary>
        /// Length from the spine to the finger tips
        /// </summary>
        private static double MeasureArm(PlayerPose pose, Vector3D up, JointType shoulder, JointType elbow, JointType wrist, JointType hand, JointType tip,
                                         out bool seen, out bool stretched)
        {
            seen = pose.IsTracked(elbow) && pose.IsTracked(wrist);
            double arm = (pose[elbow] - pose[shoulder]).Length + (pose[wrist] - pose[elbow]).Length;
            Vector3D reach = pose[wrist] - pose[shoulder];
            stretched = seen && reach.Length > StraightArm * arm && Math.Abs(Vector3D.DotProduct(reach, up)) < LevelArm * arm;
            return (pose[shoulder] - pose[JointType.SpineShoulder]).Length + arm
                 + (pose[hand] - pose[wrist]).Length + (pose[tip] - pose[hand]).Length;
        }

        /// <summary>
        /// Edge of the field of view the player is too close to
        /// </summary>
        private static Edge EdgeNear(PlayerPose pose, bool stretched)
        {
            Point3D body = pose[JointType.SpineMid], head = pose[JointType.Head];
            if (body.Z < MinDepth || head.Y > TanHalfHeight * head.Z - HeadMargin)
                return Edge.Near;
            if (body.Z > MaxDepth)
                return Edge.Far;

            Edge edge = SideEdge(body, BodyMargin);
            if (edge != Edge.None || !stretched)
                return edge;

            foreach (JointType hand in new[] { JointType.HandLeft, JointType.HandRight })
            {
                if (pose.IsTracked(hand) && edge == Edge.None)
                    edge = SideEdge(pose[hand], HandMargin);
            }

            return edge;
        }

        private static Edge SideEdge(Point3D p, double margin)
        {
            double limit = TanHalfWidth * p.Z - margin;
            return p.X < -limit ? Edge.Left : p.X > limit ? Edge.Right : Edge.None;
        }

        /// <summary>
        /// Takes over new instructions once they have been due for a moment
        /// </summary>
        private void Show(string main, string[] note, double dt)
        {
            main = main ?? Lang.Pair("So stehen bleiben!", "Stay like that!");
            string key = main + "|" + note[0] + "|" + note[1];
            if (key == this.message + "|" + this.notes[0] + "|" + this.notes[1])
            {
                this.pendingSeconds = 0;
                return;
            }

            this.pendingSeconds = key == this.pendingKey ? this.pendingSeconds + dt : 0;
            this.pendingKey = key;
            if (this.pendingSeconds < MessageDelay && this.message.Length > 0)
                return;

            this.message = main;
            this.notes[0] = note[0];
            this.notes[1] = note[1];
            this.pendingSeconds = 0;
        }

        // ---------------------------------------------------------------------
        // result
        // ---------------------------------------------------------------------

        private void ClearSamples()
        {
            this.heldSeconds = 0;
            this.samples = 0;
            this.sumPosition1 = this.sumPosition2 = this.sumUp = new Vector3D();
            this.sumReach = this.sumSpan = 0;
        }

        private void AddSample(PlayerPose[] players, Vector3D up)
        {
            var atKnees = new Vector3D[2];
            double reach = double.MaxValue;   // from the knees to the raised hand, of the one who reaches less high
            for (int p = 0; p < 2; p++)
            {
                var body = (Vector3D)players[p][JointType.SpineMid];
                double knees = this.KneeLevel(p, players[p], up);
                double shoulders = Vector3D.DotProduct((Vector3D)players[p][JointType.SpineShoulder], up);
                atKnees[p] = body + up * (knees - Vector3D.DotProduct(body, up));
                reach = Math.Min(reach, shoulders + HandReach * this.spans[p] - knees);
            }

            this.samples++;
            this.sumPosition1 += atKnees[0];
            this.sumPosition2 += atKnees[1];
            this.sumUp += up;
            this.sumReach += reach;
            this.sumSpan += this.LargerSpan;
        }

        private Court BuildCourt()
        {
            Vector3D one = this.sumPosition1 / this.samples, two = this.sumPosition2 / this.samples;
            Vector3D up = this.sumUp;
            up.Normalize();
            Vector3D between = two - one;
            between -= up * Vector3D.DotProduct(between, up);
            double length = between.Length;

            // X of the sensor, level; not the line between the players, who are rarely at the same distance from the sensor
            var axis = new Vector3D(between.X >= 0 ? 1 : -1, 0, 0);
            axis -= up * Vector3D.DotProduct(axis, up);
            axis.Normalize();
            Vector3D center = (one + two) / 2;

            return new Court
            {
                BottomCenter = (Point3D)center,
                Shift = new[] { center - axis * (length / 2) - one, center + axis * (length / 2) - two },
                Axis = axis,
                Side = Vector3D.CrossProduct(axis, up),
                Up = up,
                Length = length,
                Width = this.sumSpan / this.samples,
                Height = Math.Max(MinHeight, Math.Min(MaxHeight, this.sumReach / this.samples))
            };
        }

        // ---------------------------------------------------------------------
        // drawing
        // ---------------------------------------------------------------------

        public void Draw(DrawingContext dc, PlayerPose[] players)
        {
            if (this.Court != null)
            {
                this.DrawCourt(dc, players);
                this.DrawCentered(dc, Lang.Pair("SPIELFELD STEHT!", "COURT IS READY!"), Neon.Heading, 19, Neon.Green, 4, true);
                string size = Lang.Pair(string.Format(CultureInfo.GetCultureInfo("de-DE"), "{0:F2} m lang, {1:F2} m breit, {2:F2} m hoch",
                                                      this.Court.Length, this.Court.Width, this.Court.Height),
                                        string.Format(CultureInfo.GetCultureInfo("en-GB"), "{0:F2} m long, {1:F2} m wide, {2:F2} m high",
                                                      this.Court.Length, this.Court.Width, this.Court.Height));
                this.DrawCentered(dc, size, Neon.Body, 13, Neon.White, 30, false);
                int rest = (int)Math.Ceiling(Math.Max(0, DoneSeconds - this.doneSeconds));
                this.DrawCentered(dc, Lang.Concat(Lang.Pair("Das Spiel beginnt in ", "The game starts in "), rest, " s"), Neon.Body, 11, Neon.WithAlpha(Neon.White, 200), this.height - 26, false);
                return;
            }

            this.DrawCentered(dc, Lang.Pair("SPIELFELD EINRICHTEN", "SETTING UP THE COURT"), Neon.Heading, 12, Neon.Green, 6, true);
            bool right = this.samples > 0;
            double bottom = this.DrawCentered(dc, this.message, Neon.Heading, 20, right ? Neon.Green : Neon.White, 24, true);

            // countdown
            if (right)
            {
                var bar = new Rect(this.width / 2 - 70, bottom + 6, 140, 8);
                dc.DrawRectangle(Neon.Brush(Neon.Green), null, new Rect(bar.X, bar.Y, bar.Width * Math.Min(1, this.heldSeconds / HoldSeconds), bar.Height));
                Neon.Rectangle(dc, bar, Neon.Green, 1);
            }

            if (this.showStepBack)
            {
                var hint = Neon.Text(StepBackHint, Neon.Heading, 11, Neon.Green, this.width - 60, TextAlignment.Center);
                double y = bottom + 22;
                dc.DrawRectangle(Neon.Brush(Colors.Black, 170), null, new Rect(26, y - 3, this.width - 52, hint.Height + 6));
                Neon.DrawText(dc, hint, new Point(30, y), Neon.Green);
            }

            this.DrawNotes(dc, players);

            if (this.distance > 0 && this.LargerSpan > 0)
            {
                string numbers = Lang.Pair(string.Format(CultureInfo.GetCultureInfo("de-DE"), "Abstand {0:F2} m, richtig sind {1:F2} bis {2:F2} m",
                                                         this.distance, MinDistance, MaxDistanceFactor * this.LargerSpan),
                                           string.Format(CultureInfo.GetCultureInfo("en-GB"), "Distance {0:F2} m, right is {1:F2} to {2:F2} m",
                                                         this.distance, MinDistance, MaxDistanceFactor * this.LargerSpan));
                this.DrawCentered(dc, numbers, Neon.Body, 12, Neon.WithAlpha(Neon.White, 220), this.height - 27, false);
            }
        }

        /// <summary>
        /// Notes for the single players, below where they stand
        /// </summary>
        private void DrawNotes(DrawingContext dc, PlayerPose[] players)
        {
            const double NoteWidth = 240;
            bool swapped = this.screenX[0] > this.screenX[1];
            for (int p = 0; p < 2; p++)
            {
                if (this.notes[p].Length == 0)
                    continue;

                bool leftHalf = (p == 0) != swapped;
                double min = leftHalf ? 6 : this.width / 2 + 3, max = leftHalf ? this.width / 2 - 3 - NoteWidth : this.width - 6 - NoteWidth;
                double x = Math.Max(min, Math.Min(max, this.screenX[p] - NoteWidth / 2));
                var text = Neon.Text(Lang.Concat(Lang.Pair("SPIELER ", "PLAYER "), p + 1, "\n", this.notes[p]), Neon.Heading, 14, players[p].Color, NoteWidth, TextAlignment.Center);
                double y = this.height - 34 - text.Height;
                dc.DrawRectangle(Neon.Brush(Colors.Black, 170), null, new Rect(x, y - 2, NoteWidth, text.Height + 4));
                Neon.DrawText(dc, text, new Point(x, y), players[p].Color);
            }
        }

        private double DrawCentered(DrawingContext dc, string s, Typeface face, double size, Color color, double y, bool glow)
        {
            var text = Neon.Text(s, face, size, color, this.width - 40, TextAlignment.Center);
            Neon.DrawText(dc, text, new Point(20, y), color, glow);
            return y + text.Height;
        }

        /// <summary>
        /// Wire frame of the court: the ends in the colors of the players, lines between them in white
        /// </summary>
        private void DrawCourt(DrawingContext dc, PlayerPose[] players)
        {
            double[] across = { -1, 1, 1, -1 }, level = { 0, 0, 1, 1 };
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                this.DrawEdge(dc, this.Court.At(-1, across[i], level[i]), this.Court.At(1, across[i], level[i]), Neon.White, 1);
                this.DrawEdge(dc, this.Court.At(-1, across[i], level[i]), this.Court.At(-1, across[j], level[j]), players[0].Color, 1.6);
                this.DrawEdge(dc, this.Court.At(1, across[i], level[i]), this.Court.At(1, across[j], level[j]), players[1].Color, 1.6);
            }

            // center line on the floor of the court
            this.DrawEdge(dc, this.Court.At(0, -1, 0), this.Court.At(0, 1, 0), Neon.White, 1);
        }

        private void DrawEdge(DrawingContext dc, Point3D a, Point3D b, Color color, double lineWidth)
        {
            // cut off what is too close to the sensor (or behind it) to be projected
            const double NearPlane = 0.5;
            if (a.Z < NearPlane && b.Z < NearPlane)
                return;
            if (a.Z < NearPlane)
                a = b + (a - b) * ((b.Z - NearPlane) / (b.Z - a.Z));
            else if (b.Z < NearPlane)
                b = a + (b - a) * ((a.Z - NearPlane) / (a.Z - b.Z));

            Point p = this.project(a), q = this.project(b);
            if (IsFinite(p) && IsFinite(q))
                Neon.Line(dc, p, q, color, lineWidth);
        }

        private static bool IsFinite(Point p)
        {
            return !double.IsNaN(p.X) && !double.IsInfinity(p.X) && !double.IsNaN(p.Y) && !double.IsInfinity(p.Y);
        }
    }
}
