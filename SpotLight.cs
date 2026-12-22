// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
//------------------------------------------------------------------------------
// The moving head as a lamp: takes what it should look like (SpotCue) about 30 times per second.
//
// The lamp is dark while it moves somewhere else and while the color or gobo wheel turns, so that
// the beam does not sweep over people's faces and no other colors flash by (unless a cue wants to
// be lit all the time, see SpotCue.KeepLit). The fixture does not
// tell where its motors are, so this is estimated from the usual speed.
//
// The interface is looked for in the background, also again when it was unplugged. Without
// one, everything works the same, just without light.
//------------------------------------------------------------------------------

namespace HaveOne
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Media;
    using HaveOne.Dmx;

    /// <summary>
    /// What the lamp should do in this moment
    /// </summary>
    internal sealed class SpotCue
    {
        public string Name;         // the lamp goes dark for the way from one to the next
        public PanTilt Motors;
        public byte Wheel;          // value for the color wheel
        public int Gobo;            // 0 = open
        public bool Shake;
        public double Brightness = 1;
        public bool KeepLit;        // also while the color changes: the wheel can be seen turning
    }

    internal sealed class SpotLight : IDisposable
    {
        private const int SendRate = 40;                // Hz
        private const int Baud = 250000;                // see DmxTest/README.md
        private const int FrameChannels = 512;
        private const long RetryMs = 5000;              // looking for the interface
        private const double WheelSeconds = 0.35;       // to turn to another color or gobo
        private const double StartSeconds = 3;          // the motors may be anywhere at first
        private const double ArrivedSeconds = 0.08;     // rest of the way at which the lamp goes on
        private const double JumpSeconds = 0.3;         // a longer way in one step is made in the dark
        private const double FadeInSeconds = 0.2;

        private readonly SpotSettings settings;
        private readonly object sync = new object();
        private IDmxOutput output = new NullDmxOutput();
        private MovingHead head;
        private bool connected;
        private bool searching;
        private bool disposed;
        private long searchedMs = -RetryMs;
        private string lastError;

        private string cueName;
        private byte wheel;
        private byte gobo;
        private PanTilt motors = new PanTilt(0.5, 0.5);     // where they are sent to
        private PanTilt estimated = new PanTilt(0.5, 0.5);  // where they probably are
        private bool dark = true;       // until the motors have arrived
        private double wheelSeconds = StartSeconds;
        private double level;

        public SpotLight(SpotSettings settings)
        {
            this.settings = settings;
            this.head = this.NewHead(this.output);
        }

        /// <summary>
        /// Where the motors were sent to last
        /// </summary>
        public PanTilt Motors
        {
            get { return this.motors; }
        }

        /// <summary>
        /// Brightness that was sent last, 0 = dark
        /// </summary>
        public double Level
        {
            get { return this.level; }
        }

        /// <summary>
        /// For whoever sets up the lamp
        /// </summary>
        public string Status
        {
            get
            {
                lock (this.sync)
                {
                    if (this.connected)
                        return this.output.Description;
                    return this.settings.Port == "off" ? Lang.Pair("DMX ausgeschaltet (spot.xml)", "DMX is off (spot.xml)")
                         : Lang.Concat(Lang.Pair("Kein DMX-Interface", "No DMX interface"), this.lastError == null ? "" : ": " + this.lastError);
                }
            }
        }

        /// <summary>
        /// Color of the wheel that comes nearest to a color of the screen
        /// </summary>
        public static byte WheelFor(Color color)
        {
            // MovingHead.Colors: white, red, green, blue, yellow, orange, light blue, pink
            int index = Array.IndexOf(Neon.BodyColors, Color.FromRgb(color.R, color.G, color.B));
            int[] wheel = { 6, 7, 4, 2, 5, 3 };     // there is no violet, but nobody else is blue
            return MovingHead.Colors[index >= 0 ? wheel[index] : color == SimulatedPlayer.BodyColor ? 1 : 0].Value;
        }

        public static readonly byte WhiteWheel = MovingHead.Colors[0].Value;
        public static readonly byte RedWheel = MovingHead.Colors[1].Value;
        public static readonly byte GreenWheel = MovingHead.Colors[2].Value;

        /// <summary>
        /// Once per frame
        /// </summary>
        /// <param name="cue">null = dark</param>
        public void Show(SpotCue cue, double dt, long nowMs)
        {
            if (this.disposed)
                return;

            dt = Math.Max(0, Math.Min(0.1, dt));
            this.estimated = Towards(this.estimated, this.motors, dt);
            this.wheelSeconds = Math.Max(0, this.wheelSeconds - dt);

            if (cue != null)
            {
                byte gobo = MovingHead.GoboValue(cue.Gobo, cue.Shake);
                bool keepLit = cue.KeepLit && cue.Name == this.cueName;
                if (!keepLit && (cue.Wheel != this.wheel || gobo != this.gobo))
                {
                    this.wheelSeconds = Math.Max(WheelSeconds, this.wheelSeconds);
                    this.dark = true;
                }

                if (!keepLit && (cue.Name != this.cueName || SpotModel.TravelSeconds(this.motors, cue.Motors) > JumpSeconds))
                    this.dark = true;

                this.wheel = cue.Wheel;
                this.gobo = gobo;
                this.motors = cue.Motors;
                if (this.wheelSeconds <= 0 && SpotModel.TravelSeconds(this.estimated, this.motors) < ArrivedSeconds)
                    this.dark = false;
            }

            this.cueName = cue == null ? null : cue.Name;
            double wanted = cue == null || this.dark ? 0 : Math.Max(0, Math.Min(1, cue.Brightness)) * this.settings.Brightness;
            this.level = Math.Min(wanted, this.level + dt / FadeInSeconds);   // off at once, on softly

            lock (this.sync)
            {
                if (this.connected && !this.IsSending)
                    this.Disconnect();
                this.Send();
            }

            if (!this.connected && this.settings.Port != "off" && !this.searching && nowMs - this.searchedMs >= RetryMs)
            {
                this.searchedMs = nowMs;
                this.searching = true;
                Task.Run((Action)this.Search);
            }
        }

        private static PanTilt Towards(PanTilt from, PanTilt to, double dt)
        {
            double time = SpotModel.TravelSeconds(from, to);
            double part = time <= dt ? 1 : dt / time;
            return new PanTilt(from.Pan + (to.Pan - from.Pan) * part, from.Tilt + (to.Tilt - from.Tilt) * part);
        }

        private MovingHead NewHead(IDmxOutput dmx)
        {
            return new MovingHead(dmx, this.settings.Address, (ChannelMode)this.settings.Channels);
        }

        /// <summary>
        /// Writes everything into the buffer of the output, which sends it on its own
        /// </summary>
        private void Send()
        {
            // 10 to 255 = dark to bright, everything below is off
            this.head.SetDimmer(this.level <= 0 ? (byte)0 : (byte)(10 + Math.Round(245 * this.level)));
            this.head.SetColor(this.wheel);
            this.head.SetGobo(this.gobo);
            this.head.SetPanTilt((ushort)Math.Round(65535 * this.motors.Pan), (ushort)Math.Round(65535 * this.motors.Tilt));
        }

        // ---------------------------------------------------------------------
        // interface
        // ---------------------------------------------------------------------

        private void Disconnect()
        {
            this.lastError = this.output.Status;
            this.output.Dispose();
            this.connected = false;
            this.output = new NullDmxOutput();
            this.head = this.NewHead(this.output);
        }

#if NO_DMX
        private bool IsSending
        {
            get { return false; }
        }

        private void Search()
        {
        }
#else
        private bool IsSending
        {
            get { return ((SerialDmxOutput)this.output).IsRunning; }
        }

        /// <summary>
        /// Opens the interface, if there is one; in the background, as this may take a while
        /// </summary>
        private void Search()
        {
            EnttecProOutput found = null;
            try
            {
                string port = this.settings.Port == "auto" ? FindPort() : this.settings.Port;
                if (port != null)
                    found = new EnttecProOutput(port, SendRate, FrameChannels, Baud);
                lock (this.sync)
                {
                    this.lastError = null;
                    if (found == null || this.disposed)
                        return;

                    this.output = found;
                    this.head = this.NewHead(found);
                    this.head.ApplySafeDefaults();
                    this.dark = true;
                    this.wheelSeconds = StartSeconds;
                    this.level = 0;
                    this.Send();
                    found.Start();
                    this.connected = true;
                    found = null;
                }
            }
            catch (Exception ex)
            {
                // unplugged right now, or used by another program
                lock (this.sync)
                    this.lastError = ex.Message;
            }
            finally
            {
                if (found != null)
                    found.Dispose();
                this.searching = false;
            }
        }

        /// <summary>
        /// The serial port of the first FTDI chip "FT232R" that is plugged in, null if there is none
        /// </summary>
        private static string FindPort()
        {
            string[] present = System.IO.Ports.SerialPort.GetPortNames();
            using (var devices = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\FTDIBUS"))
            {
                if (devices == null)
                    return null;
                foreach (string device in devices.GetSubKeyNames())
                {
                    if (!device.StartsWith("VID_0403+PID_6001", StringComparison.OrdinalIgnoreCase))
                        continue;
                    using (var parameters = devices.OpenSubKey(device + @"\0000\Device Parameters"))
                    {
                        var port = parameters == null ? null : parameters.GetValue("PortName") as string;
                        if (port != null && Array.IndexOf(present, port) >= 0)
                            return port;
                    }
                }
            }

            return null;
        }
#endif

        /// <summary>
        /// Switches the lamp off
        /// </summary>
        public void Dispose()
        {
            lock (this.sync)
            {
                this.disposed = true;
                if (!this.connected)
                    return;
                this.level = 0;
                this.Send();
                Thread.Sleep(4 * 1000 / SendRate);   // a few more frames, so that it arrives
                this.output.Dispose();
                this.connected = false;
            }
        }
    }
}
