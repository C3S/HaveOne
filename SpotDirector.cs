// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// What the moving head shows on the floor; Scene decides once per frame which one of them it is:
//   - Ball: the light green shadow of the ball, as on the floor of the court on the screen
//   - Marker: the own place in red in front of the installation, while a signpost is on the
//     screen, pulsing together with the marker there
//   - Invite: faint and shaking at the feet of whoever is asked to play
//   - Circle: around the feet of the winner, in their color, flickering
//   - Outline: along the edge of the court during its calibration, each player's side in their
//     color, without ever going out. The fixture has a color wheel and cannot mix colors, so halfway
//     to the other side the wheel turns to the other color.
//
// Points the motors cannot reach are replaced by the nearest ones they can reach.
// The light only goes to points on the floor, and not if the beam would be too flat: then it
// would blind somebody, unless the lamp is so low that the beam never gets to their eyes. Without a calibration (F12, see SpotCalibration), the lamp stays dark.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Media;
    using System.Windows.Media.Media3D;

    internal sealed class SpotDirector
    {
        private const double InviteBrightness = 0.25;
        private const double InviteSeconds = 3;         // at the feet of each one, if more than one is meant
        private const double MarkerFaint = 0.15;        // part of the brightness at the end of a pulse
        private const double CircleRadius = 0.45;       // meters around the feet
        private const double CircleSeconds = 2.5;
        private const double LapSeconds = 6;            // once along the edge of the court
        private const double LargestMiss = 1.5;         // meters from a point the motors cannot reach to the edge of what they can

        // --- flickering: irregular short dips, not a strobe. Never more than three per second, as faster
        // flashes may cause seizures ---
        private const double FlickerFaint = 0.12;
        private const double FlickerDip = 0.1;          // seconds
        private const double FlickerPause = 0.36;       // from one dip to the next, at least
        private const double FlickerPauseMore = 0.5;    // ... and up to this much longer, by chance

        private const double FeetFollow = 6;            // how fast the light follows feet, 1/s

        private const double SteepEnough = 0.35;        // cosine to the vertical: at least 20° below the horizon
        private const double LowLamp = 1.2;             // meters: below the eyes, and the beam only goes down from there
        private const double LowSteepEnough = 0.07;     // 4°
        private const double MaxRight = 4;              // meters from the sensor: nothing to light up further away
        private const double MaxBack = 6;

        private readonly SpotSettings settings;
        private string feetOf;          // whom the light follows
        private Point3D feet;
        private double circle;          // turns
        private readonly Random random = new Random();
        private double flicker;         // seconds since the last dip began
        private double nextFlicker;     // seconds after it
        private double lap;             // part of the way along the edge of the court

        public SpotDirector(SpotSettings settings)
        {
            this.settings = settings;
        }

        public Floor Floor
        {
            get { return this.settings.Floor; }
        }

        public bool IsReady
        {
            get { return this.settings.Model != null; }
        }

        /// <param name="ball">in the room, at any height</param>
        public SpotCue Ball(string name, Point3D ball, double brightness, PanTilt from)
        {
            return this.At(name, ball, SpotLight.GreenWheel, brightness, from);
        }

        public SpotCue Marker(long nowMs, PanTilt from)
        {
            double brightness = 1 - (1 - MarkerFaint) * Floorplan.Pulse(nowMs);
            return this.At("marker", this.Floor.At(this.settings.MarkerRight, this.settings.MarkerBack), SpotLight.RedWheel, brightness, from);
        }

        /// <param name="people">where the ones who are meant stand, by TrackingId</param>
        public SpotCue Invite(IList<KeyValuePair<ulong, Point3D>> people, long nowMs, double dt, PanTilt from)
        {
            var person = people[(int)(nowMs / (long)(InviteSeconds * 1000) % people.Count)];
            string name = "invite " + person.Key;
            SpotCue cue = this.At(name, this.Follow(name, person.Value, dt), SpotLight.WhiteWheel, InviteBrightness, from);
            if (cue != null)
            {
                cue.Gobo = this.settings.InvitationGobo;
                cue.Shake = true;
            }

            return cue;
        }

        public SpotCue Circle(Point3D winner, Color color, double dt, PanTilt from)
        {
            this.circle = (this.circle + dt / CircleSeconds) % 1;
            double angle = this.circle * 2 * Math.PI;
            Point3D middle = this.Follow("winner", winner, dt);
            this.flicker += dt;
            if (this.flicker >= this.nextFlicker)
            {
                this.flicker = 0;
                this.nextFlicker = FlickerPause + this.random.NextDouble() * FlickerPauseMore;
            }

            return this.At("winner", middle + (this.Floor.Right * Math.Cos(angle) + this.Floor.Back * Math.Sin(angle)) * CircleRadius,
                           SpotLight.WheelFor(color), this.flicker < FlickerDip ? FlickerFaint : 1, from);
        }

        /// <param name="corners">two at player 1, then two at player 2, in order around the court</param>
        public SpotCue Outline(Point3D[] corners, Color[] colors, double dt, PanTilt from)
        {
            this.lap = (this.lap + dt / LapSeconds) % 1;
            double total = 0;
            var lengths = new double[4];
            for (int i = 0; i < 4; i++)
                total += lengths[i] = (corners[(i + 1) % 4] - corners[i]).Length;
            if (total < 0.1)
                return null;

            int side = 0;
            double rest = this.lap * total;
            while (side < 3 && rest > lengths[side])
                rest -= lengths[side++];
            double part = lengths[side] > 0 ? Math.Min(1, rest / lengths[side]) : 0;
            Point3D at = corners[side] + (corners[(side + 1) % 4] - corners[side]) * part;

            // sides 0 and 2 belong to the players, 1 and 3 lead from one to the other
            int player = side == 0 || side == 1 && part < 0.5 || side == 3 && part >= 0.5 ? 0 : 1;
            SpotCue cue = this.At("outline", at, SpotLight.WheelFor(colors[player]), 1, from);
            if (cue != null)
                cue.KeepLit = true;
            return cue;
        }

        /// <summary>
        /// Where somebody stands: between the ankles, or straight below the hips if they are hidden
        /// </summary>
        public static Point3D FeetOf(IReadOnlyDictionary<Microsoft.Kinect.JointType, Microsoft.Kinect.Joint> joints, out bool seen)
        {
            var left = joints[Microsoft.Kinect.JointType.AnkleLeft];
            var right = joints[Microsoft.Kinect.JointType.AnkleRight];
            seen = left.TrackingState == Microsoft.Kinect.TrackingState.Tracked && right.TrackingState == Microsoft.Kinect.TrackingState.Tracked;
            var hips = joints[Microsoft.Kinect.JointType.SpineBase].Position;
            return seen ? new Point3D((left.Position.X + right.Position.X) / 2, (left.Position.Y + right.Position.Y) / 2, (left.Position.Z + right.Position.Z) / 2)
                        : new Point3D(hips.X, hips.Y, hips.Z);
        }

        private Point3D Follow(string name, Point3D goal, double dt)
        {
            goal = this.Floor.Below(goal);
            this.feet = this.feetOf == name ? this.feet + (goal - this.feet) * Math.Min(1, dt * FeetFollow) : goal;
            this.feetOf = name;
            return this.feet;
        }

        private SpotCue At(string name, Point3D target, byte wheel, double brightness, PanTilt from)
        {
            Floor floor = this.Floor;
            target = floor.Below(target);
            Vector3D beam = target - this.settings.Model.Position;
            beam.Normalize();
            double right = Vector3D.DotProduct((Vector3D)target, floor.Right), back = Vector3D.DotProduct((Vector3D)target, floor.Back);
            double steepEnough = this.settings.Model.HeightAbove(floor) < LowLamp ? LowSteepEnough : SteepEnough;
            if (Vector3D.DotProduct(beam, floor.Up) > -steepEnough || Math.Abs(right) > MaxRight || back < 0 || back > MaxBack)
                return null;

            PanTilt? motors = this.settings.Model.NearestMotorsFor(target, from, floor, LargestMiss);
            return motors == null ? null : new SpotCue { Name = name, Motors = motors.Value, Wheel = wheel, Brightness = brightness };
        }
    }
}
