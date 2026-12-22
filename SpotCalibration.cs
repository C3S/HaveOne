// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Calibration of the moving head (F12 starts and ends it): somebody walks over the playing field
// and brings the spot to their own feet in several places. From these points follows where the lamp
// is and how it is turned (see SpotModel). The game rests meanwhile.
//
// The arms move the motors directly, the longer the faster, so a short gesture is a small step:
//   - right arm up: the head goes up;   left arm up: the head goes down
//   - right arm out to the side: turns to the right;   left arm: to the left
//   - both arms up: the spot is on the feet, the point is stored, and the light turns green.
//   - arms crossed to an X in front of the chest, hands up: all points are removed, and the light turns
//     red; the spot stays where it is. Folded arms do not count, as people stand like that.
// Which way the motors have to run for that depends on whether the lamp stands or hangs (key H).
// From the fourth point on, the spot follows the feet on its own and only has to be corrected.
//
// The arrow keys do the same as the arms. Backspace removes the last point, Delete starts from
// scratch with the motors in the middle.
//
// Every point is saved at once (see SpotSettings), so the next calibration goes on with the points of
// the last one. When the lamp or the sensor has been moved, they have to be removed first.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Media3D;
    using Microsoft.Kinect;

    internal sealed class SpotCalibration
    {
        private const int PointsNeeded = 4;
        private const int PointsWanted = 6;
        private const double LargestError = 0.25;       // meters on the floor (root mean square): something is wrong
        private const double SamePlace = 0.3;           // meters: a new point replaces an old one

        private const double Brightness = 0.6;
        private const int Gobo = 1;                     // its shape is easier to place than the plain spot
        private const double StoreSeconds = 1;          // both arms up this long
        private const double GreenSeconds = 0.8;        // answer that a point was stored
        private const double CrossSeconds = 2;          // arms crossed this long
        private const double CrossedBy = 0.08;          // meters: how far the wrists are on the wrong side of each other
        private const double ForearmRise = 0.45;        // of the crossed arms, as a part of the forearm: hardly any for folded arms
        private const double SideReach = 0.6;           // of the hand along the floor, as a part of the length of the arm
        private const double SideRise = 0.6;            // at most this far up or down, as a part of the length of the arm

        // --- motors, degrees (per second) ---
        private const double ArmDelay = 0.25;           // seconds an arm has to be held before the spot moves
        private const double SlowSpeed = 4;             // at first, for the last bit of the way
        private const double FastSpeed = 60;
        private const double FasterSeconds = 1.2;       // until it is that fast

        private const double FollowRate = 5;            // 1/s

        private enum Arm { Down, Side, Up, Other }

        private readonly SpotSettings settings;
        private readonly List<SpotPoint> points = new List<SpotPoint>();    // positions at the ankles, see OnFloor
        private SpotModel model;
        private Vector3D up = new Vector3D(0, 1, 0);
        private double level = -1;
        private bool levelKnown;

        private PanTilt motors = new PanTilt(0.5, 0.5);
        private int keyRight, keyUp;            // -1, 0 or 1
        private int right, higher;              // what the arms or keys want now, the same
        private double movingSeconds;           // in this direction

        // whoever calibrates
        private ulong person;
        private Point3D feet;
        private bool feetSeen;
        private Vector correction;              // of the motors (pan, tilt), once the spot follows the feet
        private bool armed;                     // the arms have been down since the last point was stored

        private double heldSeconds;             // both arms up
        private Vector3D heldSum;               // of the feet meanwhile
        private int heldFrames;
        private double greenSeconds;
        private double crossedSeconds;
        private double redSeconds;              // answer that the points were removed

        private double error, largestError;

        public SpotCalibration(SpotSettings settings)
        {
            this.settings = settings;
        }

        public bool IsRunning { get; private set; }

        private Floor Floor
        {
            get { return new Floor(this.up, this.level); }
        }

        // ---------------------------------------------------------------------
        // start, end and keys
        // ---------------------------------------------------------------------

        /// <param name="motors">where the lamp is</param>
        public void Start(PanTilt motors)
        {
            this.IsRunning = true;
            this.Clear();
            if (this.settings.Points.Count > 0)
            {
                this.points.AddRange(this.settings.Points);
                this.up = this.settings.PointsUp;
                this.Fit();
            }

            if (this.settings.Model == null)
                return;

            // begin where the spot should be in the field; the lamp may have been moved a bit
            this.motors = this.settings.Model.MotorsFor(this.settings.Floor.At(0, 2.5), motors) ?? this.motors;
        }

        private void Clear()
        {
            this.points.Clear();
            this.model = null;
            this.motors = new PanTilt(0.5, 0.5);
            this.levelKnown = false;
            this.person = 0;
            this.keyRight = this.keyUp = this.right = this.higher = 0;
            this.crossedSeconds = this.redSeconds = 0;
            this.movingSeconds = this.greenSeconds = this.error = this.largestError = 0;
            this.armed = false;
            this.correction = new Vector();
            this.Rest();
        }

        /// <summary>
        /// Begins again as if the lamp had never been calibrated
        /// </summary>
        public void StartFromScratch()
        {
            this.Clear();
            this.SavePoints();
        }

        public void RemoveLastPoint()
        {
            if (this.points.Count == 0)
                return;
            this.points.RemoveAt(this.points.Count - 1);
            this.Fit();
            this.SavePoints();
        }

        private void SavePoints()
        {
            this.settings.SavePoints(this.points, this.up);
        }

        /// <summary>
        /// Standing or hanging: up and down, right and left change places
        /// </summary>
        public void ToggleMount()
        {
            this.settings.Standing = !this.settings.Standing;
            this.Fit();
            this.SavePoints();   // and with them how the lamp is mounted
        }

        /// <param name="right">-1, 0 or 1</param>
        /// <param name="up">-1, 0 or 1</param>
        public void SetKeys(int right, int up)
        {
            this.keyRight = right;
            this.keyUp = up;
        }

        /// <summary>
        /// Ends the calibration and saves it if it is good enough
        /// </summary>
        /// <returns>what came out of it</returns>
        public string Finish()
        {
            this.IsRunning = false;
            if (this.points.Count < PointsNeeded)
            {
                return Lang.Pair("Spot nicht neu eingemessen: weniger als " + PointsNeeded + " Punkte",
                                 "Spot not calibrated: less than " + PointsNeeded + " points");
            }

            if (this.error > LargestError)
            {
                return Lang.Pair("Spot nicht neu eingemessen: Die Punkte passen nicht zusammen",
                                 "Spot not calibrated: the points do not fit together");
            }

            return this.settings.SaveCalibration(this.model, this.Floor)
                ? Lang.Pair("Spot eingemessen und gespeichert", "Spot calibrated and saved")
                : this.settings.Problem;
        }

        // ---------------------------------------------------------------------
        // each frame
        // ---------------------------------------------------------------------

        /// <param name="people">joints of everybody the sensor sees, by TrackingId</param>
        /// <param name="up">see CalibrationPhase.UpFrom</param>
        /// <returns>what the lamp should do</returns>
        public SpotCue Update(double dt, IDictionary<ulong, IReadOnlyDictionary<JointType, Joint>> people, Vector3D up)
        {
            dt = Math.Max(0, Math.Min(0.1, dt));
            this.greenSeconds = Math.Max(0, this.greenSeconds - dt);
            this.redSeconds = Math.Max(0, this.redSeconds - dt);

            IReadOnlyDictionary<JointType, Joint> joints = this.ChoosePerson(people);
            Arm left = Arm.Down, right = Arm.Down;
            if (joints != null)
            {
                if (this.points.Count == 0)
                {
                    // jitters, so take the average as long as no point depends on it
                    this.up += (up - this.up) * 0.05;
                    this.up.Normalize();
                }

                this.feet = SpotDirector.FeetOf(joints, out this.feetSeen);
                if (this.points.Count == 0 && this.feetSeen)
                {
                    double here = Vector3D.DotProduct((Vector3D)this.feet, this.up);
                    this.level = this.levelKnown ? this.level + (here - this.level) * 0.1 : here;
                    this.levelKnown = true;
                }

                left = this.ArmOf(joints, JointType.ShoulderLeft, JointType.ElbowLeft, JointType.WristLeft, JointType.HandLeft);
                right = this.ArmOf(joints, JointType.ShoulderRight, JointType.ElbowRight, JointType.WristRight, JointType.HandRight);
                if (left == Arm.Down && right == Arm.Down)
                    this.armed = true;
            }

            // only one arm, so nothing moves while both are on their way up or down
            int toRight = this.keyRight, upwards = this.keyUp;
            if (this.armed && left == Arm.Down && toRight == 0 && upwards == 0)
            {
                toRight = right == Arm.Side ? 1 : 0;
                upwards = right == Arm.Up ? 1 : 0;
            }
            else if (this.armed && right == Arm.Down && toRight == 0 && upwards == 0)
            {
                toRight = left == Arm.Side ? -1 : 0;
                upwards = left == Arm.Up ? -1 : 0;
            }

            this.movingSeconds = toRight == this.right && upwards == this.higher ? this.movingSeconds + dt : 0;
            this.right = toRight;
            this.higher = upwards;

            // crossed arms hide each other, so the sensor loses them for a moment now and then
            bool crossed = joints != null && this.points.Count > 0 && this.AreCrossed(joints);
            this.crossedSeconds = crossed ? this.crossedSeconds + dt : Math.Max(0, this.crossedSeconds - 2 * dt);
            if (this.crossedSeconds >= CrossSeconds)
                this.RemoveAllPoints();

            if (crossed)
                this.Rest();
            else if (left == Arm.Up && right == Arm.Up)
                this.Hold(dt);
            else
                this.Move(dt, joints != null);

            return new SpotCue
            {
                Name = "calibration",
                Motors = this.motors,
                Wheel = this.redSeconds > 0 ? SpotLight.RedWheel : this.greenSeconds > 0 ? SpotLight.GreenWheel : SpotLight.WhiteWheel,
                Gobo = Gobo,
                Brightness = Brightness
            };
        }

        /// <summary>
        /// Sticks to the same person; at first the one nearest to the sensor
        /// </summary>
        private IReadOnlyDictionary<JointType, Joint> ChoosePerson(IDictionary<ulong, IReadOnlyDictionary<JointType, Joint>> people)
        {
            IReadOnlyDictionary<JointType, Joint> joints;
            if (this.person != 0 && people.TryGetValue(this.person, out joints))
                return joints;

            this.person = 0;
            this.armed = false;
            this.Rest();
            joints = null;
            foreach (var entry in people)
            {
                if (joints == null || entry.Value[JointType.SpineBase].Position.Z < joints[JointType.SpineBase].Position.Z)
                {
                    joints = entry.Value;
                    this.person = entry.Key;
                }
            }

            return joints;
        }

        private Arm ArmOf(IReadOnlyDictionary<JointType, Joint> joints, JointType shoulder, JointType elbow, JointType wrist, JointType hand)
        {
            Func<JointType, Vector3D> at = type => { var p = joints[type].Position; return new Vector3D(p.X, p.Y, p.Z); };
            Func<JointType, bool> seen = type => joints[type].TrackingState == TrackingState.Tracked;

            bool aboveHead = Vector3D.DotProduct(at(hand) - at(JointType.Head), this.up) > 0;
            if (aboveHead && (seen(hand) || seen(wrist) || seen(elbow) && Vector3D.DotProduct(at(elbow) - at(shoulder), this.up) > 0))
                return Arm.Up;

            double length = (at(elbow) - at(shoulder)).Length + (at(wrist) - at(elbow)).Length + (at(hand) - at(wrist)).Length;
            Vector3D arm = (at(hand) - at(shoulder)) / Math.Max(0.1, length);
            double rise = Vector3D.DotProduct(arm, this.up);
            double reach = (arm - this.up * rise).Length;
            if (reach < SideReach)
                return rise < 0 ? Arm.Down : Arm.Other;
            return seen(elbow) && seen(wrist) && Math.Abs(rise) < SideRise ? Arm.Side : Arm.Other;
        }

        /// <summary>
        /// Whether the arms make an X in front of the chest: each wrist on the side of the other one, the forearms up
        /// </summary>
        private bool AreCrossed(IReadOnlyDictionary<JointType, Joint> joints)
        {
            Func<JointType, Vector3D> at = type => { var p = joints[type].Position; return new Vector3D(p.X, p.Y, p.Z); };
            Vector3D toRight = at(JointType.ShoulderRight) - at(JointType.ShoulderLeft);
            toRight.Normalize();
            if (Vector3D.DotProduct(at(JointType.WristLeft) - at(JointType.WristRight), toRight) < CrossedBy)
                return false;
            if (joints[JointType.WristLeft].TrackingState != TrackingState.Tracked && joints[JointType.WristRight].TrackingState != TrackingState.Tracked)
                return false;

            foreach (var arm in new[] { Tuple.Create(JointType.ElbowLeft, JointType.WristLeft), Tuple.Create(JointType.ElbowRight, JointType.WristRight) })
            {
                Vector3D forearm = at(arm.Item2) - at(arm.Item1);
                if (Vector3D.DotProduct(forearm, this.up) < ForearmRise * forearm.Length
                    || Vector3D.DotProduct(at(arm.Item2) - at(JointType.Head), this.up) > 0)
                    return false;
            }

            return true;
        }

        private void RemoveAllPoints()
        {
            this.points.Clear();
            this.Fit();
            this.SavePoints();
            this.correction = new Vector();
            this.crossedSeconds = 0;
            this.redSeconds = GreenSeconds;
            this.armed = false;
        }

        private void Rest()
        {
            this.heldSeconds = 0;
            this.heldSum = new Vector3D();
            this.heldFrames = 0;
        }

        // ---------------------------------------------------------------------
        // arms
        // ---------------------------------------------------------------------

        private bool Follows
        {
            get { return this.points.Count >= PointsNeeded && this.error <= LargestError; }
        }

        /// <summary>
        /// Both arms are up: the spot stays where it is, and after a while the point is stored
        /// </summary>
        private void Hold(double dt)
        {
            if (!this.armed || !this.feetSeen)
                return;
            this.heldSeconds += dt;
            this.heldSum += (Vector3D)this.feet;
            this.heldFrames++;
            if (this.heldSeconds < StoreSeconds)
                return;

            var here = (Point3D)(this.heldSum / this.heldFrames);
            this.points.RemoveAll(p => (p.Position - here).Length < SamePlace);
            this.points.Add(new SpotPoint { Motors = this.motors, Position = here });
            this.Fit();
            this.SavePoints();
            this.correction = new Vector();
            this.greenSeconds = GreenSeconds;
            this.armed = false;
            this.Rest();
        }

        private void Move(double dt, bool somebody)
        {
            this.Rest();
            PanTilt? atFeet = somebody && this.Follows ? this.model.MotorsFor(this.Floor.Below(this.feet), this.motors) : null;
            if (this.right != 0 || this.higher != 0)
            {
                if (this.movingSeconds < ArmDelay && this.keyRight == 0 && this.keyUp == 0)
                    return;

                // standing: more pan turns to the left, more tilt lowers the head; hanging: upside down
                double part = Clamp(this.movingSeconds / FasterSeconds);
                double way = (SlowSpeed + (FastSpeed - SlowSpeed) * part * part) * dt * (this.settings.Standing ? -1 : 1);
                this.motors = new PanTilt(Clamp(this.motors.Pan + this.right * way / Dmx.MovingHead.PanRangeDegrees),
                                          Clamp(this.motors.Tilt + this.higher * way / Dmx.MovingHead.TiltRangeDegrees));
                if (atFeet != null)
                    this.correction = new Vector(this.motors.Pan - atFeet.Value.Pan, this.motors.Tilt - atFeet.Value.Tilt);
            }
            else if (atFeet != null)
            {
                double part = Math.Min(1, dt * FollowRate);
                this.motors = new PanTilt(Clamp(this.motors.Pan + (atFeet.Value.Pan + this.correction.X - this.motors.Pan) * part),
                                          Clamp(this.motors.Tilt + (atFeet.Value.Tilt + this.correction.Y - this.motors.Tilt) * part));
            }
        }

        /// <summary>
        /// The ankles are a bit above the floor, at the same height everywhere: this plane is taken for
        /// the floor, here and later on
        /// </summary>
        private List<SpotPoint> PointsOnFloor()
        {
            Floor floor = this.Floor;
            return this.points.ConvertAll(p => new SpotPoint { Motors = p.Motors, Position = floor.Below(p.Position) });
        }

        private void Fit()
        {
            this.model = null;
            this.error = this.largestError = 0;
            if (this.points.Count == 0)
                return;

            double sum = 0;
            foreach (SpotPoint point in this.points)
                sum += Vector3D.DotProduct((Vector3D)point.Position, this.up);
            this.level = sum / this.points.Count;
            if (this.points.Count < PointsNeeded)
                return;

            List<SpotPoint> onFloor = this.PointsOnFloor();
            this.model = SpotModel.Fit(onFloor, this.Floor, this.settings.Standing, null);
            this.error = this.model.ErrorAt(onFloor, this.Floor, out this.largestError);
        }

        private static double Clamp(double x)
        {
            return Math.Max(0, Math.Min(1, x));
        }

        // ---------------------------------------------------------------------
        // drawing: instructions and a plan of the floor, the sensor at the top
        // ---------------------------------------------------------------------

        public void Draw(DrawingContext dc, double width, double height, string lampStatus)
        {
            this.DrawCentered(dc, width, Lang.Pair("SPOT EINMESSEN", "CALIBRATING THE SPOT"), Neon.Heading, 12, Neon.Green, 6);

            string text;
            bool atEnd = this.higher != 0 && (this.motors.Tilt <= 0 || this.motors.Tilt >= 1) || this.right != 0 && (this.motors.Pan <= 0 || this.motors.Pan >= 1);
            if (this.person == 0)
                text = Lang.Pair("Stell dich ins Spielfeld", "Step onto the playing field");
            else if (this.crossedSeconds > 0.3)
                text = Lang.Pair("Arme gekreuzt halten:\nalle Punkte werden gelöscht", "Keep your arms crossed:\nall points will be removed");
            else if (!this.feetSeen)
                text = Lang.Pair("Deine Füße sind nicht zu sehen:\ngeh weiter vom Sensor weg", "Your feet cannot be seen:\nstep back from the sensor");
            else if (atEnd && this.higher < 0 && this.settings.Standing)
                text = Lang.Pair("Anschlag: Tiefer kommt der Kopf nicht.\nKipp die ganze Lampe nach vorn.", "The head cannot go any lower.\nTip the whole lamp forward.");
            else if (atEnd)
                text = Lang.Pair("Anschlag: Weiter geht es nicht.\nFahr andersherum.", "End of the range.\nGo the other way round.");
            else if (this.error > LargestError)
                text = Lang.Pair("Die Punkte passen nicht zusammen. Lampe bewegt?\nArme kreuzen löscht alle.", "The points do not fit together. Was the lamp moved?\nCross your arms to remove them all.");
            else if (this.points.Count < PointsNeeded)
                text = Lang.Pair("Bring den Spot auf deine Füße,\ndann beide Arme hoch!", "Bring the spot to your feet,\nthen raise both arms!");
            else if (this.points.Count < PointsWanted)
                text = Lang.Pair("Fast fertig: " + (PointsWanted - this.points.Count) + " weitere machen es genauer.\nF12 = speichern",
                                 "Almost done: " + (PointsWanted - this.points.Count) + " more make it more exact.\nF12 = save");
            else
                text = Lang.Pair("Fertig: F12 = speichern", "Done: F12 = save");
            this.DrawCentered(dc, width, text, Neon.Heading, 11, this.greenSeconds > 0 ? Neon.Green : Neon.White, 22);

            // what each arm does, at its side of the screen; lit up while it does
            this.DrawArm(dc, 14, TextAlignment.Left, Lang.Pair("LINKER ARM", "LEFT ARM"), Lang.Pair("hoch: Spot tiefer", "up: spot down"), this.higher < 0,
                         Lang.Pair("zur Seite: nach links", "aside: to the left"), this.right < 0);
            this.DrawArm(dc, width - 144, TextAlignment.Right, Lang.Pair("RECHTER ARM", "RIGHT ARM"), Lang.Pair("hoch: Spot höher", "up: spot higher"), this.higher > 0,
                         Lang.Pair("zur Seite: nach rechts", "aside: to the right"), this.right > 0);

            this.DrawArm(dc, 14, TextAlignment.Left, Lang.Pair("BEIDE ARME", "BOTH ARMS"), Lang.Pair("hoch: Punkt speichern", "up: store the point"), this.heldSeconds > 0,
                         Lang.Pair("gekreuzt, Hände hoch:\nalle Punkte löschen", "crossed, hands up:\nremove all points"), this.crossedSeconds > 0.3, 128);

            double progress = this.crossedSeconds > 0.3 ? this.crossedSeconds / CrossSeconds : this.heldSeconds / StoreSeconds;
            if (progress > 0)
            {
                var bar = new Rect(width / 2 - 70, 58, 140, 6);
                Color color = this.crossedSeconds > 0.3 ? SimulatedPlayer.BodyColor : Neon.Green;
                dc.DrawRectangle(Neon.Brush(color), null, new Rect(bar.X, bar.Y, bar.Width * Math.Min(1, progress), bar.Height));
                Neon.Rectangle(dc, bar, color, 0.8);
            }

            this.DrawPlan(dc, new Rect(20, 72, width - 40, height - 72 - 52));

            string result = Lang.Concat(this.points.Count, Lang.Pair(" Punkte", " points"));
            if (this.model != null)
            {
                Func<double, string> cm = x => (x * 100).ToString("F0", CultureInfo.InvariantCulture) + " cm";
                result = Lang.Concat(result, Lang.Pair(", Abweichung ", ", error "), cm(this.error), Lang.Pair(", höchstens ", ", at most "), cm(this.largestError));
            }

            this.DrawCentered(dc, width, result, Neon.Body, 9, this.error > LargestError ? SimulatedPlayer.BodyColor : Neon.Green, height - 48);
            this.DrawCentered(dc, width, lampStatus, Neon.Body, 7.5, Neon.Idle, height - 34);
            this.DrawCentered(dc, width, Lang.Concat(this.settings.Standing ? Lang.Pair("Lampe STEHT", "Lamp STANDS") : Lang.Pair("Lampe HÄNGT", "Lamp HANGS"),
                              Lang.Pair(" (H: ändern) | Pfeiltasten: Spot | Rücktaste: letzten Punkt löschen | Entf: von vorn | F12: Ende",
                                                   " (H: change) | Arrow keys: spot | Backspace: remove the last point | Delete: from scratch | F12: end")),
                              Neon.Body, 7.5, Neon.WithAlpha(Neon.White, 170), height - 22);
        }

        private void DrawPlan(DrawingContext dc, Rect area)
        {
            const double Depth = 5, TanHalfWidth = 0.708;   // of the sensor's view
            double scale = area.Height / Depth;
            Floor floor = this.Floor;
            var sensor = new System.Windows.Point(area.X + area.Width / 2, area.Y);
            Func<Point3D, System.Windows.Point> at = p => new System.Windows.Point(
                sensor.X + Vector3D.DotProduct((Vector3D)p, floor.Right) * scale, sensor.Y + Vector3D.DotProduct((Vector3D)p, floor.Back) * scale);

            dc.PushClip(new RectangleGeometry(area));
            foreach (int side in new[] { -1, 1 })
                dc.DrawLine(Neon.Pen(Neon.Idle, 0.8), sensor, new System.Windows.Point(sensor.X + side * TanHalfWidth * area.Height, area.Bottom));
            dc.DrawRectangle(Neon.Brush(Neon.Idle), null, new Rect(sensor.X - 12, sensor.Y, 24, 4));

            foreach (SpotPoint point in this.points)
            {
                System.Windows.Point p = at(point.Position);
                dc.DrawRectangle(null, Neon.Pen(Neon.Green, 1.2), new Rect(p.X - 4, p.Y - 4, 8, 8));
            }

            if (this.model != null)
            {
                System.Windows.Point lamp = at(this.model.Position);
                Neon.Circle(dc, lamp, 5, Neon.BodyColors[2], 1);
                var name = Neon.Text(Lang.Concat(Lang.Pair("LAMPE ", "LAMP "), this.model.HeightAbove(floor).ToString("F1", CultureInfo.InvariantCulture), " m"),
                                     Neon.Body, 7, Neon.BodyColors[2], 80, TextAlignment.Center);
                Neon.DrawText(dc, name, new System.Windows.Point(lamp.X - 40, lamp.Y + 7), Neon.BodyColors[2], false);
                Point3D? hit = this.model.Hit(this.motors, floor);
                if (hit != null)
                    dc.DrawEllipse(Neon.Brush(Neon.White, 130), null, at(hit.Value), 8, 8);
            }

            if (this.person != 0)
            {
                System.Windows.Point p = at(this.feet);
                Color color = this.feetSeen ? Neon.BodyColors[0] : Neon.Idle;
                Neon.Circle(dc, p, 6, color, 1.2);
            }

            dc.Pop();
        }

        private void DrawArm(DrawingContext dc, double x, TextAlignment side, string arm, string up, bool isUp, string aside, bool isAside, double top = 84)
        {
            const double Width = 130;
            Action<string, Typeface, Color, double> line = (s, font, color, y) =>
                Neon.DrawText(dc, Neon.Text(s, font, 8, color, Width, side), new System.Windows.Point(x, y), color, false);
            line(arm, Neon.Heading, Neon.BodyColors[0], top);
            line(up, Neon.Body, isUp ? Neon.Green : Neon.White, top + 13);
            line(aside, Neon.Body, isAside ? Neon.Green : Neon.White, top + 24);
        }

        private void DrawCentered(DrawingContext dc, double width, string s, Typeface font, double size, Color color, double y)
        {
            Neon.DrawText(dc, Neon.Text(s, font, size, color, width, TextAlignment.Center), new System.Windows.Point(0, y), color, false);
        }
    }
}
