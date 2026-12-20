# Farming Inventory Counters

A mod for [**Melvor Idle 2**](https://store.steampowered.com/app/3218350/Melvor_Idle_2_A_RuneScape_Adventure/) that displays item quantities directly on Farming recipe buttons, so you don't have to check the bank.

## Contents

- [Features](#features)
- [Screenshots](#screenshots)
- [Requirements](#requirements)
- [Installation](#installation)
- [Compatibility & Help](#compatibility--help)
- [Building from source](#building-from-source)
- [Changelog](#changelog)
- [License](#license)

## Features

- **Ingredients:** Displays how many of each ingredient you own compared to how many the recipe requires (e.g. `12 / 20`).
- **Products:** Displays how many of each recipe's resulting items you already own.
- **Compost:** Displays how many of each compost type you own in the compost selection list.
- **Customization:**
  - Toggle each display independently and choose which corner of its button the amounts appear in.
  - Show or hide the required ingredient amounts, and customize the colors used to distinguish sufficient and insufficient amounts (for the mod text style; the game style uses the game's own colors).
  - Choose the look of the amounts: the mod's own style, or the style of the game's own label on the buttons (with the game's own colors).
  - Choose how large amounts are written: the actual value, or capped at `99+`, `999+` (like the game's label) or `9999+`.
  - For actual values, choose where the `K` / `M` / `B` indicators start (e.g. only from 10,000) and how many decimals they show.
  - Numbers follow the game's formatting and automatically shrink to fit when needed.
  - Access all settings through a dedicated options window (`F6` by default), available from the Mods menu. The window is designed to match the game's Settings interface.

## Screenshots

### Farming Counters

Shows the ingredient, product, and compost counters in their respective selection interfaces.

#### Mod Style

![Farming Counters - Mod Style](images/mod-counters-mod-style.png)

#### Game Style

![Farming Counters - Game Style](images/mod-counters-game-style.png)

### Settings

The mod includes a dedicated settings window with separate tabs for each counter type, as well as an Appearance tab for customizing text style and number formatting.

![Appearance Settings](images/settings-appearance.png)

![Ingredients Settings](images/settings-ingredients.png)

![Compost Settings](images/settings-compost.png)

![Products Settings](images/settings-products.png)

## Requirements

[Melvor Mod Loader](https://www.nexusmods.com/melvoridle2/mods/2) 0.3.0 or newer is required for Mods menu integration, tested with 0.3.2. Older versions may still run the mod, but the options window must be opened using F6.

## Installation

1. Install **Melvor Mod Loader** first.
2. Open the game folder: Steam > right-click Melvor Idle 2 > Manage > Browse local files.
3. Extract the zip there, so you end up with `Melvor Idle 2\mods\FarmingInventoryCounters\FarmingInventoryCounters.dll`.
4. Start the game.

To uninstall, delete the `FarmingInventoryCounters` folder inside the `mods` folder. The mod does not modify your save data; its options are stored in `settings.json` inside its own folder.

## Compatibility & Help

Tested with **Melvor Idle 2 v0.11.9-alpha.6**. The game is still in alpha, so updates may cause compatibility issues until the mod is updated.

Since v0.11.9 the game shows the amount of the first ingredient on each recipe button itself. The mod replaces that label with its own counters (which show every ingredient, the required amounts and the product), and shows the game's label again if you turn the ingredient or compost counters off.

The mod does not modify your save data. If something stops working, check `MelvorModLoader.log` in the game folder for entries starting with `[FarmingInventoryCounters]`. Include this log when reporting a problem.

## Building from source

You need the .NET 10 SDK and the game installed. Run `dotnet build -c Release` in this folder; the DLL is written to `<game folder>\mods\FarmingInventoryCounters\`.

The game folder is determined in the following order:

1. `-p:GameDir="..."` specified on the command line.
2. A `GameDir.props` file next to the project. This is useful if you want to set a permanent local game path without changing the project files. Example `GameDir.props`:

   ```xml
   <Project>
     <PropertyGroup>
       <GameDir>C:\Path\To\Melvor Idle 2</GameDir>
     </PropertyGroup>
   </Project>
   ```

   Place this file next to `FarmingInventoryCounters.csproj`, replacing the example path with your own. It is local to your setup and should not be committed to the repository.

3. The `MELVOR_GAME_DIR` environment variable.
4. The default Steam location: `C:\Program Files (x86)\Steam\steamapps\common\Melvor Idle 2`.

To make the release ZIP, run `package.cmd` (or `.\package.ps1` in PowerShell). It builds the mod and creates `dist/FarmingInventoryCounters-<version>.zip`, ready to install into the game's mods folder.

Add `-Publish` (for example `package.cmd -Publish` in a terminal), or run `publish.cmd`, to also create the GitHub release (requires the [GitHub CLI](https://cli.github.com/)).

If PowerShell says the script is "not digitally signed", use `package.cmd`, or run `Unblock-File .\package.ps1` once.

The `README.txt` inside the ZIP is a separate plain-text version for people who install the mod. It comes from `docs/release-readme.txt`, so update that file when the installation steps change.

All window texts are in `Texts.cs`.

## Changelog

See [CHANGELOG](CHANGELOG.md).

## License

Released under the [MIT License](LICENSE).