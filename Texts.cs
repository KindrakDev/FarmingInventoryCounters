namespace FarmingInventoryCounters;

/// <summary>
/// All the texts of the mod's window, in one file: the window styled like the game's and the simple window (shown
/// when the game's Settings window can't be copied) both use them. Edit the wording here; nothing else needs to change.
/// </summary>
internal static class Texts
{
    // Window
    public const string ModMenuName = "Farming Inventory Counters";
    public const string WindowTitle = "Farming Inventory Counters";

    // Tabs, and the divider above each group of tabs (a new divider is drawn whenever the name changes)
    public static readonly string[] TabTitles = { "Appearance", "Ingredients", "Compost", "Products" };
    public static readonly string[] TabGroups = { "General", "Input", "Input", "Output" };

    // The corners, in the order of the Corner setting (top-left, top-right, bottom-left, bottom-right)
    public static readonly string[] CornerNames = { "Top left", "Top right", "Bottom left", "Bottom right" };

    // Color code field
    public const string ColorCodePlaceholder = "#RRGGBB";
    public const string ResetButton = "Reset";

    // Ingredients tab
    public const string IngredientsShowTitle = "Show Ingredient Amounts";
    public const string IngredientsShowDescription = "Show how many of each required item you own on every recipe.";
    public const string IngredientsPositionTitle = "Amount Position";
    public const string IngredientsPositionDescription = "Choose which corner of the recipe button displays the amounts.";
    public const string ColorTitle = "Color Amounts by Availability";
    public const string ColorDescription = "Use different colors depending on whether you own enough of each item.";
    public const string EnoughColorTitle = "Sufficient Amount Color";
    public const string EnoughColorDescription = "Set the color used when you own enough to cover the required amount. Used by the mod text style.";
    public const string MissingColorTitle = "Insufficient Amount Color";
    public const string MissingColorDescription = "Set the color used when you don't own enough to cover the required amount. Used by the mod text style.";
    public const string RequiredTitle = "Show Required Amounts";
    public const string RequiredDescription = "Show the amount owned alongside the amount required (e.g. 12 / 20).";

    // Compost tab
    public const string CompostShowTitle = "Show Compost Amounts";
    public const string CompostShowDescription = "Show how many of each compost item you own in the compost selection list.";
    public const string CompostPositionTitle = "Amount Position";
    public const string CompostPositionDescription = "Choose which corner of the compost button displays the amount.";

    // Appearance tab (applies to every counter)
    public static readonly string[] StyleNames = { "Mod", "Game" };
    public const string StyleTitle = "Text Style";
    public const string StyleDescription = "Choose whether amounts use the mod's larger text or match the game's own recipe label.";

    public static readonly string[] FormatNames = { "Actual value", "99+", "999+", "9999+" };
    public const string FormatTitle = "Large Number Format";
    public const string FormatDescription = "Choose whether large amounts show their actual value or are capped, e.g. at 999+ like the game's label.";

    public static readonly string[] AbbreviationStartNames = { "1,000", "10,000", "100,000", "1,000,000" };
    public const string AbbreviationStartTitle = "Abbreviation Start";
    public const string AbbreviationStartDescription = "Choose the smallest amount that is shortened with a K, M or B indicator. Only used by the actual value format.";

    public static readonly string[] DecimalsNames = { "0", "1", "2" };
    public const string DecimalsTitle = "Abbreviation Decimals";
    public const string DecimalsDescription = "Choose how many decimals a shortened amount shows, e.g. 1.23K. Only used by the actual value format.";

    // Products tab
    public const string ProductsShowTitle = "Show Product Amounts";
    public const string ProductsShowDescription = "Show how many of each produced item you currently own.";
    public const string ProductsPositionTitle = "Amount Position";
    public const string ProductsPositionDescription = "Choose which corner of the recipe button displays the amount.";
}
