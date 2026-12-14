using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using MelvorModLoader;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Entities.Farming;

namespace FarmingInventoryCounters;

/// <summary>
/// Shows inventory counts on the recipe buttons of the farming recipe selector (compost bins included):
/// "owned / required" for every ingredient and the owned amount of the product, each anchored to a corner
/// of the button of your choice. The options window is in the loader's "Mods" menu (default key F6).
///
/// The counters are drawn the way the bank draws an item's quantity: the game's own ItemStackButton font,
/// a black outline, then the text on top, with numbers shortened by the game's own NumberFormatter.
///
/// How it fits the game's UI: FarmingSelectRecipeButton is a Godot Container (PanelButtonContainer). It
/// stretches every child to its inner area and uses the children's minimum size for its own, so we add
/// exactly ONE plain Control (minimum size 0) and draw on it. Drawing is not clipped to a control's
/// rectangle, so the text can be placed relative to the button's outer edge.
/// </summary>
public sealed class FarmingInventoryCounters : IMod
{
    // ───────────────────────── Constants you may want to tweak ─────────────────────────

    /// <summary>Default key of the options window (the Mods menu lets players rebind it).</summary>
    private const Key DefaultMenuKey = Key.F6;

    /// <summary>Gap between the text and the OUTER edge of the button, in pixels (sides / top and bottom).</summary>
    private const float EdgeGapX = 2f;
    private const float EdgeGapY = 4f;

    /// <summary>Space between two stacked lines (from the bottom of one number to the top of the next).</summary>
    private const float LineGap = 4f;

    /// <summary>Minimum space kept between two blocks of text (e.g. the ingredients and the product).</summary>
    private const float GroupGap = 6f;

    /// <summary>The bank draws its outline at this size at the theme's font size; it scales with the text.</summary>
    private const int BankOutlineSize = 16;

    /// <summary>When a button is too small, text shrinks down to this size.</summary>
    private const int MinFontSize = 8;

    /// <summary>Digits are about this tall compared to the font size (used to place text at the top edge).</summary>
    private const float DigitHeightRatio = 0.72f;

    /// <summary>
    /// While a selector is open the counters refresh when something changes (a button appears, an item amount changes,
    /// a setting changes). This is only a safety net, in milliseconds, in case a change was missed.
    /// </summary>
    private const ulong SafetyRefreshMs = 500;

    /// <summary>Item amounts can change many times a second; the counters refresh at most this often because of them (ms).</summary>
    private const ulong ChangeRefreshGapMs = 100;

    // The colours of the ingredient amounts come from the settings (these are the defaults).
    private static readonly Color DefaultEnoughColor = ColorUtil.ParseOr(Settings.DefaultEnoughColor, Colors.White);
    private static readonly Color DefaultMissingColor = ColorUtil.ParseOr(Settings.DefaultMissingColor, Colors.White);

    // ─────────────────────────────────────────────────────────────────────────

    private const string OverlayName = "FIC_Overlay";

    private sealed class LineSpec
    {
        public bool IsProduct;
        public long Owned;
        public long Required;
        public Color Color;
        public Corner Corner;
        public string Text = "";
        public float Width;
    }

    private struct DrawCommand
    {
        public string Text;
        public Vector2 Position;
        public Color Color;
    }

    private sealed class ButtonOverlay
    {
        public Control Root = null!;
        public Font? Font;
        public int BaseFontSize = 16;
        public int FontSize = 16;
        public int Outline = BankOutlineSize;
        public int LastHash;
        public int SizeRetries;
        public readonly List<DrawCommand> Commands = new();
    }

    private static readonly Dictionary<(Type, Type), MethodInfo?> QuantityMethods = new();
    private static readonly Dictionary<(long, int), string> FormatCache = new();

    private readonly Dictionary<ulong, ButtonOverlay> _overlays = new();
    private readonly HashSet<ulong> _blocked = new();
    private readonly HashSet<string> _logged = new();
    private readonly List<Node> _openViews = new();
    private readonly List<ulong> _deadViews = new();
    private readonly List<Control> _buttons = new();
    private readonly List<LineSpec> _specs = new();
    private readonly int[] _groupCount = new int[4];
    private readonly int[] _groupIndex = new int[4];
    private readonly float[] _groupWidth = new float[4];

    private ModContext _ctx = null!;
    private Settings _settings = new();
    private Color _enoughColor = DefaultEnoughColor;
    private Color _missingColor = DefaultMissingColor;
    private OptionsWindow? _window;
    private GameLook? _look;
    private bool _windowSawLiveLook;
    private bool _saveDirty;
    private bool _saveScheduled;
    private readonly Dictionary<string, int> _missing = new();
    private readonly Dictionary<ulong, Node> _trackedViews = new();   // every recipe/compost selector the game has made
    private readonly ConditionalWeakTable<object, object> _watchedInventories = new();
    private readonly object _marker = new();
    private bool _refreshRequested;   // something happened that can change what the counters show
    private bool _viewsDirty;         // a selector or button appeared or was shown/hidden: check which selectors are open
    private bool _anyViewOpen;        // at least one selector is visible right now
    private bool _ownHotkey;
    private bool _hotkeyWasDown;
    private bool _escapeWasDown;
    private int _settingsVersion;
    private ulong _lastRefreshMs;
    private int _refreshes;

    public void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        _settings = LoadSettings();
        RefreshColors();
        ctx.Frame += OnFrame;

        // Listen for what makes counters appear: recipe/compost buttons being created, and selectors being opened.
        // The handlers only note that something changed; the refresh itself runs in OnFrame, and only while a selector is open.
        if (ctx.Tree is not null)
        {
            ctx.Tree.NodeAdded += OnNodeAdded;
            RegisterExistingViews(ctx.Tree.Root);
        }

        try
        {
            RegisterModsMenu();
            ctx.Log($"Settings window: Mods menu, {DefaultMenuKey} by default.");
        }
        catch (Exception ex)
        {
            // An older loader without the Mods menu: fall back to a plain hotkey.
            _ownHotkey = true;
            ctx.Log($"Mods menu not available ({ex.GetType().Name}); using the {DefaultMenuKey} key instead.");
        }
    }

    /// <summary>Kept in its own method so a loader without AddWindow fails here, not in OnLoad.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RegisterModsMenu()
    {
        _ctx.AddWindow(Texts.ModMenuName, ToggleWindow, DefaultMenuKey);
    }

    // ───────────────────────────── Options window ─────────────────────────────

    private void ToggleWindow()
    {
        try
        {
            if (_window is not null && _window.IsOpen)
            {
                _window.Close();
                return;
            }

            // Look at the game's own Settings window once, so ours can copy how it is styled. It is looked at
            // again only if it was not found the first time.
            if (_look is null || !_look.IsLive)
            {
                _look = GameLook.Capture(_ctx.Tree);
                if (!_look.IsLive)
                    LogOnce("look-missing", "the game's Settings window was not found, so the options window uses a simple layout.");
            }
            var look = _look;

            // If the window was made before the game's Settings window could be found, redo it now that it exists.
            if (_window is not null && !_windowSawLiveLook && look.IsLive)
            {
                _window.Closed -= FlushSettings;
                _window.Dispose();
                _window = null;
            }

            if (_window is null)
            {
                _window = new OptionsWindow(_ctx.Tree, _settings, SettingsChanged, look, _ctx.Log);
                _window.Closed += FlushSettings;
                _windowSawLiveLook = look.IsLive;
            }

            _window.Open(look.Theme);
        }
        catch (Exception ex)
        {
            _ctx.Log($"Opening the settings window failed: {ex}");
        }
    }

    private void SettingsChanged()
    {
        RefreshColors();
        _settingsVersion++;
        RequestRefreshNow();   // refresh the counters on the very next frame

        // The counters change at once; the file is saved when the changes stop (typing a color code changes the
        // setting after every letter) and, at the latest, when the window is closed.
        _saveDirty = true;
        if (!_saveScheduled)
        {
            _saveScheduled = true;
            _ctx.Tree.CreateTimer(0.6).Timeout += FlushSettings;
        }
    }

    /// <summary>Writes settings.json if something changed since the last save.</summary>
    private void FlushSettings()
    {
        _saveScheduled = false;
        if (!_saveDirty)
            return;

        _saveDirty = false;
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings, JsonOptions));
        }
        catch (Exception ex)
        {
            LogOnce("save", $"could not save settings.json: {ex.Message}");
        }
    }

    /// <summary>Reads the two colour codes from the settings (a code that is not valid keeps the default).</summary>
    private void RefreshColors()
    {
        _enoughColor = ColorUtil.ParseOr(_settings.EnoughColor, DefaultEnoughColor);
        _missingColor = ColorUtil.ParseOr(_settings.MissingColor, DefaultMissingColor);
    }

    // ───────────────────────────── Main loop ─────────────────────────────

    /// <summary>
    /// Runs every frame, but does nothing unless a recipe or compost selector is open: nothing searches the game's
    /// nodes while idle. Selectors are known from the moment the game creates them (see <see cref="OnNodeAdded"/>).
    /// </summary>
    private void OnFrame()
    {
        HandleKeys();

        if (_viewsDirty)
            RecomputeViewsOpen();

        if (!_anyViewOpen)
            return;

        ulong now = Godot.Time.GetTicksMsec();
        ulong sinceLast = now - _lastRefreshMs;

        // Refresh when asked (at most every ChangeRefreshGapMs), or now and then as a safety net.
        bool due = _refreshRequested ? sinceLast >= ChangeRefreshGapMs : sinceLast >= SafetyRefreshMs;
        if (!due)
            return;

        _refreshRequested = false;
        _lastRefreshMs = now;

        try
        {
            RefreshOpenViews();
        }
        catch (Exception ex)
        {
            LogOnce("frame:" + ex.GetType().Name, $"update failed: {ex}");
        }
    }

    /// <summary>Asks for a refresh on the next frame (used when something appears that should show counters at once).</summary>
    private void RequestRefreshNow()
    {
        _refreshRequested = true;
        _lastRefreshMs = 0;
    }

    /// <summary>A node entered the game's UI: a selector is remembered, a new button asks for a refresh right away.</summary>
    private void OnNodeAdded(Node node)
    {
        try
        {
            if (node is FarmingSelectRecipeButton || node is FarmingSelectCompostButton)
            {
                _viewsDirty = true;
                RequestRefreshNow();
            }
            else if (node is FarmingRecipeSelectView || node is FarmingCompostSelectView)
            {
                TrackView(node);
            }
        }
        catch
        {
            // a listener must never disturb the game
        }
    }

    /// <summary>Remembers a selector and listens for it being shown or hidden.</summary>
    private void TrackView(Node view)
    {
        if (!_trackedViews.TryAdd(view.GetInstanceId(), view))
            return;

        if (view is CanvasItem item)
            item.VisibilityChanged += OnViewVisibilityChanged;

        _viewsDirty = true;
    }

    private void OnViewVisibilityChanged()
    {
        _viewsDirty = true;
        RequestRefreshNow();
    }

    /// <summary>Finds out which of the known selectors are visible right now (only after something changed).</summary>
    private void RecomputeViewsOpen()
    {
        _viewsDirty = false;

        bool any = false;
        foreach (var view in _trackedViews.Values)
        {
            if (GodotObject.IsInstanceValid(view) && view is CanvasItem item && item.IsVisibleInTree())
            {
                any = true;
                break;
            }
        }
        _anyViewOpen = any;
    }

    /// <summary>Updates the counters of every open selector. Only those selectors are looked into, nothing else.</summary>
    private void RefreshOpenViews()
    {
        _openViews.Clear();
        _deadViews.Clear();

        foreach (var pair in _trackedViews)
        {
            if (!GodotObject.IsInstanceValid(pair.Value))
                _deadViews.Add(pair.Key);
            else if (pair.Value is CanvasItem item && item.IsVisibleInTree())
                _openViews.Add(pair.Value);
        }

        foreach (var id in _deadViews)
            _trackedViews.Remove(id);

        _anyViewOpen = _openViews.Count > 0;

        foreach (var view in _openViews)
            UpdateView(view);

        if (++_refreshes % 100 == 0)
            PruneOverlays();
    }

    /// <summary>
    /// Once, when the mod starts: remembers selectors that already exist (the game normally creates them later,
    /// and <see cref="OnNodeAdded"/> catches those).
    /// </summary>
    private void RegisterExistingViews(Node root)
    {
        var stack = new Stack<Node>();
        stack.Push(root);

        int budget = 100_000;
        while (stack.Count > 0 && budget-- > 0)
        {
            var node = stack.Pop();
            if (!GodotObject.IsInstanceValid(node))
                continue;

            if (node is FarmingRecipeSelectView || node is FarmingCompostSelectView)
            {
                TrackView(node);
                continue;
            }

            int count = node.GetChildCount();
            for (int i = 0; i < count; i++)
                stack.Push(node.GetChild(i));
        }
    }

    /// <summary>Refresh when the amount of any item in this inventory changes (listened to once per inventory).</summary>
    private void WatchInventory(object inventory)
    {
        if (inventory is not IInventory typed || _watchedInventories.TryGetValue(typed, out _))
            return;

        _watchedInventories.Add(typed, _marker);
        typed.ItemQuantityChanged += (_, _) => _refreshRequested = true;
    }

    private void HandleKeys()
    {
        // Esc closes the window (like the game's own pop-ups). It is only looked at while the window is open.
        if (_window is not null && _window.IsOpen)
        {
            bool escape = Input.IsKeyPressed(Key.Escape);
            if (escape && !_escapeWasDown)
                _window.Close();
            _escapeWasDown = escape;
        }
        else
        {
            _escapeWasDown = true;   // after opening, Esc has to be pressed again (or released first)
        }

        if (_ownHotkey)
        {
            bool down = Input.IsKeyPressed(DefaultMenuKey);
            if (down && !_hotkeyWasDown)
                ToggleWindow();
            _hotkeyWasDown = down;
        }
    }

    private static void CollectButtons(Node node, List<Control> found)
    {
        if (!GodotObject.IsInstanceValid(node))
            return;
        if (node is CanvasItem item && !item.Visible)
            return;

        if (node is FarmingSelectRecipeButton || node is FarmingSelectCompostButton)
        {
            found.Add((Control)node);
            return;
        }

        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
            CollectButtons(node.GetChild(i), found);
    }

    private void UpdateView(Node view)
    {
        try
        {
            var component = Util.GetPropertyValue(view, "Component");
            if (component is null)
            {
                NoteMissing("no-component:" + view.GetType().Name,
                    $"cannot read the farming component of {view.GetType().Name}, so no counters are shown there (the game may have changed).");
                return;
            }

            var inventory = Util.GetPropertyValue(component, "Inventory");
            if (inventory is null)
            {
                NoteMissing("no-inventory:" + view.GetType().Name,
                    $"cannot read the inventory of {view.GetType().Name}, so no counters are shown there (the game may have changed).");
                return;
            }

            _missing.Remove("no-component:" + view.GetType().Name);
            _missing.Remove("no-inventory:" + view.GetType().Name);

            WatchInventory(inventory);

            _buttons.Clear();
            CollectButtons(view, _buttons);

            foreach (var button in _buttons)
                UpdateButton(button, inventory);
        }
        catch (Exception ex)
        {
            LogOnce("view:" + ex.GetType().Name, $"selector update failed: {ex}");
        }
    }

    // ─────────────────────────── Per-button update ───────────────────────────

    private void UpdateButton(Control button, object inventory)
    {
        if (!GodotObject.IsInstanceValid(button) || !button.IsInsideTree())
            return;

        ulong id = button.GetInstanceId();
        if (_blocked.Contains(id))
            return;

        try
        {
            var overlay = GetOrCreateOverlay(button, id);

            // The container assigns the overlay its place at the end of this frame: look again on the next
            // frame instead of waiting for the next regular refresh (a few tries at most).
            if (overlay.Root.Size.X < 10f || overlay.Root.Size.Y < 10f || overlay.Font is null)
            {
                if (overlay.SizeRetries++ < 5)
                    RequestRefreshNow();
                return;
            }
            overlay.SizeRetries = 0;

            // What goes on this button depends on its kind (recipe or compost).
            bool known = button switch
            {
                FarmingSelectRecipeButton recipeButton => BuildRecipeSpecs(recipeButton, inventory),
                FarmingSelectCompostButton compostButton => BuildCompostSpecs(compostButton, inventory),
                _ => false,
            };

            if (!known)
            {
                HideOverlay(id);
                return;
            }

            int hash = ComputeHash(button.Size, overlay.Root.Position);
            if (hash == overlay.LastHash)
                return;   // nothing changed since the last refresh

            overlay.LastHash = hash;
            Layout(overlay, button.Size);
            overlay.Root.QueueRedraw();
        }
        catch (Exception ex)
        {
            // Never let a strange button interrupt the game: give up on this button only.
            _blocked.Add(id);
            HideOverlay(id);
            LogOnce("button:" + ex.GetType().Name, $"button failed, disabled for it: {ex}");
        }
    }

    /// <summary>Recipe button: ingredient lines plus the product line. Returns false if there is nothing to show.</summary>
    private bool BuildRecipeSpecs(FarmingSelectRecipeButton button, object inventory)
    {
        var recipe = button.Recipe;
        if (recipe is null)
            return false;

        var ingredients = recipe.Ingredients?.Items;
        var product = recipe.Product;

        // Anything that is not a normal "ingredients -> product item" recipe is left alone.
        if (ingredients is null || product is null || product.Item is null)
            return false;

        _specs.Clear();
        var s = _settings;

        if (s.ShowIngredients)
        {
            foreach (var ingredient in ingredients)
            {
                if (ingredient?.Item is null)
                    continue;

                long owned = GetOwned(inventory, ingredient.Item);
                long required = Convert.ToInt64(ingredient.Quantity);

                _specs.Add(new LineSpec
                {
                    IsProduct = false,
                    Owned = owned,
                    Required = s.ShowRequiredAmount ? required : -1,
                    Color = s.ColorByAvailability ? (owned >= required ? _enoughColor : _missingColor) : Colors.White,
                    Corner = s.IngredientsCorner,
                });
            }
        }

        if (s.ShowProduct)
        {
            _specs.Add(new LineSpec
            {
                IsProduct = true,
                Owned = GetOwned(inventory, product.Item),
                Required = -1,
                Color = Colors.White,
                Corner = s.ProductCorner,
            });
        }

        return true;
    }

    /// <summary>Compost button: how many of that compost you own, shown like a product (bank style) in its own corner.</summary>
    private bool BuildCompostSpecs(FarmingSelectCompostButton button, object inventory)
    {
        var item = button.Item;
        if (item is null)
            return false;

        _specs.Clear();

        if (_settings.ShowCompost)
        {
            _specs.Add(new LineSpec
            {
                IsProduct = true,
                Owned = GetOwned(inventory, item),
                Required = -1,
                Color = Colors.White,
                Corner = _settings.CompostCorner,
            });
        }

        return true;
    }

    private int ComputeHash(Vector2 size, Vector2 rootPosition)
    {
        var hash = new HashCode();
        hash.Add(_settingsVersion);
        hash.Add(size.X);
        hash.Add(size.Y);
        hash.Add(rootPosition.X);
        hash.Add(rootPosition.Y);
        foreach (var spec in _specs)
        {
            hash.Add(spec.IsProduct);
            hash.Add(spec.Owned);
            hash.Add(spec.Required);
            hash.Add((int)spec.Corner);
            hash.Add(spec.Color.R);
            hash.Add(spec.Color.G);
            hash.Add(spec.Color.B);
        }
        return hash.ToHashCode();
    }

    // ───────────────────────────── Layout ─────────────────────────────

    /// <summary>Places every line in its corner of the BUTTON (not of the inner area) and builds the draw list.</summary>
    private void Layout(ButtonOverlay overlay, Vector2 size)
    {
        overlay.Commands.Clear();
        if (_specs.Count == 0)
            return;

        var font = overlay.Font!;
        CountGroups();

        // Largest font size (from the bank's own size downwards) where every corner group fits the
        // button and no two groups overlap.
        int fs = overlay.BaseFontSize;
        for (; fs > MinFontSize; fs--)
        {
            if (Fits(font, fs, size))
                break;
        }
        if (fs <= MinFontSize)
        {
            fs = MinFontSize;
            Fits(font, fs, size);   // fills in the texts for the minimum size
        }

        overlay.FontSize = fs;
        overlay.Outline = Math.Clamp((int)Math.Round(BankOutlineSize * (double)fs / overlay.BaseFontSize), 1, BankOutlineSize);

        float digitH = Mathf.Round(fs * DigitHeightRatio);

        // The overlay sits inside the button's padding; drawing is relative to the overlay.
        Vector2 origin = -overlay.Root.Position;

        Array.Clear(_groupIndex);
        foreach (var spec in _specs)
        {
            int c = (int)spec.Corner;
            int n = _groupCount[c];
            int k = _groupIndex[c]++;

            // Lines are stacked close together; if a corner has more lines than fit (below the minimum
            // font size) their spacing is squeezed.
            float step = digitH + LineGap;
            float groupH = digitH + (n - 1) * step;
            if (groupH > size.Y - 2f * EdgeGapY && n > 1)
                step = Mathf.Max(1f, (size.Y - 2f * EdgeGapY - digitH) / (n - 1));

            bool top = c < 2;
            bool left = c % 2 == 0;

            // Text is positioned by its baseline, like the bank does.
            float baseline = top
                ? EdgeGapY + digitH + k * step
                : size.Y - EdgeGapY - (n - 1 - k) * step;
            float x = left ? EdgeGapX : Mathf.Max(0f, size.X - EdgeGapX - spec.Width);

            overlay.Commands.Add(new DrawCommand
            {
                Text = spec.Text,
                Position = new Vector2(Mathf.Round(origin.X + x), Mathf.Round(origin.Y + baseline)),
                Color = spec.Color,
            });
        }
    }

    private void CountGroups()
    {
        Array.Clear(_groupCount);
        foreach (var spec in _specs)
            _groupCount[(int)spec.Corner]++;
    }

    private bool Fits(Font font, int fontSize, Vector2 size)
    {
        float availW = size.X - 2f * EdgeGapX;
        float availH = size.Y - 2f * EdgeGapY;
        float digitH = Mathf.Round(fontSize * DigitHeightRatio);
        float step = digitH + LineGap;

        bool allFit = true;
        Array.Clear(_groupWidth);
        foreach (var spec in _specs)
        {
            // Like the bank: drop decimals (1.23K -> 1.2K -> 1K) until the text fits the width.
            FormatToFit(font, fontSize, availW, spec);
            if (spec.Width > availW)
                allFit = false;

            int c = (int)spec.Corner;
            if (spec.Width > _groupWidth[c])
                _groupWidth[c] = spec.Width;
        }

        if (!allFit)
            return false;

        for (int c = 0; c < 4; c++)
        {
            if (_groupCount[c] == 0)
                continue;
            if (digitH + (_groupCount[c] - 1) * step > availH)
                return false;
        }

        // Two groups must not overlap each other (e.g. both on the same edge).
        for (int a = 0; a < 4; a++)
        {
            if (_groupCount[a] == 0)
                continue;
            for (int b = a + 1; b < 4; b++)
            {
                if (_groupCount[b] != 0 && GroupsOverlap(a, b, digitH, step, size))
                    return false;
            }
        }

        return true;
    }

    /// <summary>True when two blocks of text are closer than <see cref="GroupGap"/> (or overlap).</summary>
    private bool GroupsOverlap(int a, int b, float digitH, float step, Vector2 size)
    {
        GetGroupRect(a, digitH, step, size, out float ax, out float ay, out float aw, out float ah);
        GetGroupRect(b, digitH, step, size, out float bx, out float by, out float bw, out float bh);
        return ax - GroupGap < bx + bw && bx - GroupGap < ax + aw && ay - GroupGap < by + bh && by - GroupGap < ay + ah;
    }

    private void GetGroupRect(int corner, float digitH, float step, Vector2 size, out float x, out float y, out float w, out float h)
    {
        w = _groupWidth[corner];
        h = digitH + (_groupCount[corner] - 1) * step;
        x = corner % 2 == 0 ? EdgeGapX : size.X - EdgeGapX - w;
        y = corner < 2 ? EdgeGapY : size.Y - EdgeGapY - h;
    }

    private static void FormatToFit(Font font, int fontSize, float maxWidth, LineSpec spec)
    {
        for (int precision = 2; precision >= 0; precision--)
        {
            spec.Text = MakeText(spec, precision);
            spec.Width = font.GetStringSize(spec.Text, HorizontalAlignment.Left, -1f, fontSize).X;
            if (spec.Width <= maxWidth)
                return;
        }
    }

    private static string MakeText(LineSpec spec, int precision)
    {
        string owned = FormatNumber(spec.Owned, precision);
        return spec.Required >= 0 ? owned + " / " + FormatNumber(spec.Required, precision) : owned;
    }

    /// <summary>The game's own number format (1.23K, 4.5M, ...), as used by the bank's item quantities.</summary>
    private static string FormatNumber(long value, int precision)
    {
        var key = (value, precision);
        if (FormatCache.TryGetValue(key, out var cached))
            return cached;

        if (FormatCache.Count > 4000)
            FormatCache.Clear();

        string text = GamesByMalcs.Melvor2.Core.NumberFormatter.Format(value, precision);
        FormatCache[key] = text;
        return text;
    }

    // ───────────────────────────── Overlay node ─────────────────────────────

    private ButtonOverlay GetOrCreateOverlay(Control button, ulong id)
    {
        if (_overlays.TryGetValue(id, out var existing)
            && GodotObject.IsInstanceValid(existing.Root)
            && existing.Root.GetParent() == button)
            return existing;

        // The one and only child we add to the button. It is a plain Control (minimum size 0), so it
        // never changes the button's size; the button's container fits it to its inner area.
        var root = new Control
        {
            Name = OverlayName,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        button.AddChild(root);

        var overlay = new ButtonOverlay { Root = root };

        // The bank's quantity text uses the "ItemStackButton" theme font and size (falling back to "Button").
        overlay.Font = root.HasThemeFont("font", "ItemStackButton")
            ? root.GetThemeFont("font", "ItemStackButton")
            : root.GetThemeFont("font", "Button");

        int size = root.HasThemeFontSize("font_size", "ItemStackButton")
            ? root.GetThemeFontSize("font_size", "ItemStackButton")
            : root.GetThemeFontSize("font_size", "Button");
        overlay.BaseFontSize = size > 0 ? size : 16;
        overlay.FontSize = overlay.BaseFontSize;

        root.Draw += () => DrawOverlay(overlay);

        _overlays[id] = overlay;
        return overlay;
    }

    /// <summary>Same two passes as the bank: all outlines first, then all text on top of them.</summary>
    private static void DrawOverlay(ButtonOverlay overlay)
    {
        var root = overlay.Root;
        var font = overlay.Font;
        if (font is null || !GodotObject.IsInstanceValid(root))
            return;

        foreach (var command in overlay.Commands)
        {
            root.DrawStringOutline(
                font, command.Position, command.Text, HorizontalAlignment.Left, -1f,
                overlay.FontSize, overlay.Outline, Colors.Black);
        }

        foreach (var command in overlay.Commands)
        {
            root.DrawString(
                font, command.Position, command.Text, HorizontalAlignment.Left, -1f,
                overlay.FontSize, command.Color);
        }
    }

    private void HideOverlay(ulong id)
    {
        if (!_overlays.TryGetValue(id, out var overlay) || !GodotObject.IsInstanceValid(overlay.Root))
            return;

        if (overlay.Commands.Count == 0)
            return;

        overlay.Commands.Clear();
        overlay.LastHash = 0;
        overlay.Root.QueueRedraw();
    }

    private void PruneOverlays()
    {
        List<ulong>? dead = null;
        foreach (var pair in _overlays)
        {
            if (!GodotObject.IsInstanceValid(pair.Value.Root))
                (dead ??= new List<ulong>()).Add(pair.Key);
        }
        if (dead is null)
            return;
        foreach (var id in dead)
            _overlays.Remove(id);
    }

    // ───────────────────────────── Saving and loading ─────────────────────────────

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private string SettingsPath => Path.Combine(_ctx.Directory, "settings.json");

    private Settings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath), JsonOptions);
                if (loaded is not null)
                    return loaded;
            }
        }
        catch (Exception ex)
        {
            _ctx.Log($"could not read settings.json, using defaults: {ex.Message}");
        }
        return new Settings();
    }

    // ───────────────────────────── Game data helpers ─────────────────────────────

    private long GetOwned(object inventory, object item)
    {
        try
        {
            // The farming component's Inventory is an IInventory: GetQuantity(Item) -> int.
            if (inventory is IInventory typed && item is GamesByMalcs.Melvor2.Data.Items.Item typedItem)
                return typed.GetQuantity(typedItem);
        }
        catch
        {
            // fall through to reflection
        }

        var method = FindGetQuantity(inventory.GetType(), item.GetType());
        if (method is null)
        {
            LogOnce("no-getquantity", $"cannot read item amounts from {inventory.GetType().Name} (no GetQuantity found); amounts show as 0 (the game may have changed).");
            return 0;
        }

        try
        {
            object? result = method.Invoke(inventory, new[] { item });
            return result switch
            {
                int i => i,
                long l => l,
                uint u => u,
                short s => s,
                _ => 0L,
            };
        }
        catch
        {
            return 0;
        }
    }

    private static MethodInfo? FindGetQuantity(Type inventoryType, Type itemType)
    {
        var key = (inventoryType, itemType);
        if (QuantityMethods.TryGetValue(key, out var cached))
            return cached;

        MethodInfo? result = null;
        for (var type = inventoryType; type is not null && result is null; type = type.BaseType)
        {
            var methods = type.GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

            foreach (var method in methods)
            {
                if (method.Name != "GetQuantity" || method.IsGenericMethodDefinition)
                    continue;

                var parameters = method.GetParameters();
                if (parameters.Length != 1 || !parameters[0].ParameterType.IsAssignableFrom(itemType))
                    continue;

                result = method;
                break;
            }
        }

        QuantityMethods[key] = result;
        return result;
    }

    // ───────────────────────────── Logging ─────────────────────────────

    /// <summary>
    /// Logs a problem once, but only when it lasts (a selector can briefly have nothing bound right after it opens):
    /// it has to be seen on 30 refreshes in a row, about five seconds.
    /// </summary>
    private void NoteMissing(string key, string message)
    {
        _missing.TryGetValue(key, out int count);
        _missing[key] = ++count;
        if (count == 30)
            LogOnce(key, message);
    }

    private void LogOnce(string key, string message)
    {
        if (_logged.Add(key))
            _ctx.Log(message);
    }
}
