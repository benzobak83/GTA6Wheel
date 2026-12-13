# Contributing to GTA6Wheel

[Русский](CONTRIBUTING.ru.md)

Use Windows x64, the .NET 8 x64 SDK, and Zig 0.15.2. Add Zig to PATH or set `ZIG_EXE` to the full path of `zig.exe`. Run these commands from the repository root.

```powershell
dotnet build launcher -c Release
dotnet test tests -c Release
./plugin/test.ps1
```

`plugin/test.ps1` builds the ASI, runs a VISE simulator, and checks communication with .NET. It runs without a wheel, the game, or Vodka. For hardware and in-game checks, see the [acceptance procedures](docs/manual.md).

For tracking tests, install Python 3.12 x64 with Tk. These commands create the local environment and run the tests with simulated camera data.

```powershell
./Start-EyeTrack.cmd --install-only
./.tracking/Scripts/python.exe -m unittest discover -s tracking
```

## Release archive

```powershell
./scripts/package-release.ps1
```

The script builds the plugin and the self-contained Windows x64 app, then writes a ZIP and SHA-256 checksum to `artifacts\`. The first run needs internet access to restore packages and download .NET notices. Extract the archive into a clean folder before testing. Use `Get-FileHash <path-to-archive>` to verify its checksum.

## Preparing a GitHub release

1. Check the version in `launcher/GTA6Wheel.Launcher.csproj`, `src/DriveBridge.cs`, and `plugin/wheel.c`. Update the archive name in both READMEs and document the release in the changelogs.
2. Go to **Actions → Windows build and tests → Run workflow** and select the branch. Pushing a tag like `v0.10.0-preview` also triggers the build.
3. Download the **GTA6Wheel-win-x64** artifact. It contains the app archive and checksum. Extract it and verify that **Start.cmd** opens the launcher and shows the Head tracking section.
4. Attach both files to the prerelease under **Releases**. Include compatible game and Vodka versions, the wheel model, and the webcam USB ID.

When reporting a problem, include the GTA6Wheel, Vodka, and game versions, the wheel model, how the pedals are connected, steps to reproduce it, and the relevant log lines.
