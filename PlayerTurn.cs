// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Puts a player into the court on the screen: straight at their end and looking at the opponent.
//
// The players are to be put into the picture as they stand, not mirrored: the arm nearer to
// the screen is further back in the room on the screen (see Court.FromBehind). But
//   - they hardly ever stand at the same distance from the sensor, so each one is moved from
//     where they stood during the calibration to the middle of their end of the court, and a bit
//     further out, so that the hands, not the elbows, are where the paddles are;
//   - they look at the screen, so they only turn halfway to the opponent, and the sensor sees
//     even less of the turn. Then the arms are side by side instead of one behind the other,
//     and an arm seems to belong to the wrong paddle. So the skeleton is turned around its spine
//     until the line of the shoulders is across the court.
// The wire frame and the paddles both use the result. The angle is kept during the game: if it
// followed the shoulders, the paddles would move although the hands do not.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Kinect;
    using System.Windows.Media.Media3D;

    internal sealed class PlayerTurn
    {
        private const double SettleSeconds = 4;        // the angle follows the shoulders this long after the calibration, before the game starts
        private const double SettleTime = 0.5;         // seconds to get near the direction of the shoulders, at first ...
        private const double SlowTime = 2.0;           // ... and later on, so that swinging the arms does not count
        private const double MaxError = 30;            // degrees; only somebody who stands differently for a while is turned again
        private const double TurnSpeed = 60;           // ... this fast, degrees per second

        private Vector3D right;                        // direction from the left to the right shoulder on the floor, smoothed; 0 = not measured yet
        private double seconds;                        // since the calibration
        private bool turning;

        /// <summary>
        /// Angle by which the skeleton is turned, degrees
        /// </summary>
        public double Angle { get; private set; }

        public void Reset()
        {
            this.right = new Vector3D();
            this.Angle = 0;
            this.seconds = 0;
            this.turning = false;
        }

        /// <param name="player">0 or 1</param>
        /// <param name="part">0 = leave the skeleton as it is, 1 = turn and move it completely</param>
        /// <returns>the skeleton on the court</returns>
        public IReadOnlyDictionary<JointType, Joint> Apply(int player, PlayerPose pose, Court court, double part, double dt)
        {
            dt = Math.Max(0, Math.Min(0.1, dt));
            this.seconds += dt;
            this.UpdateAngle(player, pose, court, dt);

            var turn = new RotateTransform3D(new AxisAngleRotation3D(court.Up, this.Angle * part), pose[JointType.SpineMid]);
            Matrix3D matrix = turn.Value;
            matrix.Translate(court.DrawnShift(player) * part);
            var result = new Dictionary<JointType, Joint>();
            foreach (var entry in pose.Joints)
            {
                Joint joint = entry.Value;
                Point3D p = matrix.Transform(pose[entry.Key]);
                joint.Position = new CameraSpacePoint { X = (float)p.X, Y = (float)p.Y, Z = (float)p.Z };
                result[entry.Key] = joint;
            }

            return result;
        }

        private void UpdateAngle(int player, PlayerPose pose, Court court, double dt)
        {
            if (!pose.IsTracked(JointType.ShoulderLeft) || !pose.IsTracked(JointType.ShoulderRight))
                return;

            Vector3D line = pose[JointType.ShoulderRight] - pose[JointType.ShoulderLeft];
            line -= court.Up * Vector3D.DotProduct(line, court.Up);
            if (line.Length < 0.05)
                return;
            line.Normalize();

            // the right hand of the one at the left end, who looks to the right, is in front, that of the other one at the back
            bool atLeftEnd = (player == 0) == (court.Axis.X >= 0);
            Vector3D goal = atLeftEnd ? -court.ScreenBack : court.ScreenBack;

            // The body points somewhere between the sensor and the opponent. If it seems to point the
            // other way, the sensor has mixed up left and right, as it does with people seen from the side.
            if (Vector3D.DotProduct(line, goal + court.ScreenRight) < 0)
                line = -line;

            bool settling = this.seconds < SettleSeconds;
            this.right = this.right.Length == 0 ? line : this.right + (line - this.right) * Math.Min(1, dt / (settling ? SettleTime : SlowTime));
            if (this.right.Length < 0.01)
                return;

            Vector3D from = this.right;
            from.Normalize();
            double angle = Math.Atan2(Vector3D.DotProduct(Vector3D.CrossProduct(from, goal), court.Up), Vector3D.DotProduct(from, goal)) * 180 / Math.PI;
            if (settling)
            {
                this.Angle = angle;
                return;
            }

            double error = angle - this.Angle;
            if (Math.Abs(error) > MaxError)
                this.turning = true;
            if (this.turning)
            {
                double step = TurnSpeed * dt;
                this.Angle += Math.Max(-step, Math.Min(step, error));
                this.turning = Math.Abs(error) > step;
            }
        }
    }
}
