//------------------------------------------------------------------------------
// Test aid: a simulated person on the right side, who becomes player 2.
//
// F2 switches between
//   Off   - no simulation
//   Bot   - the simulated player acts on its own: raises its right arm to become player 2,
//           reaches for a floating logo,
//           drags it into its area, "reads" the info, then either chooses the team
//           (dropping the logo on the zone or resting it there) or puts it back,
//           and now and then changes its mind after choosing. Closed-hand drags
//           contain occasional short Unknown drop-outs like the real sensor.
//   Mouse - the mouse is the right hand of the simulated player; left button = fist.
//           Hold the mouse above the head for a moment to become player 2.
// While the court is calibrated (phase 2), the bot stands on the right with its arms stretched
// out; with the mouse, the mouse moves the whole body sideways and the left button stretches
// out the arms. In the game (phase 3), the bot's right hand goes for the ball, not perfectly;
// with the mouse, the mouse is the right hand in the player's end of the box: left/right moves
// it across (left = towards the sensor), up/down changes its height.
// The simulated person is fed into the same pipeline as a tracked body (player
// assignment, grabbing, drawing), with its own TrackingId and wire frame color.
//------------------------------------------------------------------------------

namespace Microsoft.Samples.Kinect.DiscreteGestureBasics
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Kinect;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Media3D;

    internal sealed class SimulatedPlayer
    {
        public enum SimMode { Off, Bot, Mouse }

        /// <summary>
        /// TrackingId of the simulated body (real ids come from the sensor and never look like this)
        /// </summary>
        public const ulong Id = 0x5133000000000002;

        /// <summary>
        /// Wire frame color of the simulated body; not one of the real body colors, so the two
        /// players still differ when a real person is player 1
        /// </summary>
        public static readonly Color BodyColor = Color.FromRgb(255, 70, 70);

        private enum Step { Rest, Reach, Carry, Read, ToZone, HoldOnZone, PutBack, Chosen }

        private const double ReachSpeed = 170;    // hand speed, units per second
        private const double CarrySpeed = 110;
        private const double DropOutChance = 0.03;  // per closed frame

        // --- standing on the court, camera space (meters) ---
        private const double CourtPlace = 1.0;
        private const double CourtDepth = 2.4;
        private const double CourtWalkSpeed = 1.5;   // meters per second
        private const double CourtHandSpeed = 1.3;   // of the bot, meters per second
        private const double CourtAimError = 0.32;   // largest error of the bot, meters in each direction
        private const double DepthFocalLength = 365; // of the depth camera, pixels

        private readonly double width;
        private readonly double height;
        private readonly Random random = new Random();

        private Step step = Step.Rest;
        private HabitatAssembly target;
        private Point goal;
        private long untilMs;
        private int dropOutFrames;

        private Point mouse;
        private bool mouseDown;
        private bool mouseInside;
        private double courtX = CourtPlace;
        private Point3D courtHand;
        private bool inGame;
        private bool ballComing;
        private Vector3D aimError;

        public SimulatedPlayer(double width, double height)
        {
            this.width = width;
            this.height = height;
            this.BodyX = width * 0.83;
            this.Hand = this.RestPosition();
        }

        public SimMode Mode { get; private set; }

        /// <summary>
        /// Position of the (right) hand in depth space
        /// </summary>
        public Point Hand { get; private set; }

        public HandState HandState { get; private set; }

        public TrackingConfidence Confidence { get; private set; }

        /// <summary>
        /// Horizontal position of the body (spine) in depth space
        /// </summary>
        public double BodyX { get; private set; }

        public bool Active
        {
            get { return this.Mode != SimMode.Off; }
        }

        public void CycleMode()
        {
            this.Mode = this.Mode == SimMode.Off ? SimMode.Bot : this.Mode == SimMode.Bot ? SimMode.Mouse : SimMode.Off;
            this.step = Step.Rest;
            this.target = null;
            this.untilMs = 0;
            this.HandState = HandState.Open;
        }

        /// <summary>
        /// Mouse position in depth space coordinates; inside = over the scene
        /// </summary>
        public void SetMouse(Point position, bool leftButtonDown, bool inside)
        {
            this.mouse = position;
            this.mouseDown = leftButtonDown;
            this.mouseInside = inside;
        }

        public void Update(long nowMs, double dt, TeamSelectionPhase phase)
        {
            this.Confidence = TrackingConfidence.High;
            dt = Math.Max(0, Math.Min(0.1, dt));

            if (this.Mode == SimMode.Mouse)
            {
                if (this.mouseInside)
                    this.Hand = this.mouse;
                this.HandState = this.mouseDown ? HandState.Closed : HandState.Open;
            }
            else if (this.Mode == SimMode.Bot)
            {
                this.UpdateBot(nowMs, dt, phase);
            }

            // the body follows the hand a little, but stays in the right half
            double bodyGoal = Math.Max(this.width * 0.58, Math.Min(this.width - 25, this.Hand.X + 60));
            this.BodyX += (bodyGoal - this.BodyX) * Math.Min(1, dt * 3);

            // occasional short drop-outs while the fist is closed, like the real sensor
            if (this.HandState == HandState.Closed && this.Mode == SimMode.Bot)
            {
                if (this.dropOutFrames == 0 && this.random.NextDouble() < DropOutChance)
                    this.dropOutFrames = 2 + this.random.Next(3);
                if (this.dropOutFrames > 0)
                {
                    this.dropOutFrames--;
                    this.HandState = HandState.Unknown;
                    this.Confidence = TrackingConfidence.Low;
                }
            }
        }

        // ---------------------------------------------------------------------
        // bot
        // ---------------------------------------------------------------------

        private void UpdateBot(long nowMs, double dt, TeamSelectionPhase phase)
        {
            int me = phase.PlayerOf(Id);

            if (!phase.IsSelecting || me < 0)
            {
                // both have chosen: rest with open hand; not a player yet: raise the right arm
                this.HandState = HandState.Open;
                bool join = me < 0 && phase.IsFree(1);
                this.MoveHand(join ? new Point(this.BodyX - 30, 70) : this.RestPosition(), ReachSpeed, dt);
                this.step = phase.SelectionOf(Math.Max(0, me)) != null && me >= 0 ? Step.Chosen : Step.Rest;
                return;
            }

            switch (this.step)
            {
                case Step.Rest:
                    this.HandState = HandState.Open;
                    this.MoveHand(this.RestPosition(), ReachSpeed, dt);
                    if (nowMs < this.untilMs)
                        break;
                    if (phase.SelectionOf(me) != null)
                    {
                        this.Wait(Step.Chosen, nowMs, 6000, 10000);
                        break;
                    }

                    this.target = this.PickFloatingLogo(phase);
                    if (this.target != null)
                    {
                        this.step = Step.Reach;
                        this.untilMs = nowMs + 5000;   // give up if it cannot be caught
                    }

                    break;

                case Step.Reach:
                    this.HandState = HandState.Open;
                    if (this.target == null || (this.target.GrabbedBy != null && !this.Holding()) || nowMs > this.untilMs)
                    {
                        this.Wait(Step.Rest, nowMs, 500, 1500);
                        break;
                    }

                    if (this.MoveHand(this.target.Center, ReachSpeed, dt) < 2)
                    {
                        this.HandState = HandState.Closed;
                        if (this.Holding())
                        {
                            this.goal = new Point(this.width * 0.83 + (this.random.NextDouble() - 0.5) * 30,
                                                  this.height * (0.45 + this.random.NextDouble() * 0.3));
                            this.step = Step.Carry;
                        }
                    }

                    break;

                case Step.Carry:
                    if (!this.KeepHolding(nowMs))
                        break;
                    if (this.MoveHand(this.goal, CarrySpeed, dt) < 2)
                        this.Wait(Step.Read, nowMs, 2000, 4000);
                    break;

                case Step.Read:
                    if (!this.KeepHolding(nowMs))
                        break;
                    if (nowMs < this.untilMs)
                        break;
                    if (this.random.NextDouble() < 0.7)
                    {
                        Rect zone = phase.SelectZone(me);
                        this.goal = new Point(zone.X + zone.Width / 2, zone.Y + zone.Height / 2);
                        this.step = Step.ToZone;
                    }
                    else
                    {
                        this.goal = new Point(this.width / 2, this.height * (0.2 + this.random.NextDouble() * 0.6));
                        this.step = Step.PutBack;
                    }

                    break;

                case Step.ToZone:
                    if (this.target != null && this.target.SelectedBy == me)
                    {
                        this.HandState = HandState.Open;   // chosen while held: the phase took the logo
                        this.Wait(Step.Chosen, nowMs, 6000, 10000);
                        break;
                    }

                    if (!this.KeepHolding(nowMs))
                        break;
                    if (this.MoveHand(this.goal, CarrySpeed, dt) < 2)
                    {
                        if (this.random.NextDouble() < 0.5)
                        {
                            this.HandState = HandState.Open;   // drop it on the zone
                            this.Wait(Step.Chosen, nowMs, 6000, 10000);
                        }
                        else
                        {
                            this.step = Step.HoldOnZone;       // rest it there until the zone has filled up
                        }
                    }

                    break;

                case Step.HoldOnZone:
                    if (this.target != null && this.target.SelectedBy == me)
                    {
                        this.HandState = HandState.Open;
                        this.Wait(Step.Chosen, nowMs, 6000, 10000);
                        break;
                    }

                    this.KeepHolding(nowMs);
                    break;

                case Step.PutBack:
                    if (!this.KeepHolding(nowMs))
                        break;
                    if (this.MoveHand(this.goal, CarrySpeed, dt) < 2)
                    {
                        this.HandState = HandState.Open;
                        this.Wait(Step.Rest, nowMs, 1000, 3000);
                    }

                    break;

                case Step.Chosen:
                    this.HandState = HandState.Open;
                    this.MoveHand(this.RestPosition(), ReachSpeed, dt);
                    if (nowMs < this.untilMs)
                        break;

                    HabitatAssembly mine = phase.SelectionOf(me);
                    if (mine == null)
                    {
                        this.Wait(Step.Rest, nowMs, 500, 1500);
                    }
                    else if (this.random.NextDouble() < 0.35)
                    {
                        // "Hmm, lieber doch ein anderes Team": pick the chosen logo up and put it back
                        this.target = mine;
                        this.step = Step.Reach;
                        this.untilMs = nowMs + 5000;
                    }
                    else
                    {
                        this.Wait(Step.Chosen, nowMs, 4000, 8000);
                    }

                    break;
            }
        }

        /// <summary>
        /// Keeps the fist closed while the logo is held; if the grab was lost, rest
        /// </summary>
        private bool KeepHolding(long nowMs)
        {
            this.HandState = HandState.Closed;
            if (this.Holding())
                return true;

            this.HandState = HandState.Open;
            this.Wait(Step.Rest, nowMs, 500, 1500);
            return false;
        }

        private bool Holding()
        {
            return this.target != null && this.target.GrabbedBy != null && this.target.GrabbedBy.TrackingId == Id;
        }

        private HabitatAssembly PickFloatingLogo(TeamSelectionPhase phase)
        {
            var free = new List<HabitatAssembly>();
            foreach (var a in phase.Assemblies)
            {
                if (a.GrabbedBy == null && !a.IsSelected && a.Center.X > this.width / 3 && a.Center.X < this.width * 2 / 3)
                    free.Add(a);
            }

            return free.Count == 0 ? null : free[this.random.Next(free.Count)];
        }

        private void Wait(Step next, long nowMs, int minMs, int maxMs)
        {
            this.step = next;
            this.untilMs = nowMs + minMs + this.random.Next(maxMs - minMs);
        }

        /// <summary>
        /// Moves the hand towards a point; returns the remaining distance
        /// </summary>
        private double MoveHand(Point to, double speed, double dt)
        {
            Vector d = to - this.Hand;
            double dist = d.Length;
            double stepLength = speed * dt;
            this.Hand = dist <= stepLength ? to : this.Hand + d / dist * stepLength;
            return Math.Max(0, dist - stepLength);
        }

        private Point RestPosition()
        {
            return new Point(this.BodyX - 26, this.height * 0.55);
        }

        // ---------------------------------------------------------------------
        // skeleton
        // ---------------------------------------------------------------------

        /// <summary>
        /// A simple standing figure facing the sensor; its right hand (on the left of the
        /// image, towards the middle) is the simulated hand
        /// </summary>
        public Dictionary<JointType, Point> Joints()
        {
            double x = this.BodyX;
            var j = new Dictionary<JointType, Point>
            {
                [JointType.Head] = new Point(x, 95),
                [JointType.Neck] = new Point(x, 117),
                [JointType.SpineShoulder] = new Point(x, 127),
                [JointType.SpineMid] = new Point(x, 175),
                [JointType.SpineBase] = new Point(x, 222),
                [JointType.ShoulderLeft] = new Point(x + 22, 132),
                [JointType.ElbowLeft] = new Point(x + 30, 175),
                [JointType.WristLeft] = new Point(x + 32, 210),
                [JointType.HandLeft] = new Point(x + 33, 220),
                [JointType.HandTipLeft] = new Point(x + 33, 232),
                [JointType.ThumbLeft] = new Point(x + 27, 223),
                [JointType.ShoulderRight] = new Point(x - 22, 132),
                [JointType.HipLeft] = new Point(x + 12, 226),
                [JointType.HipRight] = new Point(x - 12, 226),
                [JointType.KneeLeft] = new Point(x + 14, 290),
                [JointType.KneeRight] = new Point(x - 14, 290),
                [JointType.AnkleLeft] = new Point(x + 15, 350),
                [JointType.AnkleRight] = new Point(x - 15, 350),
                [JointType.FootLeft] = new Point(x + 22, 356),
                [JointType.FootRight] = new Point(x - 22, 356),
            };

            // right arm from the shoulder to the simulated hand, with a slight bend at the elbow
            Point s = j[JointType.ShoulderRight], h = this.Hand;
            Vector arm = h - s;
            double length = Math.Max(1, arm.Length);
            Vector dir = arm / length, normal = new Vector(-dir.Y, dir.X);
            if (normal.Y < 0)
                normal = -normal;   // bend downwards
            j[JointType.ElbowRight] = s + arm * 0.5 + normal * Math.Min(14, length * 0.15);
            j[JointType.WristRight] = h - dir * 7;
            j[JointType.HandRight] = h;
            j[JointType.HandTipRight] = h + dir * 9;
            j[JointType.ThumbRight] = h + normal * 5;
            return j;
        }

        /// <summary>
        /// The simulated person on the court, in camera space: standing sideways to the sensor and
        /// facing the opponent on the left, so one arm points towards the sensor, the other away
        /// </summary>
        /// <param name="game">the running game, null during the calibration</param>
        /// <param name="player">player slot of the simulated person</param>
        public Dictionary<JointType, Joint> CourtJoints(double dt, PongPhase game, int player)
        {
            dt = Math.Max(0, Math.Min(0.1, dt));
            if (game != null && player >= 0)
            {
                Dictionary<JointType, Joint> joints = this.StandingJoints(false);
                this.MoveCourtHand(dt, game, player, joints);
                return joints;
            }

            this.inGame = false;
            double goal = this.Mode == SimMode.Mouse ? (this.mouseInside ? (this.mouse.X - this.width / 2) * CourtDepth / DepthFocalLength : this.courtX)
                                                     : CourtPlace;
            double way = CourtWalkSpeed * dt;
            this.courtX += Math.Max(-way, Math.Min(way, goal - this.courtX));
            return this.StandingJoints(this.Mode == SimMode.Bot || this.mouseDown);
        }

        /// <summary>
        /// Moves the right hand for the game and puts it into the joints
        /// </summary>
        private void MoveCourtHand(double dt, PongPhase game, int player, Dictionary<JointType, Joint> joints)
        {
            if (!this.inGame)
            {
                CameraSpacePoint start = joints[JointType.HandRight].Position;
                this.courtHand = new Point3D(start.X, start.Y, start.Z);
                this.inGame = true;
                this.ballComing = false;
            }

            if (this.Mode == SimMode.Mouse)
            {
                if (this.mouseInside)
                    this.courtHand = game.PointInEnd(player, MouseAcross(game, player, this.mouse.X / this.width), 1 - this.mouse.Y / this.height);
            }
            else
            {
                bool coming;
                Point3D goal = game.GoalFor(player, out coming);
                if (coming && !this.ballComing)
                    this.aimError = new Vector3D(0, (this.random.NextDouble() * 2 - 1) * CourtAimError, (this.random.NextDouble() * 2 - 1) * CourtAimError);
                this.ballComing = coming;
                if (coming)
                    goal += this.aimError;

                Vector3D way = goal - this.courtHand;
                double step = CourtHandSpeed * dt;
                this.courtHand += way.Length <= step ? way : way / way.Length * step;
            }

            CameraSpacePoint s = joints[JointType.ShoulderRight].Position;
            var shoulder = new Point3D(s.X, s.Y, s.Z);
            Vector3D arm = this.courtHand - shoulder;
            Action<JointType, double> put = (type, part) =>
            {
                Point3D p = shoulder + arm * part;
                joints[type] = new Joint
                {
                    JointType = type,
                    Position = new CameraSpacePoint { X = (float)p.X, Y = (float)p.Y, Z = (float)p.Z },
                    TrackingState = TrackingState.Tracked
                };
            };
            put(JointType.ElbowRight, 0.46);
            put(JointType.WristRight, 0.87);
            put(JointType.HandRight, 1);
            put(JointType.HandTipRight, 1.1);
            put(JointType.ThumbRight, 1.02);
        }

        /// <summary>
        /// Mouse position (0 = left to 1 = right) as a position across the court, so that left is
        /// always the wall nearer to the sensor, whichever way the court points
        /// </summary>
        private static double MouseAcross(PongPhase game, int player, double x)
        {
            return game.PointInEnd(player, 0, 0).Z < game.PointInEnd(player, 1, 0).Z ? x : 1 - x;
        }

        private Dictionary<JointType, Joint> StandingJoints(bool armsOut)
        {
            var j = new Dictionary<JointType, Joint>();
            Action<JointType, double, double, double> add = (type, x, y, z) => j[type] = new Joint
            {
                JointType = type,
                Position = new CameraSpacePoint { X = (float)(this.courtX + x), Y = (float)y, Z = (float)(CourtDepth + z) },
                TrackingState = TrackingState.Tracked
            };

            add(JointType.Head, 0, 0.72, 0);
            add(JointType.Neck, 0, 0.56, 0);
            add(JointType.SpineShoulder, 0, 0.48, 0);
            add(JointType.SpineMid, 0, 0.2, 0);
            add(JointType.SpineBase, 0, -0.1, 0);
            this.AddSide(add, armsOut, -1, JointType.ShoulderRight, JointType.ElbowRight, JointType.WristRight, JointType.HandRight, JointType.HandTipRight,
                         JointType.ThumbRight, JointType.HipRight, JointType.KneeRight, JointType.AnkleRight, JointType.FootRight);
            this.AddSide(add, armsOut, 1, JointType.ShoulderLeft, JointType.ElbowLeft, JointType.WristLeft, JointType.HandLeft, JointType.HandTipLeft,
                         JointType.ThumbLeft, JointType.HipLeft, JointType.KneeLeft, JointType.AnkleLeft, JointType.FootLeft);
            return j;
        }

        private void AddSide(Action<JointType, double, double, double> add, bool armOut, int side, JointType shoulder, JointType elbow, JointType wrist,
                             JointType hand, JointType tip, JointType thumb, JointType hip, JointType knee, JointType ankle, JointType foot)
        {
            const double ShoulderY = 0.44, ShoulderZ = 0.18;
            double[] reach = { 0.28, 0.53, 0.61, 0.69 };
            JointType[] arm = { elbow, wrist, hand, tip };
            add(shoulder, 0, ShoulderY, side * ShoulderZ);
            for (int i = 0; i < arm.Length; i++)
                add(arm[i], 0, armOut ? ShoulderY : ShoulderY - reach[i], side * (armOut ? ShoulderZ + reach[i] : ShoulderZ + 0.04));
            add(thumb, -0.04, armOut ? ShoulderY : ShoulderY - reach[2], side * (armOut ? ShoulderZ + reach[2] : ShoulderZ + 0.04));
            add(hip, 0, -0.12, side * 0.1);
            add(knee, -0.02, -0.5, side * 0.1);
            add(ankle, 0, -0.9, side * 0.1);
            add(foot, -0.12, -0.94, side * 0.1);
        }
    }
}
