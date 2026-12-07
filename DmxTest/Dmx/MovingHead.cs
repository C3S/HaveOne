using System;

namespace HaveOne.Dmx
{
    public enum ChannelMode
    {
        NineChannel = 9,
        ElevenChannel = 11,
    }

    public sealed class NamedValue
    {
        public NamedValue(string name, byte value)
        {
            this.Name = name;
            this.Value = value;
        }

        public string Name { get; private set; }

        public byte Value { get; private set; }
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

        /// <summary>Farbrad, jeweils Mitte des Wertebereichs.</summary>
        public static readonly NamedValue[] Colors =
        {
            new NamedValue("Weiss", 5),
            new NamedValue("Rot", 15),
            new NamedValue("Gruen", 25),
            new NamedValue("Blau", 35),
            new NamedValue("Gelb", 45),
            new NamedValue("Orange", 55),
            new NamedValue("Hellblau", 65),
            new NamedValue("Pink", 75),
            new NamedValue("Hellblau+Pink", 85),
            new NamedValue("Orange+Hellblau", 95),
            new NamedValue("Gelb+Orange", 105),
            new NamedValue("Blau+Gelb", 115),
            new NamedValue("Gruen+Blau", 125),
            new NamedValue("Rot+Gruen", 135),
            new NamedValue("Farbwechsel auto", 200),
        };

        /// <summary>Gobo-Rad, jeweils Mitte des Wertebereichs.</summary>
        public static readonly NamedValue[] Gobos =
        {
            new NamedValue("offen", 3),
            new NamedValue("Gobo 1", 11),
            new NamedValue("Gobo 2", 19),
            new NamedValue("Gobo 3", 27),
            new NamedValue("Gobo 4", 35),
            new NamedValue("Gobo 5", 43),
            new NamedValue("Gobo 6", 51),
            new NamedValue("Gobo 7", 59),
            new NamedValue("offen Shake", 67),
            new NamedValue("Gobo 1 Shake", 75),
            new NamedValue("Gobo 2 Shake", 83),
            new NamedValue("Gobo 3 Shake", 91),
            new NamedValue("Gobo 4 Shake", 99),
            new NamedValue("Gobo 5 Shake", 107),
            new NamedValue("Gobo 6 Shake", 115),
            new NamedValue("Gobo 7 Shake", 123),
            new NamedValue("Gobowechsel auto", 190),
        };

        /// <summary>Strobe: 10..249 langsam..schnell, 250..255 aus.</summary>
        public static readonly NamedValue[] Strobes =
        {
            new NamedValue("aus (Licht an)", StrobeOpen),
            new NamedValue("langsam", 20),
            new NamedValue("mittel", 130),
            new NamedValue("schnell", 240),
        };

        /// <summary>Pan/Tilt-Speed: 0 = schnell, 255 = langsam.</summary>
        public static readonly NamedValue[] Speeds =
        {
            new NamedValue("schnell", 0),
            new NamedValue("mittel", 100),
            new NamedValue("langsam", 200),
            new NamedValue("sehr langsam", 255),
        };

        public static readonly NamedValue[] AutoModes =
        {
            new NamedValue("DMX", AutoModeDmx),
            new NamedValue("Auto 0", 147),
            new NamedValue("Auto 1", 122),
            new NamedValue("Auto 2", 97),
            new NamedValue("Auto 3", 72),
            new NamedValue("Sound 0", 244),
            new NamedValue("Sound 1", 222),
            new NamedValue("Sound 2", 197),
            new NamedValue("Sound 3", 172),
        };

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
