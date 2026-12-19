// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO.Ports;
using System.Text;

namespace HaveOne.Dmx
{
    /// <summary>
    /// DMX-Ausgabe ueber ein Interface mit eigenem Prozessor, das das
    /// Enttec-DMX-USB-Pro-Protokoll spricht (virtueller COM-Port).
    ///
    /// Nachrichtenaufbau: 0x7E, Label, Laenge LSB, Laenge MSB, Daten..., 0xE7.
    /// Label 6 = "Output Only Send DMX Packet", Daten = Startcode (0) + Kanaele.
    /// </summary>
    public sealed class EnttecProOutput : SerialDmxOutput
    {
        public const byte LabelGetWidgetParameters = 3;
        public const byte LabelSendDmx = 6;
        public const byte LabelGetSerialNumber = 10;

        private const byte StartOfMessage = 0x7E;
        private const byte EndOfMessage = 0xE7;

        /// <param name="portName">z. B. "COM5"</param>
        /// <param name="rateHz">Sendetakt, 1..44 Hz (bei 512 Kanaelen sind physikalisch max. ~44 Hz moeglich)</param>
        /// <param name="frameChannels">Anzahl gesendeter Kanaele pro Frame, 24..512</param>
        /// <param name="baud">Baudrate. Beim echten Enttec Pro bedeutungslos; bei Nachbauten
        /// mit FTDI-UART zwischen USB und Mikrocontroller (z. B. Eurolite USB-DMX512 PRO) zaehlt sie:
        /// QLC+ verwendet 250000 Baud, 8N2; das wird hier uebernommen.</param>
        public EnttecProOutput(string portName, int rateHz, int frameChannels, int baud)
            : base(portName, baud, StopBits.Two, rateHz, frameChannels)
        {
        }

        public override string Description
        {
            get
            {
                return string.Format(
                    "Enttec-Pro-Protokoll an {0} ({1} Baud), {2} Hz, {3} Kanaele/Frame",
                    this.Port.PortName,
                    this.Port.BaudRate,
                    this.RateHz,
                    this.FrameChannels);
            }
        }

        /// <summary>
        /// Fragt Seriennummer (Label 10) und Widget-Parameter (Label 3) ab.
        /// Nur aufrufen, solange der Sende-Thread nicht laeuft.
        /// Antwortet das Interface, ist das Enttec-Protokoll praktisch bestaetigt.
        /// Antwortet es nicht, heisst das noch nichts: manche Nachbauten koennen nur Label 6.
        /// </summary>
        public string Probe()
        {
            if (this.IsRunning)
            {
                throw new InvalidOperationException("Probe() nur vor Start() aufrufen.");
            }

            var sb = new StringBuilder();
            this.Port.DiscardInBuffer();

            this.WriteMessage(LabelGetSerialNumber, new byte[0], 0);
            byte[] serial = this.ReadMessage(LabelGetSerialNumber, 1000);
            if (serial != null && serial.Length >= 4)
            {
                // Seriennummer ist BCD, Little Endian.
                sb.AppendFormat("Seriennummer: {0:X2}{1:X2}{2:X2}{3:X2}", serial[3], serial[2], serial[1], serial[0]).AppendLine();
            }
            else
            {
                sb.AppendLine("Seriennummer (Label 10): keine Antwort.");
            }

            this.WriteMessage(LabelGetWidgetParameters, new byte[] { 0, 0 }, 2);
            byte[] p = this.ReadMessage(LabelGetWidgetParameters, 1000);
            if (p != null && p.Length >= 5)
            {
                sb.AppendFormat(
                    "Firmware {0}.{1}, Break {2:0} us, MAB {3:0} us, Wiederholrate {4} Hz",
                    p[1],
                    p[0],
                    p[2] * 10.67,
                    p[3] * 10.67,
                    p[4] == 0 ? "max." : p[4].ToString()).AppendLine();
            }
            else
            {
                sb.AppendLine("Widget-Parameter (Label 3): keine Antwort.");
            }

            return sb.ToString().TrimEnd();
        }

        protected override void SendFrame(byte[] frame)
        {
            this.WriteMessage(LabelSendDmx, frame, frame.Length);
        }

        private void WriteMessage(byte label, byte[] data, int length)
        {
            var msg = new byte[length + 5];
            msg[0] = StartOfMessage;
            msg[1] = label;
            msg[2] = (byte)(length & 0xFF);
            msg[3] = (byte)(length >> 8);
            Buffer.BlockCopy(data, 0, msg, 4, length);
            msg[msg.Length - 1] = EndOfMessage;
            this.Port.Write(msg, 0, msg.Length);
        }

        /// <summary>Liest eine Antwort mit dem erwarteten Label; null bei Timeout.</summary>
        private byte[] ReadMessage(byte expectedLabel, int timeoutMs)
        {
            var deadline = Stopwatch.StartNew();
            while (deadline.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    if (this.Port.ReadByte() != StartOfMessage)
                    {
                        continue;
                    }

                    int label = this.Port.ReadByte();
                    int length = this.Port.ReadByte() | (this.Port.ReadByte() << 8);
                    if (length < 0 || length > 600)
                    {
                        continue;
                    }

                    var data = new byte[length];
                    for (int i = 0; i < length; i++)
                    {
                        data[i] = (byte)this.Port.ReadByte();
                    }

                    if (this.Port.ReadByte() == EndOfMessage && label == expectedLabel)
                    {
                        return data;
                    }
                }
                catch (TimeoutException)
                {
                    // weiter bis zur Deadline
                }
            }

            return null;
        }
    }
}
