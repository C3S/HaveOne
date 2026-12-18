//---------------------------------------------------------------------------------------------------
// <copyright file="MainWindow.xaml.cs" company="Microsoft">
//     Copyright (c) Microsoft Corporation.  All rights reserved.
// </copyright>
//
// <Description>
// This program tracks up to 6 people simultaneously.
// The gesture detection of the SDK sample this is based on (Visual Gesture Builder, "Seated") has
// been removed: its result was shown nowhere, but it cost computing time for every tracked person.
// </Description>
//----------------------------------------------------------------------------------------------------

namespace Microsoft.Samples.Kinect.DiscreteGestureBasics
{
    using Microsoft.Kinect;
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Controls;
    using System.Windows.Input;
    using System.Windows.Media.Imaging;
    using System.Windows.Threading;

    /// <summary>
    /// Interaction logic for the MainWindow
    /// </summary>
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        /// <summary> Active Kinect sensor </summary>
        private KinectSensor kinectSensor = null;
        
        /// <summary> Array for the bodies (Kinect will track up to 6 people simultaneously) </summary>
        private Body[] bodies = null;

        /// <summary> Reader for body frames </summary>
        private BodyFrameReader bodyFrameReader = null;

        /// <summary> Current status text to display </summary>
        private string statusText = null;

        /// <summary> KinectBodyView object which handles drawing the Kinect bodies to a View box in the UI </summary>
        private KinectBodyView kinectBodyView = null;
        
        /// <summary> Time window in which sensor drop-outs are counted </summary>
        private static readonly TimeSpan SensorDropoutWindow = TimeSpan.FromMinutes(1);

        /// <summary> Number of drop-outs within SensorDropoutWindow that triggers the troubleshooting hint </summary>
        private const int SensorDropoutHintThreshold = 2;

        /// <summary>
        /// The hint is only shown this long after the app started, so that someone unplugging the cable
        /// later during normal operation does not get it
        /// </summary>
        private static readonly TimeSpan SensorDropoutHintArmedFor = TimeSpan.FromMinutes(5);

        /// <summary> Time since the app started; a Stopwatch, because the system clock may jump right after boot </summary>
        private readonly Stopwatch appUptime = Stopwatch.StartNew();

        /// <summary> Uptimes at which the sensor became unavailable within the last SensorDropoutWindow </summary>
        private readonly Queue<TimeSpan> sensorDropouts = new Queue<TimeSpan>();

        /// <summary> True once the troubleshooting hint was shown; it is shown at most once per run </summary>
        private bool sensorDropoutHintShown = false;

        /// <summary>
        /// True while the sensor is available. Only a change from available to unavailable counts as a drop-out:
        /// while the sensor starts up, the SDK may raise IsAvailableChanged(false) before the sensor was
        /// ever available.
        /// </summary>
        private bool sensorWasAvailable = false;

        /// <summary>
        /// Without a sensor the SDK sends no frames at all, so nothing would be drawn and the app would
        /// seem to hang. Once no frame has come for this long and the sensor is not available, this
        /// timer feeds empty frames instead, so that the simulated players (F1/F2) can be used.
        /// </summary>
        private readonly DispatcherTimer noSensorTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };

        /// <summary> Time the sensor gets after the start, and after its last frame, before empty frames are fed </summary>
        private static readonly TimeSpan NoSensorGrace = TimeSpan.FromSeconds(3);

        /// <summary> How long the message that there is no sensor is shown </summary>
        private const double NoSensorMessageSeconds = 8;

        /// <summary> Uptime of the last body frame from the sensor </summary>
        private TimeSpan lastSensorFrame = TimeSpan.Zero;

        /// <summary> Empty frames, there are no Body objects without a sensor </summary>
        private static readonly Body[] NoBodies = new Body[0];

        /// <summary>
        /// Initializes a new instance of the MainWindow class
        /// </summary>
        public MainWindow()
        {
            this.PreviewKeyDown += new KeyEventHandler(HandleEsc);

            // Enter fullscreen
            this.ResizeMode = ResizeMode.NoResize;
            this.WindowStyle = WindowStyle.None;
            this.WindowState = WindowState.Normal;
            this.WindowState = WindowState.Maximized;

            // only one sensor is currently supported
            this.kinectSensor = KinectSensor.GetDefault();
            
            // set IsAvailableChanged event notifier
            this.kinectSensor.IsAvailableChanged += this.Sensor_IsAvailableChanged;

            // open the sensor
            this.kinectSensor.Open();

            // set the status text
            this.StatusText = this.kinectSensor.IsAvailable ? Properties.Resources.RunningStatusText
                                                            : Properties.Resources.NoSensorStatusText;

            // open the reader for the body frames
            this.bodyFrameReader = this.kinectSensor.BodyFrameSource.OpenReader();

            // set the BodyFramedArrived event notifier
            this.bodyFrameReader.FrameArrived += this.Reader_BodyFrameArrived;

            // initialize the BodyViewer object for displaying tracked bodies in the UI
            this.kinectBodyView = new KinectBodyView(this.kinectSensor);

            // initialize the MainWindow
            this.InitializeComponent();

            // set our data context objects for display in UI
            this.DataContext = this;
            this.kinectBodyViewbox.DataContext = this.kinectBodyView;

            // mouse as the hand of a simulated player (F1 or F2 -> mouse mode)
            this.PreviewMouseMove += (s, e) => this.UpdateSimulatedMouse(e.LeftButton == MouseButtonState.Pressed);
            this.PreviewMouseDown += (s, e) => this.UpdateSimulatedMouse(e.LeftButton == MouseButtonState.Pressed);
            this.PreviewMouseUp += (s, e) => this.UpdateSimulatedMouse(e.LeftButton == MouseButtonState.Pressed);

            this.noSensorTimer.Tick += this.NoSensorTimer_Tick;
            this.noSensorTimer.Start();
        }

        /// <summary>
        /// Feeds an empty frame while the sensor is missing; see noSensorTimer. The message is shown
        /// only if the sensor was never there: a sensor that drops out for a moment during the
        /// congress should not bring it up.
        /// </summary>
        private void NoSensorTimer_Tick(object sender, EventArgs e)
        {
            if (this.kinectSensor == null || this.kinectBodyView == null)
                return;

            TimeSpan now = this.appUptime.Elapsed;
            if (this.kinectSensor.IsAvailable || now - this.lastSensorFrame < NoSensorGrace)
                return;

            if (!this.noSensorMessageShown && !this.sensorWasAvailable)
            {
                this.noSensorMessageShown = true;
                this.kinectBodyView.ShowNoSensorMessage(NoSensorMessageSeconds);
            }

            this.kinectBodyView.UpdateBodyFrame(NoBodies, new Vector4());
        }

        /// <summary> True once the message that there is no sensor was shown; at most once per run </summary>
        private bool noSensorMessageShown = false;

        /// <summary>
        /// Passes the mouse position, in scene (depth space) coordinates, to the simulated players
        /// </summary>
        private void UpdateSimulatedMouse(bool leftButtonDown)
        {
            if (this.kinectBodyView == null || this.sceneImage == null)
                return;

            // the image shows the scene at its natural size inside the Viewbox, so its local
            // coordinates are the scene's coordinates
            Point p = Mouse.GetPosition(this.sceneImage);
            bool inside = p.X >= 0 && p.Y >= 0 && p.X <= this.sceneImage.ActualWidth && p.Y <= this.sceneImage.ActualHeight;
            foreach (SimulatedPlayer simulation in this.kinectBodyView.Simulations)
                simulation.SetMouse(p, leftButtonDown, inside);
        }

        private void HandleEsc(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
                this.Close();
            else if (e.Key == Key.F1 || e.Key == Key.F2)
            {
                // test aid: simulated player 1 or 2 (off / bot / mouse)
                this.kinectBodyView.CycleSimulation(e.Key == Key.F1 ? 0 : 1);
                e.Handled = true;
                this.UpdateSimulatedMouse(Mouse.LeftButton == MouseButtonState.Pressed);
            }
            else if (e.Key == Key.F11)
            {
                if (this.WindowState == WindowState.Normal)
                {
                    // Enter fullscreen
                    this.ResizeMode = ResizeMode.NoResize;
                    this.WindowStyle = WindowStyle.None;
                    this.WindowState = WindowState.Normal;
                    this.WindowState = WindowState.Maximized;
                }
                else
                {
                    // Exit fullscreen
                    this.ResizeMode = ResizeMode.CanResize;
                    this.WindowStyle = WindowStyle.SingleBorderWindow;
                    this.WindowState = WindowState.Normal;
                }
            }
        }

        /// <summary>
        /// INotifyPropertyChangedPropertyChanged event to allow window controls to bind to changeable data
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// Gets or sets the current status text to display
        /// </summary>
        public string StatusText
        {
            get
            {
                return this.statusText;
            }

            set
            {
                if (this.statusText != value)
                {
                    this.statusText = value;

                    // notify any bound elements that the text has changed
                    if (this.PropertyChanged != null)
                    {
                        this.PropertyChanged(this, new PropertyChangedEventArgs("StatusText"));
                    }
                }
            }
        }

        /// <summary>
        /// Execute shutdown tasks
        /// </summary>
        /// <param name="sender">object sending the event</param>
        /// <param name="e">event arguments</param>
        private void MainWindow_Closing(object sender, CancelEventArgs e)
        {
            this.noSensorTimer.Stop();

            if (this.bodyFrameReader != null)
            {
                // BodyFrameReader is IDisposable
                this.bodyFrameReader.FrameArrived -= this.Reader_BodyFrameArrived;
                this.bodyFrameReader.Dispose();
                this.bodyFrameReader = null;
            }

            if (this.kinectBodyView != null)
            {
                this.kinectBodyView.CloseGrabLog();
            }

            if (this.kinectSensor != null)
            {
                this.kinectSensor.IsAvailableChanged -= this.Sensor_IsAvailableChanged;
                this.kinectSensor.Close();
                this.kinectSensor = null;
            }
        }

        /// <summary>
        /// Handles the event when the sensor becomes unavailable (e.g. paused, closed, unplugged).
        /// </summary>
        /// <param name="sender">object sending the event</param>
        /// <param name="e">event arguments</param>
        private void Sensor_IsAvailableChanged(object sender, IsAvailableChangedEventArgs e)
        {
            // on failure, set the status text
            this.StatusText = this.kinectSensor.IsAvailable ? Properties.Resources.RunningStatusText
                                                            : Properties.Resources.SensorNotAvailableStatusText;

            // use the sensor's actual state, so an event that does not change it is not counted
            if (this.kinectSensor.IsAvailable)
            {
                this.sensorWasAvailable = true;
            }
            else if (this.sensorWasAvailable)
            {
                this.sensorWasAvailable = false;
                this.RegisterSensorDropout();
            }
        }

        /// <summary>
        /// Counts sensor drop-outs. A Kinect v2 that keeps dropping out every 15-30 seconds on Windows 11
        /// is usually caused by audio enhancements on its microphone array; after repeated drop-outs
        /// within one minute the user is shown how to turn them off, but only during the first
        /// SensorDropoutHintArmedFor after the app started.
        /// </summary>
        private void RegisterSensorDropout()
        {
            TimeSpan now = this.appUptime.Elapsed;
            if (now > SensorDropoutHintArmedFor)
            {
                return;
            }

            this.sensorDropouts.Enqueue(now);
            while (now - this.sensorDropouts.Peek() > SensorDropoutWindow)
            {
                this.sensorDropouts.Dequeue();
            }

            if (this.sensorDropoutHintShown || this.sensorDropouts.Count < SensorDropoutHintThreshold)
            {
                return;
            }

            this.sensorDropoutHintShown = true;
            string message = string.Format(CultureInfo.CurrentCulture, Properties.Resources.SensorUnstableMessageFormat, this.sensorDropouts.Count);

            // show the box after the event handler has returned, so the sensor events are not blocked
            this.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (this.kinectSensor != null)
                {
                    MessageBox.Show(this, message, Properties.Resources.SensorUnstableCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }));
        }

        /// <summary>
        /// Handles the body frame data arriving from the sensor
        /// </summary>
        /// <param name="sender">object sending the event</param>
        /// <param name="e">event arguments</param>
        private void Reader_BodyFrameArrived(object sender, BodyFrameArrivedEventArgs e)
        {
            bool dataReceived = false;
            Vector4 floor = new Vector4();

            using (BodyFrame bodyFrame = e.FrameReference.AcquireFrame())
            {
                if (bodyFrame != null)
                {
                    if (this.bodies == null)
                    {
                        // creates an array of 6 bodies, which is the max number of bodies that Kinect can track simultaneously
                        this.bodies = new Body[bodyFrame.BodyCount];
                    }

                    // The first time GetAndRefreshBodyData is called, Kinect will allocate each Body in the array.
                    // As long as those body objects are not disposed and not set to null in the array,
                    // those body objects will be re-used.
                    bodyFrame.GetAndRefreshBodyData(this.bodies);
                    floor = bodyFrame.FloorClipPlane;
                    dataReceived = true;
                }
            }

            if (dataReceived)
            {
                this.lastSensorFrame = this.appUptime.Elapsed;

                // visualize the new body data
                this.kinectBodyView.UpdateBodyFrame(this.bodies, floor);
            }
        }
    }
}
