# HaveOne

Habitat Augmented Virtuality Experiment One: Using a Kinect One to aid communication on the 40c3's Bits&Bäume / about:freedom habitat.

HaveOne started from the DiscreteGestureBasics-WPF sample of the Kinect SDK 2.0; its code has been replaced since.

## Goal

A Kinect v2 tracks people. Two of them play 3D-Pong on the screen for a team of the habitat, and a mini moving head, driven via DMX from a Windows PC, brings the game onto the floor: the shadow of the ball, the edge of the court, the winner. There is no fog machine, only the spot on the floor can be seen.

## Screenshots

Taken with simulated players (F1/F2), without a Kinect. The QR codes of the badges have been made unrecognizable.

| | |
|---|---|
| ![Team selection: two players with a logo in their hand, the info text of the team above and the signpost below](Images/Readme/team-selection.png)<br>Team selection with info text and [signpost](#signpost) | ![The game: two wire frames with their paddles in the court, the ball in the middle](Images/Readme/game.png)<br>The game |
| ![The winner, the latest matches of the two teams and the badges](Images/Readme/winner.png)<br>The winner and the badges | ![Ranking of the test matches with two teams](Images/Readme/ranking.png)<br>Ranking, here just after the test match |

## Hardware and software

| Part | Details |
|---|---|
| Sensor | Kinect v2 (Xbox One) with Windows adapter |
| PC | Windows (required by the Kinect SDK 2.0), .NET Framework 4.8. Demo without Kinect support available as self-contained Linux build |
| Moving head | "YoKen" 60 W LED mini moving head (spot), 7 colors + white, 7 gobos + open, pan 540°, tilt 205°, 9 or 11 DMX channels |
| DMX interface | Eurolite USB-DMX512 PRO |

### DMX interface notes (verified)

- Shows up as an FTDI chip ("FT232R USB UART", VID 0403, PID 6001) with a virtual COM port.
- Protocol: Enttec DMX USB Pro, label 6 ("Send DMX"). In QLC+ the mode "Pro RX/TX" works.
- The baud rate matters: **250000 baud, 8N2**. Nothing reaches the fixture at 57600 baud.
- **Do not run it through a USB hub.** On the hub, frames were sent without errors but the fixture did not react.
- Send at a fixed rate (30–40 Hz) from a timer, not on every Kinect frame, to avoid buffer overruns in the interface.
- Accessories: DMX terminator in the fixture's DMX OUT; the interface goes into DMX IN (male XLR on this fixture).

### Moving head notes

- Only the fixed gobos on the gobo wheel can be projected; no custom images or animation. Colors are a fixed color wheel, no RGB mixing.
- The stepper motors are rather slow and audible; the beam lags behind fast movements.
- For light output: dimmer > 9, strobe ≥ 250 ("strobe off"), auto/sound channel < 60 (DMX mode), sound mode off in the fixture menu.
- Direction (measured): increasing pan turns the head left, increasing tilt lowers it.

Channel table, fixture menu and addressing: see [DmxTest/README.md](DmxTest/README.md).

## Projects

- `HaveOne.sln` / `HaveOne.csproj`: the Kinect application (WPF, .NET Framework 4.8, Kinect SDK 2.0).
- [`DmxTest/`](DmxTest/): stand-alone console tool that drives the moving head from the keyboard, to test the DMX interface without the Kinect. Same target framework and C# 7.3, because the WPF project uses the classes in `DmxTest/Dmx/` (`IDmxOutput`, `EnttecProOutput`, `MovingHead`), too.

```powershell
dotnet build DmxTest\DmxTest.csproj
DmxTest\bin\Debug\net48\DmxTest.exe -list
DmxTest\bin\Debug\net48\DmxTest.exe -port COM7
```

### Without a Kinect

If no Kinect v2 is found within 3 seconds, the app runs on its own clock and shows a short message in the middle of the screen. F1 and F2 switch player 1 and 2 between off, bot and mouse, so the whole game can be tried out on a developer machine. Without a sensor, the picture of the sensor is approximated with the typical lens of a Kinect v2, because the SDK's coordinate mapper needs a connected sensor.

## Tournament

Visitors play 3D-Pong for the teams (assemblies) of the habitat. There is no schedule: anybody can play for any team at any time.

While a player area is free, spectators may grab logos in the middle as well, to read about the teams: the info is shown in a free player area, the one on the spectator's side if both are free. They cannot take the logos out of the middle or choose a team.

- A round lasts one day, from 6:00 to 6:00.
- Each pairing of two teams is worth 10 points per round, shared according to the matches won (rounded half up). A team only reaches the maximum by playing all others.
- Logos on the start screen shrink with the logarithm of the matches their team has played in this round: 25 % after 10 matches, at most 50 %. When a player has chosen a team, all teams that have not played against it in this round grow by 25 % and shiver now and then.
- After a match: the winner, the last 5 matches of the pairing and the congress badge for taking part; after the first match of the pairing in this round also the hidden badge for the winner. Then the ranking. While nobody is a player (there are only spectators, or nobody at all) and no spectator reads about a team, the start screen fades over every 37 seconds, by turns, to the ranking (8 seconds) and to three rallies of two bots, which do not count for anything. As soon as somebody raises an arm during the rallies, the start screen is back at once. The ranking does not appear before the first match of a round, unless there have been matches with simulated players in this round: then their ranking is shown, marked in red as a test. Without a ranking, there are only the rallies.

Everything is kept in `Documents\HaveOne` (or the folder in the environment variable `HAVEONE_DATA`):

| File | Content |
|---|---|
| `matches.csv` | one line per finished match, written to the disk as soon as it is decided. May be corrected by hand while the app is not running. |
| `matches-test.csv` | matches with simulated players (F1/F2), which do not count |
| `spot.xml` | settings and calibration of the [moving head](#moving-head); only written by the calibration |
| `logs\` | wire frame and spot logs for development, until 26 December 2026 (see below) |
| `badges\teilgenommen.png`, `badges\gewinner.png` | pictures of the QR codes; not in the repository, because whoever has the codes can collect the badges. Read when the app starts. |

The rules are constants in `Tournament.cs`, the display times in `PongPhase.cs` and `TeamSelectionPhase.cs`.

## German and English

The congress is bilingual, so is the installation. Every text on the screen exists in German and English (`Lang.Pair` in `Lang.cs`), and all of them fade to the other language at the same time: every 6 seconds, the info texts of the teams every 15 seconds. The English info texts are in `Assemblies.xml`, as `<info lang="en">` beside the German `<info>`.

## Signpost

Below the info text of a team, a small floor plan of the habitat shows where the assembly is, in the color of the player, and where HaveOne is ("you are here"). `Floorplan.cs` draws it from `Floorplan.xml`: the areas of the habitat, the furniture of the assembly on top, then the marker. The shapes were taken from the plan of the hall in Rayon (layers `area_*` and `as_*`), in meters. An assembly without an entry there has no signpost.

## Guide and privacy statement

Two buttons at the bottom of the frame with the logos open a guide ("?") and the privacy statement (padlock), German on the left and English on the right. They are pressed like logos are grabbed: a fist on the button; an open hand over it lights it up and says so. The page fades in over the whole screen; a fist on the same button closes it, on the other one switches to the other page. It also closes when somebody raises an arm, when nobody has been seen for 5 seconds, and after 5 minutes. Players can always use the buttons, spectators while a player area is free. Both pages also show the address of this repository with a QR code. The texts are in `InfoPages.cs`.

What the privacy statement says has to stay true: while visitors are there, only the tournament files above are written, and nothing is sent anywhere. The computer is operated offline, and its disk is erased after the congress. The note on the telemetry of Microsoft is required by the license terms of the Kinect SDK 2.0. The wire frame logs for development (`logs\grab-*.csv`, `logs\frames-*.csv`, `logs\spot-*.csv` in the data folder) are written no more from 27 December 2026 on (`TelemetryEnds` in `Scene.cs`); a log that is open at midnight is closed then.

## Setup

`HaveOne.iss` (Inno Setup 6) packs the Release|x64 build into `Setup\HaveOne-Setup-<version>.exe`, German and English. It needs the Kinect for Windows SDK 2.0 on the build machine, because it takes the Kinect for Windows Runtime 2.0 from there: the setup installs it if it is missing (HaveOne needs it even without a sensor). The pictures of the badges are not in the setup; they go into `Documents\HaveOne\badges`, which the setup creates.

```powershell
msbuild HaveOne.sln /t:Rebuild /p:Configuration=Release /p:Platform=x64
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" HaveOne.iss
```

The setup and `HaveOne.exe` are signed with the sign tool `winsdk10sha256` configured in the Inno Setup IDE (Tools > Configure Sign Tools). For a test without signing: `ISCC /DNoSign HaveOne.iss`.

## Moving head

The spot lights up the floor in front of the installation. What it shows depends on what is on the screen (`SpotDirector.cs`, chosen in `Scene.DirectSpot`):

| On the screen | On the floor |
|---|---|
| Game, and the rallies of the bots on the start screen | the light green shadow of the ball, between the real players |
| Signpost of a team | the own place in red in front of the installation, pulsing together with the marker in the plan |
| Somebody is asked to play | faint and shaking at their feet; if two are meant, by turns |
| Setting up the court | along the edge of the court again and again, each player's side in their color |
| The winner | circles around their feet in their color and flickers (at most three times per second, as faster flashes may cause seizures) |

Otherwise the lamp is dark. It is also dark on the way from one of these to the next, and while a wheel turns. Only on the way along the edge of the court it never goes out: the fixture cannot mix colors, so the color wheel turns halfway between the players. Violet players get blue light.

The interface is found by itself (the first FTDI chip "FT232R") and again after it was unplugged. Without it, and before the first calibration, everything else works the same.

### Where to put it

- Hanging is best, **not straight above the court**: below the lamp the pan motor has to turn fast for a small way on the floor.
- It **cannot stand upright**: with a tilt range of 205° the beam only gets 12.5° below the horizon, so at a height of 1 m it reaches the floor 4.5 m away. Tip the whole fixture forward by about 45° or lay it on its side.
- The beam has to go down by at least 20°, or the lamp stays dark there, so that nobody is blinded. Only a lamp lower than 1.2 m may shine flatter, as its beam is below the eyes of a standing adult; mind children.
- Points the motors cannot reach are replaced by the nearest ones they can reach, so the spot stays on, but it is not where the ball is. If it often stops at an edge, tip the fixture further towards it and calibrate again.
- In the menu of the fixture: 11 channels, start address 1, sound mode off, and `bLAnd` on `bLAc`, so that it is dark when HaveOne is not running.

### Calibration (F12)

Somebody walks over the court and brings the spot to their own feet in several places. From this, the app computes where the lamp is and how it is turned (`SpotModel.cs`), so nothing has to be measured. The game rests meanwhile.

1. Press F12 and step onto the court. The spot shows gobo 1. The last line on the screen tells whether the lamp stands or hangs; the key H changes it, as up and down, left and right change places then.
2. Bring the spot to your feet with your arms. The longer you hold an arm, the faster it gets, so a short gesture is a small step:

   | | right arm | left arm |
   |---|---|---|
   | up | spot higher | spot lower |
   | out to the side | turns to the right | turns to the left |

3. Raise both arms for a second: the light turns green, the point is stored. To begin again, cross your arms to an X in front of your chest, hands up, for two seconds: the light turns red, all points are removed. (Folded arms do nothing.)
4. Do this at the corners of the court, then in between. From the fourth point on, the spot follows your feet and only has to be corrected. At least 4 points, better 6. The screen shows how well they fit together.
5. F12 saves and ends the calibration. With less than 4 points, or if they do not fit together, the old one stays.

The arrow keys do the same as the arms. Backspace removes the last point, Delete starts from scratch with the motors in the middle. Every point is saved at once, also if there are less than 4 yet. The next calibration goes on with them: points can be added or corrected, a new one replaces an old one within 30 cm.

**Whenever the lamp or the sensor has been moved, remove all points (arms crossed or Delete) and calibrate again.**

### Settings

`spot.xml` in the data folder is written by the calibration. It may be edited while the app is not running:

```xml
<spot port="auto" address="1" channels="11" brightness="1" lead="0.12" mount="hanging">
  <marker right="0" back="1.2" />
  <invitation gobo="1" />
  <points ... />
  <calibration ... />
</spot>
```

`port` is `auto`, `off` or e.g. `COM5`. `mount` is `standing` (the default) or `hanging`, see the key H above. `lead` is how many seconds the shadow of the ball is ahead, because the motors are late. `marker` is the own place, in meters to the right of the sensor (looking at it) and away from it. `gobo` is the one that shakes at the feet (0 = open, 1 to 7).

## Architecture

```
Kinect v2 --(SDK 2.0, BodyFrame)--> MainWindow --> Scene --> screen
                                                     |
                                                     +--> SpotDirector --> SpotModel --> SpotLight --(USB-DMX interface)--> moving head
                                                          what and where   pan and tilt   color, dimmer
```

`SpotLight` fills a buffer with 512 channels, which a thread of its own sends 40 times per second. The classes for DMX in `DmxTest/Dmx/` belong to both projects.

## Safety

- Moving heads are very bright: always aim at the floor/feet, never at head height. `SpotDirector` only aims at points on the floor; keep it that way. During the calibration, the spot goes wherever it is sent to, with less light.
- Mount the fixture securely (clamp plus safety cable), preferably high and steep above the area so the gobo is not stretched into an oval.
- Dark room and light floor; 60 W LED has little effect otherwise.

## License

GNU Affero General Public License, version 3 or later, see [LICENSE](LICENSE), with an additional permission for the Kinect SDK. The logos of the assemblies, the fonts and the plan of the hall are not covered by it, see [NOTICE.md](NOTICE.md).
