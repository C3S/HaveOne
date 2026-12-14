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

    /// <summary>
    /// Visualizes the Kinect Body stream for display in the UI
    /// </summary>
    public sealed class KinectBodyView
    {

        /// <summary>
        /// Radius of drawn hand circles
        /// </summary>
        private const double HandSize = 30;

        /// <summary>
        /// Thickness of drawn joint lines
        /// </summary>
        private const double JointThickness = 3;

        /// <summary>
        /// Thickness of clip edge rectangles
        /// </summary>
        private const double ClipBoundsThickness = 10;

        /// <summary>
        /// Constant for clamping Z values of camera space points from being negative
        /// </summary>
        private const float InferredZPositionClamp = 0.1f;

        /// <summary>
        /// Brush used for drawing hands that are currently tracked as closed
        /// </summary>
        private readonly Brush handClosedBrush = new SolidColorBrush(Color.FromArgb(128, 255, 0, 0));

        /// <summary>
        /// Brush used for drawing hands that are currently tracked as opened
        /// </summary>
        private readonly Brush handOpenBrush = new SolidColorBrush(Color.FromArgb(128, 0, 255, 0));

        /// <summary>
        /// Brush used for drawing hands that are currently tracked as in lasso (pointer) position
        /// </summary>
        private readonly Brush handLassoBrush = new SolidColorBrush(Color.FromArgb(128, 0, 0, 255));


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
        private List<Pen> bodyColors;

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
            this.bodyColors = new List<Pen>();

            this.bodyColors.Add(new Pen(Brushes.Red, 6));
            this.bodyColors.Add(new Pen(Brushes.Orange, 6));
            this.bodyColors.Add(new Pen(Brushes.Green, 6));
            this.bodyColors.Add(new Pen(Brushes.Blue, 6));
            this.bodyColors.Add(new Pen(Brushes.Indigo, 6));
            this.bodyColors.Add(new Pen(Brushes.Violet, 6));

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
        /// Private class to hold information about each Habitat Assembly
        /// </summary>
        private class HabitatAssembly
        {
            public string name;
            public BitmapImage logo;
            public Point position;
            public HandGrab grabbedBy = null;
            public HabitatAssembly(string name, BitmapImage logo, Point position)
            {
                this.name = name;
                this.logo = logo;
                this.position = position;
            }
        };

        /// <summary>
        /// Holds a list of HabitatAssembly objects, each initialized with a name, logo image, and position. 
        /// </summary>
        private readonly List<HabitatAssembly> assemblies = new List<HabitatAssembly>
        {
            new HabitatAssembly("Cultural Commons Collecting Society",
                                new BitmapImage(new Uri("pack://application:,,,/Images/c3s-logo.png")),
                                new Point(110, 110)
                               ),
            new HabitatAssembly("Forum InformatikerInnen für Frieden und gesellschaftliche Verantwortung", 
                                new BitmapImage(new Uri("pack://application:,,,/Images/fiff-logo.png")),
                                new Point(220, 110)
                               ),
            new HabitatAssembly("Freifunk", 
                                new BitmapImage(new Uri("pack://application:,,,/Images/freifunk-logo.png")),
                                new Point(330, 110)
                               )
        };

        private const int logoSize = 50;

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
        /// Grab state of one hand of one body
        /// </summary>
        private class HandGrab
        {
            public ulong trackingId;
            public bool leftHand;
            public HabitatAssembly target = null;
            public Vector offset;                 // hand position minus logo position at grab start
            public long lastClosedMs;
            public int releaseCount = 0;
            public bool catchingUp = false;       // logo is gliding back to the hand after a drop-out
        }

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
        public void UpdateBodyFrame(Body[] bodies)
        {
            this.frameNumber++;

            if (bodies == null)
            {
                this.LogFrame(null, "bodies == null");
                return;
            }

            try
            {
                this.DrawBodyFrame(bodies);
                this.LogFrame(bodies, null);
            }
            catch (Exception ex)
            {
                this.LogFrame(bodies, ex.ToString());
                throw;
            }
        }

        /// <summary>
        /// Draws logos, skeletons and hands for one body frame and updates the grabs
        /// </summary>
        private void DrawBodyFrame(Body[] bodies)
        {
            {
                using (DrawingContext dc = this.drawingGroup.Open())
                {
                    // Draw a transparent background to set the render size
                    dc.DrawRectangle(Brushes.Black, null, new Rect(0.0, 0.0, this.displayWidth, this.displayHeight));

                    // Draw logos
                    foreach (var assembly in assemblies)
                        dc.DrawImage(assembly.logo, new Rect(assembly.position.X, assembly.position.Y, logoSize, logoSize));

                    int penIndex = 0;
                    foreach (Body body in bodies)
                    {
                        Pen drawPen = this.bodyColors[penIndex++];

                        if (body.IsTracked)
                        {
                            this.DrawClippedEdges(body, dc);

                            IReadOnlyDictionary<JointType, Joint> joints = body.Joints;

                            // convert the joint points to depth (display) space
                            Dictionary<JointType, Point> jointPoints = new Dictionary<JointType, Point>();

                            foreach (JointType jointType in joints.Keys)
                            {
                                // sometimes the depth(Z) of an inferred joint may show as negative
                                // clamp down to 0.1f to prevent coordinatemapper from returning (-Infinity, -Infinity)
                                CameraSpacePoint position = joints[jointType].Position;
                                if (position.Z < 0)
                                {
                                    position.Z = InferredZPositionClamp;
                                }

                                DepthSpacePoint depthSpacePoint = this.coordinateMapper.MapCameraPointToDepthSpace(position);
                                jointPoints[jointType] = new Point(depthSpacePoint.X, depthSpacePoint.Y);
                            }

                            this.DrawBody(joints, jointPoints, dc, drawPen);

                            this.DrawHand(body, body.HandLeftState, body.HandLeftConfidence, true, jointPoints[JointType.HandLeft], dc);
                            this.LogHand(body, true, jointPoints[JointType.HandLeft]);
                            this.DrawHand(body, body.HandRightState, body.HandRightConfidence, false, jointPoints[JointType.HandRight], dc);
                            this.LogHand(body, false, jointPoints[JointType.HandRight]);
                        }
                    }

                    this.ReleaseTimedOutGrabs();
                    this.SeparateLogos();

                    // prevent drawing outside of our render area
                    this.drawingGroup.ClipGeometry = new RectangleGeometry(new Rect(0.0, 0.0, this.displayWidth, this.displayHeight));
                }
            }
        }

        /// <summary>
        /// Draws a body
        /// </summary>
        /// <param name="joints">joints to draw</param>
        /// <param name="jointPoints">translated positions of joints to draw</param>
        /// <param name="drawingContext">drawing context to draw to</param>
        /// <param name="drawingPen">specifies color to draw a specific body</param>
        private void DrawBody(IReadOnlyDictionary<JointType, Joint> joints, IDictionary<JointType, Point> jointPoints, DrawingContext drawingContext, Pen drawingPen)
        {
            // Draw the bones
            foreach (var bone in this.bones)
            {
                if (bone.Item1 != JointType.Head && bone.Item2 != JointType.Head)
                    this.DrawBone(joints, jointPoints, bone.Item1, bone.Item2, drawingContext, drawingPen);
                else if (joints[JointType.Head].TrackingState == TrackingState.Tracked
                      && joints[JointType.Neck].TrackingState == TrackingState.Tracked)
                {
                    // Draw head
                    int headSize = (int)Math.Sqrt(Math.Pow(jointPoints[JointType.Head].X - jointPoints[JointType.Neck].X, 2)
                                                + Math.Pow(jointPoints[JointType.Head].Y - jointPoints[JointType.Neck].Y, 2));
                    drawingContext.DrawEllipse(null, drawingPen, jointPoints[JointType.Head], headSize, headSize);
                }
            }
 
            // Draw the joints; inferred joints are only guesses of the sensor and often far off, so skip them
            foreach (JointType jointType in joints.Keys)
            {
                if (jointType != JointType.Head && joints[jointType].TrackingState == TrackingState.Tracked)
                    drawingContext.DrawEllipse(drawingPen.Brush, null, jointPoints[jointType], JointThickness, JointThickness);
            }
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
        private void DrawBone(IReadOnlyDictionary<JointType, Joint> joints, IDictionary<JointType, Point> jointPoints, JointType jointType0, JointType jointType1, DrawingContext drawingContext, Pen drawingPen)
        {
            Joint joint0 = joints[jointType0];
            Joint joint1 = joints[jointType1];

            // Only draw bones the sensor actually sees: inferred joints (hidden or out of view)
            // are guesses and produce lines into nowhere
            if (joint0.TrackingState != TrackingState.Tracked ||
                joint1.TrackingState != TrackingState.Tracked)
            {
                return;
            }

            drawingContext.DrawLine(drawingPen, jointPoints[jointType0], jointPoints[jointType1]);
        }

        /// <summary>
        /// Updates the grab state of one hand and draws the hand symbol:
        /// red circle = closed or holding a logo, blue circle = open/lasso.
        ///
        /// Grab start: hand Closed (high confidence) within the catch radius of a free logo.
        /// While holding: the logo follows the hand with a fixed offset in Closed frames
        /// (no distance check). In Unknown/NotTracked frames the grab is kept, but the logo
        /// stays where it was at the last Closed frame, so it does not stick to an opening
        /// hand; when Closed returns, it glides back to the hand (CatchUpFactor).
        /// Release: ReleaseFrames Open/Lasso frames (any confidence), or no Closed frame
        /// for ReleaseTimeoutMs (see ReleaseTimedOutGrabs). The logo then stays at its
        /// position from the last Closed frame.
        /// </summary>
        private void DrawHand(Body body, HandState handState, TrackingConfidence confidence, bool leftHand, Point handPosition, DrawingContext drawingContext)
        {
            bool validPosition = !double.IsNaN(handPosition.X) && !double.IsNaN(handPosition.Y)
                              && !double.IsInfinity(handPosition.X) && !double.IsInfinity(handPosition.Y);
            if (!validPosition)
                return;

            var key = Tuple.Create(body.TrackingId, leftHand);
            HandGrab grab;
            if (!this.handGrabs.TryGetValue(key, out grab))
            {
                grab = new HandGrab { trackingId = body.TrackingId, leftHand = leftHand };
                this.handGrabs[key] = grab;
            }

            long now = this.clock.ElapsedMilliseconds;
            bool closed = handState == HandState.Closed;
            bool open = handState == HandState.Open || handState == HandState.Lasso;

            if (grab.target != null)
            {
                if (closed)
                {
                    Point goal = handPosition - grab.offset;
                    if (now - grab.lastClosedMs > CatchUpGapMs)
                        grab.catchingUp = true;

                    if (grab.catchingUp)
                    {
                        Vector rest = goal - grab.target.position;
                        if (rest.Length < 1.0)
                        {
                            grab.target.position = goal;
                            grab.catchingUp = false;
                        }
                        else
                        {
                            grab.target.position += rest * CatchUpFactor;
                        }
                    }
                    else
                    {
                        grab.target.position = goal;
                    }

                    grab.lastClosedMs = now;
                    grab.releaseCount = 0;
                }
                else if (open)
                {
                    if (++grab.releaseCount >= ReleaseFrames)
                        this.Release(grab);
                }
                // Unknown / NotTracked: no information, keep holding but leave the logo where it is
            }
            else if (closed && confidence == TrackingConfidence.High)
            {
                HabitatAssembly nearest = null;
                double nearestDist = logoSize / 2;
                foreach (var assembly in this.assemblies)
                {
                    if (assembly.grabbedBy != null)
                        continue;
                    double dist = (Point.Add(assembly.position, new Vector(logoSize / 2, logoSize / 2)) - handPosition).Length;
                    if (dist < nearestDist)
                    {
                        nearest = assembly;
                        nearestDist = dist;
                    }
                }

                if (nearest != null)
                {
                    grab.target = nearest;
                    grab.offset = handPosition - nearest.position;
                    grab.lastClosedMs = now;
                    grab.releaseCount = 0;
                    grab.catchingUp = false;
                    nearest.grabbedBy = grab;
                }
            }

            if (grab.target != null || closed)
                drawingContext.DrawEllipse(this.handClosedBrush, null, handPosition, HandSize, HandSize);
            else if (handState == HandState.Open || handState == HandState.Lasso)
                drawingContext.DrawEllipse(this.handLassoBrush, null, handPosition, HandSize, HandSize);
        }

        /// <summary>
        /// Releases a grab; the logo stays where it is (it has not followed the hand
        /// since the last Closed frame)
        /// </summary>
        private void Release(HandGrab grab)
        {
            if (grab.target != null)
            {
                grab.target.grabbedBy = null;
                grab.target = null;
            }
            grab.releaseCount = 0;
            grab.catchingUp = false;
        }

        /// <summary>
        /// Pushes overlapping logos apart, so they repel each other instead of being
        /// stacked: logos held by a hand stay put and push free ones away; two held
        /// logos (or two free ones) give way by half each. Logos are treated as circles
        /// of diameter logoSize and kept inside the display area.
        /// </summary>
        private void SeparateLogos()
        {
            // a few passes, so chains of logos (A pushes B pushes C) settle as well
            for (int pass = 0; pass < 4; pass++)
            {
                bool moved = false;
                for (int i = 0; i < this.assemblies.Count; i++)
                {
                    for (int j = i + 1; j < this.assemblies.Count; j++)
                    {
                        HabitatAssembly a = this.assemblies[i];
                        HabitatAssembly b = this.assemblies[j];

                        Vector delta = b.position - a.position;
                        double dist = delta.Length;
                        if (dist >= logoSize)
                            continue;

                        // exactly on top of each other: push apart sideways
                        Vector dir = dist > 0.001 ? delta / dist : new Vector(1, 0);
                        double overlap = logoSize - dist;

                        bool aHeld = a.grabbedBy != null;
                        bool bHeld = b.grabbedBy != null;
                        double shareA = aHeld == bHeld ? 0.5 : (aHeld ? 0.0 : 1.0);

                        a.position -= dir * overlap * shareA;
                        b.position += dir * overlap * (1.0 - shareA);
                        moved = true;
                    }
                }

                foreach (var assembly in this.assemblies)
                    assembly.position = this.ClampToDisplay(assembly.position);

                if (!moved)
                    break;
            }
        }

        /// <summary>
        /// Keeps a logo position (top left corner) inside the display area
        /// </summary>
        private Point ClampToDisplay(Point p)
        {
            return new Point(Math.Max(0, Math.Min(this.displayWidth - logoSize, p.X)),
                             Math.Max(0, Math.Min(this.displayHeight - logoSize, p.Y)));
        }

        /// <summary>
        /// Releases grabs whose hand has not been seen Closed for ReleaseTimeoutMs,
        /// including hands of bodies that are no longer tracked, and forgets idle hands.
        /// </summary>
        private void ReleaseTimedOutGrabs()
        {
            long now = this.clock.ElapsedMilliseconds;
            var idle = new List<Tuple<ulong, bool>>();
            foreach (var entry in this.handGrabs)
            {
                HandGrab grab = entry.Value;
                if (grab.target != null && now - grab.lastClosedMs > ReleaseTimeoutMs)
                    this.Release(grab);
                if (grab.target == null)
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
        private long frameNumber = 0;

        /// <summary>
        /// Writes one line per call of UpdateBodyFrame, also when nobody is tracked,
        /// plus the full exception text if drawing the frame failed.
        /// </summary>
        private void LogFrame(Body[] bodies, string error)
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
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                Directory.CreateDirectory(dir);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                this.GrabLogPath = Path.Combine(dir, "grab-" + stamp + ".csv");
                this.grabLog = new StreamWriter(this.GrabLogPath, false) { AutoFlush = true };

                this.frameLog = new StreamWriter(Path.Combine(dir, "frames-" + stamp + ".csv"), false) { AutoFlush = true };
                this.frameLog.WriteLine("t_ms,frame,bodyCount,tracked,trackedIds,error");

                var header = new List<string> { "t_ms", "frame", "trackingId", "hand", "state", "confidence", "handX", "handY", "grabTarget", "msSinceClosed", "releaseCount" };
                for (int i = 0; i < assemblies.Count; i++)
                {
                    string p = "a" + i + "_";
                    header.AddRange(new[] { p + "dist", p + "grabbed", p + "byThisHand", p + "grabHand", p + "x", p + "y" });
                }
                this.grabLog.WriteLine(string.Join(",", header));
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
            if (this.handGrabs.TryGetValue(Tuple.Create(body.TrackingId, leftHand), out grab) && grab.target != null)
            {
                cols.Add(this.assemblies.IndexOf(grab.target).ToString(ci));
                cols.Add((this.clock.ElapsedMilliseconds - grab.lastClosedMs).ToString(ci));
                cols.Add(grab.releaseCount.ToString(ci));
            }
            else
            {
                cols.AddRange(new[] { "", "", "" });
            }

            foreach (var assembly in assemblies)
            {
                Point center = Point.Add(assembly.position, new Vector(logoSize / 2, logoSize / 2));
                cols.Add((center - handPosition).Length.ToString("F1", ci));
                cols.Add(assembly.grabbedBy != null ? "1" : "0");
                cols.Add(assembly.grabbedBy != null && assembly.grabbedBy.trackingId == body.TrackingId && assembly.grabbedBy.leftHand == leftHand ? "1" : "0");
                cols.Add(assembly.grabbedBy == null ? "" : (assembly.grabbedBy.leftHand ? "L" : "R"));
                cols.Add(assembly.position.X.ToString("F1", ci));
                cols.Add(assembly.position.Y.ToString("F1", ci));
            }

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

        /// <summary>
        /// Draws indicators to show which edges are clipping body data
        /// </summary>
        /// <param name="body">body to draw clipping information for</param>
        /// <param name="drawingContext">drawing context to draw to</param>
        private void DrawClippedEdges(Body body, DrawingContext drawingContext)
        {
            FrameEdges clippedEdges = body.ClippedEdges;

            if (clippedEdges.HasFlag(FrameEdges.Bottom))
            {
                drawingContext.DrawRectangle(
                    Brushes.Red,
                    null,
                    new Rect(0, this.displayHeight - ClipBoundsThickness, this.displayWidth, ClipBoundsThickness));
            }

            if (clippedEdges.HasFlag(FrameEdges.Top))
            {
                drawingContext.DrawRectangle(
                    Brushes.Red,
                    null,
                    new Rect(0, 0, this.displayWidth, ClipBoundsThickness));
            }

            if (clippedEdges.HasFlag(FrameEdges.Left))
            {
                drawingContext.DrawRectangle(
                    Brushes.Red,
                    null,
                    new Rect(0, 0, ClipBoundsThickness, this.displayHeight));
            }

            if (clippedEdges.HasFlag(FrameEdges.Right))
            {
                drawingContext.DrawRectangle(
                    Brushes.Red,
                    null,
                    new Rect(this.displayWidth - ClipBoundsThickness, 0, ClipBoundsThickness, this.displayHeight));
            }
        }
    }
}
