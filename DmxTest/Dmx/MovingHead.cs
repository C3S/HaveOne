// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
using System;

namespace HaveOne.Dmx
{
    public enum ChannelMode
    {
        NineChannel = 9,
        ElevenChannel = 11,
    }

    /// <summary>
    /// Ein benannter Wertebereich eines Kanals (Min..Max) mit dem Wert, der fuer
    /// diese Funktion gesendet wird.
    /// </summary>
    public sealed class NamedValue
    {
        public NamedValue(string name, byte value)
            : this(name, value, value, value)
        {
        }

        /// <summary>Bereich Min..Max, gesendet wird die Mitte.</summary>
        public NamedValue(string name, byte min, byte max)
            : this(name, min, max, (byte)((min + max + 1) / 2))
        {
        }

        public NamedValue(string name, byte min, byte max, byte value)
        {
            if (min > max || value < min || value > max)
            {
                throw new ArgumentOutOfRangeException("value", value, "Wert liegt nicht im Bereich " + min + ".." + max + ".");
            }

            this.Name = name;
            this.Min = min;
            this.Max = max;
            this.Value = value;
        }

        public string Name { get; private set; }

        public byte Min { get; private set; }

        public byte Max { get; private set; }

        public byte Value { get; private set; }

        public bool Contains(byte value)
        {
            return value >= this.Min && value <= this.Max;
        }
    }

    /// <summary>
    /// "YoKen" 60 W LED Mini-Moving-Head (Spot), Kanalbelegung laut Anleitung:
    ///
    ///   Funktion          9 Kanaele  11 Kanaele
    ///   Pan                   1          1
    ///   Pan Fine              -          2
    ///   Tilt                  2          3
    ///   Tilt Fine             -          4
    ///   Farbrad               3          5
    ///   Gobo-Rad              4          6
    ///   Strobe                5          7
    ///   Master-Dimmer         6          8
    ///   Pan/Tilt-Speed        7          9
    ///   Auto/Sound            8         10
    ///   Reset                 9         11
    /// </summary>
    public sealed class MovingHead
    {
        /// <summary>Pan-Bereich laut technischen Daten.</summary>
        public const double PanRangeDegrees = 540.0;

        /// <summary>Tilt-Bereich laut technischen Daten.</summary>
        public const double TiltRangeDegrees = 205.0;

        /// <summary>Strobe 250..255 = Strobe aus (Licht dauerhaft an).</summary>
        public const byte StrobeOpen = 255;

        /// <summary>Auto/Sound 0..59 = normale DMX-Steuerung.</summary>
        public const byte AutoModeDmx = 0;

        /// <summary>Reset 250..255 (einige Sekunden halten).</summary>
        public const byte ResetValue = 255;

        /// <summary>Farbrad: 10er-Bereiche, 140..255 Farbwechsel automatisch.</summary>
        public static readonly NamedValue[] Colors =
        {
            new NamedValue("Weiss", 0, 9),
            new NamedValue("Rot", 10, 19),
            new NamedValue("Gruen", 20, 29),
            new NamedValue("Blau", 30, 39),
            new NamedValue("Gelb", 40, 49),
            new NamedValue("Orange", 50, 59),
            new NamedValue("Hellblau", 60, 69),
            new NamedValue("Pink", 70, 79),
            new NamedValue("Hellblau+Pink", 80, 89),
            new NamedValue("Orange+Hellblau", 90, 99),
            new NamedValue("Gelb+Orange", 100, 109),
            new NamedValue("Blau+Gelb", 110, 119),
            new NamedValue("Gruen+Blau", 120, 129),
            new NamedValue("Rot+Gruen", 130, 139),
            new NamedValue("Farbwechsel auto", 140, 255, 200),
        };

        /// <summary>Anzahl der Gobos ohne "offen".</summary>
        public const int GoboCount = 7;

        /// <summary>Erster Wert des Shake-Bereichs auf dem Gobo-Kanal.</summary>
        public const byte GoboShakeOffset = 64;

        /// <summary>Erster Wert des Bereichs "Gobowechsel automatisch".</summary>
        public const byte GoboAutoMin = 128;

        /// <summary>Gobo-Rad: 8er-Bereiche, 64..127 dasselbe mit Shake, 128..255 Gobowechsel automatisch.</summary>
        public static readonly NamedValue[] Gobos =
        {
            new NamedValue("offen", 0, 7),
            new NamedValue("Gobo 1", 8, 15),
            new NamedValue("Gobo 2", 16, 23),
            new NamedValue("Gobo 3", 24, 31),
            new NamedValue("Gobo 4", 32, 39),
            new NamedValue("Gobo 5", 40, 47),
            new NamedValue("Gobo 6", 48, 55),
            new NamedValue("Gobo 7", 56, 63),
            new NamedValue("offen Shake", 64, 71),
            new NamedValue("Gobo 1 Shake", 72, 79),
            new NamedValue("Gobo 2 Shake", 80, 87),
            new NamedValue("Gobo 3 Shake", 88, 95),
            new NamedValue("Gobo 4 Shake", 96, 103),
            new NamedValue("Gobo 5 Shake", 104, 111),
            new NamedValue("Gobo 6 Shake", 112, 119),
            new NamedValue("Gobo 7 Shake", 120, 127),
            new NamedValue("Gobowechsel auto", 128, 255, 190),
        };

        /// <summary>
        /// Strobe: 0..9 ohne Funktion, 10..249 langsam..schnell, 250..255 aus (Licht an).
        /// Die Aufteilung in langsam/mittel/schnell ist nur fuer die Anzeige.
        /// </summary>
        public static readonly NamedValue[] Strobes =
        {
            new NamedValue("aus (Licht an)", 250, 255, StrobeOpen),
            new NamedValue("langsam", 10, 89, 20),
            new NamedValue("mittel", 90, 169, 130),
            new NamedValue("schnell", 170, 249, 240),
        };

        /// <summary>Pan/Tilt-Speed: 0 = schnell, 255 = langsam. Bereiche nur fuer die Anzeige.</summary>
        public static readonly NamedValue[] Speeds =
        {
            new NamedValue("schnell", 0, 49, 0),
            new NamedValue("mittel", 50, 149, 100),
            new NamedValue("langsam", 150, 229, 200),
            new NamedValue("sehr langsam", 230, 255, 255),
        };

        /// <summary>
        /// Auto/Sound: 0..59 DMX, 60..159 Auto 3..0, 160..255 Sound 3..0.
        /// Die Grenzen innerhalb von Auto und Sound sind gleichmaessig angenommen.
        /// </summary>
        public static readonly NamedValue[] AutoModes =
        {
            new NamedValue("DMX", 0, 59, AutoModeDmx),
            new NamedValue("Auto 0", 135, 159, 147),
            new NamedValue("Auto 1", 110, 134, 122),
            new NamedValue("Auto 2", 85, 109, 97),
            new NamedValue("Auto 3", 60, 84, 72),
            new NamedValue("Sound 0", 232, 255, 244),
            new NamedValue("Sound 1", 208, 231, 222),
            new NamedValue("Sound 2", 184, 207, 197),
            new NamedValue("Sound 3", 160, 183, 172),
        };

        /// <summary>Index des Bereichs, der <paramref name="value"/> enthaelt, sonst -1.</summary>
        public static int IndexOf(NamedValue[] list, byte value)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].Contains(value))
                {
                    return i;
                }
            }

            return -1;
        }

        public static string DescribeColor(byte value)
        {
            return Colors[IndexOf(Colors, value)].Name;
        }

        public static string DescribeGobo(byte value)
        {
            return Gobos[IndexOf(Gobos, value)].Name;
        }

        public static string DescribeStrobe(byte value)
        {
            if (value < 10)
            {
                return "ohne Funktion";
            }

            int i = IndexOf(Strobes, value);
            if (Strobes[i].Value == StrobeOpen)
            {
                return Strobes[i].Name;
            }

            // 10 = langsamste, 249 = schnellste Stufe.
            return string.Format("{0} {1}%", Strobes[i].Name, (value - 10) * 100 / 239);
        }

        public static string DescribeDimmer(byte value)
        {
            if (value < 10)
            {
                return "aus";
            }

            // 10 = schwaechstes Licht, 255 = voll.
            return string.Format("{0:0.0}%", (value - 9) * 100.0 / 246);
        }

        public static string DescribeSpeed(byte value)
        {
            return Speeds[IndexOf(Speeds, value)].Name;
        }

        public static string DescribeAutoMode(byte value)
        {
            return AutoModes[IndexOf(AutoModes, value)].Name;
        }

        /// <summary>Wert fuer Gobo <paramref name="gobo"/> (0 = offen, 1..7), wahlweise mit Shake.</summary>
        public static byte GoboValue(int gobo, bool shake)
        {
            if (gobo < 0 || gobo > GoboCount)
            {
                throw new ArgumentOutOfRangeException("gobo", gobo, "Gobo muss zwischen 0 (offen) und 7 liegen.");
            }

            return Gobos[gobo + (shake ? GoboCount + 1 : 0)].Value;
        }

        /// <summary>Gobo-Nummer (0 = offen, 1..7) eines Kanalwerts, -1 bei Gobowechsel auto.</summary>
        public static int GoboIndex(byte value)
        {
            return value >= GoboAutoMin ? -1 : (value % GoboShakeOffset) / 8;
        }

        public static bool IsGoboShake(byte value)
        {
            return value >= GoboShakeOffset && value < GoboAutoMin;
        }

        private readonly IDmxOutput dmx;

        public MovingHead(IDmxOutput dmx, int address, ChannelMode mode)
        {
            if (dmx == null)
            {
                throw new ArgumentNullException("dmx");
            }

            int count = (int)mode;
            if (address < 1 || address + count - 1 > DmxUniverse.ChannelCount)
            {
                throw new ArgumentOutOfRangeException("address", address, "Startadresse passt nicht ins Universum.");
            }

            this.dmx = dmx;
            this.Address = address;
            this.Mode = mode;

            // Absolute Kanalnummern. Im 9-Kanal-Modus gibt es keine Fine-Kanaele (0).
            int a = address - 1;
            bool fine = mode == ChannelMode.ElevenChannel;
            int o = fine ? 2 : 0;
            this.PanChannel = a + 1;
            this.PanFineChannel = fine ? a + 2 : 0;
            this.TiltChannel = fine ? a + 3 : a + 2;
            this.TiltFineChannel = fine ? a + 4 : 0;
            this.ColorChannel = a + 3 + o;
            this.GoboChannel = a + 4 + o;
            this.StrobeChannel = a + 5 + o;
            this.DimmerChannel = a + 6 + o;
            this.SpeedChannel = a + 7 + o;
            this.AutoChannel = a + 8 + o;
            this.ResetChannel = a + 9 + o;
        }

        public int Address { get; private set; }

        public ChannelMode Mode { get; private set; }

        public int ChannelCount
        {
            get { return (int)this.Mode; }
        }

        public bool HasFineChannels
        {
            get { return this.Mode == ChannelMode.ElevenChannel; }
        }

        public int PanChannel { get; private set; }

        public int PanFineChannel { get; private set; }

        public int TiltChannel { get; private set; }

        public int TiltFineChannel { get; private set; }

        public int ColorChannel { get; private set; }

        public int GoboChannel { get; private set; }

        public int StrobeChannel { get; private set; }

        public int DimmerChannel { get; private set; }

        public int SpeedChannel { get; private set; }

        public int AutoChannel { get; private set; }

        public int ResetChannel { get; private set; }

        /// <summary>Pan/Tilt als 16-Bit-Wert (0..65535). Ohne Fine-Kanaele zaehlt nur das obere Byte.</summary>
        public void SetPanTilt(ushort pan, ushort tilt)
        {
            this.dmx.Set(this.PanChannel, (byte)(pan >> 8));
            this.dmx.Set(this.TiltChannel, (byte)(tilt >> 8));
            if (this.HasFineChannels)
            {
                this.dmx.Set(this.PanFineChannel, (byte)(pan & 0xFF));
                this.dmx.Set(this.TiltFineChannel, (byte)(tilt & 0xFF));
            }
        }

        public void SetColor(byte value)
        {
            this.dmx.Set(this.ColorChannel, value);
        }

        public void SetGobo(byte value)
        {
            this.dmx.Set(this.GoboChannel, value);
        }

        /// <summary>Gobo 0 (offen) bis 7, wahlweise mit Shake.</summary>
        public void SetGobo(int gobo, bool shake)
        {
            this.SetGobo(GoboValue(gobo, shake));
        }

        public void SetStrobe(byte value)
        {
            this.dmx.Set(this.StrobeChannel, value);
        }

        /// <summary>0..9 = aus, 10..255 = dunkel bis hell.</summary>
        public void SetDimmer(byte value)
        {
            this.dmx.Set(this.DimmerChannel, value);
        }

        public void SetSpeed(byte value)
        {
            this.dmx.Set(this.SpeedChannel, value);
        }

        public void SetAutoMode(byte value)
        {
            this.dmx.Set(this.AutoChannel, value);
        }

        public void SetReset(bool active)
        {
            this.dmx.Set(this.ResetChannel, active ? ResetValue : (byte)0);
        }

        /// <summary>
        /// Sicherer Ausgangszustand: Mitte, Weiss, offenes Gobo, kein Strobe,
        /// Dimmer aus, schnelle Bewegung, DMX-Modus, kein Reset.
        /// </summary>
        public void ApplySafeDefaults()
        {
            this.SetPanTilt(32768, 32768);
            this.SetColor(Colors[0].Value);
            this.SetGobo(Gobos[0].Value);
            this.SetStrobe(StrobeOpen);
            this.SetDimmer(0);
            this.SetSpeed(0);
            this.SetAutoMode(AutoModeDmx);
            this.SetReset(false);
        }

        /// <summary>Aktuelle Rohwerte der Kanaele des Geraets.</summary>
        public byte[] ReadRawValues()
        {
            var values = new byte[this.ChannelCount];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = this.dmx.Get(this.Address + i);
            }

            return values;
        }
    }
}
