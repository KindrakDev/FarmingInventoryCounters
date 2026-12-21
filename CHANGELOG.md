# Changelog

## 1.1.1

### Fixes
- A value in settings.json that does not exist (for example a corner typed in by hand) is replaced by its default when the file is read, instead of switching the counters off.
- settings.json is saved through a temporary file, so a crash while saving can no longer leave a half-written file.

## 1.1.0

Update for Melvor Idle 2 v0.11.9-alpha.6, which added a quantity label to the recipe and compost buttons.

### Features
- Adds an Appearance tab (the first tab) to the options window with new options:
  - Text Style: draw the amounts in the mod's own style or in the style of the game's new label (font, size and the padding inside the button are copied from it, and it uses the game's own green and orange-red, also for the compost amount; the colors from the options apply to the mod style).
  - Large Number Format: show the actual value of large amounts, or cap them at 99+, 999+ (like the game's label) or 9999+.
  - Abbreviation Start: the smallest amount that is shortened with a K, M or B indicator (1,000 up to 1,000,000), for example to show 9,999 in full.
  - Abbreviation Decimals: how many decimals a shortened amount shows (0 to 2).

### Changes
- The game's own label only shows the first ingredient, so it is hidden while the mod shows the ingredient or compost amounts. It is shown again when that counter is turned off.

## 1.0.0

First release for Melvor Idle 2 v0.11.8-alpha.

### Features
- Displays the amount of each ingredient you own and the amount required by each recipe.
- Displays the amount of each recipe product you currently own.
- Displays the amount of each compost type you currently own.

### Customization
- Each counter type (Ingredients, Products, and Compost) can be enabled or disabled independently.
- Each counter type has its own position setting, allowing amounts to be displayed in any corner of their respective buttons.
- Ingredient required amounts can be shown or hidden.
- Ingredient amounts can be color-coded based on availability, with customizable colors for sufficient and insufficient amounts.
- Automatically formats numbers using the game's formatting and shrinks text to fit when necessary.

### Settings
- Adds a dedicated options window, accessible through the Mods menu or with `F6` by default.
- Includes separate settings tabs for Ingredients, Products, and Compost.
- Uses an interface designed to match the game's Settings window.