# HaveOne demo for Linux

HaveOne without a Kinect, under Wine: the 3D-Pong tournament with simulated players,
to look at the app without a sensor and without Windows.

## Run it

```sh
tar -xzf HaveOne-Demo-1.1.1-linux.tar.gz
cd HaveOne-Demo-1.1.1-linux
./run.sh
```

Wine has to be installed (`sudo apt install wine` on Ubuntu, `sudo dnf install wine` on
Fedora). Everything else is in the archive: the app brings its own .NET, nothing is
installed into the system, and `run.sh` keeps the Wine prefix (`wine/`) and the matches
(`data/`) inside the unpacked folder. Deleting the folder removes every trace.

The first start sets up the Wine prefix and takes a moment, later ones are quick.

| Key | |
|---|---|
| F1 | player 1 off / bot / mouse |
| F2 | player 2 off / bot / mouse |
| Esc | quit |

Without a sensor, nobody is seen, so the app shows a short message and waits. F1 and F2
put bots into the two player areas, which then choose a team and play a match against
each other; the results land in `data/matches-test.csv`. A player in mouse mode follows
the mouse with a hand, the left button closes the hand to a fist, which is how logos are
grabbed.

## No Kinect here

This build cannot use a Kinect v2, not even if one is plugged in. It is built against a
stand-in for the Kinect SDK (`Demo/KinectStub/`) that always answers "no sensor".

The reason is Wine, not laziness: the sensor needs a Windows kernel driver and the
`KinectService`, which Wine cannot load. And the real `Microsoft.Kinect.dll` of the SDK
is a mixed mode assembly that only the .NET Framework loads, which would mean a Wine
prefix with .NET Framework 4.8 installed into it (about 2.6 GB and ten minutes) for an
app that could not see a sensor anyway.

For a Kinect, use the Windows setup (`HaveOne.iss`), which is what the installation at
the congress runs on.

## Build it

```sh
Demo/build.sh            # needs the .NET SDK 10 or later, nothing else
```

This publishes `HaveOne.Demo.csproj` self contained for `win-x64` and packs
`Demo/HaveOne-Demo-<version>-linux.tar.gz`. It works on Linux; no Windows and no Kinect
SDK are needed, because the stand-in replaces the only assembly that would ask for them.

The three projects beside each other:

| Project | For |
|---|---|
| `HaveOne.csproj` | Windows with a Kinect, built in Visual Studio, packed by `HaveOne.iss` |
| `HaveOne.Wine.csproj` | the same .NET Framework 4.8 build, but buildable on Linux |
| `HaveOne.Demo.csproj` | this demo: .NET 10, self contained, stand-in instead of the Kinect SDK |

All three compile the same sources; only the Kinect assembly and the target framework
differ.
