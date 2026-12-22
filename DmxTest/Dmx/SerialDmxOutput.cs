// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Threading;

namespace HaveOne.Dmx
{
    /// <summary>
    /// Gemeinsame Basis fuer DMX-Interfaces am (virtuellen) COM-Port:
    /// Kanalpuffer und Sende-Thread mit festem Takt. Das eigentliche Protokoll
    /// steckt in <see cref="SendFrame"/>.
    ///
    /// Gesendet wird mit festem Takt, nicht bei jeder Aenderung
    /// (Schutz gegen Buffer-Overruns im Interface).
    /// </summary>
    public abstract class SerialDmxOutput : IDmxOutput
    {
        private readonly byte[] universe = new byte[DmxUniverse.ChannelCount]; // Index 0 = Kanal 1
        private readonly object sync = new object();

        private Thread sendThread;
        private volatile bool running;
        private long framesSent;
        private long writeErrors;
        private volatile string lastError;

        protected SerialDmxOutput(string portName, int baud, StopBits stopBits, int rateHz, int frameChannels)
        {
            if (rateHz < 1 || rateHz > 44)
            {
                throw new ArgumentOutOfRangeException("rateHz", rateHz, "Sendetakt muss zwischen 1 und 44 Hz liegen.");
            }

            if (frameChannels < 24 || frameChannels > DmxUniverse.ChannelCount)
            {
                throw new ArgumentOutOfRangeException("frameChannels", frameChannels, "Kanalanzahl muss zwischen 24 und 512 liegen.");
            }

            this.RateHz = rateHz;
            this.FrameChannels = frameChannels;

            this.Port = new SerialPort(portName, baud, Parity.None, 8, stopBits);
            this.Port.Handshake = Handshake.None;
            this.Port.DtrEnable = false;
            this.Port.RtsEnable = false; // wie QLC+ (RTS geloescht)
            this.Port.ReadTimeout = 300;
            this.Port.WriteTimeout = 500;
            this.Port.Open();
        }

        public abstract string Description { get; }

        public string Status
        {
            get
            {
                string s = string.Format("{0} Frames, {1} Fehler", Interlocked.Read(ref this.framesSent), Interlocked.Read(ref this.writeErrors));
                string err = this.lastError;
                if (err != null)
                {
                    s += " (zuletzt: " + err + ")";
                }

                if (this.sendThread != null && !this.running)
                {
                    s += " [Senden gestoppt]";
                }

                return s;
            }
        }

        public bool IsRunning
        {
            get { return this.running; }
        }

        protected SerialPort Port { get; private set; }

        protected int RateHz { get; private set; }

        protected int FrameChannels { get; private set; }

        public void Set(int channel, byte value)
        {
            DmxUniverse.CheckChannel(channel);
            lock (this.sync)
            {
                this.universe[channel - 1] = value;
            }
        }

        public void Set(int firstChannel, byte[] values)
        {
            DmxUniverse.CheckChannel(firstChannel);
            DmxUniverse.CheckChannel(firstChannel + values.Length - 1);
            lock (this.sync)
            {
                Array.Copy(values, 0, this.universe, firstChannel - 1, values.Length);
            }
        }

        public byte Get(int channel)
        {
            DmxUniverse.CheckChannel(channel);
            lock (this.sync)
            {
                return this.universe[channel - 1];
            }
        }

        public void Clear()
        {
            lock (this.sync)
            {
                Array.Clear(this.universe, 0, this.universe.Length);
            }
        }

        /// <summary>Startet den Sende-Thread.</summary>
        public void Start()
        {
            if (this.running)
            {
                return;
            }

            this.running = true;
            this.sendThread = new Thread(this.SendLoop);
            this.sendThread.IsBackground = true;
            this.sendThread.Name = "DMX send";
            this.sendThread.Priority = ThreadPriority.AboveNormal;
            this.sendThread.Start();
        }

        /// <summary>Stoppt den Sende-Thread.</summary>
        public void Stop()
        {
            this.running = false;
            if (this.sendThread != null)
            {
                this.sendThread.Join(1000);
            }
        }

        public void Dispose()
        {
            this.Stop();
            if (this.Port.IsOpen)
            {
                this.Port.Close();
            }

            this.Port.Dispose();
        }

        /// <summary>Sendet einen Frame. <paramref name="frame"/>[0] ist der Startcode (0), danach die Kanaele.</summary>
        protected abstract void SendFrame(byte[] frame);

        private void SendLoop()
        {
            var frame = new byte[this.FrameChannels + 1];
            var stopwatch = Stopwatch.StartNew();
            long period = Stopwatch.Frequency / this.RateHz;
            long next = stopwatch.ElapsedTicks;

            while (this.running)
            {
                lock (this.sync)
                {
                    Buffer.BlockCopy(this.universe, 0, frame, 1, this.FrameChannels);
                }

                try
                {
                    this.SendFrame(frame);
                    Interlocked.Increment(ref this.framesSent);
                }
                catch (TimeoutException)
                {
                    Interlocked.Increment(ref this.writeErrors);
                    this.lastError = "Schreib-Timeout";
                }
                catch (IOException ex)
                {
                    Interlocked.Increment(ref this.writeErrors);
                    this.lastError = ex.Message;
                }
                catch (InvalidOperationException ex)
                {
                    // Port geschlossen, z. B. Interface abgezogen.
                    this.lastError = ex.Message;
                    this.running = false;
                    break;
                }
                catch (UnauthorizedAccessException ex)
                {
                    this.lastError = ex.Message;
                    this.running = false;
                    break;
                }

                next += period;
                long wait = next - stopwatch.ElapsedTicks;
                if (wait > 0)
                {
                    Thread.Sleep((int)(wait * 1000 / Stopwatch.Frequency));
                }
                else if (wait < -period)
                {
                    // Deutlich hinterher (z. B. nach Timeout): nicht aufholen, neu einsynchronisieren.
                    next = stopwatch.ElapsedTicks;
                }
            }
        }
    }
}
