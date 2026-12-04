# Last Epoch Save Editor

[![Release](https://img.shields.io/github/v/release/IgorBabayan/le-save-editor)](https://github.com/IgorBabayan/le-save-editor/releases) ![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS-blue) ![Avalonia](https://img.shields.io/badge/Avalonia-11.3-purple) ![.NET](https://img.shields.io/badge/.NET-10-512BD4) [![MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

**Last Epoch Save Editor** is a cross-platform desktop application for editing offline [Last Epoch](https://lastepoch.com/) character saves. Create equipment, customize item affixes, manage idols, crafting materials, currencies, blessings, faction ranks and waypoints using a game-inspired interface built with Avalonia and .NET 10.

[Official project website](https://igorbabayan.github.io/le-save-editor/) · [Download releases](https://github.com/IgorBabayan/le-save-editor/releases) · [Download via Game Dock](https://github.com/IgorBabayan/game-dock) · [Report an issue](https://github.com/IgorBabayan/le-save-editor/issues)

> [!IMPORTANT]
> Offline characters only. Close Last Epoch before editing, and back up your entire save directory. Online server-side characters are not supported.

![Last Epoch offline save editor inventory and equipment](docs/screenshots/inventory.png)

## Features

### Characters and inventory
- Browse offline Softcore, Hardcore and SSF characters.
- Inspect equipped gear, backpacks, idol grids, idol altars and shared stash data.
- Click items to edit them; drag to rearrange or right-click empty compatible cells to create items.
- Work with Normal, Magic, Rare, Exalted, Unique, Set and Legendary equipment.

### Item editor and builder
- Search game database item bases and uniques.
- Change rarity, implicit values, prefixes, suffixes, corruption, affix tiers and stat rolls.
- Preview game-style item tooltips and roll ranges.
- Edit supported Weaver, Heretical and Unique idols, altar layouts and refracted slots.

### Stash, crafting and currencies
- Edit affix shards, runes, glyphs, dungeon and arena keys and supported consumables.
- Search the game-data catalog to add or remove materials.
- Adjust supported Gold, Favor and Bones values.
- Shared stash changes may affect other offline characters using that stash.

### Progression
- Toggle waypoints individually, by chapter or globally.
- Choose Monolith timeline blessings, including Grand blessings, and adjust rolls.
- Edit ranks for already unlocked factions.
- Access Woven echoes inventory and idol placements.

### Save protection
- Timestamped backups (five most recent per file), atomic writes and external-change detection.
- Preserve unrelated or unknown save fields where possible.
- Unsaved-change prompts and application update support.

## Download and installation

Visit [GitHub Releases](https://github.com/IgorBabayan/le-save-editor/releases) and choose the available package matching your operating system and architecture, or visit [Game Dock](https://github.com/IgorBabayan/game-dock) to access the launcher.

| Platform | Target runtime |
| --- | --- |
| Windows x64 | `win-x64` |
| Linux x64 | `linux-x64` |
| macOS Intel | `osx-x64` |
| macOS Apple silicon | `osx-arm64` |

These are the configured build targets; consult Releases for actual package availability and installation instructions.

## Getting started

1. Close Last Epoch and back up the entire save directory.
2. Launch Last Epoch Save Editor and select the intended offline save folder and character.
3. Edit the desired items or progression data.
4. Save changes before restarting the game.

On Windows, the usual save location is:

```text
%USERPROFILE%\AppData\LocalLow\Eleventh Hour Games\Last Epoch\Saves
```

On Linux using Steam/Proton, look inside the game's compatibility prefix (`compatdata/899770/pfx/drive_c/users/steamuser/AppData/LocalLow/Eleventh Hour Games/Last Epoch/Saves`); Steam library locations can vary. On macOS, use the actual save folder of your game installation or compatibility environment. Character files commonly begin with `1CHARACTERSLOT_`; shared stash files begin with `STASH_`.

## Screenshots

| Item builder | Item inspector |
| --- | --- |
| ![Item builder](docs/screenshots/item-builder.png) | ![Item inspector](docs/screenshots/item-inspector.png) |
| Crafting materials | Waypoints |
| ![Crafting materials](docs/screenshots/crafting-materials.png) | ![Waypoints](docs/screenshots/waypoints.png) |
| Resources | Blessings |
| ![Resources](docs/screenshots/resources.png) | ![Blessings](docs/screenshots/blessings.png) |
| Factions | Item tooltip |
| ![Factions](docs/screenshots/factions.png) | ![Item tooltip](docs/screenshots/item-tooltip.png) |

## Building from source

Requires Git and the .NET 10 SDK. Avalonia provides the cross-platform desktop UI.

```sh
git clone https://github.com/IgorBabayan/le-save-editor.git
cd le-save-editor
dotnet restore LE.SaveEditor/LE.SaveEditor.csproj
dotnet run --project LE.SaveEditor/LE.SaveEditor.csproj
```

The local build copies the companion database generator into `Tools/LE.SaveEditor.DB`. For release packaging, consult the [GitHub Actions workflows](.github/workflows). The editor and its database generator need to be published for the same target runtime.

## Game database

The local SQLite database contains item bases, uniques, affixes and other game data. The companion `LE.SaveEditor.DB` generator uses [Maxroll's Last Epoch planner data](https://maxroll.gg/last-epoch/planner/). Use the application database update action to refresh data. Availability depends on the upstream data and game version.

## Save safety

The editor writes character data and shared stash data to their respective files. Timestamped backups are kept alongside saves; the editor checks for external modifications before overwriting files. Automatic backups are not a substitute for an independent backup, especially after game updates or Steam Cloud synchronization.

## Project structure

```text
LE.SaveEditor/       # Avalonia desktop application
LE.SaveEditor.DB/    # Game database generator
.github/workflows/   # Build and release automation
docs/screenshots/    # Application screenshots
```

## Contributing

Report bugs or incompatibilities through [GitHub Issues](https://github.com/IgorBabayan/le-save-editor/issues). Include the app version, game version, platform, reproduction steps and non-sensitive logs. Do not upload private save files without reviewing them. Pull requests are welcome.

## License and disclaimer

Released under the [MIT License](LICENSE). Copyright © 2026 Igor Babayan.

Last Epoch and its assets belong to their respective owners. This is an independent fan-made project, not affiliated with or endorsed by Eleventh Hour Games. Third-party data and imagery remain subject to their own terms.
