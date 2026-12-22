// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// Where the moving head is and how it is turned, and with it: which pan and tilt light up a point
// on the floor. All of it is found out from points somebody has stood on (see SpotCalibration),
// so the fixture may hang, lie or stand anywhere.
//
// Everything is in camera space (meters). The pan axis is the direction of the beam at half tilt;
// for a hanging fixture it points down. A beam direction in the fixture's own frame is
//   (sin t cos p, sin t sin p, cos t)   with the angles p (pan) and t (tilt) from the middle of their range.
//
// Unknown are the position (3), the rotation (3), the error of the zero point of the tilt and those
// of the two ranges in the data sheet. The least squares fit (Levenberg-Marquardt) starts in many
// places, because the direction the fixture is turned to is not known at all at first. Weak
// assumptions (hanging about 3 m above the floor or standing at 1 m, data sheet about right) stand
// in for what the points do not tell exactly; with four points and more they hardly matter.
// A fixture mirrored at the floor would light up the same points, so it has to be above the floor.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Media.Media3D;

    /// <summary>
    /// Position of the two motors, each 0 to 1 over its whole range
    /// </summary>
    internal struct PanTilt
    {
        public readonly double Pan;
        public readonly double Tilt;

        public PanTilt(double pan, double tilt)
        {
            this.Pan = pan;
            this.Tilt = tilt;
        }
    }

    /// <summary>
    /// The floor: a plane with its upward direction
    /// </summary>
    internal sealed class Floor
    {
        public readonly Vector3D Up;
        public readonly double Level;   // of the floor along Up; negative, as it is below the sensor

        public Floor(Vector3D up, double level)
        {
            up.Normalize();
            this.Up = up;
            this.Level = level;

            // directions of the plan of the floor, as somebody sees them who looks at the sensor
            Vector3D right = new Vector3D(1, 0, 0) - up * up.X;
            right.Normalize();
            this.Right = right;
            this.Back = Vector3D.CrossProduct(right, up);
            if (this.Back.Z < 0)
                this.Back = -this.Back;
        }

        public Vector3D Right { get; private set; }

        /// <summary>
        /// Away from the sensor
        /// </summary>
        public Vector3D Back { get; private set; }

        /// <summary>
        /// The point of the floor straight below (or above) a point
        /// </summary>
        public Point3D Below(Point3D p)
        {
            return p + this.Up * (this.Level - Vector3D.DotProduct((Vector3D)p, this.Up));
        }

        /// <summary>
        /// Point of the floor: meters to the right and away from the sensor
        /// </summary>
        public Point3D At(double right, double back)
        {
            return (Point3D)(this.Right * right + this.Back * back + this.Up * this.Level);
        }
    }

    /// <summary>
    /// Somebody stood here while the spot was on their feet
    /// </summary>
    internal sealed class SpotPoint
    {
        public PanTilt Motors;
        public Point3D Position;    // on the floor
    }

    internal sealed class SpotModel
    {
        // --- assumptions, each with its usual error ---
        private const double PointError = 0.012;        // radians, 4 cm at 3 m: the feet are not seen more exactly
        private const double UprightError = 0.6;        // of the pan axis; weak, the fixture may be tipped or lie on its side, too
        private const double HangingHeight = 3;         // meters above the floor
        private const double StandingHeight = 1;
        private const double HeightError = 1.5;
        private const double MirroredPenalty = 2;       // only if it fits clearly better
        private const double DistanceError = 3;         // meters from the middle of the points, along the floor
        private const double TiltZeroError = 0.03;      // radians
        private const double RangeError = 0.03;         // part of the range in the data sheet
        private const double MinHeight = 0.3;           // meters above the floor

        private const double Grazing = -0.05;           // the floor is only hit by a beam that goes down at least this steeply (cosine)
        private const int Unknowns = 9;

        // x, y, z, rotation vector (3), tilt zero, error of the pan range, error of the tilt range
        private readonly double[] values;
        private Matrix3D turn;      // fixture frame to camera space

        private SpotModel(double[] values, bool mirrored)
        {
            this.values = values;
            this.IsMirrored = mirrored;
            this.turn = Rotation(values[3], values[4], values[5]);
        }

        /// <summary>
        /// Pan turns the other way round (there is a setting for it in the menu of the fixture)
        /// </summary>
        public bool IsMirrored { get; private set; }

        public Point3D Position
        {
            get { return new Point3D(this.values[0], this.values[1], this.values[2]); }
        }

        /// <summary>
        /// Numbers to store, see FromNumbers
        /// </summary>
        public double[] ToNumbers()
        {
            return (double[])this.values.Clone();
        }

        public static SpotModel FromNumbers(double[] numbers, bool mirrored)
        {
            if (numbers.Length != Unknowns)
                throw new FormatException("A spot model has " + Unknowns + " numbers.");
            return new SpotModel((double[])numbers.Clone(), mirrored);
        }

        // ---------------------------------------------------------------------
        // motors <-> floor
        // ---------------------------------------------------------------------

        private double PanRange
        {
            get { return Dmx.MovingHead.PanRangeDegrees * Math.PI / 180 * (1 + this.values[7]) * (this.IsMirrored ? -1 : 1); }
        }

        private double TiltRange
        {
            get { return Dmx.MovingHead.TiltRangeDegrees * Math.PI / 180 * (1 + this.values[8]); }
        }

        /// <summary>
        /// Direction of the beam
        /// </summary>
        public Vector3D Beam(PanTilt motors)
        {
            double p = (motors.Pan - 0.5) * this.PanRange;
            double t = (motors.Tilt - 0.5) * this.TiltRange + this.values[6];
            return new Vector3D(Math.Sin(t) * Math.Cos(p), Math.Sin(t) * Math.Sin(p), Math.Cos(t)) * this.turn;
        }

        /// <summary>
        /// Where the beam hits the floor, null if it does not
        /// </summary>
        public Point3D? Hit(PanTilt motors, Floor floor)
        {
            Vector3D beam = this.Beam(motors);
            double down = Vector3D.DotProduct(beam, floor.Up);
            double height = this.HeightAbove(floor);
            return down > Grazing || height <= 0 ? (Point3D?)null : this.Position + beam * (height / -down);
        }

        public double HeightAbove(Floor floor)
        {
            return Vector3D.DotProduct((Vector3D)this.Position, floor.Up) - floor.Level;
        }

        /// <summary>
        /// The position of the motors that lights up a point; of the two to six possible ones, the one
        /// that is reached fastest. Null if it is out of the range of the motors.
        /// </summary>
        /// <param name="from">present position of the motors</param>
        public PanTilt? MotorsFor(Point3D target, PanTilt from)
        {
            PanTilt? best = null;
            foreach (PanTilt candidate in this.Candidates(target))
            {
                if (candidate.Pan >= 0 && candidate.Pan <= 1 && candidate.Tilt >= 0 && candidate.Tilt <= 1
                    && (best == null || TravelSeconds(from, candidate) < TravelSeconds(from, best.Value)))
                    best = candidate;
            }

            return best;
        }

        /// <summary>
        /// The same, but a point out of reach is replaced by one at the edge of what the motors can
        /// reach, so that the light does not go out there. Null if that is too far away.
        /// </summary>
        /// <param name="largestMiss">meters on the floor</param>
        public PanTilt? NearestMotorsFor(Point3D target, PanTilt from, Floor floor, double largestMiss)
        {
            const double MissPerSecond = 0.05;   // meters: of two places that are about as near, the one reached faster
            PanTilt? best = this.MotorsFor(target, from);
            if (best != null)
                return best;

            double bestCost = double.MaxValue;
            foreach (PanTilt candidate in this.Candidates(target))
            {
                var possible = new PanTilt(Math.Max(0, Math.Min(1, candidate.Pan)), Math.Max(0, Math.Min(1, candidate.Tilt)));
                Point3D? hit = this.Hit(possible, floor);
                if (hit == null)
                    continue;
                double miss = (hit.Value - target).Length, cost = miss + MissPerSecond * TravelSeconds(from, possible);
                if (miss <= largestMiss && cost < bestCost)
                {
                    best = possible;
                    bestCost = cost;
                }
            }

            return best;
        }

        /// <summary>
        /// All positions of the motors that would light up a point, also those out of their range
        /// </summary>
        private IEnumerable<PanTilt> Candidates(Point3D target)
        {
            Vector3D d = target - this.Position;
            if (d.Length < 1e-6)
                yield break;
            d.Normalize();
            Matrix3D back = this.turn;
            back.Invert();
            d = d * back;

            double t = Math.Acos(Math.Max(-1, Math.Min(1, d.Z)));
            double p = Math.Atan2(d.Y, d.X);
            for (int side = 0; side < 2; side++)
            {
                // the head can also be turned by half a circle and tilted to the other side
                double tilt = ((side == 0 ? t : -t) - this.values[6]) / this.TiltRange + 0.5;
                for (int turns = -2; turns <= 2; turns++)
                    yield return new PanTilt((p + side * Math.PI + turns * 2 * Math.PI) / this.PanRange + 0.5, tilt);
            }
        }

        /// <summary>
        /// About how long the motors take for a way
        /// </summary>
        public static double TravelSeconds(PanTilt from, PanTilt to)
        {
            const double WholePan = 3.0, WholeTilt = 1.6;   // seconds for the whole range
            return Math.Max(Math.Abs(to.Pan - from.Pan) * WholePan, Math.Abs(to.Tilt - from.Tilt) * WholeTilt);
        }

        // ---------------------------------------------------------------------
        // fit
        // ---------------------------------------------------------------------

        /// <summary>
        /// Finds the model that fits best
        /// </summary>
        /// <param name="standing">whether the fixture rather stands than hangs</param>
        /// <param name="start">tried as well, may be null</param>
        public static SpotModel Fit(IList<SpotPoint> points, Floor floor, bool standing, SpotModel start)
        {
            // middle of the points; without any, a usual place in front of the sensor
            var middle = new Vector3D();
            foreach (SpotPoint point in points)
                middle += (Vector3D)point.Position;
            Point3D center = points.Count > 0 ? (Point3D)(middle / points.Count) : floor.At(0, 2.5);

            var starts = new List<Attempt>();
            foreach (bool mirrored in new[] { false, true })
            {
                var problem = new Problem(points, floor, center, standing, mirrored);
                foreach (Vector3D axis in new[] { -floor.Up, floor.Up, floor.Right, -floor.Right, floor.Back, -floor.Back })
                {
                    foreach (Vector3D aside in new[] { new Vector3D(), floor.Right * 2, floor.Right * -2, floor.Back * 2, floor.Back * -2 })
                    {
                        for (int yaw = 0; yaw < 8; yaw++)
                        {
                            double[] rotation = RotationTo(axis, yaw * Math.PI / 4);
                            Point3D at = center + aside + floor.Up * problem.UsualHeight;
                            starts.Add(new Attempt(problem, new[] { at.X, at.Y, at.Z, rotation[0], rotation[1], rotation[2], 0, 0, 0 }));
                        }
                    }
                }

                if (start != null && start.IsMirrored == mirrored)
                    starts.Add(new Attempt(problem, start.ToNumbers()));
            }

            // a few steps from everywhere, the rest of the way only for the best ones
            foreach (Attempt attempt in starts)
                attempt.Improve(6);
            starts.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            int kept = Math.Min(12, starts.Count);
            Attempt best = null;
            for (int i = 0; i < kept; i++)
            {
                starts[i].Improve(80);
                if (best == null || starts[i].Cost < best.Cost)
                    best = starts[i];
            }

            return new SpotModel(best.Values, best.Problem.Mirrored);
        }

        /// <summary>
        /// How far the beam misses the points on the floor, meters: root mean square and the largest one
        /// </summary>
        public double ErrorAt(IList<SpotPoint> points, Floor floor, out double largest)
        {
            largest = 0;
            double sum = 0;
            foreach (SpotPoint point in points)
            {
                Point3D? hit = this.Hit(point.Motors, floor);
                double error = hit == null ? 9.99 : Math.Min(9.99, (hit.Value - point.Position).Length);
                largest = Math.Max(largest, error);
                sum += error * error;
            }

            return points.Count == 0 ? 0 : Math.Sqrt(sum / points.Count);
        }

        private sealed class Problem
        {
            public readonly bool Mirrored;
            private readonly IList<SpotPoint> points;
            private readonly Floor floor;
            private readonly Point3D center;
            private readonly bool standing;

            public Problem(IList<SpotPoint> points, Floor floor, Point3D center, bool standing, bool mirrored)
            {
                this.points = points;
                this.floor = floor;
                this.center = center;
                this.standing = standing;
                this.Mirrored = mirrored;
            }

            public double UsualHeight
            {
                get { return this.standing ? StandingHeight : HangingHeight; }
            }

            /// <summary>
            /// What does not fit, each in units of its usual error
            /// </summary>
            public double[] Misfits(double[] values)
            {
                var r = new double[3 * this.points.Count + 11];
                int n = 0;
                Action<Vector3D> add = v => { r[n++] = v.X; r[n++] = v.Y; r[n++] = v.Z; };

                var model = new SpotModel(values, this.Mirrored);
                foreach (SpotPoint point in this.points)
                {
                    Vector3D wanted = point.Position - model.Position;
                    wanted.Normalize();
                    add((model.Beam(point.Motors) - wanted) / PointError);
                }

                double height = model.HeightAbove(this.floor);
                add((new Vector3D(0, 0, 1) * model.turn - this.floor.Up * (this.standing ? 1 : -1)) / UprightError);
                Vector3D away = model.Position - this.center;
                r[n++] = Vector3D.DotProduct(away, this.floor.Right) / DistanceError;
                r[n++] = Vector3D.DotProduct(away, this.floor.Back) / DistanceError;
                r[n++] = (height - this.UsualHeight) / HeightError;
                r[n++] = height < MinHeight ? (MinHeight - height) / 0.01 : 0;
                r[n++] = values[6] / TiltZeroError;
                r[n++] = values[7] / RangeError;
                r[n++] = values[8] / RangeError;
                r[n++] = this.Mirrored ? MirroredPenalty : 0;
                return r;
            }
        }

        private sealed class Attempt
        {
            public readonly Problem Problem;
            private double damping = 1e-2;
            private double[] misfits;

            public Attempt(Problem problem, double[] values)
            {
                this.Problem = problem;
                this.Values = values;
                this.misfits = problem.Misfits(values);
                this.Cost = SumOfSquares(this.misfits);
            }

            public double[] Values { get; private set; }

            public double Cost { get; private set; }

            /// <summary>
            /// Levenberg-Marquardt, the derivatives from small steps
            /// </summary>
            public void Improve(int steps)
            {
                const double Step = 1e-6;
                for (int s = 0; s < steps; s++)
                {
                    var slopes = new double[Unknowns][];
                    for (int i = 0; i < Unknowns; i++)
                    {
                        var moved = (double[])this.Values.Clone();
                        moved[i] += Step;
                        slopes[i] = this.Problem.Misfits(moved);
                        for (int k = 0; k < slopes[i].Length; k++)
                            slopes[i][k] = (slopes[i][k] - this.misfits[k]) / Step;
                    }

                    double before = this.Cost;
                    while (this.damping < 1e9)
                    {
                        double[] change = this.Solve(slopes);
                        var next = new double[Unknowns];
                        for (int i = 0; i < Unknowns; i++)
                            next[i] = this.Values[i] + change[i];
                        double[] misfits = this.Problem.Misfits(next);
                        double cost = SumOfSquares(misfits);
                        if (cost < this.Cost)
                        {
                            this.Values = next;
                            this.misfits = misfits;
                            this.Cost = cost;
                            this.damping = Math.Max(1e-9, this.damping / 5);
                            break;
                        }

                        this.damping *= 4;
                    }

                    if (before - this.Cost < 1e-9 * (1 + before))
                        return;
                }
            }

            private double[] Solve(double[][] slopes)
            {
                var a = new double[Unknowns, Unknowns + 1];
                for (int i = 0; i < Unknowns; i++)
                {
                    for (int j = 0; j < Unknowns; j++)
                        a[i, j] = Product(slopes[i], slopes[j]);
                    a[i, i] += this.damping * (a[i, i] + 1e-9);
                    a[i, Unknowns] = -Product(slopes[i], this.misfits);
                }

                return Gauss(a);
            }
        }

        private static double Product(double[] a, double[] b)
        {
            double sum = 0;
            for (int i = 0; i < a.Length; i++)
                sum += a[i] * b[i];
            return sum;
        }

        private static double SumOfSquares(double[] a)
        {
            double sum = Product(a, a);
            return double.IsNaN(sum) ? double.MaxValue : sum;
        }

        /// <summary>
        /// Solves linear equations, the last column is the right side
        /// </summary>
        private static double[] Gauss(double[,] a)
        {
            int n = a.GetLength(0);
            for (int i = 0; i < n; i++)
            {
                int pivot = i;
                for (int k = i + 1; k < n; k++)
                {
                    if (Math.Abs(a[k, i]) > Math.Abs(a[pivot, i]))
                        pivot = k;
                }

                for (int j = i; j <= n; j++)
                {
                    double swap = a[i, j];
                    a[i, j] = a[pivot, j];
                    a[pivot, j] = swap;
                }

                for (int k = i + 1; k < n; k++)
                {
                    double part = a[k, i] / a[i, i];
                    for (int j = i; j <= n; j++)
                        a[k, j] -= part * a[i, j];
                }
            }

            var x = new double[n];
            for (int i = n - 1; i >= 0; i--)
            {
                x[i] = a[i, n];
                for (int j = i + 1; j < n; j++)
                    x[i] -= a[i, j] * x[j];
                x[i] /= a[i, i];
            }

            return x;
        }

        /// <summary>
        /// Rotation around a vector by its length
        /// </summary>
        private static Matrix3D Rotation(double x, double y, double z)
        {
            var m = Matrix3D.Identity;
            var axis = new Vector3D(x, y, z);
            if (axis.Length > 1e-12)
                m.Rotate(new Quaternion(axis, axis.Length * 180 / Math.PI));
            return m;
        }

        /// <summary>
        /// Rotation vector that turns z to an axis, after a rotation around z
        /// </summary>
        private static double[] RotationTo(Vector3D axis, double yaw)
        {
            var z = new Vector3D(0, 0, 1);
            axis.Normalize();
            Vector3D across = Vector3D.CrossProduct(z, axis);
            double angle = Vector3D.AngleBetween(z, axis);
            if (across.Length < 1e-6)
                across = new Vector3D(1, 0, 0);
            Quaternion q = new Quaternion(across, angle) * new Quaternion(z, yaw * 180 / Math.PI);
            q.Normalize();
            Vector3D v = q.IsIdentity ? new Vector3D() : q.Axis * (q.Angle * Math.PI / 180);
            return new[] { v.X, v.Y, v.Z };
        }
    }
}
