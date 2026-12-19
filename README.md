# HaveOne

Habitat Augmented Virtuality Experiment One: Using a Kinect One to aid communication on the 40c3's Bits&Bäume / about:freedom habitat.

HaveOne started from the DiscreteGestureBasics-WPF sample of the Kinect SDK 2.0; its code has been replaced since.

## Goal

A Kinect v2 tracks people. A mini moving head, driven via DMX from a Windows PC, follows a person with its light spot on the floor and reacts to gestures (color, gobo, dimmer). There is no fog machine: the effect is a gobo symbol projected onto the floor.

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
- [`DmxTest/`](DmxTest/): stand-alone console tool that drives the moving head from the keyboard, to test the DMX interface without the Kinect. Same target framework and C# 7.3, so the classes in `DmxTest/Dmx/` (`IDmxOutput`, `EnttecProOutput`, `MovingHead`) can be used in the WPF project unchanged.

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
| `logs\` | wire frame logs for development, until 26 December 2026 (see below) |
| `badges\teilgenommen.png`, `badges\gewinner.png` | pictures of the QR codes; not in the repository, because whoever has the codes can collect the badges. Read when the app starts. |

The rules are constants in `Tournament.cs`, the display times in `PongPhase.cs` and `TeamSelectionPhase.cs`.

## German and English

The congress is bilingual, so is the installation. Every text on the screen exists in German and English (`Lang.Pair` in `Lang.cs`), and all of them fade to the other language at the same time: every 6 seconds, the info texts of the teams every 15 seconds. The English info texts are in `Assemblies.xml`, as `<info lang="en">` beside the German `<info>`.

## Signpost

Below the info text of a team, a small floor plan of the habitat shows where the assembly is, in the color of the player, and where HaveOne is ("you are here"). `Floorplan.cs` draws it from `Floorplan.xml`: the areas of the habitat, the furniture of the assembly on top, then the marker. The shapes were taken from the plan of the hall in Rayon (layers `area_*` and `as_*`), in meters. An assembly without an entry there has no signpost.

## Guide and privacy statement

Two buttons at the bottom of the frame with the logos open a guide ("?") and the privacy statement (padlock), German on the left and English on the right. They are pressed like logos are grabbed: a fist on the button; an open hand over it lights it up and says so. The page fades in over the whole screen; a fist on the same button closes it, on the other one switches to the other page. It also closes when somebody raises an arm, when nobody has been seen for 5 seconds, and after 5 minutes. Players can always use the buttons, spectators while a player area is free. Both pages also show the address of this repository with a QR code. The texts are in `InfoPages.cs`.

What the privacy statement says has to stay true: only the tournament files above are written, and nothing is sent anywhere. The computer is operated offline, and its disk is erased after the congress. The note on the telemetry of Microsoft is required by the license terms of the Kinect SDK 2.0. The wire frame logs for development (`logs\grab-*.csv`, `logs\frames-*.csv` in the data folder) are written no more from 27 December 2026 on (`TelemetryEnds` in `Scene.cs`); a log that is open at midnight is closed then.

## Setup

`HaveOne.iss` (Inno Setup 6) packs the Release|x64 build into `Setup\HaveOne-Setup-<version>.exe`, German and English. It needs the Kinect for Windows SDK 2.0 on the build machine, because it takes the Kinect for Windows Runtime 2.0 from there: the setup installs it if it is missing (HaveOne needs it even without a sensor). The pictures of the badges are not in the setup; they go into `Documents\HaveOne\badges`, which the setup creates.

```powershell
msbuild HaveOne.sln /t:Rebuild /p:Configuration=Release /p:Platform=x64
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" HaveOne.iss
```

The setup and `HaveOne.exe` are signed with the sign tool `winsdk10sha256` configured in the Inno Setup IDE (Tools > Configure Sign Tools). For a test without signing: `ISCC /DNoSign HaveOne.iss`.

## Architecture

```
Kinect v2 --(SDK 2.0, BodyFrame)--> C# app --(SerialPort)--> USB-DMX interface --(XLR)--> moving head
                                      |
                                      +-- skeleton -> target point on the floor -> pan/tilt
                                      +-- HandState -> color/gobo/dimmer
```

Building blocks:

1. **Kinect input:** BodyFrame reader (exists). Provides joints, `HandState` and `FloorClipPlane` per frame.
2. **Target selection:** pick one person (e.g. the closest or the first tracked).
3. **Smoothing:** `smoothed += 0.2 * (new - smoothed)` on the target point.
4. **Geometry:** project the target onto the floor and compute pan/tilt relative to the fixture position (see below).
5. **DMX output:** 512-channel buffer, sent by a timer at a fixed rate.
6. **Gestures:** `HandState` open/closed/lasso switches gobo, color, dimmer.
7. **Calibration:** pan/tilt offsets and fixture position in a configuration file, not in code (also COM port, channel numbers, send rate).

### Geometry: person → pan/tilt

`BodyFrame.FloorClipPlane` gives the floor plane A·x + B·y + C·z + W = 0, with (A, B, C) the "up" normal and W the height of the Kinect above the floor. This makes the coordinate system independent of the Kinect's tilt.

```csharp
// floor = bodyFrame.FloorClipPlane (x, y, z = up normal, w = Kinect height)
// p     = body.Joints[JointType.SpineBase].Position
// head  = measured position of the moving head in Kinect camera space (meters)

Vector3 up = new Vector3(floor.X, floor.Y, floor.Z);
Vector3 P  = new Vector3(p.X, p.Y, p.Z);
Vector3 target = P - (Vector3.Dot(up, P) + floor.W) * up;   // point on the floor
Vector3 fwd    = Vector3.Normalize(new Vector3(0, 0, 1) - up * up.Z);
Vector3 right  = Vector3.Cross(up, fwd);

Vector3 d = target - head;
float dx = Vector3.Dot(d, right), dz = Vector3.Dot(d, fwd), dy = Vector3.Dot(d, up);

double pan  = Math.Atan2(dx, dz) * 180 / Math.PI;                         // direction
double tilt = Math.Atan2(Math.Sqrt(dx * dx + dz * dz), -dy) * 180 / Math.PI; // 0° = straight down
// then scale with 540° (pan) / 205° (tilt) plus offsets to 16 bit and write coarse + fine channels
```

To check: the sign of `right`/`dx` (handedness is easy to mix up), and the zero direction of the fixture (use `panOffset`/`tiltOffset`). Calibrate by standing at a known spot and adjusting the offsets until the spot is at the person's feet, then cross-check at two or three other spots.

## Safety

- Moving heads are very bright: always aim at the floor/feet, never at head height. The geometry targets the floor point; keep it that way.
- Mount the fixture securely (clamp plus safety cable), preferably high and steep above the area so the gobo is not stretched into an oval.
- Dark room and light floor; 60 W LED has little effect otherwise.

## Next steps

1. Bring the `DmxTest/Dmx/` classes into the WPF project.
2. Connect the Kinect skeleton to the DMX output (fixed fixture position, one body, pan/tilt only).
3. Add calibration and smoothing.
4. Add gestures (color, gobo, dimmer).
5. Optional: a ceiling projector for a real avatar, with the moving head as accent light.

## License

GNU Affero General Public License, version 3 or later, see [LICENSE](LICENSE), with an additional permission for the Kinect SDK. The logos of the assemblies, the fonts and the plan of the hall are not covered by it, see [NOTICE.md](NOTICE.md).
