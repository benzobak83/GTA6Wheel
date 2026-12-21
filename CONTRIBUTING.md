# Development

[Русский](CONTRIBUTING.ru.md)

Use Windows x64, the .NET 8 x64 SDK, and Zig 0.15.2. Set `ZIG_EXE` to the full path of Zig or add it to PATH. Run the commands from the repository root.

```powershell
dotnet build launcher -c Release
dotnet test tests -c Release
./plugin/test.ps1
```

`plugin/test.ps1` builds the ASI, runs a VISE simulator, and checks interop with .NET. It requires no wheel, game, or Vodka instance. For hardware and in-game acceptance, follow the [test protocols](docs/manual.en.md).

To test Head Look, install Python 3.12 x64 with Tk. Set up the environment and run the simulated-camera tests.

```powershell
./Start-EyeTrack.cmd --install-only
./.tracking/Scripts/python.exe -m unittest discover -s tracking
```

## Localization

Keep Russian text and its English translation in sync. The app and tracker share `tracking/english.json`, with Russian text as the key. Preserve the argument indexes and format specifiers when translating formatted messages. After changing a UI label, check the text at the default window size in both languages and keep the README and manual in sync.

## Release archive

```powershell
./scripts/package-release.ps1
```

The script builds the plugin and standalone Windows x64 launcher and produces a ZIP and SHA-256 file in `artifacts\`. The initial package restore and .NET notice downloads need internet access. Extract into a clean folder and check the archive with `Get-FileHash <archive-path>`.

For a launcher-only release, first verify that the plugin sources match the previously shipped build. Extract its ASI from the verified ZIP and pass `-PublishedPlugin <path-to-asi> -PublishedPluginSha256 <sha256-of-asi>` to the packaging script. This avoids an update prompt caused solely by changed build metadata.

## Testing and installing local plugin changes

After changes to `plugin/wheel.c`, rebuild the ASI, install it into the saved Vodka folder, and verify that the installed binary and `plugin/bin/GTA6Wheel.asi` have the same SHA-256.

```powershell
./plugin/build.ps1
$vodkaRoot = Get-Content "$env:LOCALAPPDATA/GTA6Wheel/vodka-path.txt" -Raw
./plugin/install.ps1 -VodkaRoot $vodkaRoot
Get-FileHash plugin/bin/GTA6Wheel.asi, "$vodkaRoot/plugins/GTA6Wheel.asi"
```

Close Vodka if installation fails because a file is locked. The installer refuses an invalid receipt or a disabled or manually modified plugin. Investigate the existing installation before making changes.

## GitHub release

1. Check the version in `launcher/GTA6Wheel.Launcher.csproj`, `src/DriveBridge.cs`, and `plugin/wheel.c`. Update the archive name in both READMEs and record the changes in both changelogs.
2. Run **Actions → Windows build and tests → Run workflow** on the required branch. Pushing a tag like `v0.11.1-preview` starts the same workflow.
3. Download **GTA6Wheel-win-x64**, which contains the ZIP and its checksum. Extract it and verify that **GTA6Wheel Launcher.exe**, the language control, and Head Look work.
4. Attach both files to the GitHub prerelease. List the compatible game and Vodka versions, the tested wheel model, and the camera USB ID.

When reporting a problem, include GTA6Wheel, Vodka, and game versions, your wheel model and pedal connection, steps to reproduce, and the relevant log lines.
