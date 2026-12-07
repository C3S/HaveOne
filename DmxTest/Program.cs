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
@"Tasten:
  Pfeile         Pan/Tilt um Schrittweite, mit Umschalt x10
  , .            Schrittweite kleiner/groesser
  Pos1           Pan/Tilt Mitte
  + -            Dimmer +/-16      0 = Dimmer aus, 9 = voll
  c / C          Farbe vor/zurueck
  g / G          Gobo vor/zurueck
  s              Strobe durchschalten (aus/langsam/mittel/schnell)
  v              Pan/Tilt-Speed durchschalten
  a              Auto/Sound-Modus durchschalten (DMX = normale Steuerung)
  k              Beliebigen Kanal direkt setzen
  r              Reset des Moving Heads
  Leertaste      Blackout an/aus
  ?              Diese Hilfe
  q / Esc        Beenden (Dimmer vorher auf 0)";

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
                Console.WriteLine("Start mit Dimmer 0. Mit 9 oder + Licht einschalten. Nicht in die Lampe schauen.");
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
            private readonly MovingHead head;
            private readonly IDmxOutput dmx;

            private int pan = 32768;
            private int tilt = 32768;
            private int stepIndex = 4; // 256 = ein Schritt im groben Kanal
            private int dimmer;
            private int color;
            private int gobo;
            private int strobe;
            private int speed;
            private int auto;
            private bool blackout;

            public Controller(MovingHead head, IDmxOutput dmx)
            {
                this.head = head;
                this.dmx = dmx;
            }

            public void Run()
            {
                Console.TreatControlCAsInput = true;
                this.PrintState();

                while (true)
                {
                    ConsoleKeyInfo key = Console.ReadKey(true);
                    bool shift = (key.Modifiers & ConsoleModifiers.Shift) != 0;
                    int step = Steps[this.stepIndex] * (shift ? 10 : 1);

                    if (key.Key == ConsoleKey.Escape || key.KeyChar == 'q' || key.KeyChar == 'Q'
                        || (key.Key == ConsoleKey.C && (key.Modifiers & ConsoleModifiers.Control) != 0))
                    {
                        break;
                    }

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
                        default:
                            if (!this.HandleChar(key.KeyChar))
                            {
                                continue;
                            }

                            break;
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
                switch (c)
                {
                    case ',': this.stepIndex = Math.Max(0, this.stepIndex - 1); break;
                    case '.': this.stepIndex = Math.Min(Steps.Length - 1, this.stepIndex + 1); break;
                    case '+': this.dimmer += 16; this.blackout = false; break;
                    case '-': this.dimmer -= 16; break;
                    case '0': this.dimmer = 0; break;
                    case '9': this.dimmer = 255; this.blackout = false; break;
                    case 'c': this.color = Wrap(this.color + 1, MovingHead.Colors.Length); break;
                    case 'C': this.color = Wrap(this.color - 1, MovingHead.Colors.Length); break;
                    case 'g': this.gobo = Wrap(this.gobo + 1, MovingHead.Gobos.Length); break;
                    case 'G': this.gobo = Wrap(this.gobo - 1, MovingHead.Gobos.Length); break;
                    case 's':
                    case 'S': this.strobe = Wrap(this.strobe + 1, MovingHead.Strobes.Length); break;
                    case 'v':
                    case 'V': this.speed = Wrap(this.speed + 1, MovingHead.Speeds.Length); break;
                    case 'a':
                    case 'A': this.auto = Wrap(this.auto + 1, MovingHead.AutoModes.Length); break;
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

            private void Apply()
            {
                this.pan = Clamp(this.pan, 0, 65535);
                this.tilt = Clamp(this.tilt, 0, 65535);
                this.dimmer = Clamp(this.dimmer, 0, 255);

                this.head.SetPanTilt((ushort)this.pan, (ushort)this.tilt);
                this.head.SetDimmer(this.blackout ? (byte)0 : (byte)this.dimmer);
                this.head.SetColor(MovingHead.Colors[this.color].Value);
                this.head.SetGobo(MovingHead.Gobos[this.gobo].Value);
                this.head.SetStrobe(MovingHead.Strobes[this.strobe].Value);
                this.head.SetSpeed(MovingHead.Speeds[this.speed].Value);
                this.head.SetAutoMode(MovingHead.AutoModes[this.auto].Value);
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
                    // Gilt bis zur naechsten Taste, die diesen Kanal ueber das Geraetemodell setzt.
                    this.dmx.Set(ch, (byte)val);
                    Console.WriteLine("Kanal {0} = {1}", ch, val);
                }
                else
                {
                    Console.WriteLine("Ungueltige Eingabe.");
                }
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
                    "Pan {0,5} Tilt {1,5} Schritt {2,4} | Dimmer {3,3}{4} | {5} | {6} | Strobe {7} | Speed {8} | Modus {9}",
                    this.pan,
                    this.tilt,
                    Steps[this.stepIndex],
                    this.dimmer,
                    this.blackout ? " (Blackout)" : string.Empty,
                    MovingHead.Colors[this.color].Name,
                    MovingHead.Gobos[this.gobo].Name,
                    MovingHead.Strobes[this.strobe].Name,
                    MovingHead.Speeds[this.speed].Name,
                    MovingHead.AutoModes[this.auto].Name);
                Console.WriteLine(
                    "  DMX {0}..{1}: {2}   [{3}]",
                    this.head.Address,
                    this.head.Address + this.head.ChannelCount - 1,
                    string.Join(" ", this.head.ReadRawValues().Select(v => v.ToString().PadLeft(3)).ToArray()),
                    this.dmx.Status);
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
