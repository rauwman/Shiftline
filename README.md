# Shiftline

Shiftline aims to be one free plugin for everything around SimHub: LED devices, on-screen overlays, and later dashboards and control devices.

- **LEDs:** rev lights, brake and pedal bars, fuel, flags and effects for any SimHub LED device, with presets per game and car.
- **Overlays:** standings, relatives, a battle bar and a track map, more are on the way.

> **Shiftline is still in beta.** The LED part has been tested by one person on one device (an Arduino with a WS2812B strip, 5 | 16 | 5 LEDs, SimHub 9.13.7, mainly iRacing). The overlays are new: the standings, relatives, battle bar and track map were tested in iRacing, the track map also in Assetto Corsa and Automobilista 2; other games use SimHub's opponent data and are untested. Please report what you find.

<img src="docs/images/dash-panel.png" width="830" alt="The Dash Panel page of Shiftline">

<img src="docs/images/led-effects.png" width="830" alt="The Effects tab of the Dash Panel with its groups">

*The Effects tab: every effect can be switched and coloured, in groups*

## Features

- **RPM bar** with several styles (outside to centre, left to right, SimHub setting), colour themes, blocks or gradient, start and end points, redline behaviour and an optional flash at SimHub's shift point
- **Brake and throttle bars** with pedal presets (brake on the sides or the top, throttle in the centre and more), ABS and TC stay visible while braking
- **Effects** with their own switch and colours: flags, spotter, pit lane, pit limiter, low fuel, TC/ABS, DRS, ERS, turn indicators and more. One main switch turns them all off
- **LED functions:** RPM and brake, RPM only, brake only, throttle and brake, fuel gauge or flags
- **Fuel gauge** on the sides or the top, together with any function
- **Idle animations** (16 styles) while no game runs, and in the garage and menus
- **Presets:** a full set of settings per game and car, switched automatically, with import and export as plain JSON files
- **Theme Studio:** your own colour themes with 2 to 5 colours. The "Shiftline" theme is the default
- **Layout** for your strip: up to 8 LEDs per side and 32 on top
- **Hotkeys** for next and previous preset, brightness and night mode (map them in SimHub under Controls and events)
- **Night mode** switch (halves the brightness) and brightness for everything and for the idle animation
- **Backups, settings profiles, a system log and a test mode** (manual sliders or an automatic scenario loop) on the Settings page
- **Updates:** the plugin looks for a newer release on GitHub and can install it

Untested so far: ERS mode and the safety car delta (F1 games).

### Overlays (new)

<img src="docs/images/standings.png" width="830" alt="Standings in a multi-class race">

*Standings in a multi-class race, with header and footer (invented data)*

<img src="docs/images/relatives.png" width="439" alt="Relatives">

*Relatives: the cars around you, in the same look as the standings (invented data)*

<img src="docs/images/battle-bar.png" width="830" alt="The Battle Bar">

*Battle Bar: you in the middle, the cars around you with gaps, trend arrows and a battle frame (invented data)*

<img src="docs/images/track-map.png" width="495" alt="The Track Map">

*Track Map: the real track shape with the cars, lap rings and the pit lane (invented data)*

- **Standings:** position, class colour, places gained, car number, country flag (iRacing), name, car make, licence and iRating with an estimated change (iRacing), gap and interval, last lap, tyres, pit stops and the live delta to the cars around you. Header with session, track, time left, SOF and clock; footer with your last, best and delta
- **Relatives:** the cars around you on the track with the gap to you, in the same look as the standings. How many cars you see in front and behind is up to you
- **Battle Bar:** you in the middle with the cars around you, or a ticker with the field like on TV (fixed or running), with gaps, trend arrows, country flags and a battle frame
- **Track Map:** the track as its real shape for iRacing and many tracks in other SimHub games (about 400 layouts, installed with the plugin), or as a ring or a line when no shape is known. Cars with lap rings, the fastest lap, the pit lane and an animated start/finish line
- Every column can be switched and styled: number styles, name formats, decimals, backgrounds, fonts (Inter and Saira SemiCondensed built in), rounded or square corners, rows and size
- **Main settings** on the General page: update rate and frame rate, overlay, table and header opacity, row spacing, font, weight and corners for all overlays at once. Each overlay page follows them ("Same as in General") or has its own values
- Classes on their own, grouped or mixed; animated position changes
- **Edit mode** to drag and size the overlays, also on a second monitor. They show only while the game is in front, and hide in replays and the garage unless you switch that on
- Other games (Assetto Corsa, Automobilista, rFactor and more) use SimHub's data. Columns a game does not provide are hidden
- More overlays are planned: fuel calculator, pit helper, pedals, inputs graph and spotter

<img src="docs/images/standings-settings.png" width="830" alt="The Standings page of Shiftline">

*The Standings page: a live preview and the options for columns, look, header and footer*

## Install

1. Download `Shiftline-Setup-<version>.exe` from the [latest release](https://github.com/rauwman/Shiftline/releases) and run it. It asks for the SimHub folder (the one with `SimHubWPF.exe`) and closes SimHub if it is running.
2. Start SimHub. Shiftline appears in the left menu.
3. Import the LED profile **Shiftline Loader** into your LED device, once. The installer puts it into `C:\Users\Public\Documents\Shiftline`.

Windows SmartScreen may warn about an unknown publisher because the installer is not signed. Choose "More info" and "Run anyway".
4. Select that profile and choose what the LEDs do under **Shiftline > LED Devices > Dash Panel**.

The loader profile contains no LED logic. It runs the script that the plugin delivers, so a plugin update updates the LEDs and you do not import anything again.

Without the installer, copy `Shiftline.Plugin.dll` from a release into the SimHub folder.

## Update and uninstall

- **Update:** the Home page shows a new version and can install it. Or run the new installer, it offers "Update or repair".
- **Uninstall:** run the installer again and choose "Uninstall", or use Windows' app list. You can keep or delete your settings and presets (`SimHub\PluginsData\Shiftline`). The imported LED profile has to be removed in SimHub.

## Known limits

- Tested with SimHub 9.13.7 on Windows with one Arduino strip. Please open an issue with your SimHub version, game and the system log (Shiftline > Settings) when something does not work.
- ERS mode and the safety car delta use SimHub property names found by research, not confirmed in a real F1 game.
- Overlays need the game in windowed or borderless mode.
- The overlays are drawn with Microsoft's WebView2 Runtime (part of Windows 10 and 11). If it is missing, the General page says so.

## Build from source

Visual Studio, .NET Framework 4.8. Set the environment variable `SIMHUB_INSTALL_PATH` to your SimHub folder (with a trailing backslash). A Debug build copies the plugin straight into SimHub, a Release build ends up in `plugin\Shiftline\bin\Release`. Details: [`docs/BUILD.md`](docs/BUILD.md), release steps: [`docs/RELEASE.md`](docs/RELEASE.md).

Shiftline is developed with heavy use of an AI coding assistant (Claude by Anthropic). Design decisions, testing on real hardware and releases are done by the author.

| Path | Content |
|---|---|
| `plugin/Shiftline/` | The SimHub plugin (WPF). `Settings.cs`, `TestScenarios.cs` and `TabSettings.cs` are generated by `tools/gen.py` |
| `tools/Shiftline.plugin.js` | The LED logic and the defaults of all settings (source of truth) |
| `tools/gen.py` | Generates `Settings.cs`, `TestScenarios.cs` and `TabSettings.cs` from the script |
| `tools/check.py`, `tools/test_*.js` | Static checks and mock tests |
| `profiles/` | The loader LED profile (import it once into SimHub) |
| `installer/` | Inno Setup script for the installer |

```
cd tools
python3 -I gen.py ../plugin/Shiftline
python3 -I check.py ../plugin/Shiftline gen_summary.json    # needs: pip install tree-sitter tree-sitter-c-sharp
node test_modes.js && node test_layout.js && node test_ui_values.js && node test_effects.js && node test_loader.js
```

## About

Shiftline is free and open source under the GNU General Public License v3 or later, with an additional permission for SimHub. You can use, change and share it; changed versions have to stay open source under the same licence. Bug reports, ideas and pull requests are welcome in the issues of this repository.

## License

GNU GPL v3 or later, see `LICENSE.txt`, with an additional permission for SimHub, see `NOTICE.txt`. `NOTICE.txt` also lists the third-party parts and their licences.

The overlays include the fonts Inter and Saira SemiCondensed under the SIL Open Font License 1.1, see `plugin/Shiftline/Assets/Fonts`.

The country flags are from the [flag-icons](https://github.com/lipis/flag-icons) project (MIT licence), see `plugin/Shiftline/Assets/Flags/LICENSE-flag-icons.txt`.

The track shapes in `data/tracks` come from [SIMRacingApps](https://github.com/SIMRacingApps/SIMRacingAppsServer) (Apache License 2.0), from OpenStreetMap (© OpenStreetMap contributors, [ODbL](https://www.openstreetmap.org/copyright)) and, for a few tracks, from freely licensed drawings, for example CC BY-SA 3.0 (author and changes are named in `data/tracks/LICENSES/CC-BY-SA`), see `data/tracks/LICENSES`.
