// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// The only window: shows the scene, passes the frames of the sensor on to it, and the mouse and
// the keys to the simulated players.
//   Esc = quit, F1 / F2 = simulated player 1 / 2, F11 = full screen or window,
//   F12 = calibration of the moving head (see SpotCalibration; also arrow keys, H, Backspace, Delete)
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.Globalization;
    using System.Windows;
    using System.Windows.Input;
    using System.Windows.Threading;
    using Microsoft.Kinect;

    public partial class MainWindow : Window
    {
        private const string SensorDropoutTitle = "Kinect bricht immer wieder ab";

        private const string SensorDropoutHint = @"Die Kinect war in der letzten Minute {0}-mal nicht verfügbar.

Unter Windows 11 liegt das meist an den Audioverbesserungen des Kinect-Mikrofons. So lässt es sich beheben:

1. Win + R drücken, „mmsys.cpl“ eingeben und Enter drücken.
2. Den Reiter „Aufnahme“ öffnen. Fehlt die Kinect in der Liste: rechte Maustaste in die Liste und „Getrennte Geräte anzeigen“ wählen.
3. „Mikrofonarray (Xbox NUI Sensor)“ doppelklicken und den Reiter „Erweitert“ öffnen.
4. Den Haken bei „Audioverbesserungen aktivieren“ entfernen und mit OK bestätigen.
5. Falls unter Einstellungen → System → Sound beim Mikrofonarray „Audioverbesserungen“ oder „Sprachklarheit“ angezeigt wird, dort ebenfalls „Aus“ wählen.
6. Die Kinect kurz abziehen und wieder anstecken.

Das Kinect-Mikrofon selbst darf nicht deaktiviert werden. Nach größeren Windows-Updates kann die Einstellung wieder eingeschaltet sein.";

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

        private readonly KinectSensor sensor = KinectSensor.GetDefault();
        private readonly BodyFrameReader frames;
        private readonly Scene scene;
        private Body[] people = NoBodies;      // the SDK fills the same objects again for every frame
        private bool noSensorMessageShown;     // at most once per run
        private bool fullScreen;
        private bool closed;

        public MainWindow()
        {
            this.InitializeComponent();
            this.scene = new Scene(this.sensor.CoordinateMapper);
            this.sceneImage.Source = this.scene.Image;
            this.ShowFullScreen(true);

            this.sensor.IsAvailableChanged += (s, e) => this.OnSensorChanged();
            this.frames = this.sensor.BodyFrameSource.OpenReader();
            this.frames.FrameArrived += (s, e) => this.OnFrame(e.FrameReference);
            this.sensor.Open();

            // mouse as the hand of a simulated player (F1 or F2 -> mouse mode)
            this.PreviewMouseMove += (s, e) => this.UpdateSimulatedMouse(e.LeftButton == MouseButtonState.Pressed);
            this.PreviewMouseDown += (s, e) => this.UpdateSimulatedMouse(e.LeftButton == MouseButtonState.Pressed);
            this.PreviewMouseUp += (s, e) => this.UpdateSimulatedMouse(e.LeftButton == MouseButtonState.Pressed);

            this.noSensorTimer.Tick += (s, e) => this.FeedEmptyFrame();
            this.noSensorTimer.Start();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            switch (e.Key)
            {
                case Key.Escape:
                    this.Close();
                    break;

                case Key.F1:
                case Key.F2:
                    this.scene.CycleSimulation(e.Key == Key.F1 ? 0 : 1);
                    this.UpdateSimulatedMouse(Mouse.LeftButton == MouseButtonState.Pressed);
                    e.Handled = true;
                    break;

                case Key.F11:
                    this.ShowFullScreen(!this.fullScreen);
                    break;

                case Key.F12:
                    if (!e.IsRepeat)
                        this.scene.ToggleSpotCalibration();
                    e.Handled = true;
                    break;

                case Key.Back:
                    if (this.scene.CalibratesSpot && !e.IsRepeat)
                        this.scene.RemoveLastSpotPoint();
                    break;

                case Key.H:
                    if (this.scene.CalibratesSpot && !e.IsRepeat)
                        this.scene.ToggleSpotMount();
                    break;

                case Key.Delete:
                    if (this.scene.CalibratesSpot && !e.IsRepeat)
                        this.scene.RestartSpotCalibration();
                    break;
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || this.closed)
                return;

            this.closed = true;
            this.noSensorTimer.Stop();
            this.frames.Dispose();
            this.sensor.Close();
            this.scene.CloseSpot();
            this.scene.CloseGrabLog();
        }

        private void ShowFullScreen(bool on)
        {
            this.fullScreen = on;

            // a window that is maximized already would leave the taskbar visible
            this.WindowState = WindowState.Normal;
            this.WindowStyle = on ? WindowStyle.None : WindowStyle.SingleBorderWindow;
            this.ResizeMode = on ? ResizeMode.NoResize : ResizeMode.CanResize;
            if (on)
                this.WindowState = WindowState.Maximized;
        }

        /// <summary>
        /// A frame of the sensor with everybody it sees
        /// </summary>
        private void OnFrame(BodyFrameReference reference)
        {
            if (this.closed)
                return;

            Vector4 floor;
            using (BodyFrame frame = reference.AcquireFrame())
            {
                if (frame == null)
                    return;   // too late, the next one is there already

                if (this.people.Length != frame.BodyCount)
                    this.people = new Body[frame.BodyCount];
                frame.GetAndRefreshBodyData(this.people);
                floor = frame.FloorClipPlane;
            }

            this.lastSensorFrame = this.appUptime.Elapsed;
            this.UpdateSpotKeys();
            this.scene.ShowFrame(this.people, floor);
        }

        /// <summary>
        /// Arrow keys move the spot during its calibration
        /// </summary>
        private void UpdateSpotKeys()
        {
            if (!this.scene.CalibratesSpot)
                return;
            Func<Key, int> down = key => this.IsActive && Keyboard.IsKeyDown(key) ? 1 : 0;
            this.scene.SetSpotKeys(down(Key.Right) - down(Key.Left), down(Key.Up) - down(Key.Down));
        }

        /// <summary>
        /// Feeds an empty frame while the sensor is missing; see noSensorTimer. The message is shown
        /// only if the sensor was never there: a sensor that drops out for a moment during the
        /// congress should not bring it up.
        /// </summary>
        private void FeedEmptyFrame()
        {
            if (this.sensor.IsAvailable || this.appUptime.Elapsed - this.lastSensorFrame < NoSensorGrace)
                return;

            if (!this.noSensorMessageShown && !this.sensorWasAvailable)
            {
                this.noSensorMessageShown = true;
                this.scene.ShowNoSensorMessage(NoSensorMessageSeconds);
            }

            this.UpdateSpotKeys();
            this.scene.ShowFrame(NoBodies, new Vector4());
        }

        /// <summary>
        /// Passes the mouse position, in scene (depth space) coordinates, to the simulated players
        /// </summary>
        private void UpdateSimulatedMouse(bool leftButtonDown)
        {
            if (this.scene == null)
                return;

            // the image shows the scene at its natural size inside the Viewbox, so its local
            // coordinates are the scene's coordinates
            Point p = Mouse.GetPosition(this.sceneImage);
            bool inside = p.X >= 0 && p.Y >= 0 && p.X <= this.sceneImage.ActualWidth && p.Y <= this.sceneImage.ActualHeight;
            foreach (SimulatedPlayer simulation in this.scene.Simulations)
                simulation.SetMouse(p, leftButtonDown, inside);
        }

        /// <summary>
        /// The sensor came or went; an event that changes nothing does not count as a drop-out
        /// </summary>
        private void OnSensorChanged()
        {
            bool dropped = this.sensorWasAvailable && !this.sensor.IsAvailable;
            this.sensorWasAvailable = this.sensor.IsAvailable;
            if (dropped && !this.closed)
                this.RegisterSensorDropout();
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
            string message = string.Format(CultureInfo.CurrentCulture, SensorDropoutHint, this.sensorDropouts.Count);

            // show the box after the event handler has returned, so the sensor events are not blocked
            this.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!this.closed)
                {
                    MessageBox.Show(this, message, SensorDropoutTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }));
        }
    }
}
