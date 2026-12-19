// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Test aid: a simulated person, who becomes player 1 (on the left side) or player 2 (on the
// right side). Player 1 is the mirror image of player 2: what is said about the right hand of
// player 2 below applies to the left hand of player 1.
//
// F1 (player 1) and F2 (player 2) switch between
//   Off   - no simulation
//   Bot   - the simulated player acts on its own: raises its outer arm to become player 2 (the right
//           one in the mirror image of the sensor, as the instructions on the screen say),
//           reaches for a floating logo,
//           drags it into its area, "reads" the info, then either chooses the team
//           (dropping the logo on the zone or resting it there) or puts it back,
//           and now and then changes its mind after choosing. Closed-hand drags
//           contain occasional short Unknown drop-outs like the real sensor.
//           It walks like Charlie Chaplin.
//   Mouse - the mouse is the right hand of the simulated player; left button = fist.
//           Hold the mouse above the head for a moment to become player 2.
//           Only one of the two can be moved with the mouse at a time.
// While the court is calibrated (phase 2), the bot stands on its side with its arms stretched
// out; with the mouse, the mouse moves the whole body sideways, moving it up raises the arms
// sideways (from hanging down to straight up), moving it down lowers them, and the left button
// stretches them out at once. In the game (phase 3), the bot goes for the ball with the hand on whose side it
// comes, not perfectly; where its arm is too short, it steps aside or bends its knees;
// with the mouse, the mouse is the right hand in the player's end of the box: left/right moves
// it across, as seen on the screen, up/down changes its height.
// The simulated person is fed into the same pipeline as a tracked body (player
// assignment, grabbing, drawing), with its own TrackingId and wire frame color.
//------------------------------------------------------------------------------

namespace HaveOne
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

        private const ulong FirstId = 0x5133000000000001;

        /// <summary>
        /// Wire frame color of the simulated body; not one of the real body colors, so the two
        /// players still differ when the other one is a real person. If both are simulated, the
        /// team selection gives the second one another color.
        /// </summary>
        public static readonly Color BodyColor = Color.FromRgb(255, 165, 155);   // light red, unlike the red of the own place in Floorplan

        private enum Step { Rest, Reach, Carry, Read, ToZone, HoldOnZone, PutBack, Chosen }

        private const double ReachSpeed = 170;    // hand speed, units per second
        private const double CarrySpeed = 110;
        private const double DropOutChance = 0.03;  // per closed frame

        // --- standing on the court, camera space (meters) ---
        private const double CourtPlace = 1.0;
        private const double CourtDepth = 2.4;
        private const double KneeY = -0.5;
        private const double CourtWalkSpeed = 1.5;   // meters per second
        private const double CourtHandSpeed = 1.3;   // of the bot, meters per second
        private const double CourtAimError = 0.32;   // largest error of the bot, meters in each direction
        private const double DepthFocalLength = 365; // of the depth camera, pixels
        private const double UpperArm = 0.28;        // meters, as in StandingJoints
        private const double Forearm = 0.25;
        private const double Palm = 0.08;            // wrist to the middle of the hand, and from there to the finger tips
        private const double ArmReach = UpperArm + Forearm + Palm - 0.005;
        private const double HandsAhead = 0.2;       // in front of the body

        private readonly double width;
        private readonly double height;
        private readonly int slot;      // player to become
        private readonly int side;      // -1 = left, 1 = right
        private readonly Random random;

        private Step step = Step.Rest;
        private HabitatAssembly target;
        private Point goal;
        private long untilMs;
        private int dropOutFrames;

        private Point mouse;
        private bool mouseDown;
        private bool mouseInside;
        private double armAngle;                     // during the calibration with the mouse: 0 = arms down, pi/2 = out, pi = up
        private double armMouseY;                    // mouse height at the last calibration frame
        private bool calibrating;                    // CourtJoints was called for the calibration in this frame
        private bool wasCalibrating;                 // and in the previous one
        private double courtX;
        private double courtRaise;                   // up or down to the level of the real player, meters
        private readonly Point3D[] courtHands = new Point3D[2];   // 0 = playing hand, 1 = the other one
        private int activeHand;                      // that goes for the ball
        private double stepAside;                    // on the court, across, meters
        private double kneeBend;                     // on the court, how much lower the body is, meters
        private double feetAside;                    // the feet follow the body
        private double crouch;                       // in the team selection, how much lower the body is, units
        private bool goingHome;                      // in the team selection: the hand moves with the body, not the other way round
        private double walkPhase;                    // two steps are 2 pi
        private double walkSwing;                    // 0 = standing to 1 = walking
        private int walkDirection = 1;
        private double armRaise;                     // of the bot, the outer arm to become a player: 0 = hanging down, 1 = up
        private long armLowerMs;                     // when the bot lowers it for another try
        private long armRestMs;                      // until when it stays down then
        private bool inGame;
        private bool ballComing;
        private Vector3D aimError;

        /// <param name="player">player to become, 0 or 1</param>
        public SimulatedPlayer(int player, double width, double height)
        {
            this.slot = player;
            this.side = player == 0 ? -1 : 1;
            this.random = new Random(Environment.TickCount + player);   // two bots should not act alike
            this.width = width;
            this.height = height;
            this.courtX = this.side * CourtPlace;
            this.BodyX = this.AreaMiddle;
            this.Hand = this.RestPosition();
        }

        public SimMode Mode { get; private set; }

        /// <summary>
        /// TrackingId of the simulated body (real ids come from the sensor and never look like this)
        /// </summary>
        public ulong Id
        {
            get { return FirstId + (ulong)this.slot; }
        }

        /// <summary>
        /// The hand the simulated person plays with: the one towards the middle of the screen
        /// </summary>
        public JointType HandJoint
        {
            get { return this.Own(JointType.HandRight); }
        }

        /// <summary>
        /// Middle of the player's area, depth space
        /// </summary>
        private double AreaMiddle
        {
            get { return this.width * (0.5 + this.side * 0.33); }
        }

        /// <summary>
        /// Position of the playing hand in depth space
        /// </summary>
        public Point Hand { get; private set; }

        public HandState HandState { get; private set; }

        public TrackingConfidence Confidence { get; private set; }

        /// <summary>
        /// Horizontal position of the body (spine) in depth space
        /// </summary>
        public double BodyX { get; private set; }

        /// <summary>
        /// Whether the bot holds up its arm to become a player
        /// </summary>
        public bool IsArmRaised
        {
            get { return this.Mode == SimMode.Bot && this.armRaise > 0.8; }
        }

        public bool Active
        {
            get { return this.Mode != SimMode.Off; }
        }

        /// <param name="mouseFree">false if the mouse already moves the other simulated player</param>
        public void CycleMode(bool mouseFree)
        {
            this.Mode = this.Mode == SimMode.Off ? SimMode.Bot : this.Mode == SimMode.Bot && mouseFree ? SimMode.Mouse : SimMode.Off;
            this.step = Step.Rest;
            this.target = null;
            this.untilMs = 0;
            this.armRaise = 0;
            this.armLowerMs = this.armRestMs = 0;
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
            this.wasCalibrating = this.calibrating;
            this.calibrating = false;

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

            this.FollowHand(dt);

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

        // --- proportions in the team selection, units (about 158 per meter) ---
        private const double ShoulderHeight = 132;     // from the top of the picture
        private const double ShoulderAside = 22;       // from the spine
        private const double UpperArmUnits = 44;
        private const double ForearmUnits = 47;        // to the middle of the hand
        private const double ReachUnits = UpperArmUnits + ForearmUnits - 2;
        private const double MaxCrouch = 70;

        /// <summary>
        /// Moves the body so that the hand is within reach: it walks, and it bends the knees for something low
        /// </summary>
        private void FollowHand(double dt)
        {
            const double BodySpeed = 230;   // units per second
            double low = Math.Max(0, Math.Min(MaxCrouch, this.Hand.Y - ShoulderHeight - ReachUnits + 4));
            this.crouch += (low - this.crouch) * Math.Min(1, dt * 8);

            double up = this.Hand.Y - ShoulderHeight - this.crouch;
            double aside = Math.Max(8, Math.Min(52, Math.Sqrt(Math.Max(0, ReachUnits * ReachUnits - up * up)) - 4));
            double goal = this.goingHome && this.Mode == SimMode.Bot ? this.AreaMiddle : this.Hand.X + this.side * (aside + ShoulderAside);
            goal = Math.Max(25, Math.Min(this.width - 25, goal));
            double most = BodySpeed * dt;
            double move = Math.Max(-most, Math.Min(most, (goal - this.BodyX) * Math.Min(1, dt * 7)));
            this.BodyX += move;
            this.Walk(move, dt);

            // the arm does not get longer: the hand of the bot waits for the body (the mouse cannot)
            if (this.Mode == SimMode.Bot)
            {
                var shoulder = new Point(this.BodyX - this.side * ShoulderAside, ShoulderHeight + this.crouch);
                Vector arm = this.Hand - shoulder;
                if (arm.Length > ReachUnits)
                    this.Hand = shoulder + arm / arm.Length * ReachUnits;

                // not through the shoulder, but around it on the outside: otherwise the arm would turn over in an instant
                const double Around = 36;
                if (arm.Length < Around)
                    this.Hand = new Point(shoulder.X - this.side * Math.Sqrt(Around * Around - arm.Y * arm.Y), this.Hand.Y);
            }
        }

        /// <summary>
        /// Position of an elbow or a knee between two joints, for limbs of fixed length
        /// </summary>
        /// <param name="towards">direction to which it bends</param>
        private static Point3D Bend(Point3D from, Point3D to, double upper, double lower, Vector3D towards)
        {
            Vector3D line = to - from;
            double distance = Math.Max(0.001, line.Length);
            line /= distance;

            // slightly too far or too near: adapt instead of tearing off
            double scale = Math.Max(1, distance / (upper + lower));
            upper *= scale;
            lower *= scale;
            distance = Math.Max(distance, Math.Abs(upper - lower) + 0.001);

            double along = (upper * upper - lower * lower + distance * distance) / (2 * distance);
            double aside = Math.Sqrt(Math.Max(0, upper * upper - along * along));
            Vector3D direction = towards - line * Vector3D.DotProduct(towards, line);
            if (direction.Length < 0.001)
                return from + line * along;
            direction.Normalize();
            return from + line * along + direction * aside;
        }

        /// <summary>
        /// Moves the legs along with the body, for Joints()
        /// </summary>
        private void Walk(double move, double dt)
        {
            const double StepLength = 13, WalkingSpeed = 12;   // units and units per second
            if (dt <= 0)
                return;

            double speed = Math.Abs(move) / dt;
            double swing = Math.Min(1, speed / WalkingSpeed);
            this.walkSwing += (swing - this.walkSwing) * Math.Min(1, dt * 8);
            this.walkPhase += Math.Min(Math.Abs(move) / StepLength * Math.PI, dt * 16);   // not faster than 5 steps per second
            if (speed > 2)
                this.walkDirection = move > 0 ? 1 : -1;
        }

        /// <summary>
        /// The walk of Charlie Chaplin, seen from the front: feet turned outwards, the body waddles
        /// from one leg to the other, the free leg swings out sideways with the toes up
        /// </summary>
        /// <param name="j">standing figure, put together as player 2</param>
        private void Waddle(Dictionary<JointType, Point> j)
        {
            // bent knees first: everything above them is lower
            foreach (JointType type in new List<JointType>(j.Keys))
            {
                if (type != JointType.AnkleLeft && type != JointType.AnkleRight && type != JointType.FootLeft && type != JointType.FootRight)
                    j[type] += new Vector(0, this.crouch);
            }

            double wave = Math.Sin(this.walkPhase) * this.walkSwing;
            double stride = Math.Cos(this.walkPhase) * this.walkSwing * 9 * this.walkDirection * this.side;
            for (int leg = -1; leg <= 1; leg += 2)   // -1 = right leg, on the left of the picture
            {
                JointType knee = leg < 0 ? JointType.KneeRight : JointType.KneeLeft, ankle = leg < 0 ? JointType.AnkleRight : JointType.AnkleLeft,
                          foot = leg < 0 ? JointType.FootRight : JointType.FootLeft;
                double lift = Math.Max(0, -leg * wave);
                Point a = j[ankle] + new Vector(leg * (3 + 10 * lift) - leg * stride, -16 * lift);
                j[ankle] = a;

                // the knees point outwards like the feet
                Point hip = j[leg < 0 ? JointType.HipRight : JointType.HipLeft];
                Point3D bent = Bend(new Point3D(hip.X, hip.Y, 0), new Point3D(a.X, a.Y, 0), 64, 61, new Vector3D(leg, 0, 0));
                j[knee] = new Point(bent.X, bent.Y);
                j[foot] = a + new Vector(leg * 17, 5 - 14 * lift);
            }

            // the upper part leans over the leg that stands
            var lean = new RotateTransform(7 * wave, j[JointType.SpineBase].X, j[JointType.SpineBase].Y);
            foreach (JointType type in new[] { JointType.Head, JointType.Neck, JointType.SpineShoulder, JointType.SpineMid, JointType.ShoulderLeft, JointType.ShoulderRight,
                                               JointType.ElbowLeft, JointType.WristLeft, JointType.HandLeft, JointType.HandTipLeft, JointType.ThumbLeft })
                j[type] = lean.Transform(j[type]);
        }

        // ---------------------------------------------------------------------
        // bot
        // ---------------------------------------------------------------------

        private void UpdateBot(long nowMs, double dt, TeamSelectionPhase phase)
        {
            int me = phase.PlayerOf(this.Id);
            this.goingHome = !phase.IsSelecting || me < 0 || this.step == Step.Rest || this.step == Step.Chosen;

            if (!phase.IsSelecting || me < 0)
            {
                // both have chosen: rest with open hand; not a player yet: raise the arm
                this.HandState = HandState.Open;
                // real people who are asked to join go first
                bool join = me < 0 && phase.IsFree(this.slot) && phase.MaySimulatedJoin(nowMs);
                bool handDown = this.MoveHand(this.RestPosition(), ReachSpeed, dt) < 2;
                this.RaiseArm(join && handDown, nowMs, dt);
                this.step = phase.SelectionOf(Math.Max(0, me)) != null && me >= 0 ? Step.Chosen : Step.Rest;
                return;
            }

            this.RaiseArm(false, nowMs, dt);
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
                            this.goal = new Point(this.AreaMiddle + (this.random.NextDouble() - 0.5) * 30,
                                                  this.height * (0.42 + this.random.NextDouble() * 0.2));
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
                        this.goal = new Point(this.width / 2, this.height * (0.2 + this.random.NextDouble() * 0.4));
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
        /// Raises or lowers the outer arm. A raised arm only counts if it was down before, so if
        /// nothing happens, it is lowered for a moment and raised again.
        /// </summary>
        private void RaiseArm(bool up, long nowMs, double dt)
        {
            const double Seconds = 0.7;      // from hanging down to up
            const long TryMs = 2500, RestMs = 1200;
            if (!up)
                this.armLowerMs = this.armRestMs = 0;
            else if (this.armLowerMs == 0)
                this.armLowerMs = nowMs + TryMs;
            else if (nowMs >= this.armLowerMs)
            {
                this.armRestMs = nowMs + RestMs;
                this.armLowerMs = this.armRestMs + TryMs;
            }

            double change = dt / Seconds;
            this.armRaise = Math.Max(0, Math.Min(1, this.armRaise + (up && nowMs >= this.armRestMs ? change : -change)));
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
            return this.target != null && this.target.GrabbedBy != null && this.target.GrabbedBy.TrackingId == this.Id;
        }

        private HabitatAssembly PickFloatingLogo(TeamSelectionPhase phase)
        {
            var free = new List<HabitatAssembly>();
            foreach (var a in phase.Assemblies)
            {
                if (a.GrabbedBy == null && !a.IsSelected && a.Center.X > this.width / 3 && a.Center.X < this.width * 2 / 3
                    && a.Center.Y > ShoulderHeight - ReachUnits + 20 && a.Center.Y < ShoulderHeight + ReachUnits + MaxCrouch - 20)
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
            return new Point(this.BodyX - this.side * (ShoulderAside + 6), ShoulderHeight + ReachUnits - 6);
        }

        // ---------------------------------------------------------------------
        // skeleton
        // ---------------------------------------------------------------------

        /// <summary>
        /// The joint of player 2 that corresponds to one of the mirror-inverted player 1: left
        /// and right are exchanged; for player 2 the joint itself
        /// </summary>
        private JointType Own(JointType type)
        {
            if (this.side > 0)
                return type;
            string name = type.ToString();
            string other = name.EndsWith("Right") ? name.Replace("Right", "Left") : name.Replace("Left", "Right");
            return (JointType)Enum.Parse(typeof(JointType), other);
        }

        /// <summary>
        /// A simple standing figure facing the sensor; its hand towards the middle of the image
        /// is the simulated hand
        /// </summary>
        public Dictionary<JointType, Point> Joints()
        {
            // put together as player 2, then mirrored for player 1
            Func<Point, Point> mirror = p => this.side > 0 ? p : new Point(this.width - p.X, p.Y);
            double x = mirror(new Point(this.BodyX, 0)).X;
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

            // the bot raises its outer arm sideways to become a player
            if (this.Mode == SimMode.Bot && this.armRaise > 0)
            {
                double angle = 0.12 + this.armRaise * 2.85;   // from hanging down
                var along = new Vector(Math.Sin(angle), Math.Cos(angle));
                var across = new Vector(along.Y, -along.X);
                Point shoulder = j[JointType.ShoulderLeft];
                j[JointType.ElbowLeft] = shoulder + along * UpperArmUnits + across * 3;
                j[JointType.WristLeft] = shoulder + along * 79;
                j[JointType.HandLeft] = shoulder + along * 89;
                j[JointType.HandTipLeft] = shoulder + along * 100;
                j[JointType.ThumbLeft] = shoulder + along * 91 - across * 6;
            }

            this.Waddle(j);

            // Right arm from the shoulder to the simulated hand. The elbow is always on the same side of the line
            // between them, so it never jumps: below a hand stretched out, outside a raised one, at the waist for a low one.
            Point s = j[JointType.ShoulderRight], h = mirror(this.Hand);
            Point3D elbow = Bend(new Point3D(s.X, s.Y, 0), new Point3D(h.X, h.Y, 0), UpperArmUnits, ForearmUnits, new Vector3D(h.Y - s.Y, s.X - h.X, 0));
            j[JointType.ElbowRight] = new Point(elbow.X, elbow.Y);
            Vector dir = h - j[JointType.ElbowRight];
            dir /= Math.Max(1, dir.Length);
            var normal = new Vector(-dir.Y, dir.X);
            j[JointType.WristRight] = h - dir * 10;
            j[JointType.HandRight] = h;
            j[JointType.HandTipRight] = h + dir * 9;
            j[JointType.ThumbRight] = h + normal * 5;

            var own = new Dictionary<JointType, Point>();
            foreach (var entry in j)
                own[this.Own(entry.Key)] = mirror(entry.Value);
            return own;
        }

        /// <summary>
        /// The simulated person on the court, in camera space: standing sideways to the sensor and
        /// facing the opponent on the other side, so one arm points towards the sensor, the other away
        /// </summary>
        /// <param name="game">the running game, null during the calibration</param>
        /// <param name="player">player slot of the simulated person</param>
        public Dictionary<JointType, Joint> CourtJoints(double dt, PongPhase game, int player)
        {
            dt = Math.Max(0, Math.Min(0.1, dt));
            if (game != null && player >= 0)
            {
                Dictionary<JointType, Joint> joints = this.StandingJoints(0);
                this.MoveCourtHands(dt, game, player, joints);
                return joints;
            }

            this.inGame = false;
            double goal = this.Mode == SimMode.Mouse ? (this.mouseInside ? (this.mouse.X - this.width / 2) * CourtDepth / DepthFocalLength : this.courtX)
                                                     : this.side * CourtPlace;
            double way = CourtWalkSpeed * dt;
            this.courtX += Math.Max(-way, Math.Min(way, goal - this.courtX));
            this.MoveArmsWithMouse();
            return this.StandingJoints(this.Mode == SimMode.Bot || this.mouseDown ? Math.PI / 2 : this.armAngle);
        }

        /// <summary>
        /// Mouse movement, in depth space units, that raises the arms from hanging down to stretched out
        /// </summary>
        private const double ArmRaiseUnits = 140;

        /// <summary>
        /// During the calibration with the mouse: moving the mouse up raises the arms, moving it down
        /// lowers them. They hang down when the calibration begins.
        /// </summary>
        private void MoveArmsWithMouse()
        {
            if (!this.wasCalibrating)
                this.armAngle = 0;
            else
                this.armAngle = Math.Max(0, Math.Min(Math.PI, this.armAngle + (this.armMouseY - this.mouse.Y) * Math.PI / 2 / ArmRaiseUnits));

            this.armMouseY = this.mouse.Y;
            this.calibrating = true;
        }

        /// <summary>
        /// Puts the simulated person on the same level as the real player, whose height in
        /// camera space depends on how the sensor is set up
        /// </summary>
        /// <param name="kneeLevel">height of the real player's knees in camera space, along up</param>
        public void StandOnLevel(double kneeLevel, Vector3D up, double dt)
        {
            const double MaxRaise = 0.5, Rate = 3;
            double y = (kneeLevel - up.X * this.courtX - up.Z * CourtDepth) / up.Y;
            double raise = Math.Max(-MaxRaise, Math.Min(MaxRaise, y - KneeY));
            this.courtRaise += (raise - this.courtRaise) * Math.Max(0, Math.Min(1, dt * Rate));
        }

        /// <summary>
        /// Moves the hands for the game and puts them into the joints
        /// </summary>
        private void MoveCourtHands(double dt, PongPhase game, int player, Dictionary<JointType, Joint> joints)
        {
            JointType[] hands = { JointType.HandRight, JointType.HandLeft };
            if (!this.inGame)
            {
                for (int h = 0; h < 2; h++)
                    this.courtHands[h] = PositionOf(joints[this.Own(hands[h])]);
                this.inGame = true;
                this.ballComing = false;
                this.stepAside = this.kneeBend = this.feetAside = 0;
            }

            // The hands are a little in front of the body, towards the opponent
            var ahead = new Vector3D(-this.side * HandsAhead, 0, 0);
            if (this.Mode == SimMode.Mouse)
            {
                // the other hand just hangs down
                if (this.mouseInside)
                    this.courtHands[0] = game.PointInEnd(player, this.MouseAcross(game, player, this.mouse.X / this.width), 1 - this.mouse.Y / this.height) + ahead;
                this.MoveBody(dt, joints, 0, this.courtHands[0], true);
                this.PutArm(joints, 0);
                return;
            }

            const double RestAside = 0.28;     // hands waiting for the ball, from the middle of the body
            const double ChangeHands = 0.08;   // the ball has to be this far on the other side

            bool coming;
            Point3D goal = game.GoalFor(player, out coming);
            if (coming)
            {
                // the playing hand is on the side of the sensor
                double aside = goal.Z - CourtDepth;
                if (!this.ballComing)
                {
                    this.aimError = new Vector3D(0, (this.random.NextDouble() * 2 - 1) * CourtAimError, (this.random.NextDouble() * 2 - 1) * CourtAimError);
                    this.activeHand = aside < 0 ? 0 : 1;
                }
                else if (Math.Abs(aside) > ChangeHands)
                {
                    this.activeHand = aside < 0 ? 0 : 1;   // it has bounced off a wall
                }
            }

            this.ballComing = coming;
            goal += this.aimError + ahead;
            this.MoveBody(dt, joints, this.activeHand, goal, coming);

            // waiting hands: relaxed, a bit lower and further ahead
            Point3D middle = game.PointInEnd(player, 0.5, 0.5) + ahead * 1.7 + new Vector3D(0, -0.12 - this.kneeBend, this.stepAside);
            for (int h = 0; h < 2; h++)
            {
                Point3D to = coming && h == this.activeHand ? goal : middle + new Vector3D(0, 0, h == 0 ? -RestAside : RestAside);
                Vector3D way = to - this.courtHands[h];
                double step = CourtHandSpeed * dt;
                this.courtHands[h] += way.Length <= step ? way : way / way.Length * step;
                this.PutArm(joints, h);
            }
        }

        /// <summary>
        /// Steps aside and bends the knees as far as necessary for a hand to reach a point, and back
        /// </summary>
        /// <param name="joints">standing figure, is changed</param>
        private void MoveBody(double dt, Dictionary<JointType, Joint> joints, int hand, Point3D target, bool needed)
        {
            const double ComfortableReach = 0.92 * ArmReach;
            const double MaxAside = 0.55, MaxBend = 0.42, Speed = 1.4;   // meters (per second)

            double aside = 0, bend = 0;
            if (needed)
            {
                Vector3D arm = target - PositionOf(joints[this.Own(hand == 0 ? JointType.ShoulderRight : JointType.ShoulderLeft)]);
                bend = Math.Max(0, Math.Min(MaxBend, -arm.Y - 0.75 * ArmReach));
                double up = arm.Y + bend;
                double across = Math.Sqrt(Math.Max(0.01, ComfortableReach * ComfortableReach - up * up - arm.X * arm.X));
                aside = Math.Max(-MaxAside, Math.Min(MaxAside, Math.Sign(arm.Z) * Math.Max(0, Math.Abs(arm.Z) - across)));
            }

            double most = Speed * dt;
            this.stepAside += Math.Max(-most, Math.Min(most, aside - this.stepAside));
            this.kneeBend += Math.Max(-most, Math.Min(most, bend - this.kneeBend));
            double behind = this.stepAside - this.feetAside;
            this.feetAside += Math.Max(-most, Math.Min(most, behind * Math.Min(1, dt * 8)));
            double lift = Math.Min(0.06, Math.Abs(behind) * 0.4);   // the foot on the side to which it steps

            var body = new Vector3D(0, -this.kneeBend, this.stepAside);
            foreach (JointType type in new List<JointType>(joints.Keys))
            {
                bool isFoot = type == JointType.AnkleLeft || type == JointType.AnkleRight || type == JointType.FootLeft || type == JointType.FootRight;
                Point3D p = PositionOf(joints[type]);
                if (!isFoot)
                {
                    this.Put(joints, type, p + body);
                    continue;
                }

                bool leading = (p.Z - CourtDepth) * behind > 0;
                this.Put(joints, type, p + new Vector3D(0, leading ? lift : 0, this.feetAside));
            }

            // the knees bend towards the opponent
            var ahead = new Vector3D(-this.side, 0, 0);
            this.Put(joints, JointType.KneeLeft, Bend(PositionOf(joints[JointType.HipLeft]), PositionOf(joints[JointType.AnkleLeft]), 0.39, 0.4, ahead));
            this.Put(joints, JointType.KneeRight, Bend(PositionOf(joints[JointType.HipRight]), PositionOf(joints[JointType.AnkleRight]), 0.39, 0.4, ahead));
        }

        private void Put(Dictionary<JointType, Joint> joints, JointType type, Point3D p)
        {
            joints[type] = new Joint
            {
                JointType = type,
                Position = new CameraSpacePoint { X = (float)p.X, Y = (float)p.Y, Z = (float)p.Z },
                TrackingState = TrackingState.Tracked
            };
        }

        private static Point3D PositionOf(Joint joint)
        {
            return new Point3D(joint.Position.X, joint.Position.Y, joint.Position.Z);
        }

        /// <summary>
        /// Puts an arm into the joints: the hand where it should be, but not further than the arm
        /// reaches, the elbow bent down, backwards and a little outwards
        /// </summary>
        /// <param name="h">0 = playing hand, 1 = the other one</param>
        private void PutArm(Dictionary<JointType, Joint> joints, int h)
        {
            Point3D shoulder = PositionOf(joints[this.Own(h == 0 ? JointType.ShoulderRight : JointType.ShoulderLeft)]);
            Vector3D arm = this.courtHands[h] - shoulder;
            if (arm.Length > ArmReach)
                this.courtHands[h] = shoulder + arm / arm.Length * ArmReach;

            Point3D hand = this.courtHands[h];
            Point3D elbow = Bend(shoulder, hand, UpperArm, Forearm + Palm, new Vector3D(this.side * 0.4, -1, h == 0 ? -0.35 : 0.35));
            Vector3D direction = hand - elbow;
            direction.Normalize();
            this.Put(joints, this.Own(h == 0 ? JointType.ElbowRight : JointType.ElbowLeft), elbow);
            this.Put(joints, this.Own(h == 0 ? JointType.WristRight : JointType.WristLeft), hand - direction * Palm);
            this.Put(joints, this.Own(h == 0 ? JointType.HandRight : JointType.HandLeft), hand);
            this.Put(joints, this.Own(h == 0 ? JointType.HandTipRight : JointType.HandTipLeft), hand + direction * Palm);
            this.Put(joints, this.Own(h == 0 ? JointType.ThumbRight : JointType.ThumbLeft), hand + direction * 0.02 + new Vector3D(0, 0.05, 0));
        }

        /// <summary>
        /// Mouse position (0 = left to 1 = right) as a position across the court, so that the
        /// hand moves to the left and right on the screen with the mouse: the wall nearer to the
        /// sensor is at the back of the picture, which is left for player 2 and right for player 1
        /// </summary>
        private double MouseAcross(PongPhase game, int player, double x)
        {
            bool nearFirst = game.PointInEnd(player, 0, 0).Z < game.PointInEnd(player, 1, 0).Z;
            return nearFirst == this.side > 0 ? x : 1 - x;
        }

        /// <param name="armAngle">of both arms, raised sideways: 0 = hanging down, pi/2 = stretched out, pi = straight up</param>
        private Dictionary<JointType, Joint> StandingJoints(double armAngle)
        {
            var j = new Dictionary<JointType, Joint>();
            Action<JointType, double, double, double> add = (type, x, y, z) => j[this.Own(type)] = new Joint
            {
                JointType = this.Own(type),
                Position = new CameraSpacePoint { X = (float)(this.courtX + this.side * x), Y = (float)(this.courtRaise + y), Z = (float)(CourtDepth + z) },
                TrackingState = TrackingState.Tracked
            };

            add(JointType.Head, 0, 0.72, 0);
            add(JointType.Neck, 0, 0.56, 0);
            add(JointType.SpineShoulder, 0, 0.48, 0);
            add(JointType.SpineMid, 0, 0.2, 0);
            add(JointType.SpineBase, 0, -0.1, 0);
            this.AddSide(add, armAngle, -1, JointType.ShoulderRight, JointType.ElbowRight, JointType.WristRight, JointType.HandRight, JointType.HandTipRight,
                         JointType.ThumbRight, JointType.HipRight, JointType.KneeRight, JointType.AnkleRight, JointType.FootRight);
            this.AddSide(add, armAngle, 1, JointType.ShoulderLeft, JointType.ElbowLeft, JointType.WristLeft, JointType.HandLeft, JointType.HandTipLeft,
                         JointType.ThumbLeft, JointType.HipLeft, JointType.KneeLeft, JointType.AnkleLeft, JointType.FootLeft);
            return j;
        }

        private void AddSide(Action<JointType, double, double, double> add, double armAngle, int side, JointType shoulder, JointType elbow, JointType wrist,
                             JointType hand, JointType tip, JointType thumb, JointType hip, JointType knee, JointType ankle, JointType foot)
        {
            const double ShoulderY = 0.44, ShoulderZ = 0.18;
            double[] reach = { 0.28, 0.53, 0.61, 0.69 };
            JointType[] arm = { elbow, wrist, hand, tip };
            add(shoulder, 0, ShoulderY, side * ShoulderZ);
            double down = Math.Cos(armAngle), aside = Math.Sin(armAngle);
            const double Hanging = 0.04;    // a hanging arm is a bit away from the body
            for (int i = 0; i < arm.Length; i++)
                add(arm[i], 0, ShoulderY - reach[i] * down, side * (ShoulderZ + Hanging * Math.Max(0, down) + reach[i] * aside));
            add(thumb, -0.04, ShoulderY - reach[2] * down, side * (ShoulderZ + Hanging * Math.Max(0, down) + reach[2] * aside));
            add(hip, 0, -0.12, side * 0.1);
            add(knee, -0.02, KneeY, side * 0.1);
            add(ankle, 0, -0.9, side * 0.1);
            add(foot, -0.12, -0.94, side * 0.1);
        }
    }
}
