using System;

namespace FarmingInventoryCounters;

public enum Corner
{
    TopLeft = 0,
    TopRight = 1,
    BottomLeft = 2,
    BottomRight = 3,
}

/// <summary>How the amounts are drawn on the buttons.</summary>
public enum CounterStyle
{
    /// <summary>The mod's own look: bigger text drawn like the bank draws an item's quantity.</summary>
    Mod = 0,

    /// <summary>The look of the game's own quantity label on the buttons: its font, size, padding and colors are copied from it.</summary>
    Game = 1,
}

/// <summary>How large amounts are written.</summary>
public enum LargeNumberFormat
{
    /// <summary>Always the actual amount; large ones are shortened by the game's number formatter (see AbbreviateFrom).</summary>
    Actual = 0,

    /// <summary>Like the game's own label, but capped at 99: "99+" above it.</summary>
    Max99 = 1,

    /// <summary>Like the game's own label: the amount up to 999, "999+" above it.</summary>
    Max999 = 2,

    /// <summary>Capped at 9999: "9999+" above it.</summary>
    Max9999 = 3,
}

/// <summary>The smallest amount that is shortened with a K, M, B... indicator.</summary>
public enum AbbreviationStart
{
    Thousand = 0,
    TenThousand = 1,
    HundredThousand = 2,
    Million = 3,
}

/// <summary>The options saved in settings.json (in the mod's folder).</summary>
public sealed class Settings
{
    public bool ShowIngredients { get; set; } = true;
    public Corner IngredientsCorner { get; set; } = Corner.TopRight;
    public bool ShowProduct { get; set; } = true;
    public Corner ProductCorner { get; set; } = Corner.BottomRight;
    public bool ColorByAvailability { get; set; } = true;

    /// <summary>Colour of an ingredient amount when you have enough / when you don't (colour codes).</summary>
    public string EnoughColor { get; set; } = DefaultEnoughColor;
    public string MissingColor { get; set; } = DefaultMissingColor;
    public const string DefaultEnoughColor = "#00DB00";
    public const string DefaultMissingColor = "#E23B00";
    
    public bool ShowRequiredAmount { get; set; } = true;
    public bool ShowCompost { get; set; } = true;
    public Corner CompostCorner { get; set; } = Corner.BottomRight;

    /// <summary>Look of the amounts on every button (the mod's own, or the game's label).</summary>
    public CounterStyle Style { get; set; } = CounterStyle.Mod;

    /// <summary>Actual amounts, or capped at 99+, 999+ or 9999+.</summary>
    public LargeNumberFormat LargeNumbers { get; set; } = LargeNumberFormat.Actual;

    /// <summary>With actual amounts: the smallest amount that gets a K / M / B indicator.</summary>
    public AbbreviationStart AbbreviateFrom { get; set; } = AbbreviationStart.Thousand;

    /// <summary>With actual amounts: decimals of a shortened amount (0 to 2).</summary>
    public int AbbreviationDecimals { get; set; } = 2;

    /// <summary>
    /// Puts back the default of anything that cannot be right, like a value typed into settings.json by hand
    /// (a corner or choice that does not exist). The rest of the file is kept.
    /// </summary>
    public void Normalize()
    {
        var defaults = new Settings();

        if (!Enum.IsDefined(IngredientsCorner))
            IngredientsCorner = defaults.IngredientsCorner;
        if (!Enum.IsDefined(ProductCorner))
            ProductCorner = defaults.ProductCorner;
        if (!Enum.IsDefined(CompostCorner))
            CompostCorner = defaults.CompostCorner;
        if (!Enum.IsDefined(Style))
            Style = defaults.Style;
        if (!Enum.IsDefined(LargeNumbers))
            LargeNumbers = defaults.LargeNumbers;
        if (!Enum.IsDefined(AbbreviateFrom))
            AbbreviateFrom = defaults.AbbreviateFrom;

        AbbreviationDecimals = Math.Clamp(AbbreviationDecimals, 0, 2);
    }
}
