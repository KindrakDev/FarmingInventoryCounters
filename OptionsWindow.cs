using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using GameDropdown = GamesByMalcs.Melvor2.CustomControls.CustomDropdown;
using GameDropdownEntry = GamesByMalcs.Melvor2.CustomControls.DropdownEntry;

namespace FarmingInventoryCounters;

/// <summary>
/// The options window, built from the game's own Settings window. The game's window is CLONED (frame, title
/// ribbon, tab column, close button) and its tabs and pages are replaced with ours:
///  * the tab column keeps only our tabs (the game's headers and cloud buttons are removed),
///  * every tab is a copy of one of the game's settings pages (dark container, tab-name ribbon, scrolling
///    list) whose rows are copies of a real game row (bold title, grey description, control on the right),
///  * the corner choice is the game's own dropdown when it can be created, otherwise a standard dropdown.
/// If the game's Settings window can't be copied, a similar window is built from the game's theme.
/// </summary>
internal sealed class OptionsWindow
{
    /// <summary>Space kept between a row's text and the control on its right (like next to the game's checkboxes).</summary>
    private const int RowGap = 14;

    /// <summary>The farming skill icon shown above the tabs.</summary>
    private const string IconPath = "res://Assets/Icons/Farming.png";

    private const float TabsWidth = 190f;
    private const float ContentWidth = 600f;
    private const int ScrollbarGap = 16;


    private static readonly string[] GameTabNames =
    {
        "LanguageSettingsButton", "GameSettingsButton", "DisplaySettingsButton", "AudioSettingsButton",
        "InterfaceSettingsButton", "TimeOfDaySettingsButton", "NotificationSettingsButton", "AccessibilitySettingsButton",
    };

    private static readonly string[] GameViewNames =
    {
        "LanguageSettingsView", "GameSettingsView", "DisplaySettingsView", "AudioSettingsView",
        "InterfaceSettingsView", "TimeOfDaySettingsView", "NotificationSettingsView", "AccessibilitySettingsView",
    };

    /// <summary>How the game's dropdowns look (closed box, list background, text, arrow), read from a live one.</summary>
    private sealed class DropdownLook
    {
        public StyleBox? Normal;
        public StyleBox? Hover;
        public StyleBox? Pressed;
        public StyleBox? Disabled;
        public StyleBox? ListPanel;
        public Font? Font;
        public int FontSize = 16;
        public Color FontColor = new(0.1f, 0.07f, 0.04f);
        public Texture2D? Arrow;
        public Vector2 MinSize = new(200f, 36f);
    }

    private sealed class DropdownSlot
    {
        public Control Dropdown = null!;
        public string[] Names = null!;
        public int Current;
        public Action<int> Set = null!;
    }

    private readonly SceneTree _tree;
    private readonly Settings _settings;
    private readonly Action _changed;
    private readonly GameLook _look;
    private readonly Action<string> _log;

    private readonly CanvasLayer _layer = new() { Layer = 120, Name = "FarmingInventoryCountersLayer" };
    private readonly Control _host = new() { Name = "FarmingInventoryCountersWindow", MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly ColorRect _dim = new() { Color = new Color(0f, 0f, 0f, 0.55f), Visible = false };
    private readonly List<Control> _pages = new();
    private readonly List<Button> _tabButtons = new();
    private readonly List<DropdownSlot> _dropdowns = new();
    private readonly ButtonGroup _tabGroup = new();
    private readonly List<(Control Control, MarginContainer Margin)> _reserves = new();
    private TextureRect? _icon;
    private Vector2 _panelBaseMin;
    private int _currentPage;

    private Control _panel = null!;
    private Control? _sizeHolder;       // keeps the biggest tab's size (plain pages only)
    private ScrollContainer? _scroll;   // only in the plain window
    private PackedScene? _dropdownScene;
    private GameDropdown? _liveDropdown;   // the game's own dropdown we copy the settings of
    private DropdownLook? _dropdownLook;
    private Control? _rowTemplate;      // a copy of one of the game's setting rows
    private Control? _headerTemplate;   // a copy of the game's "General Settings" divider (line, label, line)
    private NodePath? _rowControlPath;  // where the checkbox is inside that row
    private bool _cloned;
    private Tween? _tween;

    public OptionsWindow(SceneTree tree, Settings settings, Action changed, GameLook look, Action<string> log)
    {
        _tree = tree;
        _settings = settings;
        _changed = changed;
        _look = look;
        _log = log;

        // Dimmed backdrop: clicking it closes the window.
        _dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _dim.MouseFilter = Control.MouseFilterEnum.Stop;
        _dim.GuiInput += e =>
        {
            if (e is InputEventMouseButton mouse && mouse.Pressed && mouse.ButtonIndex == MouseButton.Left)
                Close();
        };
        _host.AddChild(_dim);

        Control? clone = null;
        try
        {
            clone = look.IsLive ? CloneGameWindow() : null;
        }
        catch (Exception ex)
        {
            _log($"copying the game's Settings window failed, using a plain window instead: {ex}");
            _pages.Clear();
            _tabButtons.Clear();
            _dropdowns.Clear();
        }

        if (clone is not null)
        {
            _panel = clone;
            _cloned = true;
        }
        else
        {
            BuildPlainPages();
            _panel = BuildPlainWindow();
        }

        _panel.Visible = false;
        _panelBaseMin = _panel.CustomMinimumSize;
        _host.AddChild(_panel);

        // The first tab is selected.
        if (_tabButtons.Count > 0)
            _tabButtons[0].SetPressedNoSignal(true);
        ShowPage(0);

        _tree.Root.AddChild(_layer);
        _layer.AddChild(_host);
        ((Viewport)_tree.Root).SizeChanged += Layout;

        ValidateDropdowns();
    }

    public bool IsAlive => GodotObject.IsInstanceValid(_host) && GodotObject.IsInstanceValid(_panel);

    public bool IsOpen => IsAlive && _panel.Visible;

    public void Open(Theme? theme)
    {
        bool wasOpen = IsOpen;

        _panel.Theme = theme;
        _dim.Visible = true;
        _panel.Visible = true;
        Layout();

        if (!wasOpen)
            Animate();

        // The size of the content is only known after the first layout pass: lay out again.
        Callable.From(Layout).CallDeferred();
        _tree.CreateTimer(0.05, true, false, false).Timeout += Layout;
    }

    /// <summary>Raised when the window is closed (the mod saves the settings then).</summary>
    public event Action? Closed;

    public void Close()
    {
        if (!IsAlive)
            return;

        bool wasOpen = _panel.Visible;
        _dim.Visible = false;
        _panel.Visible = false;

        if (wasOpen)
            Closed?.Invoke();
    }

    /// <summary>Removes the window (used when it is rebuilt with a better copy of the game's look).</summary>
    public void Dispose()
    {
        ((Viewport)_tree.Root).SizeChanged -= Layout;
        _tween?.Kill();
        if (GodotObject.IsInstanceValid(_layer))
            _layer.QueueFree();
    }

    // ───────────────────────────── The game's window, cloned ─────────────────────────────

    /// <summary>
    /// Copies the game's Settings window (without its scripts, so nothing in it is connected to the game's
    /// settings) and puts our tabs and pages in it.
    /// </summary>
    private Control? CloneGameWindow()
    {
        var live = _look.SettingsPanel;
        if (live is null || !GodotObject.IsInstanceValid(live))
            return null;

        // 0 = copy how everything looks, but no scripts, signals or groups.
        var root = (Control)live.Duplicate(0);

        // Find the game's tab buttons and pages inside the copy (same path as in the original).
        var tabs = FindInClone(live, root, GameTabNames);
        var views = FindInClone(live, root, GameViewNames);
        if (tabs.Count == 0 || views.Count == 0)
        {
            root.QueueFree();
            _log("the game's Settings window has an unexpected layout (tabs or pages not found); using a plain window instead.");
            return null;
        }

        var tabParent = tabs[0].GetParent();
        var viewParent = views[0].GetParent();
        int viewIndex = views[0].GetIndex();

        // The game's group headers and cloud buttons are not ours: remove them (with the lines around them).
        // Keep a copy of the game's group header ("-- General Settings --"): it is used for our own "Input" and
        // "Output" dividers before the game's headers are removed.
        _headerTemplate = CopyHeader(root, "General Settings");

        PruneByText(root, "General Settings", "Cloud Settings", "My Account", "Privacy Settings");

        foreach (var node in tabs)
            RemoveAndFree(node);
        foreach (var node in views)
            RemoveAndFree(node);

        // Anything still left in the tab column (divider lines, spacers) goes too.
        ClearChildren(tabParent);

        // The title ribbon says the mod's name instead of "Settings".
        foreach (var label in FindLabels(root, null))
        {
            if (SameText(label.Text, "Settings"))
            {
                label.Text = Texts.WindowTitle;
                break;
            }
        }

        // Pages: copies of the game's pages with our rows, or simple pages if that is not possible.
        bool livePages = false;
        try
        {
            livePages = BuildLivePages(live);
        }
        catch (Exception ex)
        {
            _log($"building pages from the game's rows failed, using simple pages: {ex.Message}");
        }

        if (!livePages)
        {
            foreach (var page in _pages)
                page.QueueFree();
            _pages.Clear();
            _dropdowns.Clear();
            BuildPlainPages();
            _sizeHolder = viewParent as Control;
        }

        // The farming icon goes above the tabs.
        int tabOffset = 0;
        var icon = MakeIcon();
        if (icon is not null)
        {
            tabParent.AddChild(icon);
            tabParent.MoveChild(icon, 0);
            _icon = icon;
            tabOffset = 1;
        }

        // Our tabs and pages go where the game's were, with a divider ("General" / "Input" / "Output") above each group.
        int position = tabOffset;
        string? lastGroup = null;
        for (int i = 0; i < _pages.Count; i++)
        {
            if (Texts.TabGroups[i] != lastGroup)
            {
                lastGroup = Texts.TabGroups[i];
                var header = MakeGroupHeader(lastGroup);
                tabParent.AddChild(header);
                tabParent.MoveChild(header, position++);
            }

            var tab = MakeTabButton(Texts.TabTitles[i]);
            int index = i;
            tab.Pressed += () =>
            {
                ShowPage(index);
                Layout();
            };
            tabParent.AddChild(tab);
            tabParent.MoveChild(tab, position++);
            _tabButtons.Add(tab);

            viewParent.AddChild(_pages[i]);
            viewParent.MoveChild(_pages[i], viewIndex + i);
        }

        // The game's own close button, now closing our window.
        var closeLive = Util.GetPropertyValue(live, "CloseButton") as Node;
        if (closeLive is not null && root.GetNodeOrNull(live.GetPathTo(closeLive)) is Button close)
        {
            close.Visible = true;
            close.Pressed += Close;
        }

        // Make it a normal, static window: visible, not animated or faded by the game, placed by us.
        root.Name = "FIC_SettingsClone";
        root.Visible = true;
        root.Modulate = new Color(1f, 1f, 1f, 1f);
        root.SelfModulate = new Color(1f, 1f, 1f, 1f);
        root.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        root.Set("offset_transform_enabled", false);

        // The game draws its frame with a child node (its own panel style is empty); if the copy has no
        // visible frame at all, draw a simple one so the window is never see-through.
        bool frame = HasVisibleFrame(root, 0);
        if (!frame)
            root.AddThemeStyleboxOverride("panel", FallbackFrame());

        // Only worth a line when something had to be replaced by a simpler version.
        var differences = new List<string>();
        if (!livePages)
            differences.Add("simple pages");
        if (!frame)
            differences.Add("own frame");
        if (_dropdownScene is null)
            differences.Add("standard dropdown");
        if (differences.Count > 0)
            _log($"copied the game's Settings window, with {string.Join(", ", differences)}.");

        return root;
    }

    /// <summary>
    /// Builds our pages (one per tab) as copies of one of the game's own pages, with its rows replaced by rows made
    /// from a real game row. Returns false when the game's page has an unexpected layout.
    /// </summary>
    private bool BuildLivePages(Control live)
    {
        var view = Util.GetPropertyValue(live, "InterfaceSettingsView") as Control;
        var tab = Util.GetPropertyValue(live, "InterfaceSettingsButton") as Button;
        var rowControl = _look.SwitchTemplate;
        if (view is null || tab is null || rowControl is null)
            return false;

        // The row = the nearest container around the checkbox that also holds the row's text labels.
        Node? row = null;
        for (Node? n = rowControl.GetParent(); n is not null && n != view; n = n.GetParent())
        {
            if (FindLabels(n, rowControl).Count > 0)
            {
                row = n;
                break;
            }
        }

        var rowsParent = row?.GetParent();
        if (row is null || rowsParent is null)
            return false;

        _rowTemplate = (Control)row.Duplicate(0);
        _rowControlPath = row.GetPathTo(rowControl);

        // The game's real dropdown, if it is a scene of its own we can create again.
        var display = Util.GetPropertyValue(live, "DisplaySettingsView");
        if (Util.GetPropertyValue(display, "ScreenModeDropdown") is Control dropdownOriginal)
        {
            // How the game's dropdowns look: used to style ours when the game's can't be created again.
            _dropdownLook = CaptureDropdownLook(dropdownOriginal);

            if (!string.IsNullOrEmpty(dropdownOriginal.SceneFilePath) && ResourceLoader.Exists(dropdownOriginal.SceneFilePath))
            {
                _dropdownScene = GD.Load<PackedScene>(dropdownOriginal.SceneFilePath);
                _liveDropdown = dropdownOriginal as GameDropdown;
            }
        }

        string gameTabText = tab.Text;
        var rowsPath = view.GetPathTo(rowsParent);

        for (int i = 0; i < Texts.TabTitles.Length; i++)
        {
            var page = (Control)view.Duplicate(0);
            page.Name = "FIC_Page";
            page.Visible = false;

            var rows = page.GetNodeOrNull(rowsPath);
            if (rows is null)
                return false;

            // The ribbon with the tab's name (it carries the same text as the game's tab button).
            Label? ribbon = null;
            foreach (var label in FindLabels(page, null))
            {
                if (SameText(label.Text, gameTabText))
                {
                    ribbon = label;
                    break;
                }
            }

            // Remove the game's rows, but keep whatever holds the ribbon.
            for (int c = rows.GetChildCount() - 1; c >= 0; c--)
            {
                var child = rows.GetChild(c);
                if (ribbon is not null && (child == ribbon || child.IsAncestorOf(ribbon)))
                    continue;
                RemoveAndFree(child);
            }

            if (ribbon is not null)
                ribbon.Text = Texts.TabTitles[i];

            switch (i)
            {
                case 0:
                    rows.AddChild(ChoiceRow(Texts.StyleTitle, Texts.StyleDescription, Texts.StyleNames,
                        (int)_settings.Style, v => _settings.Style = (CounterStyle)v));
                    rows.AddChild(ChoiceRow(Texts.FormatTitle, Texts.FormatDescription, Texts.FormatNames,
                        (int)_settings.LargeNumbers, v => _settings.LargeNumbers = (LargeNumberFormat)v));
                    rows.AddChild(ChoiceRow(Texts.AbbreviationStartTitle, Texts.AbbreviationStartDescription, Texts.AbbreviationStartNames,
                        (int)_settings.AbbreviateFrom, v => _settings.AbbreviateFrom = (AbbreviationStart)v));
                    rows.AddChild(ChoiceRow(Texts.DecimalsTitle, Texts.DecimalsDescription, Texts.DecimalsNames,
                        Math.Clamp(_settings.AbbreviationDecimals, 0, 2), v => _settings.AbbreviationDecimals = v));
                    break;

                case 1:
                    rows.AddChild(SwitchRow(Texts.IngredientsShowTitle, Texts.IngredientsShowDescription,
                        _settings.ShowIngredients, on => _settings.ShowIngredients = on));
                    rows.AddChild(DropdownRow(Texts.IngredientsPositionTitle, Texts.IngredientsPositionDescription,
                        _settings.IngredientsCorner, c => _settings.IngredientsCorner = c));
                    rows.AddChild(SwitchRow(Texts.ColorTitle, Texts.ColorDescription,
                        _settings.ColorByAvailability, on => _settings.ColorByAvailability = on));
                    rows.AddChild(ColorRow(Texts.EnoughColorTitle, Texts.EnoughColorDescription,
                        _settings.EnoughColor, Settings.DefaultEnoughColor, hex => _settings.EnoughColor = hex));
                    rows.AddChild(ColorRow(Texts.MissingColorTitle, Texts.MissingColorDescription,
                        _settings.MissingColor, Settings.DefaultMissingColor, hex => _settings.MissingColor = hex));
                    rows.AddChild(SwitchRow(Texts.RequiredTitle, Texts.RequiredDescription,
                        _settings.ShowRequiredAmount, on => _settings.ShowRequiredAmount = on));
                    break;

                case 2:
                    rows.AddChild(SwitchRow(Texts.CompostShowTitle, Texts.CompostShowDescription,
                        _settings.ShowCompost, on => _settings.ShowCompost = on));
                    rows.AddChild(DropdownRow(Texts.CompostPositionTitle, Texts.CompostPositionDescription,
                        _settings.CompostCorner, c => _settings.CompostCorner = c));
                    break;

                default:
                    rows.AddChild(SwitchRow(Texts.ProductsShowTitle, Texts.ProductsShowDescription,
                        _settings.ShowProduct, on => _settings.ShowProduct = on));
                    rows.AddChild(DropdownRow(Texts.ProductsPositionTitle, Texts.ProductsPositionDescription,
                        _settings.ProductCorner, c => _settings.ProductCorner = c));
                    break;

            }

            _pages.Add(page);
        }

        return true;
    }

    // ───────────────────────────── Rows made from the game's row ─────────────────────────────

    /// <summary>A row with a title, a description and a checkbox, copied from a real game row.</summary>
    private Control SwitchRow(string title, string description, bool value, Action<bool> set)
    {
        var row = (Control)_rowTemplate!.Duplicate(0);
        row.Visible = true;

        var control = row.GetNodeOrNull(_rowControlPath!) as CheckButton;
        if (control is null)
            throw new InvalidOperationException("the game's row has no checkbox where expected");

        SetRowTexts(row, control, title, description);

        control.SetPressedNoSignal(value);
        control.Toggled += on =>
        {
            set(on);
            _changed();
        };
        return row;
    }

    /// <summary>A row with a title, a description and the corner dropdown on the right, where the checkbox would be.</summary>
    private Control DropdownRow(string title, string description, Corner current, Action<Corner> set)
    {
        return ChoiceRow(title, description, Texts.CornerNames, (int)current, i => set((Corner)i));
    }

    /// <summary>A row with a title, a description and a dropdown of the given choices on the right, where the checkbox would be.</summary>
    private Control ChoiceRow(string title, string description, string[] names, int current, Action<int> set)
    {
        var row = (Control)_rowTemplate!.Duplicate(0);
        row.Visible = true;

        var control = row.GetNodeOrNull(_rowControlPath!) as Control;
        if (control is null)
            throw new InvalidOperationException("the game's row has no control where expected");

        SetRowTexts(row, control, title, description);
        PlaceInRow(row, control, CreateChoiceDropdown(names, current, set));
        return row;
    }

    /// <summary>A row with a title, a description and a color code field (with a swatch and Reset) on the right.</summary>
    private Control ColorRow(string title, string description, string current, string defaultCode, Action<string> set)
    {
        var row = (Control)_rowTemplate!.Duplicate(0);
        row.Visible = true;

        var control = row.GetNodeOrNull(_rowControlPath!) as Control;
        if (control is null)
            throw new InvalidOperationException("the game's row has no control where expected");

        SetRowTexts(row, control, title, description);
        PlaceInRow(row, control, CreateColorEdit(current, defaultCode, set));
        return row;
    }

    /// <summary>
    /// Puts a control where the row's checkbox was: on the right edge of the row, vertically centred, at its own
    /// size, and drawn on top of the row's texts. In the game's rows the checkbox spans the whole row (its tick
    /// is drawn at the right) and the texts are laid over it, so the new control must not inherit "fill the row".
    /// The texts stop just before the new control (see <see cref="UpdateReserves"/>).
    /// </summary>
    private void PlaceInRow(Control row, Control old, Control replacement)
    {
        var parent = old.GetParent();
        if (parent is null)
            return;

        var labels = FindLabels(row, old);

        parent.RemoveChild(old);
        old.QueueFree();
        parent.AddChild(replacement);   // last child = drawn on top of the texts

        if (parent is Container)
        {
            replacement.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
            replacement.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

            // Next to the texts in a box row the space is shared automatically; in an overlay it must be reserved.
            if (parent is not BoxContainer)
                ReserveSpaceNextTo(row, parent, labels, replacement);
            return;
        }

        replacement.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterRight, Control.LayoutPresetMode.Minsize, 12);
        replacement.GrowHorizontal = Control.GrowDirection.Begin;   // if it gets wider, it grows to the left
        replacement.GrowVertical = Control.GrowDirection.Both;
        ReserveRightSpace(row, labels, replacement);
    }

    /// <summary>
    /// The texts sit in the same container as the control (laid over each other): put the block of texts in a
    /// margin on the right. The game's own rows already keep some room on the right for their checkbox; the new
    /// control takes that place, so that room is cleared and replaced by exactly the width of the new control.
    /// </summary>
    private void ReserveSpaceNextTo(Control row, Node parent, List<Label> labels, Control control)
    {
        if (labels.Count == 0)
            return;

        // The block of texts = the ancestor of the first label that is a direct child of that container.
        Node? block = labels[0];
        while (block is not null && block.GetParent() != parent)
        {
            if (block == row)
            {
                block = null;
                break;
            }
            block = block.GetParent();
        }

        if (block is Control blockControl)
        {
            ClearRightMargins(labels[0], blockControl);

            int index = blockControl.GetIndex();
            var wrapper = new MarginContainer
            {
                SizeFlagsHorizontal = blockControl.SizeFlagsHorizontal,
                SizeFlagsVertical = blockControl.SizeFlagsVertical,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            wrapper.AddThemeConstantOverride("margin_right", RowGap);   // set to the control's real width in Layout()

            parent.RemoveChild(blockControl);
            wrapper.AddChild(blockControl);
            parent.AddChild(wrapper);
            parent.MoveChild(wrapper, index);

            _reserves.Add((control, wrapper));
            return;
        }

        ReserveRightSpace(row, labels, control);
    }

    /// <summary>Uses a margin around the row's texts (if the game has one) to keep them clear of the control.</summary>
    private void ReserveRightSpace(Control row, List<Label> labels, Control control)
    {
        if (labels.Count == 0)
            return;

        ClearRightMargins(labels[0], row);

        for (Node? node = labels[0].GetParent(); node is not null; node = node.GetParent())
        {
            if (node is MarginContainer margin)
            {
                margin.AddThemeConstantOverride("margin_right", RowGap);   // set to the control's real width in Layout()
                _reserves.Add((control, margin));
                return;
            }
            if (node == row)
                break;
        }
    }

    /// <summary>Removes the right margin of every margin container from a node up to (and including) an ancestor.</summary>
    private static void ClearRightMargins(Node from, Node upTo)
    {
        for (Node? node = from.GetParent(); node is not null; node = node.GetParent())
        {
            if (node is MarginContainer margin)
                margin.AddThemeConstantOverride("margin_right", 0);
            if (node == upTo)
                break;
        }
    }

    /// <summary>Makes each row's text end just before its control, using the control's real width.</summary>
    private void UpdateReserves()
    {
        for (int i = _reserves.Count - 1; i >= 0; i--)
        {
            var (control, margin) = _reserves[i];
            if (!GodotObject.IsInstanceValid(control) || !GodotObject.IsInstanceValid(margin))
            {
                _reserves.RemoveAt(i);
                continue;
            }

            int want = (int)Mathf.Ceil(control.GetCombinedMinimumSize().X) + RowGap;
            if (margin.GetThemeConstant("margin_right") != want)
                margin.AddThemeConstantOverride("margin_right", want);
        }
    }

    // ───────────────────────────── Icon above the tabs ─────────────────────────────

    private static TextureRect? MakeIcon()
    {
        if (!ResourceLoader.Exists(IconPath))
            return null;

        var texture = GD.Load<Texture2D>(IconPath);
        if (texture is null)
            return null;

        return new TextureRect
        {
            Name = "FIC_Icon",
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
        };
    }

    /// <summary>The icon is a square, half as wide as the tab column.</summary>
    private void UpdateIconSize()
    {
        if (_icon is null || !GodotObject.IsInstanceValid(_icon) || _tabButtons.Count == 0)
            return;

        float width = _tabButtons[0].Size.X;
        if (width > 8f)
            _icon.CustomMinimumSize = new Vector2(0f, width * 0.5f);
    }

    /// <summary>
    /// The window keeps the size of its biggest tab (both width and height): every tab is shown once to measure
    /// the window, and the largest size is kept as the window's minimum, so it never changes between tabs.
    /// </summary>
    private void ReserveBiggestTab(Vector2 screen)
    {
        int current = _currentPage;

        _panel.CustomMinimumSize = _panelBaseMin;
        Vector2 biggest = _panelBaseMin;

        for (int i = 0; i < _pages.Count; i++)
        {
            ShowPage(i);
            Vector2 needed = _panel.GetCombinedMinimumSize();
            biggest = new Vector2(Mathf.Max(biggest.X, needed.X), Mathf.Max(biggest.Y, needed.Y));
        }

        ShowPage(current);

        // Never bigger than the screen.
        _panel.CustomMinimumSize = new Vector2(
            Mathf.Min(biggest.X, screen.X * 0.96f),
            Mathf.Min(biggest.Y, screen.Y * 0.96f));
    }

    /// <summary>The row's first label is the title, the second is the description.</summary>
    private static void SetRowTexts(Control row, Control control, string title, string description)
    {
        var labels = FindLabels(row, control);

        if (labels.Count >= 1)
            labels[0].Text = title;
        else if (control is Button button)
            button.Text = title;

        if (labels.Count >= 2)
            labels[1].Text = description;
        else
            row.TooltipText = description;

        // If the checkbox had its own text, the labels now say it instead.
        if (labels.Count >= 1 && control is Button own)
            own.Text = "";
    }

    // ───────────────────────────── Dropdown ─────────────────────────────

    private Control CreateChoiceDropdown(string[] names, int current, Action<int> set)
    {
        if (_dropdownScene is not null)
        {
            try
            {
                if (_dropdownScene.Instantiate() is GameDropdown dropdown)
                {
                    // The dropdown's own scene is only a bare template: its textures, text style and arrow are set
                    // on each instance in the settings page. Copy them from the game's live dropdown.
                    if (_liveDropdown is not null && GodotObject.IsInstanceValid(_liveDropdown))
                        CopyDropdownSettings(_liveDropdown, dropdown);

                    var entries = new GameDropdownEntry[names.Length];
                    for (int i = 0; i < entries.Length; i++)
                        entries[i] = new GameDropdownEntry { Text = names[i] };

                    dropdown.Items = entries;
                    dropdown.AutoSelectIndex = Math.Clamp(current, 0, names.Length - 1);
                    dropdown.ItemSelected += (_, e) =>
                    {
                        set((int)e.Index);
                        _changed();
                    };

                    _dropdowns.Add(new DropdownSlot { Dropdown = dropdown, Names = names, Current = current, Set = set });
                    return dropdown;
                }
            }
            catch (Exception ex)
            {
                _log($"could not create the game's dropdown, using a standard one: {ex.Message}");
            }
        }

        return CreateOptionDropdown(names, current, set);
    }

    /// <summary>
    /// A dropdown built from a standard one and dressed like the game's: the same closed box, text, arrow and
    /// list background (read from a live game dropdown).
    /// </summary>
    /// <summary>
    /// Copies the exported settings (textures, colours, sizes, theme variations, item scene...) of the game's
    /// dropdown to a new one. Node references are not copied: they belong to each instance's own scene.
    /// </summary>
    private void CopyDropdownSettings(GameDropdown from, GameDropdown to)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        int copied = 0;
        int skipped = 0;
        foreach (var property in typeof(GameDropdown).GetProperties(flags))
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0)
                continue;
            if (property.GetCustomAttribute<ExportAttribute>() is null)
                continue;
            if (typeof(Node).IsAssignableFrom(property.PropertyType))
                continue;
            if (property.Name is "Items" or "AutoSelectIndex" or "SelectedIndex")
                continue;

            try
            {
                property.SetValue(to, property.GetValue(from));
                copied++;
            }
            catch
            {
                skipped++;
            }
        }

        if (skipped > 0)
            _log($"copied {copied} settings of the game's dropdown; {skipped} could not be copied.");
    }

    private Control CreateOptionDropdown(string[] names, int current, Action<int> set)
    {
        var dropdown = new OptionButton
        {
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(200f, 0f),
        };

        var look = _dropdownLook;
        if (look is not null)
        {
            dropdown.CustomMinimumSize = look.MinSize;

            var normal = look.Normal;
            var hover = look.Hover ?? normal;
            var pressed = look.Pressed ?? normal;
            var disabled = look.Disabled ?? normal;
            if (normal is not null)
            {
                dropdown.AddThemeStyleboxOverride("normal", normal);
                dropdown.AddThemeStyleboxOverride("hover", hover!);
                dropdown.AddThemeStyleboxOverride("pressed", pressed!);
                dropdown.AddThemeStyleboxOverride("hover_pressed", pressed!);
                dropdown.AddThemeStyleboxOverride("disabled", disabled!);
                dropdown.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
            }

            StyleText(dropdown, look);
            if (look.Arrow is not null)
                dropdown.AddThemeIconOverride("arrow", look.Arrow);

            // The list that opens: the game's list background and the same text.
            var popup = dropdown.GetPopup();
            if (look.ListPanel is not null)
                popup.AddThemeStyleboxOverride("panel", look.ListPanel);
            if (look.Font is not null)
                popup.AddThemeFontOverride("font", look.Font);
            popup.AddThemeFontSizeOverride("font_size", look.FontSize);
            popup.AddThemeColorOverride("font_color", look.FontColor);
            popup.AddThemeColorOverride("font_hover_color", look.FontColor);
            popup.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0.14f) });
            popup.AddThemeConstantOverride("v_separation", 8);
        }

        foreach (var name in names)
            dropdown.AddItem(name);
        dropdown.Select(Math.Clamp(current, 0, names.Length - 1));
        dropdown.ItemSelected += index =>
        {
            set((int)index);
            _changed();
        };
        return dropdown;
    }

    private static void StyleText(OptionButton dropdown, DropdownLook look)
    {
        if (look.Font is not null)
            dropdown.AddThemeFontOverride("font", look.Font);
        dropdown.AddThemeFontSizeOverride("font_size", look.FontSize);
        foreach (var name in new[]
                 {
                     "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color",
                     "font_focus_color", "font_disabled_color",
                 })
        {
            dropdown.AddThemeColorOverride(name, look.FontColor);
        }
    }

    /// <summary>
    /// Reads how a live game dropdown looks. The game builds its closed box and its list background itself, from
    /// textures and a style template with a colour per state (see its UpdateTextures); the same is done here.
    /// </summary>
    private DropdownLook? CaptureDropdownLook(Control dropdown)
    {
        var look = new DropdownLook();

        // Closed box: the game's closed texture in a style template, with a colour for each state.
        if (Util.GetMemberValue(dropdown, "ClosedTexture") is Texture2D closed)
        {
            var template = Util.GetMemberValue(dropdown, "_closedStyleTemplate") as StyleBoxTexture;
            var modulate = Util.GetMemberValue(dropdown, "ClosedTextureModulate") is Color m ? m : new Color(1f, 1f, 1f, 1f);

            look.Normal = MakeTextureStyle(template, closed, Multiply(modulate, new Color(1f, 1f, 1f, 1f)));
            look.Hover = MakeTextureStyle(template, closed, Multiply(modulate, new Color(1.08f, 1.08f, 1.08f, 1f)));
            look.Pressed = MakeTextureStyle(template, closed, Multiply(modulate, new Color(0.88f, 0.88f, 0.88f, 1f)));
            look.Disabled = MakeTextureStyle(template, closed, Multiply(modulate, new Color(1f, 1f, 1f, 0.45f)));
        }
        else if (Util.GetPropertyValue(dropdown, "Toggle") is Control toggle && GodotObject.IsInstanceValid(toggle))
        {
            // No closed texture: use whatever styles the game's button currently has.
            look.Normal = toggle.GetThemeStylebox("normal");
            look.Hover = toggle.GetThemeStylebox("hover");
            look.Pressed = toggle.GetThemeStylebox("pressed");
            look.Disabled = toggle.GetThemeStylebox("disabled");
        }

        // The list that opens.
        if (Util.GetMemberValue(dropdown, "ListTexture") is Texture2D listTexture)
        {
            var template = Util.GetMemberValue(dropdown, "_listStyleTemplate") as StyleBoxTexture;
            var modulate = Util.GetMemberValue(dropdown, "ListTextureModulate") is Color m ? m : new Color(1f, 1f, 1f, 1f);
            look.ListPanel = MakeTextureStyle(template, listTexture, modulate);
        }

        // The text: the game's value label (its theme variation decides font, size and colour).
        if (Util.GetPropertyValue(dropdown, "ValueLabel") is Label value && GodotObject.IsInstanceValid(value))
        {
            look.Font = value.GetThemeFont("font");
            look.FontSize = Math.Max(10, value.GetThemeFontSize("font_size"));
            look.FontColor = value.GetThemeColor("font_color");
        }

        look.Arrow = Util.GetMemberValue(dropdown, "ArrowTexture") as Texture2D;

        if (Util.GetMemberValue(dropdown, "ToggleMinSize") is Vector2 min && min.X > 0f)
            look.MinSize = new Vector2(Math.Max(min.X, 190f), Math.Max(min.Y, 32f));

        if (look.Normal is null)
        {
            _log("could not read how the game's dropdown looks; dropdowns use the standard look.");
            return null;
        }

        return look;
    }

    private static StyleBoxTexture MakeTextureStyle(StyleBoxTexture? template, Texture2D texture, Color modulate)
    {
        var style = template is not null ? (StyleBoxTexture)template.Duplicate(false) : new StyleBoxTexture();
        style.Texture = texture;
        style.ModulateColor = modulate;
        return style;
    }

    private static Color Multiply(Color a, Color b)
    {
        return new Color(a.R * b.R, a.G * b.G, a.B * b.B, a.A * b.A);
    }

    // ───────────────────────────── Color code field ─────────────────────────────

    /// <summary>
    /// A color code field with a live swatch and a Reset button. Typing a valid code (#RRGGBB, RRGGBB or #RGB)
    /// applies it immediately; an invalid code is shown in red and ignored.
    /// </summary>
    private Control CreateColorEdit(string current, string defaultCode, Action<string> set)
    {
        Color start = ColorUtil.ParseOr(current, ColorUtil.ParseOr(defaultCode, Colors.White));

        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", 8);

        // The swatch shows the color as it will appear.
        var swatchStyle = new StyleBoxFlat
        {
            BgColor = start,
            BorderColor = new Color(1f, 1f, 1f, 0.7f),
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        };
        var swatch = new Panel
        {
            CustomMinimumSize = new Vector2(34f, 34f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        swatch.AddThemeStyleboxOverride("panel", swatchStyle);
        box.AddChild(swatch);

        var edit = new LineEdit
        {
            Text = ColorUtil.ToHex(start),
            PlaceholderText = Texts.ColorCodePlaceholder,
            MaxLength = 7,
            Alignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(120f, 0f),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        box.AddChild(edit);

        var reset = new Button
        {
            Text = Texts.ResetButton,
            ThemeTypeVariation = "TexturedButton4x",
            FocusMode = Control.FocusModeEnum.None,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        box.AddChild(reset);

        string lastValid = ColorUtil.ToHex(start);

        void Apply(string text)
        {
            if (ColorUtil.TryParse(text, out var color))
            {
                lastValid = ColorUtil.ToHex(color);
                swatchStyle.BgColor = color;
                edit.Modulate = new Color(1f, 1f, 1f, 1f);
                set(lastValid);
                _changed();
            }
            else
            {
                edit.Modulate = new Color(1f, 0.55f, 0.55f, 1f);   // not a valid color code (yet)
            }
        }

        // When the field is left (or Enter is pressed), show the tidy form of a valid code, or go back to the last valid one.
        void Finish()
        {
            edit.Text = lastValid;
            edit.Modulate = new Color(1f, 1f, 1f, 1f);
        }

        edit.TextChanged += Apply;
        edit.TextSubmitted += _ => Finish();
        edit.FocusExited += Finish;
        reset.Pressed += () =>
        {
            edit.Text = defaultCode;
            Apply(defaultCode);
            Finish();
        };

        return box;
    }

    /// <summary>
    /// The game's dropdown fills itself in when it enters the tree. If it did not come out working (its
    /// parts are missing), it is replaced by a standard dropdown in the same place.
    /// </summary>
    private void ValidateDropdowns()
    {
        foreach (var slot in _dropdowns)
        {
            var dropdown = slot.Dropdown;
            if (!GodotObject.IsInstanceValid(dropdown))
                continue;

            bool works =
                Util.GetPropertyValue(dropdown, "Toggle") is Control toggle && GodotObject.IsInstanceValid(toggle)
                && Util.GetPropertyValue(dropdown, "ItemList") is Node
                && Util.GetPropertyValue(dropdown, "ValueLabel") is Control;

            if (works)
                continue;

            var parent = dropdown.GetParent();
            if (parent is null)
                continue;

            int index = dropdown.GetIndex();
            var replacement = CreateOptionDropdown(slot.Names, slot.Current, slot.Set);
            replacement.SizeFlagsHorizontal = dropdown.SizeFlagsHorizontal;
            replacement.SizeFlagsVertical = dropdown.SizeFlagsVertical;

            parent.RemoveChild(dropdown);
            dropdown.QueueFree();
            parent.AddChild(replacement);
            parent.MoveChild(replacement, index);

            _log("the game's dropdown did not initialise when created by the mod; a styled standard dropdown is used instead.");
        }
    }

    // ───────────────────────────── Finding and removing nodes ─────────────────────────────

    private static List<Node> FindInClone(Control live, Control clone, string[] names)
    {
        var found = new List<Node>();
        foreach (var name in names)
        {
            if (Util.GetPropertyValue(live, name) is not Node original || !GodotObject.IsInstanceValid(original))
                continue;

            var copy = clone.GetNodeOrNull(live.GetPathTo(original));
            if (copy is not null)
                found.Add(copy);
        }
        return found;
    }

    /// <summary>All Label nodes under a node (in tree order), except those inside <paramref name="except"/>.</summary>
    private static List<Label> FindLabels(Node under, Node? except)
    {
        var result = new List<Label>();
        foreach (var node in under.FindChildren("*", "Label", true, false))
        {
            if (node is not Label label)
                continue;
            if (except is not null && (node == except || except.IsAncestorOf(node)))
                continue;
            result.Add(label);
        }
        return result;
    }

    private static bool SameText(string? a, string? b)
    {
        return string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static void RemoveAndFree(Node node)
    {
        node.GetParent()?.RemoveChild(node);
        node.QueueFree();
    }

    private static void ClearChildren(Node parent)
    {
        for (int i = parent.GetChildCount() - 1; i >= 0; i--)
            RemoveAndFree(parent.GetChild(i));
    }

    /// <summary>Removes every label or button with this text, together with divider lines around it.</summary>
    private static void PruneByText(Node root, params string[] texts)
    {
        var targets = new List<Node>();
        foreach (var node in root.FindChildren("*", "Control", true, false))
        {
            foreach (var text in texts)
            {
                if ((node is Label label && SameText(label.Text, text)) || (node is Button button && SameText(button.Text, text)))
                    targets.Add(node);
            }
        }

        foreach (var node in targets)
        {
            if (!GodotObject.IsInstanceValid(node) || node.GetParent() is null)
                continue;

            Node target = ClimbDecorations(node, root);
            RemoveAndFree(target);
        }
    }

    /// <summary>
    /// From a label or button, climbs to the container that holds it together with only decoration (for example the
    /// lines beside a header), without going into containers that also hold other things (like the other tabs).
    /// </summary>
    private static Node ClimbDecorations(Node node, Node root)
    {
        Node target = node;
        while (true)
        {
            var parent = target.GetParent();
            if (parent is null || parent == root)
                break;

            bool onlyDecoration = true;
            for (int i = 0; i < parent.GetChildCount(); i++)
            {
                var sibling = parent.GetChild(i);
                if (sibling != target && !IsDecoration(sibling))
                {
                    onlyDecoration = false;
                    break;
                }
            }

            if (!onlyDecoration)
                break;
            target = parent;
        }
        return target;
    }

    /// <summary>A copy of a header of the game's tab column (the label with its lines), found by its text.</summary>
    private static Control? CopyHeader(Node root, string text)
    {
        foreach (var node in root.FindChildren("*", "Control", true, false))
        {
            if (node is Label label && SameText(label.Text, text))
                return ClimbDecorations(node, root).Duplicate(0) as Control;
        }
        return null;
    }

    /// <summary>A divider for the tab column, like the game's "General Settings": a label with a line each side.</summary>
    private Control MakeGroupHeader(string text)
    {
        if (_headerTemplate is not null && GodotObject.IsInstanceValid(_headerTemplate))
        {
            var header = (Control)_headerTemplate.Duplicate(0);
            header.Visible = true;

            Label? label = header as Label;
            if (label is null)
            {
                var labels = FindLabels(header, null);
                if (labels.Count > 0)
                    label = labels[0];
            }
            if (label is not null)
                label.Text = text;
            return header;
        }

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(new HSeparator { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });

        var title = new Label { Text = text, SelfModulate = new Color(1f, 1f, 1f, 0.7f) };
        title.AddThemeFontSizeOverride("font_size", 15);
        row.AddChild(title);

        row.AddChild(new HSeparator { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter });
        return row;
    }

    private static bool IsDecoration(Node node)
    {
        return node is HSeparator || node is VSeparator || node is ColorRect || node is TextureRect
               || node is Panel || node is NinePatchRect
               || (node.GetType() == typeof(Control) && node.GetChildCount() == 0);
    }

    /// <summary>Does the copy contain something that draws a frame (a framed panel or a nine-patch)?</summary>
    private static bool HasVisibleFrame(Node node, int depth)
    {
        if (depth > 8)
            return false;

        if (node is NinePatchRect)
            return true;

        if ((node is Panel || node is PanelContainer) && node is Control control && control.HasThemeStylebox("panel"))
        {
            var style = control.GetThemeStylebox("panel");
            if (style is not null && style is not StyleBoxEmpty)
                return true;
        }

        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            if (HasVisibleFrame(node.GetChild(i), depth + 1))
                return true;
        }
        return false;
    }

    // ───────────────────────────── Plain window (when the game's can't be copied) ─────────────────────────────

    private Control BuildPlainWindow()
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", FallbackFrame());

        var margin = new MarginContainer();
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            margin.AddThemeConstantOverride(side, 14);
        panel.AddChild(margin);

        var body = new HBoxContainer();
        body.AddThemeConstantOverride("separation", 16);
        margin.AddChild(body);

        var tabs = new VBoxContainer { CustomMinimumSize = new Vector2(TabsWidth, 0f) };
        tabs.AddThemeConstantOverride("separation", 4);
        body.AddChild(tabs);

        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 10);
        body.AddChild(right);

        var header = new HBoxContainer();
        right.AddChild(header);

        var title = new Label
        {
            Text = Texts.WindowTitle,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        title.AddThemeFontSizeOverride("font_size", 22);
        header.AddChild(title);
        header.AddChild(MakeCloseButton());

        _scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        right.AddChild(_scroll);
        _sizeHolder = _scroll;

        var pagesMargin = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        pagesMargin.AddThemeConstantOverride("margin_right", ScrollbarGap);
        _scroll.AddChild(pagesMargin);

        var pagesHost = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        pagesMargin.AddChild(pagesHost);

        var plainIcon = MakeIcon();
        if (plainIcon is not null)
        {
            tabs.AddChild(plainIcon);
            _icon = plainIcon;
        }

        string? plainGroup = null;
        for (int i = 0; i < _pages.Count; i++)
        {
            if (Texts.TabGroups[i] != plainGroup)
            {
                plainGroup = Texts.TabGroups[i];
                tabs.AddChild(MakeGroupHeader(plainGroup));
            }

            var tab = MakeTabButton(Texts.TabTitles[i]);
            int index = i;
            tab.Pressed += () =>
            {
                ShowPage(index);
                Layout();
            };
            tabs.AddChild(tab);
            _tabButtons.Add(tab);

            pagesHost.AddChild(_pages[i]);
        }

        return panel;
    }

    private static StyleBoxFlat FallbackFrame()
    {
        return new StyleBoxFlat
        {
            BgColor = new Color(0.09f, 0.1f, 0.13f, 0.98f),
            BorderColor = new Color(0.45f, 0.4f, 0.28f),
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = 10f,
            ContentMarginRight = 10f,
            ContentMarginTop = 10f,
            ContentMarginBottom = 10f,
        };
    }

    // ───────────────────────────── Simple pages (fallback) ─────────────────────────────

    /// <summary>Simple pages with the same texts as the game-styled ones and normal dropdowns for the choices.</summary>
    private void BuildPlainPages()
    {
        var appearance = NewPlainPage();
        appearance.AddChild(Heading(Texts.TabTitles[0]));
        appearance.AddChild(PlainRow(Texts.StyleTitle, Texts.StyleDescription,
            CreateOptionDropdown(Texts.StyleNames, (int)_settings.Style, v => _settings.Style = (CounterStyle)v)));
        appearance.AddChild(PlainRow(Texts.FormatTitle, Texts.FormatDescription,
            CreateOptionDropdown(Texts.FormatNames, (int)_settings.LargeNumbers, v => _settings.LargeNumbers = (LargeNumberFormat)v)));
        appearance.AddChild(PlainRow(Texts.AbbreviationStartTitle, Texts.AbbreviationStartDescription,
            CreateOptionDropdown(Texts.AbbreviationStartNames, (int)_settings.AbbreviateFrom, v => _settings.AbbreviateFrom = (AbbreviationStart)v)));
        appearance.AddChild(PlainRow(Texts.DecimalsTitle, Texts.DecimalsDescription,
            CreateOptionDropdown(Texts.DecimalsNames, Math.Clamp(_settings.AbbreviationDecimals, 0, 2), v => _settings.AbbreviationDecimals = v)));

        var ingredients = NewPlainPage();
        ingredients.AddChild(Heading(Texts.TabTitles[1]));
        ingredients.AddChild(PlainRow(Texts.IngredientsShowTitle, Texts.IngredientsShowDescription,
            Switch("", _settings.ShowIngredients, on => _settings.ShowIngredients = on)));
        ingredients.AddChild(PlainRow(Texts.IngredientsPositionTitle, Texts.IngredientsPositionDescription,
            CreateCornerOptionDropdown(_settings.IngredientsCorner, c => _settings.IngredientsCorner = c)));
        ingredients.AddChild(PlainRow(Texts.ColorTitle, Texts.ColorDescription,
            Switch("", _settings.ColorByAvailability, on => _settings.ColorByAvailability = on)));
        ingredients.AddChild(PlainRow(Texts.EnoughColorTitle, Texts.EnoughColorDescription,
            CreateColorEdit(_settings.EnoughColor, Settings.DefaultEnoughColor, hex => _settings.EnoughColor = hex)));
        ingredients.AddChild(PlainRow(Texts.MissingColorTitle, Texts.MissingColorDescription,
            CreateColorEdit(_settings.MissingColor, Settings.DefaultMissingColor, hex => _settings.MissingColor = hex)));
        ingredients.AddChild(PlainRow(Texts.RequiredTitle, Texts.RequiredDescription,
            Switch("", _settings.ShowRequiredAmount, on => _settings.ShowRequiredAmount = on)));

        var compost = NewPlainPage();
        compost.AddChild(Heading(Texts.TabTitles[2]));
        compost.AddChild(PlainRow(Texts.CompostShowTitle, Texts.CompostShowDescription,
            Switch("", _settings.ShowCompost, on => _settings.ShowCompost = on)));
        compost.AddChild(PlainRow(Texts.CompostPositionTitle, Texts.CompostPositionDescription,
            CreateCornerOptionDropdown(_settings.CompostCorner, c => _settings.CompostCorner = c)));

        var products = NewPlainPage();
        products.AddChild(Heading(Texts.TabTitles[3]));
        products.AddChild(PlainRow(Texts.ProductsShowTitle, Texts.ProductsShowDescription,
            Switch("", _settings.ShowProduct, on => _settings.ShowProduct = on)));
        products.AddChild(PlainRow(Texts.ProductsPositionTitle, Texts.ProductsPositionDescription,
            CreateCornerOptionDropdown(_settings.ProductCorner, c => _settings.ProductCorner = c)));
    }

    private Control CreateCornerOptionDropdown(Corner current, Action<Corner> set)
    {
        return CreateOptionDropdown(Texts.CornerNames, (int)current, i => set((Corner)i));
    }

    private VBoxContainer NewPlainPage()
    {
        var page = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(ContentWidth, 0f),   // every tab is equally wide
            Visible = false,
        };
        page.AddThemeConstantOverride("separation", 10);
        _pages.Add(page);
        return page;
    }

    /// <summary>A simple row: title and description on the left, the control on the right.</summary>
    private static Control PlainRow(string title, string description, Control control)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 14);

        var texts = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        texts.AddThemeConstantOverride("separation", 2);

        var titleLabel = new Label { Text = title };
        titleLabel.AddThemeFontSizeOverride("font_size", 17);
        texts.AddChild(titleLabel);

        var descriptionLabel = new Label
        {
            Text = description,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(240f, 0f),
            SelfModulate = new Color(1f, 1f, 1f, 0.65f),
        };
        descriptionLabel.AddThemeFontSizeOverride("font_size", 14);
        texts.AddChild(descriptionLabel);

        row.AddChild(texts);

        control.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        control.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(control);
        return row;
    }

    private void ShowPage(int index)
    {
        _currentPage = index;
        for (int i = 0; i < _pages.Count; i++)
            _pages[i].Visible = i == index;
        if (_scroll is not null)
            _scroll.ScrollVertical = 0;
    }

    private static Label Heading(string text)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", 19);
        return label;
    }

    /// <summary>A switch row, copied from the game's own settings switches.</summary>
    private CheckButton Switch(string text, bool value, Action<bool> set)
    {
        CheckButton box;
        if (_look.SwitchTemplate is not null && GodotObject.IsInstanceValid(_look.SwitchTemplate))
            box = (CheckButton)_look.SwitchTemplate.Duplicate(0);   // 0 = copy the look only (no scripts or signals)
        else
            box = new CheckButton();

        box.Name = "FIC_Switch";
        box.Text = text;
        box.Visible = true;
        box.Disabled = false;
        box.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        box.SetPressedNoSignal(value);
        box.Toggled += on =>
        {
            set(on);
            _changed();
        };
        return box;
    }

    // ───────────────────────────── Tabs and close button ─────────────────────────────

    /// <summary>A tab button on the left, copied from the game's own settings tabs.</summary>
    private Button MakeTabButton(string text)
    {
        Button tab;
        if (_look.TabTemplate is not null && GodotObject.IsInstanceValid(_look.TabTemplate))
        {
            tab = (Button)_look.TabTemplate.Duplicate(0);
            tab.Icon = null;
        }
        else
        {
            tab = new Button { ThemeTypeVariation = "TexturedTabButtonLeft" };
        }

        tab.Name = "FIC_Tab";
        tab.Text = text;
        tab.Visible = true;
        tab.Disabled = false;
        tab.ToggleMode = true;
        tab.ButtonGroup = _tabGroup;   // our own group, so the game's own tabs are never affected
        tab.SetPressedNoSignal(false);
        return tab;
    }

    private Button MakeCloseButton()
    {
        Button close;
        if (_look.CloseTemplate is not null && GodotObject.IsInstanceValid(_look.CloseTemplate))
        {
            close = (Button)_look.CloseTemplate.Duplicate(0);
            close.Visible = true;
            close.Disabled = false;
        }
        else
        {
            close = new Button
            {
                Text = "X",
                ThemeTypeVariation = "TexturedButtonCancel2x",
                CustomMinimumSize = new Vector2(32f, 32f),
            };
        }

        close.Name = "FIC_Close";
        close.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        close.FocusMode = Control.FocusModeEnum.None;
        close.Pressed += Close;
        return close;
    }

    // ───────────────────────────── Layout and animation ─────────────────────────────

    private void Layout()
    {
        if (!IsOpen)
            return;

        Vector2 size = _panel.GetViewportRect().Size;

        // Simple pages: the window is as tall as its tallest tab (but never taller than 80% of the screen),
        // so it keeps the same size whichever tab is shown. (The game's own pages have a fixed size.)
        if (_scroll is not null || _sizeHolder is not null)
        {
            float tallest = 120f;
            foreach (var page in _pages)
                tallest = Mathf.Max(tallest, page.GetCombinedMinimumSize().Y);

            if (_scroll is not null)
            {
                float chrome = _panel.GetCombinedMinimumSize().Y - _scroll.GetCombinedMinimumSize().Y;
                _scroll.CustomMinimumSize = new Vector2(
                    ContentWidth + ScrollbarGap,
                    Mathf.Clamp(tallest, 120f, Mathf.Max(200f, size.Y * 0.8f - chrome)));
            }
            else if (_sizeHolder is not null)
            {
                _sizeHolder.CustomMinimumSize = new Vector2(ContentWidth, tallest);
            }
        }

        UpdateIconSize();
        UpdateReserves();
        if (_cloned)
            ReserveBiggestTab(size);

        _host.GlobalPosition = Vector2.Zero;
        _host.Size = size;
        _dim.Position = Vector2.Zero;
        _dim.Size = size;

        _panel.Size = Vector2.Zero;
        _panel.Size = _panel.GetCombinedMinimumSize();
        _panel.GlobalPosition = ((size - _panel.Size) / 2f).Floor();
    }

    private void Animate()
    {
        _tween?.Kill();

        _panel.Set("offset_transform_enabled", true);
        _panel.Set("offset_transform_position", new Vector2(0f, 32f));
        _panel.Modulate = new Color(1f, 1f, 1f, 0f);
        _dim.Modulate = new Color(1f, 1f, 1f, 0f);

        _tween = _tree.CreateTween().SetParallel(true);
        _tween.TweenProperty(_panel, "offset_transform_position", Vector2.Zero, 0.2)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_panel, "modulate:a", 1.0, 0.2)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_dim, "modulate:a", 1.0, 0.2)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
    }
}
