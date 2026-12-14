namespace FarmingInventoryCounters;

public enum Corner
{
    TopLeft = 0,
    TopRight = 1,
    BottomLeft = 2,
    BottomRight = 3,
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
}
