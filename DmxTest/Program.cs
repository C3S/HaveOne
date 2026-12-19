// SPDX-FileCopyrightText: 2025-2026 Thomas Mielke
// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using HaveOne.Dmx;

namespace HaveOne.DmxTest
{
    internal sealed class Options
    {
        public string Port;
        public int Address = 1;
        public ChannelMode Mode = ChannelMode.ElevenChannel;
        public int RateHz = 30;
        public int FrameChannels = 512;
        public bool DryRun;
        public bool List;
        public bool Probe;
        public int Baud = 250000;
        public bool Help;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].TrimStart('-', '/').ToLowerInvariant();
                switch (a)
                {
                    case "port": o.Port = Next(args, ref i).ToUpperInvariant(); break;
                    case "address": o.Address = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                    case "mode":
                        int m = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture);
                        if (m != 9 && m != 11)
                        {
                            throw new ArgumentException("-mode muss 9 oder 11 sein.");
                        }

                        o.Mode = (ChannelMode)m;
                        break;
                    case "rate": o.RateHz = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                    case "channels": o.FrameChannels = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                    case "dry": o.DryRun = true; break;
                    case "list": o.List = true; break;
                    case "probe": o.Probe = true; break;
                    case "baud": o.Baud = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                    case "help":
                    case "h":
                    case "?": o.Help = true; break;
                    default:
                        // "COM5" ohne -port ist auch erlaubt.
                        if (Regex.IsMatch(args[i], "^COM[0-9]+$", RegexOptions.IgnoreCase))
                        {
                            o.Port = args[i].ToUpperInvariant();
                            break;
                        }

                        throw new ArgumentException("Unbekannte Option: " + args[i]);
                }
            }

            return o;
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
            {
                throw new ArgumentException("Wert fehlt nach " + args[i]);
            }

            return args[++i];
        }
    }

    internal static class Program
    {
        private const string Usage =
@"DmxTest - Test fuer USB-DMX-Interface (Enttec-Pro-Protokoll) und Moving Head

Aufruf:
  DmxTest -list                      COM-Ports mit Geraetenamen anzeigen
  DmxTest -port COM5 [Optionen]      Interaktiv steuern
  DmxTest -dry [Optionen]            Trockenlauf ohne Hardware

Optionen:
  -address N     DMX-Startadresse des Moving Heads (Standard 1)
  -mode 9|11     Kanalmodus des Moving Heads (Standard 11)
  -rate HZ       Sendetakt 1..44 Hz (Standard 30)
  -channels N    Kanaele pro Frame 24..512 (Standard 512)
  -probe         Vor dem Start Seriennummer/Parameter abfragen (Label 10/3)
  -baud N        Baudrate des COM-Ports (Standard 250000, wie QLC+)";

        private const string Keys =
@"Tastenbelegung (Kleinbuchstabe = vor, Grossbuchstabe = zurueck)

 Bewegung
  Pfeile           Pan/Tilt um Schrittweite, mit Umschalt x10
  , .              Schrittweite kleiner/groesser (1..4096)
  Pos1             Pan/Tilt Mitte

 Helligkeit
  0                Dimmer aus
  1..8             Zwischenstufen: 10 20 28 38 50 66 90 130
  9                Dimmer voll (255)
  + -              Dimmer +/-16
  Leertaste        Blackout an/aus

 Farbe, Gobo, Effekte
  c C              Farbrad: Weiss, 7 Farben, 6 Mischfarben, Farbwechsel auto
  z Z              Zufallsfarbe (Rot..Pink), Wechsel alle 8 / 4 / 2 / 1 / 0,5 s
                   oder aus; c, C und Feineinstellung der Farbe schalten sie aus
  b                Zufallshelligkeit an/aus: mit jeder Farbe eine Stufe 1..9;
                   startet die Zufallsfarbe (mittel), falls sie aus ist;
                   0..9, + und - schalten sie aus
  g G              Gobo-Rad: offen, Gobo 1..7, alle mit Shake, Gobowechsel auto
  F1..F8           Gobo direkt: F1 offen, F2..F8 Gobo 1..7
  x                Shake an/aus fuer das aktuelle Gobo
  s S              Strobe: aus, langsam, mittel, schnell
  v V              Pan/Tilt-Speed: schnell, mittel, langsam, sehr langsam
  a A              Auto/Sound-Modus (DMX = normale Steuerung)

 Feineinstellung (jeder Wert 0..255 erreichbar)
  Tab, Umsch+Tab   Wert waehlen: Dimmer, Farbe, Gobo, Strobe, Speed, Modus
                   (c, g, s, v, a, 0..9, + und - waehlen ihn ebenfalls)
  Bild auf/ab      gewaehlten Wert +/-1, mit Umschalt +/-10

 Sonstiges
  k                Beliebigen Kanal direkt setzen
  r                Reset (Referenzfahrt)
  ? h              Diese Hilfe
  q Esc            Beenden (Dimmer vorher auf 0)";

        private static readonly ushort[] Steps = { 1, 4, 16, 64, 256, 1024, 4096 };

        private static int Main(string[] args)
        {
            Options o;
            try
            {
                o = Options.Parse(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                Console.Error.WriteLine();
                Console.Error.WriteLine(Usage);
                return 2;
            }

            if (o.Help)
            {
                Console.WriteLine(Usage);
                Console.WriteLine();
                Console.WriteLine(Keys);
                return 0;
            }

            if (o.List)
            {
                ListPorts();
                return 0;
            }

            IDmxOutput output;
            try
            {
                output = CreateOutput(o);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Fehler beim Oeffnen: " + ex.Message);
                return 1;
            }

            if (output == null)
            {
                return 1;
            }

            using (output)
            {
                MovingHead head;
                try
                {
                    head = new MovingHead(output, o.Address, o.Mode);
                }
                catch (ArgumentException ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return 2;
                }

                // Erst sichere Startwerte in den Puffer, dann senden. Sonst gehen kurz
                // lauter Nullen raus (Pan/Tilt fahren an den Anschlag).
                head.ApplySafeDefaults();
                var serial = output as SerialDmxOutput;
                if (serial != null)
                {
                    serial.Start();
                }

                Console.WriteLine(output.Description);
                Console.WriteLine(
                    "Moving Head: Adresse {0}, {1}-Kanal-Modus (Kanaele {0}..{2})",
                    head.Address,
                    head.ChannelCount,
                    head.Address + head.ChannelCount - 1);
                Console.WriteLine("Start mit Dimmer 0. Mit 1..9 oder + Licht einschalten. Nicht in die Lampe schauen.");
                Console.WriteLine();
                Console.WriteLine(Keys);
                Console.WriteLine();

                new Controller(head, output).Run();
            }

            return 0;
        }

        private static IDmxOutput CreateOutput(Options o)
        {
            if (o.DryRun)
            {
                return new NullDmxOutput();
            }

            string port = o.Port;
            if (port == null)
            {
                string[] ports = SerialPort.GetPortNames().Distinct().ToArray();
                if (ports.Length == 1)
                {
                    port = ports[0];
                    Console.WriteLine("Einziger COM-Port gefunden: " + port);
                }
                else
                {
                    Console.Error.WriteLine(ports.Length == 0
                        ? "Kein COM-Port gefunden. Interface eingesteckt und Treiber installiert?"
                        : "Mehrere COM-Ports gefunden, bitte mit -port waehlen:");
                    ListPorts();
                    return null;
                }
            }

            var dmx = new EnttecProOutput(port, o.RateHz, o.FrameChannels, o.Baud);
            if (o.Probe)
            {
                Console.WriteLine("Abfrage des Interfaces ...");
                Console.WriteLine(dmx.Probe());
                Console.WriteLine();
            }

            // Start() erst in Main, nachdem die Startwerte gesetzt sind.
            return dmx;
        }

        private static void ListPorts()
        {
            string[] ports = SerialPort.GetPortNames().Distinct().OrderBy(p => p).ToArray();
            var names = new Dictionary<string, string>();
            var ids = new Dictionary<string, string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                {
                    foreach (ManagementBaseObject mo in searcher.Get())
                    {
                        string name = (mo["Name"] as string) ?? string.Empty;
                        Match m = Regex.Match(name, @"\((COM[0-9]+)\)");
                        if (m.Success)
                        {
                            names[m.Groups[1].Value] = name;
                            ids[m.Groups[1].Value] = (mo["PNPDeviceID"] as string) ?? string.Empty;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("(Geraetenamen nicht verfuegbar: " + ex.Message + ")");
            }

            if (ports.Length == 0)
            {
                Console.WriteLine("Keine COM-Ports gefunden.");
                return;
            }

            foreach (string p in ports)
            {
                string name;
                string id;
                names.TryGetValue(p, out name);
                ids.TryGetValue(p, out id);
                Console.WriteLine("{0,-6} {1}", p, name ?? string.Empty);
                if (!string.IsNullOrEmpty(id))
                {
                    Console.WriteLine("       {0}{1}", id, Hint(id));
                }
            }
        }

        private static string Hint(string pnpId)
        {
            // USB-IDs: "USB\VID_xxxx&PID_yyyy", beim FTDI-Treiber "FTDIBUS\VID_xxxx+PID_yyyy".
            string id = pnpId.ToUpperInvariant().Replace('+', '&');
            if (id.Contains("VID_0403&PID_6001"))
            {
                return "   <- FTDI-Chip (Eurolite USB-DMX512 PRO, Enttec Pro u. a.)";
            }

            if (id.Contains("VID_04D8&PID_FA63"))
            {
                return "   <- vermutlich Eurolite USB-DMX512 PRO (Microchip-Variante)";
            }

            return string.Empty;
        }

        /// <summary>Interaktive Tastatursteuerung.</summary>
        private sealed class Controller
        {
            /// <summary>
            /// Dimmerwerte fuer die Tasten 0..9. Am YoKen sehen 10..15 gleich aus,
            /// sichtbare Unterschiede erst ab etwa 20.
            /// </summary>
            private static readonly byte[] DimmerKeys = { 0, 10, 20, 28, 38, 50, 66, 90, 130, 255 };

            private static readonly string[] ParamNames = { "Dimmer", "Farbe", "Gobo", "Strobe", "Speed", "Modus" };

            private readonly MovingHead head;
            private readonly IDmxOutput dmx;
            private readonly RandomColorEffect randomColor;

            // Rohwerte der Kanaele, Index = Param.
            private readonly int[] values = new int[ParamNames.Length];

            private int pan = 32768;
            private int tilt = 32768;
            private int stepIndex = 4; // 256 = ein Schritt im groben Kanal
            private Param active = Param.Dimmer;
            private bool blackout;

            public Controller(MovingHead head, IDmxOutput dmx)
            {
                this.head = head;
                this.dmx = dmx;
                this.randomColor = new RandomColorEffect(head);
                this.randomColor.DimmerLevels = DimmerKeys.Skip(1).ToArray(); // Stufen 1..9

                // Wie MovingHead.ApplySafeDefaults.
                this.values[(int)Param.Dimmer] = 0;
                this.values[(int)Param.Color] = MovingHead.Colors[0].Value;
                this.values[(int)Param.Gobo] = MovingHead.Gobos[0].Value;
                this.values[(int)Param.Strobe] = MovingHead.StrobeOpen;
                this.values[(int)Param.Speed] = 0;
                this.values[(int)Param.Auto] = MovingHead.AutoModeDmx;
            }

            private enum Param
            {
                Dimmer,
                Color,
                Gobo,
                Strobe,
                Speed,
                Auto,
            }

            public void Run()
            {
                Console.TreatControlCAsInput = true;
                this.PrintState();

                while (true)
                {
                    // Nicht blockierend warten, damit die Zufallsfarbe weiterlaeuft.
                    while (!Console.KeyAvailable)
                    {
                        if (this.randomColor.Update(DateTime.Now))
                        {
                            this.values[(int)Param.Color] = this.randomColor.CurrentColor.Value;
                            if (this.randomColor.RandomDimmer)
                            {
                                this.values[(int)Param.Dimmer] = this.randomColor.CurrentDimmer;
                            }

                            // Dimmer ueber Apply, damit ein Blackout Vorrang behaelt.
                            this.Apply();
                        }

                        Thread.Sleep(20);
                    }

                    ConsoleKeyInfo key = Console.ReadKey(true);
                    bool shift = (key.Modifiers & ConsoleModifiers.Shift) != 0;
                    int step = Steps[this.stepIndex] * (shift ? 10 : 1);

                    if (key.Key == ConsoleKey.Escape || key.KeyChar == 'q' || key.KeyChar == 'Q'
                        || (key.Key == ConsoleKey.C && (key.Modifiers & ConsoleModifiers.Control) != 0))
                    {
                        break;
                    }

                    if (key.Key >= ConsoleKey.F1 && key.Key <= ConsoleKey.F8)
                    {
                        // F1 = offen, F2..F8 = Gobo 1..7; Shake bleibt, wie er war.
                        bool shake = MovingHead.IsGoboShake(this.Get(Param.Gobo));
                        this.Set(Param.Gobo, MovingHead.GoboValue(key.Key - ConsoleKey.F1, shake));
                    }
                    else
                    {
                        switch (key.Key)
                        {
                            // Richtungen am YoKen ausprobiert: Pan-Wert steigt = dreht nach links,
                            // Tilt-Wert steigt = Kopf senkt sich.
                            case ConsoleKey.LeftArrow: this.pan += step; break;
                            case ConsoleKey.RightArrow: this.pan -= step; break;
                            case ConsoleKey.UpArrow: this.tilt -= step; break;
                            case ConsoleKey.DownArrow: this.tilt += step; break;
                            case ConsoleKey.Home: this.pan = 32768; this.tilt = 32768; break;
                            case ConsoleKey.Spacebar: this.blackout = !this.blackout; break;
                            case ConsoleKey.Tab:
                                this.active = (Param)Wrap((int)this.active + (shift ? -1 : 1), ParamNames.Length);
                                break;
                            case ConsoleKey.PageUp: this.Adjust(shift ? 10 : 1); break;
                            case ConsoleKey.PageDown: this.Adjust(shift ? -10 : -1); break;
                            default:
                                if (!this.HandleChar(key.KeyChar))
                                {
                                    continue;
                                }

                                break;
                        }
                    }

                    this.Apply();
                    this.PrintState();
                }

                Console.WriteLine("Dimmer aus, beende ...");
                this.head.SetDimmer(0);
                Thread.Sleep(300); // ein paar Frames mit Dimmer 0 senden
            }

            private bool HandleChar(char c)
            {
                if (c >= '0' && c <= '9')
                {
                    this.SetDimmer(DimmerKeys[c - '0']);
                    return true;
                }

                switch (c)
                {
                    case ',': this.stepIndex = Math.Max(0, this.stepIndex - 1); break;
                    case '.': this.stepIndex = Math.Min(Steps.Length - 1, this.stepIndex + 1); break;
                    case '+': this.SetDimmer(this.Get(Param.Dimmer) + 16); break;
                    case '-': this.SetDimmer(this.Get(Param.Dimmer) - 16); break;
                    case 'c': this.Cycle(Param.Color, MovingHead.Colors, 1); break;
                    case 'C': this.Cycle(Param.Color, MovingHead.Colors, -1); break;
                    case 'z': this.randomColor.TempoIndex++; this.active = Param.Color; break;
                    case 'Z': this.randomColor.TempoIndex--; this.active = Param.Color; break;
                    case 'b':
                    case 'B': this.ToggleRandomDimmer(); break;
                    case 'g': this.Cycle(Param.Gobo, MovingHead.Gobos, 1); break;
                    case 'G': this.Cycle(Param.Gobo, MovingHead.Gobos, -1); break;
                    case 'x':
                    case 'X': this.ToggleShake(); break;
                    case 's': this.Cycle(Param.Strobe, MovingHead.Strobes, 1); break;
                    case 'S': this.Cycle(Param.Strobe, MovingHead.Strobes, -1); break;
                    case 'v': this.Cycle(Param.Speed, MovingHead.Speeds, 1); break;
                    case 'V': this.Cycle(Param.Speed, MovingHead.Speeds, -1); break;
                    case 'a': this.Cycle(Param.Auto, MovingHead.AutoModes, 1); break;
                    case 'A': this.Cycle(Param.Auto, MovingHead.AutoModes, -1); break;
                    case 'k':
                    case 'K': this.SetRawChannel(); break;
                    case 'r':
                    case 'R': this.Reset(); break;
                    case '?':
                    case 'h':
                    case 'H': Console.WriteLine(Keys); break;
                    default: return false;
                }

                return true;
            }

            private byte Get(Param p)
            {
                return (byte)this.values[(int)p];
            }

            /// <summary>Setzt einen Wert und macht ihn zum gewaehlten (fuer Bild auf/ab).</summary>
            private void Set(Param p, int value)
            {
                this.values[(int)p] = Clamp(value, 0, 255);
                this.active = p;
                if (p == Param.Color)
                {
                    // Farbe von Hand gewaehlt: Zufall aus (auch die Zufallshelligkeit).
                    this.randomColor.TempoIndex = 0;
                }
                else if (p == Param.Dimmer)
                {
                    // Helligkeit von Hand gewaehlt: Zufallshelligkeit aus, Zufallsfarbe laeuft weiter.
                    this.randomColor.RandomDimmer = false;
                }
            }

            private void ToggleRandomDimmer()
            {
                bool on = !this.randomColor.RandomDimmer;
                if (on && !this.randomColor.IsActive)
                {
                    this.randomColor.TempoIndex = 3; // mittel
                }

                this.randomColor.RandomDimmer = on;
                this.active = Param.Dimmer;
                if (on)
                {
                    this.blackout = false;
                }
            }

            private void SetDimmer(int value)
            {
                this.Set(Param.Dimmer, value);
                if (value > 0)
                {
                    this.blackout = false;
                }
            }

            /// <summary>Zum naechsten/vorigen Bereich der Liste springen.</summary>
            private void Cycle(Param p, NamedValue[] list, int direction)
            {
                int i = MovingHead.IndexOf(list, this.Get(p));
                if (i < 0)
                {
                    // Wert ausserhalb aller Bereiche (z. B. Strobe 0..9): vorwaerts beim ersten anfangen.
                    i = direction > 0 ? -1 : 0;
                }

                this.Set(p, list[Wrap(i + direction, list.Length)].Value);
            }

            private void Adjust(int delta)
            {
                if (this.active == Param.Dimmer)
                {
                    this.SetDimmer(this.Get(Param.Dimmer) + delta);
                }
                else
                {
                    this.Set(this.active, this.Get(this.active) + delta);
                }
            }

            private void ToggleShake()
            {
                byte v = this.Get(Param.Gobo);
                int gobo = MovingHead.GoboIndex(v);
                this.Set(Param.Gobo, MovingHead.GoboValue(gobo < 0 ? 0 : gobo, !MovingHead.IsGoboShake(v)));
            }

            private void Apply()
            {
                this.pan = Clamp(this.pan, 0, 65535);
                this.tilt = Clamp(this.tilt, 0, 65535);

                this.head.SetPanTilt((ushort)this.pan, (ushort)this.tilt);
                this.head.SetDimmer(this.blackout ? (byte)0 : this.Get(Param.Dimmer));
                this.head.SetColor(this.Get(Param.Color));
                this.head.SetGobo(this.Get(Param.Gobo));
                this.head.SetStrobe(this.Get(Param.Strobe));
                this.head.SetSpeed(this.Get(Param.Speed));
                this.head.SetAutoMode(this.Get(Param.Auto));
            }

            private void SetRawChannel()
            {
                Console.Write("Kanal und Wert (z. B. \"5 128\"), leer = abbrechen: ");
                string line = Console.ReadLine();
                if (string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                string[] parts = line.Split(new[] { ' ', '=', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                int ch;
                int val;
                if (parts.Length == 2
                    && int.TryParse(parts[0], out ch) && ch >= 1 && ch <= DmxUniverse.ChannelCount
                    && int.TryParse(parts[1], out val) && val >= 0 && val <= 255)
                {
                    this.dmx.Set(ch, (byte)val);
                    this.TakeOver(ch, val);
                    Console.WriteLine("Kanal {0} = {1}", ch, val);
                }
                else
                {
                    Console.WriteLine("Ungueltige Eingabe.");
                }
            }

            /// <summary>Direkt gesetzten Kanal des Moving Heads in den Zustand uebernehmen.</summary>
            private void TakeOver(int ch, int val)
            {
                MovingHead h = this.head;
                if (ch == h.PanChannel) { this.pan = (val << 8) | (this.pan & 0xFF); }
                else if (ch == h.PanFineChannel) { this.pan = (this.pan & 0xFF00) | val; }
                else if (ch == h.TiltChannel) { this.tilt = (val << 8) | (this.tilt & 0xFF); }
                else if (ch == h.TiltFineChannel) { this.tilt = (this.tilt & 0xFF00) | val; }
                else if (ch == h.DimmerChannel) { this.SetDimmer(val); }
                else if (ch == h.ColorChannel) { this.Set(Param.Color, val); }
                else if (ch == h.GoboChannel) { this.Set(Param.Gobo, val); }
                else if (ch == h.StrobeChannel) { this.Set(Param.Strobe, val); }
                else if (ch == h.SpeedChannel) { this.Set(Param.Speed, val); }
                else if (ch == h.AutoChannel) { this.Set(Param.Auto, val); }

                // Reset-Kanal und fremde Kanaele bleiben, wie gesetzt.
            }

            private void Reset()
            {
                Console.Write("Moving Head zuruecksetzen? (j/n) ");
                ConsoleKeyInfo k = Console.ReadKey(true);
                Console.WriteLine(k.KeyChar);
                if (k.KeyChar != 'j' && k.KeyChar != 'J' && k.KeyChar != 'y' && k.KeyChar != 'Y')
                {
                    return;
                }

                Console.WriteLine("Reset-Kanal 3 s auf 255 ...");
                this.head.SetReset(true);
                Thread.Sleep(3000);
                this.head.SetReset(false);
                Console.WriteLine("Reset-Kanal wieder 0. Das Geraet faehrt jetzt seine Referenzfahrt.");
            }

            private void PrintState()
            {
                Console.WriteLine(
                    "Pan {0,5} Tilt {1,5} Schritt {2,4}{3}   Bild auf/ab: {4}",
                    this.pan,
                    this.tilt,
                    Steps[this.stepIndex],
                    this.blackout ? "   BLACKOUT" : string.Empty,
                    ParamNames[(int)this.active]);
                Console.WriteLine(
                    "  {0} | {1} | {2} | {3} | {4} | {5}",
                    this.Show(Param.Dimmer, this.DescribeDimmer()),
                    this.Show(Param.Color, this.DescribeColor()),
                    this.Show(Param.Gobo, MovingHead.DescribeGobo(this.Get(Param.Gobo))),
                    this.Show(Param.Strobe, MovingHead.DescribeStrobe(this.Get(Param.Strobe))),
                    this.Show(Param.Speed, MovingHead.DescribeSpeed(this.Get(Param.Speed))),
                    this.Show(Param.Auto, MovingHead.DescribeAutoMode(this.Get(Param.Auto))));
                Console.WriteLine(
                    "  DMX {0}..{1}: {2}   [{3}]",
                    this.head.Address,
                    this.head.Address + this.head.ChannelCount - 1,
                    string.Join(" ", this.head.ReadRawValues().Select(v => v.ToString().PadLeft(3)).ToArray()),
                    this.dmx.Status);
            }

            private string DescribeDimmer()
            {
                string level = MovingHead.DescribeDimmer(this.Get(Param.Dimmer));
                return this.randomColor.RandomDimmer ? "Zufall, " + level : level;
            }

            private string DescribeColor()
            {
                string name = MovingHead.DescribeColor(this.Get(Param.Color));
                return this.randomColor.IsActive
                    ? string.Format("Zufall {0}, {1}", this.randomColor.TempoName, name)
                    : name;
            }

            /// <summary>"Gobo: Gobo 3 (28)", der gewaehlte Wert mit Stern.</summary>
            private string Show(Param p, string description)
            {
                return string.Format(
                    "{0}{1}: {2} ({3})",
                    p == this.active ? "*" : string.Empty,
                    ParamNames[(int)p],
                    description,
                    this.Get(p));
            }

            private static int Wrap(int value, int count)
            {
                return ((value % count) + count) % count;
            }

            // Math.Clamp gibt es in .NET Framework 4.8 nicht.
            private static int Clamp(int value, int min, int max)
            {
                return value < min ? min : (value > max ? max : value);
            }
        }
    }
}
