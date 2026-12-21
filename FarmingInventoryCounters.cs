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
/// The counters are drawn in one of two styles (option "Text Style"). The mod style draws them the
/// way the bank draws an item's quantity: the game's own ItemStackButton font, a black outline,
/// then the text on top. The game style copies the look of the game's own quantity label on the
/// buttons (font, size and padding, read from the running game, and its colors). Large numbers are
/// shortened by the game's own NumberFormatter, or capped at "99+", "999+" or "9999+" (option
/// "Large Number Format").
///
/// Since game version 0.11.9 the buttons have a quantity label of their own that shows the first
/// ingredient. The mod draws every ingredient itself, so while it does, the game's label is made
/// see-through (see <see cref="SetGameLabelHidden"/>) and given back when the mod no longer draws
/// that ingredient.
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

    /// <summary>Metadata on the game's label holding its own SelfModulate while the mod keeps the label see-through.</summary>
    private const string HiddenLabelMeta = "FIC_GameLabelSelfModulate";

    private sealed class LineSpec
    {
        public bool IsProduct;
        public bool IsCompost;
        public bool Colored;   // ingredient line colored by "enough / missing"
        public long Owned;
        public long Required;
        public long ColoredRequired;   // the amount an ingredient line is compared with (Required is -1 when not shown)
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

    /// <summary>How the text is drawn: font, size, outline, shadow and padding (the mod's look, or one copied from the game's label).</summary>
    private sealed class TextStyle
    {
        public bool IsGame;   // copied from the game's label
        public Font? Font;
        public int FontSize = 16;
        public Color FontColor = Colors.White;
        public int OutlineSize;
        public Color OutlineColor = Colors.Black;
        public Color ShadowColor = new(0f, 0f, 0f, 0f);
        public Vector2 ShadowOffset;
        public int ShadowOutlineSize;

        // Distance from the edge of the button to the text (the line box), read from where the game puts its label.
        // Without it (the mod style) the fixed EdgeGapX / EdgeGapY are used.
        public bool HasPadding;
        public float PadX;
        public float PadY;
    }

    /// <summary>How numbers are written, from the settings: an optional cap, and where the K / M / B indicators start.</summary>
    private readonly struct NumberRules
    {
        public readonly long Cap;             // 0 = no cap; otherwise "<cap>+" above it
        public readonly long AbbreviateFrom;  // smaller amounts are written in full
        public readonly int Decimals;         // of a shortened amount, at most
        public readonly int Variant;          // identifies these rules in the cache

        public NumberRules(Settings settings)
        {
            Cap = settings.LargeNumbers switch
            {
                LargeNumberFormat.Max99 => 99,
                LargeNumberFormat.Max999 => 999,
                LargeNumberFormat.Max9999 => 9999,
                _ => 0,
            };
            AbbreviateFrom = settings.AbbreviateFrom switch
            {
                AbbreviationStart.TenThousand => 10_000,
                AbbreviationStart.HundredThousand => 100_000,
                AbbreviationStart.Million => 1_000_000,
                _ => 1_000,
            };
            Decimals = Math.Clamp(settings.AbbreviationDecimals, 0, 2);
            Variant = ((int)settings.LargeNumbers * 4 + (int)settings.AbbreviateFrom) * 10 + Decimals;
        }
    }

    private sealed class ButtonOverlay
    {
        public Control Root = null!;
        public TextStyle ModStyle = new();
        public TextStyle? GameStyle;            // read from the game's quantity label (null when the game has none)
        public TextStyle? Style;                // the style of the current drawing
        public Label? GameLabel;                // the game's own quantity label on this button
        public int LabelLookups;
        public bool GameLabelHidden;
        public int FontSize = 16;               // the size in use (the style's, or smaller to fit the button)
        public int Outline;
        public int ShadowOutline;
        public Vector2 ShadowOffset;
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
    private float _edgeX = EdgeGapX;
    private float _edgeFar = EdgeGapX;   // the side opposite to the anchored one: only limits the width
    private float _edgeTop = EdgeGapY;
    private float _edgeBottom = EdgeGapY;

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
            // Written to a temporary file first, so a crash while saving can never leave a half-written settings.json.
            string temp = SettingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_settings, JsonOptions));
            File.Move(temp, SettingsPath, overwrite: true);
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
            FindGameLabel(button, overlay);

            // What goes on this button depends on its kind (recipe or compost).
            bool known = button switch
            {
                FarmingSelectRecipeButton recipeButton => BuildRecipeSpecs(recipeButton, inventory),
                FarmingSelectCompostButton compostButton => BuildCompostSpecs(compostButton, inventory),
                _ => false,
            };

            // The game's own label steps aside while the mod draws that ingredient (or compost) itself. This is
            // done before the size check below, so the game's label never shows next to ours.
            SetGameLabelHidden(overlay, known && ReplacesGameLabel(button));

            if (!known)
            {
                HideOverlay(id);
                return;
            }

            // The container assigns the overlay its place at the end of this frame: look again on the next
            // frame instead of waiting for the next regular refresh (a few tries at most).
            if (overlay.Root.Size.X < 10f || overlay.Root.Size.Y < 10f || overlay.ModStyle.Font is null)
            {
                if (overlay.SizeRetries++ < 5)
                    RequestRefreshNow();
                return;
            }
            overlay.SizeRetries = 0;

            if (overlay.GameLabel is not null && overlay.GameStyle is { HasPadding: false } gameStyle)
                ReadLabelPadding(button, overlay.GameLabel, gameStyle);

            var style = ChooseStyle(overlay);

            int hash = ComputeHash(button.Size, overlay.Root.Position, style);
            if (hash == overlay.LastHash)
                return;   // nothing changed since the last refresh

            overlay.LastHash = hash;
            Layout(overlay, style, button.Size);
            overlay.Root.QueueRedraw();
        }
        catch (Exception ex)
        {
            // Never let a strange button interrupt the game: give up on this button only.
            _blocked.Add(id);
            HideOverlay(id);
            if (_overlays.TryGetValue(id, out var failed))
                SetGameLabelHidden(failed, false);
            LogOnce("button:" + ex.GetType().Name, $"button failed, disabled for it: {ex}");
        }
    }

    /// <summary>The style to draw with: the game's label look when chosen and available, otherwise the mod's own.</summary>
    private TextStyle ChooseStyle(ButtonOverlay overlay)
    {
        if (_settings.Style == CounterStyle.Game)
        {
            if (overlay.GameStyle is not null)
                return overlay.GameStyle;

            LogOnce("game-style-missing",
                "the game's own label style could not be read, so the mod style is used instead (the game may have changed).");
        }
        return overlay.ModStyle;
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
                    ColoredRequired = required,
                    Colored = s.ColorByAvailability,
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
                Corner = s.ProductCorner,
            });
        }

        return true;
    }

    /// <summary>Compost button: how many of that compost you own, in its own corner (colored like the game does in the game style).</summary>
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
                IsCompost = true,
                Owned = GetOwned(inventory, item),
                Required = -1,
                Corner = _settings.CompostCorner,
            });
        }

        return true;
    }

    /// <summary>
    /// The color of a line, or null for the plain text color of the style. The mod style colors ingredient lines with
    /// the colors from the options. The game style does what the game's own label does: its green and orange-red, for
    /// the ingredient lines and for the compost amount (enough when you own at least one).
    /// </summary>
    private Color? ColorFor(LineSpec spec, TextStyle style)
    {
        if (style.IsGame)
        {
            if (spec.IsCompost)
                return spec.Owned >= 1 ? Colors.Green : Colors.OrangeRed;
            if (!spec.IsProduct && spec.Colored)
                return spec.Owned >= spec.ColoredRequired ? Colors.Green : Colors.OrangeRed;
            return null;
        }

        if (!spec.IsProduct && spec.Colored)
            return spec.Owned >= spec.ColoredRequired ? _enoughColor : _missingColor;
        return null;
    }

    /// <summary>
    /// True when the mod now draws what the game's own label shows on this button: the (first) ingredient of a
    /// recipe, or the amount of a compost.
    /// </summary>
    private bool ReplacesGameLabel(Control button)
    {
        return button is FarmingSelectRecipeButton
            ? _specs.Exists(spec => !spec.IsProduct)
            : _specs.Count > 0;
    }

    private int ComputeHash(Vector2 size, Vector2 rootPosition, TextStyle style)
    {
        var hash = new HashCode();
        hash.Add(_settingsVersion);
        hash.Add(style);   // another style (or a style found later) lays the text out again
        hash.Add(style.HasPadding);
        hash.Add(style.PadX);
        hash.Add(style.PadY);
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
            hash.Add(spec.IsCompost);
            hash.Add(spec.Colored);
            hash.Add(spec.ColoredRequired);
        }
        return hash.ToHashCode();
    }

    // ───────────────────────────── The game's own label ─────────────────────────────

    /// <summary>
    /// Finds the game's quantity label on the button (a private property of the game's button) and reads its style once.
    /// A few tries at most: a game without that label (older than 0.11.9) never has one.
    /// </summary>
    private void FindGameLabel(Control button, ButtonOverlay overlay)
    {
        if (overlay.GameLabel is not null || overlay.LabelLookups >= 3)
            return;

        overlay.LabelLookups++;

        var label = Util.GetPropertyValue(button, "QuantityLabel") as Label;
        if (label is null || !GodotObject.IsInstanceValid(label))
        {
            if (overlay.LabelLookups == 3)
                LogOnce("no-game-label:" + button.GetType().Name,
                    $"{button.GetType().Name} has no quantity label (an older game?), so the game style is not available there.");
            return;
        }

        overlay.GameLabel = label;
        overlay.GameLabelHidden = label.HasMeta(HiddenLabelMeta);   // an earlier overlay of this button may have hidden it
        overlay.GameStyle = ReadLabelStyle(label);
    }

    /// <summary>
    /// Copies how a Label draws its text: from its LabelSettings when it has them, otherwise from the theme values
    /// the label would use (which include the label's own overrides). The game colors the label with its Modulate,
    /// not with the font color, so the font color read here is only the plain text color.
    /// </summary>
    private static TextStyle? ReadLabelStyle(Label label)
    {
        var style = new TextStyle { IsGame = true };
        var settings = label.LabelSettings;

        if (settings is not null)
        {
            style.Font = settings.Font ?? label.GetThemeFont("font");
            style.FontSize = settings.FontSize;
            style.FontColor = settings.FontColor;
            style.OutlineSize = settings.OutlineSize;
            style.OutlineColor = settings.OutlineColor;
            style.ShadowColor = settings.ShadowColor;
            style.ShadowOffset = settings.ShadowOffset;
            style.ShadowOutlineSize = settings.ShadowSize;
        }
        else
        {
            style.Font = label.GetThemeFont("font");
            style.FontSize = label.GetThemeFontSize("font_size");
            style.FontColor = label.GetThemeColor("font_color");
            style.OutlineSize = label.GetThemeConstant("outline_size");
            style.OutlineColor = label.GetThemeColor("font_outline_color");
            style.ShadowColor = label.GetThemeColor("font_shadow_color");
            style.ShadowOffset = new Vector2(label.GetThemeConstant("shadow_offset_x"), label.GetThemeConstant("shadow_offset_y"));
            style.ShadowOutlineSize = label.GetThemeConstant("shadow_outline_size");
        }

        if (style.Font is null)
            return null;
        if (style.FontSize <= 0)
            style.FontSize = 16;
        return style;
    }

    /// <summary>
    /// Works out how far the game keeps its text from the edges of the button, from where its label sits: the
    /// text box is the label's line (aligned inside the label), and the nearer side of the button on each axis
    /// gives the padding. The mod uses that padding for every corner. Waits until the label has its layout.
    /// </summary>
    private static void ReadLabelPadding(Control button, Label label, TextStyle style)
    {
        var font = style.Font;
        Vector2 box = button.Size;
        Vector2 pos = label.GlobalPosition - button.GlobalPosition;   // not Position: that is relative to the label's parent
        Vector2 labelSize = label.Size;
        if (font is null || box.X < 1f || box.Y < 1f || labelSize.X < 1f || labelSize.Y < 1f)
            return;

        // Horizontally the text is flush with the side it is aligned to (center: the nearer side).
        bool rightSide = label.HorizontalAlignment == HorizontalAlignment.Right
            || (label.HorizontalAlignment != HorizontalAlignment.Left && pos.X + labelSize.X / 2f > box.X / 2f);
        style.PadX = Mathf.Max(0f, rightSide ? box.X - (pos.X + labelSize.X) : pos.X);

        // Vertically the text is one line, placed at the top, middle or bottom of the label.
        float lineHeight = Mathf.Min(font.GetHeight(style.FontSize), labelSize.Y);
        float textTop = label.VerticalAlignment switch
        {
            VerticalAlignment.Bottom => pos.Y + labelSize.Y - lineHeight,
            VerticalAlignment.Center => pos.Y + (labelSize.Y - lineHeight) / 2f,
            _ => pos.Y,
        };
        float textBottom = textTop + lineHeight;
        bool lowerHalf = (textTop + textBottom) / 2f > box.Y / 2f;
        style.PadY = Mathf.Max(0f, lowerHalf ? box.Y - textBottom : textTop);

        style.HasPadding = true;
    }

    /// <summary>
    /// Hides the game's label, or shows it again. It is made see-through (SelfModulate) and not hidden with Visible:
    /// the game sets Visible and Modulate again every time an amount changes, but never touches SelfModulate. The
    /// label's own SelfModulate is kept in its metadata, so it can always be restored exactly.
    /// </summary>
    private static void SetGameLabelHidden(ButtonOverlay overlay, bool hide)
    {
        var label = overlay.GameLabel;
        if (label is null || !GodotObject.IsInstanceValid(label) || hide == overlay.GameLabelHidden)
            return;

        if (hide)
        {
            var current = label.SelfModulate;
            if (!label.HasMeta(HiddenLabelMeta))
                label.SetMeta(HiddenLabelMeta, current);
            label.SelfModulate = new Color(current.R, current.G, current.B, 0f);
        }
        else if (label.HasMeta(HiddenLabelMeta))
        {
            label.SelfModulate = label.GetMeta(HiddenLabelMeta).AsColor();
            label.RemoveMeta(HiddenLabelMeta);
        }

        overlay.GameLabelHidden = hide;
    }

    // ───────────────────────────── Layout ─────────────────────────────

    /// <summary>Places every line in its corner of the BUTTON (not of the inner area) and builds the draw list.</summary>
    private void Layout(ButtonOverlay overlay, TextStyle style, Vector2 size)
    {
        overlay.Style = style;
        overlay.Commands.Clear();
        if (_specs.Count == 0)
            return;

        var font = style.Font!;
        CountGroups();
        var rules = new NumberRules(_settings);

        // Largest font size (from the style's own size downwards) where every corner group fits the
        // button and no two groups overlap.
        int minSize = Math.Min(MinFontSize, style.FontSize);
        int fs = style.FontSize;
        for (; fs > minSize; fs--)
        {
            if (Fits(style, font, fs, size, rules))
                break;
        }
        if (fs <= minSize)
        {
            fs = minSize;
            Fits(style, font, fs, size, rules);   // fills in the texts for the minimum size
        }

        // The outline and the shadow shrink with the text.
        double ratio = (double)fs / style.FontSize;
        overlay.FontSize = fs;
        overlay.Outline = ScaleSize(style.OutlineSize, ratio);
        overlay.ShadowOutline = ScaleSize(style.ShadowOutlineSize, ratio);
        overlay.ShadowOffset = style.ShadowOffset * (float)ratio;

        float digitH = Mathf.Round(fs * DigitHeightRatio);
        SetEdges(style, font, fs, digitH);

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
            if (groupH > size.Y - _edgeTop - _edgeBottom && n > 1)
                step = Mathf.Max(1f, (size.Y - _edgeTop - _edgeBottom - digitH) / (n - 1));

            bool top = c < 2;
            bool left = c % 2 == 0;

            // Text is positioned by its baseline, like the bank does.
            float baseline = top
                ? _edgeTop + digitH + k * step
                : size.Y - _edgeBottom - (n - 1 - k) * step;
            float x = left ? _edgeX : Mathf.Max(0f, size.X - _edgeX - spec.Width);

            overlay.Commands.Add(new DrawCommand
            {
                Text = spec.Text,
                Position = new Vector2(Mathf.Round(origin.X + x), Mathf.Round(origin.Y + baseline)),
                Color = ColorFor(spec, style) ?? style.FontColor,
            });
        }
    }

    /// <summary>An outline or shadow size at a smaller font size: 0 stays 0, anything else stays at least 1.</summary>
    private static int ScaleSize(int size, double ratio)
    {
        if (size <= 0)
            return 0;
        return Math.Clamp((int)Math.Round(size * ratio), 1, size);
    }

    private void CountGroups()
    {
        Array.Clear(_groupCount);
        foreach (var spec in _specs)
            _groupCount[(int)spec.Corner]++;
    }

    /// <summary>
    /// Sets the distances from the edges of the button to the text for this font size: the fixed gaps of the mod
    /// style, or, for the game style, its padding plus what the line box adds above and below the digits.
    /// </summary>
    private void SetEdges(TextStyle style, Font font, int fontSize, float digitH)
    {
        if (!style.HasPadding)
        {
            _edgeX = EdgeGapX;
            _edgeFar = EdgeGapX;
            _edgeTop = EdgeGapY;
            _edgeBottom = EdgeGapY;
            return;
        }

        // The game's label does not shrink: it keeps its padding on the side it is anchored to and may reach
        // almost to the other edge.
        _edgeX = style.PadX;
        _edgeFar = Mathf.Min(style.PadX, EdgeGapX);
        _edgeTop = Mathf.Max(0f, style.PadY + font.GetAscent(fontSize) - digitH);
        _edgeBottom = style.PadY + font.GetDescent(fontSize);
    }

    private bool Fits(TextStyle style, Font font, int fontSize, Vector2 size, NumberRules rules)
    {
        float digitH = Mathf.Round(fontSize * DigitHeightRatio);
        SetEdges(style, font, fontSize, digitH);

        float availW = size.X - _edgeX - _edgeFar;
        float availH = size.Y - _edgeTop - _edgeBottom;
        float step = digitH + LineGap;

        bool allFit = true;
        Array.Clear(_groupWidth);
        foreach (var spec in _specs)
        {
            // Drop decimals of shortened amounts (1.23K -> 1.2K -> 1K) until the text fits the width, like the bank does.
            FormatToFit(font, fontSize, availW, spec, rules);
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
        x = corner % 2 == 0 ? _edgeX : size.X - _edgeX - w;
        y = corner < 2 ? _edgeTop : size.Y - _edgeBottom - h;
    }

    private static void FormatToFit(Font font, int fontSize, float maxWidth, LineSpec spec, NumberRules rules)
    {
        // Only shortened amounts have decimals to drop: a capped or fully written amount is always the same text.
        for (int decimals = rules.Cap > 0 ? 0 : rules.Decimals; decimals >= 0; decimals--)
        {
            spec.Text = MakeText(spec, decimals, rules);
            spec.Width = font.GetStringSize(spec.Text, HorizontalAlignment.Left, -1f, fontSize).X;
            if (spec.Width <= maxWidth)
                return;
        }
    }

    private static string MakeText(LineSpec spec, int decimals, NumberRules rules)
    {
        string owned = FormatNumber(spec.Owned, decimals, rules);
        return spec.Required >= 0 ? owned + " / " + FormatNumber(spec.Required, decimals, rules) : owned;
    }

    /// <summary>
    /// With a cap, the game's recipe label format: the amount up to the cap and "999+" (or "99+", "9999+") above it.
    /// Otherwise the amount in full below the abbreviation start, and from there on the game's own number format
    /// (1.23K, 4.5M, ...), as used by the bank's item quantities, with at most the given decimals.
    /// </summary>
    private static string FormatNumber(long value, int decimals, NumberRules rules)
    {
        var key = (value, rules.Variant * 10 + decimals);
        if (FormatCache.TryGetValue(key, out var cached))
            return cached;

        if (FormatCache.Count > 4000)
            FormatCache.Clear();

        string text;
        if (rules.Cap > 0)
        {
            var culture = GamesByMalcs.Melvor2.Localization.Locale.Current;
            text = value > rules.Cap
                ? string.Format(culture, "{0:N0}+", rules.Cap)
                : value.ToString("N0", culture);
        }
        else if (value < rules.AbbreviateFrom)
        {
            text = value.ToString("N0", GamesByMalcs.Melvor2.Localization.Locale.Current);
        }
        else
        {
            text = GamesByMalcs.Melvor2.Core.NumberFormatter.Format(value, decimals);
        }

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
        int size = root.HasThemeFontSize("font_size", "ItemStackButton")
            ? root.GetThemeFontSize("font_size", "ItemStackButton")
            : root.GetThemeFontSize("font_size", "Button");

        overlay.ModStyle = new TextStyle
        {
            Font = root.HasThemeFont("font", "ItemStackButton")
                ? root.GetThemeFont("font", "ItemStackButton")
                : root.GetThemeFont("font", "Button"),
            FontSize = size > 0 ? size : 16,
            FontColor = Colors.White,
            OutlineSize = BankOutlineSize,
            OutlineColor = Colors.Black,
        };

        root.Draw += () => DrawOverlay(overlay);

        _overlays[id] = overlay;
        return overlay;
    }

    /// <summary>The same passes as the bank (and the game's labels): shadows, then all outlines, then all text on top of them.</summary>
    private static void DrawOverlay(ButtonOverlay overlay)
    {
        var root = overlay.Root;
        var style = overlay.Style;
        var font = style?.Font;
        if (style is null || font is null || !GodotObject.IsInstanceValid(root))
            return;

        if (style.ShadowColor.A > 0f)
        {
            if (overlay.ShadowOutline > 0)
            {
                foreach (var command in overlay.Commands)
                {
                    root.DrawStringOutline(
                        font, command.Position + overlay.ShadowOffset, command.Text, HorizontalAlignment.Left, -1f,
                        overlay.FontSize, overlay.ShadowOutline, style.ShadowColor);
                }
            }

            foreach (var command in overlay.Commands)
            {
                root.DrawString(
                    font, command.Position + overlay.ShadowOffset, command.Text, HorizontalAlignment.Left, -1f,
                    overlay.FontSize, style.ShadowColor);
            }
        }

        if (overlay.Outline > 0 && style.OutlineColor.A > 0f)
        {
            foreach (var command in overlay.Commands)
            {
                root.DrawStringOutline(
                    font, command.Position, command.Text, HorizontalAlignment.Left, -1f,
                    overlay.FontSize, overlay.Outline, style.OutlineColor);
            }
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
                {
                    loaded.Normalize();
                    return loaded;
                }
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
