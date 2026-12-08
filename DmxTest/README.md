# DmxTest

Stand-alone-Konsolenprogramm zum Testen des USB-DMX-Interfaces (Eurolite USB-DMX512 PRO, Enttec-Pro-Protokoll) mit dem Moving Head, ohne Kinect.

- Ziel: .NET Framework 4.8, C# 7.3, wie `DiscreteGestureBasics-WPF.csproj`.
- Die Dateien in `Dmx/` (`IDmxOutput`, `EnttecProOutput`, `NullDmxOutput`, `MovingHead`) sind für die Übernahme ins WPF-Projekt gedacht (Namespace `HaveOne.Dmx`, nur `System.IO.Ports` aus `System.dll`).
- `Program.cs` enthält nur die Tastatursteuerung.

## Bauen und starten

```powershell
dotnet build DmxTest\DmxTest.csproj
DmxTest\bin\Debug\net48\DmxTest.exe -list
DmxTest\bin\Debug\net48\DmxTest.exe -port COM7 -probe -address 1 -mode 11
```

Alternativ `DmxTest.csproj` in Visual Studio öffnen. `DmxTest.exe -help` zeigt alle Optionen und Tasten; die Tastenbelegung steht auch beim Start und mit `?` jederzeit im Fenster.

## Moving Head (YoKen 60 W Spot): Kanalbelegung

| Funktion | Werte | 9 Kanäle | 11 Kanäle |
|---|---|---|---|
| Pan | 0–255 | 1 | 1 |
| Pan Fine | 0–255 | – | 2 |
| Tilt | 0–255 | 2 | 3 |
| Tilt Fine | 0–255 | – | 4 |
| Farbrad | 0–9 Weiß, 10er-Schritte: Rot, Grün, Blau, Gelb, Orange, Hellblau, Pink, Mischfarben bis 139; 140–255 Auto | 3 | 5 |
| Gobo-Rad | 0–7 offen, 8er-Schritte Gobo 1–7, 64–127 dasselbe mit Shake, 128–255 Auto | 4 | 6 |
| Strobe | 0–9 ohne Funktion, 10–249 langsam→schnell, **250–255 Strobe aus** | 5 | 7 |
| Master-Dimmer | 0–9 aus, 10–255 dunkel→hell | 6 | 8 |
| Pan/Tilt-Speed | 0 schnell → 255 langsam | 7 | 9 |
| Auto/Sound | **0–59 DMX-Betrieb**, 60–159 Auto 3..0, 160–255 Sound 3..0 | 8 | 10 |
| Reset | 250–255 Reset | 9 | 11 |

Damit Licht kommt: Dimmer > 9, Strobe ≥ 250, Auto/Sound < 60.

Adressierung: Gerät *n* bekommt Startadresse 1 + (n−1)·Kanalzahl, also im 11-Kanal-Modus 1, 12, 23, 34, im 9-Kanal-Modus 1, 10, 19, 28.

## Moving Head: Menü am Gerät

Bedienung: MENU (entsperrt das Display bzw. öffnet das Hauptmenü), UP/DOWN blättern, ENTER wählt aus, UP/DOWN ändert, ENTER bestätigt, MENU verlässt das Menü jederzeit.

| Menü | Optionen | Bedeutung |
|---|---|---|
| `A001` | 001–512 | DMX-Startadresse |
| `CHnd` | CH 9 / CH 11 | Kanalmodus |
| `SLnd` | AUTO, SH1, SH2 | Auto-Run-Modus |
| `SHnd` | SH0–SH3 | Show-Modus |
| `SoUd` | ON / OFF | Sound-Modus (muss für DMX aus sein) |
| `SEns` | 0–99 | Mikrofon-Empfindlichkeit |
| `bLAnd` | bLAc, Auto, SOun, HoLd | Verhalten ohne DMX-Signal (Interpretation, Tabelle im Handbuch verrutscht) |
| `LEd` | ON / OFF | Display-Beleuchtung |
| `dISP` | | Display normal / gedreht |
| `rPAN` | | Pan normal / invertiert |
| `rtiL` | | Tilt normal / invertiert |
| `REST` | | Motoren zurücksetzen |

Offset-Menü (Nullposition von Pan, Tilt, Farb- und Goborad): MENU, dann ENTER mindestens 5 s halten, mit UP/DOWN „Pan Offset“ usw. wählen, ENTER, einstellen, ENTER, MENU 1 s halten zum Verlassen.

Pan-Bereich 540°, Tilt-Bereich 205° (technische Daten). Ein Schritt im groben Kanal sind also etwa 2,1° Pan bzw. 0,8° Tilt.

Richtung (ausprobiert): Pan-Wert steigt = Kopf dreht nach links, Tilt-Wert steigt = Kopf senkt sich. Die Pfeiltasten im Testprogramm sind entsprechend belegt.

## Interface: Eurolite USB-DMX512 PRO (verifiziert 2026-12-07)

- Meldet sich als FTDI-Chip „FT232R USB UART“ (VID 0403, PID 6001), Windows legt einen COM-Port an (hier COM7).
- Protokoll: Enttec Pro, Label 6 („Send DMX“). In QLC+ funktioniert der Modus „Pro RX/TX“.
- **Baudrate zählt:** 250000 Baud, 8N2 (wie QLC+). Mit 57600 Baud kommt nichts an.
- Auf Abfragen (Label 3, Label 10) kam bei 57600 Baud keine Antwort; bei 250000 Baud noch nicht geprüft. `-probe` ist nur informativ.
- **Nicht über den USB-Hub betreiben:** Am Hub wurde fehlerfrei gesendet, die Lampe reagierte aber nicht. Direkt am PC geht es.
