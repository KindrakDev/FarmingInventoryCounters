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
    public static readonly string[] TabTitles = { "Ingredients", "Compost", "Products" };
    public static readonly string[] TabGroups = { "Input", "Input", "Output" };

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
    public const string EnoughColorDescription = "Set the color used when you own enough to cover the required amount.";
    public const string MissingColorTitle = "Insufficient Amount Color";
    public const string MissingColorDescription = "Set the color used when you don't own enough to cover the required amount.";
    public const string RequiredTitle = "Show Required Amounts";
    public const string RequiredDescription = "Show the amount owned alongside the amount required (e.g. 12 / 20).";

    // Compost tab
    public const string CompostShowTitle = "Show Compost Amounts";
    public const string CompostShowDescription = "Show how many of each compost item you own in the compost selection list.";
    public const string CompostPositionTitle = "Amount Position";
    public const string CompostPositionDescription = "Choose which corner of the compost button displays the amount.";

    // Products tab
    public const string ProductsShowTitle = "Show Product Amounts";
    public const string ProductsShowDescription = "Show how many of each produced item you currently own.";
    public const string ProductsPositionTitle = "Amount Position";
    public const string ProductsPositionDescription = "Choose which corner of the recipe button displays the amount.";
}
