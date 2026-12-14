using System;
using Godot;

namespace FarmingInventoryCounters;

/// <summary>
/// How the game's own Settings window looks, read from the running game: its theme, its panel frame, and
/// a tab button, a switch (CheckButton) and the close button to copy. The options window clones these so
/// it looks like part of the game. If the game's settings window can't be found, the game's theme and its
/// named button styles are used instead.
/// </summary>
internal sealed class GameLook
{
    /// <summary>True when the look was copied from the game's own Settings window.</summary>
    public bool IsLive;

    /// <summary>The game's own Settings window (kept so the options window can clone it).</summary>
    public Control? SettingsPanel;

    public Theme? Theme;
    public string PanelVariation = "";
    public StyleBox? PanelStyle;
    public Button? TabTemplate;
    public Button? CloseTemplate;
    public CheckButton? SwitchTemplate;

    public static GameLook Capture(SceneTree tree)
    {
        var look = new GameLook();
        Node root = tree.Root;

        Node? settings = Util.FindNodeByTypeName(root, "SettingsPanel", 40000);

        if (settings is Control panel)
        {
            look.IsLive = true;
            look.SettingsPanel = panel;
            look.Theme = Util.ThemeOf(panel);
            look.PanelVariation = panel.ThemeTypeVariation.ToString() ?? "";
            if (panel.HasThemeStylebox("panel"))
                look.PanelStyle = panel.GetThemeStylebox("panel");

            look.TabTemplate =
                Util.GetPropertyValue(settings, "InterfaceSettingsButton") as Button
                ?? Util.GetPropertyValue(settings, "GameSettingsButton") as Button;
            look.CloseTemplate = Util.GetPropertyValue(settings, "CloseButton") as Button;

            var interfaceView = Util.GetPropertyValue(settings, "InterfaceSettingsView");
            look.SwitchTemplate =
                Util.GetPropertyValue(interfaceView, "InterfaceAnimations") as CheckButton
                ?? Util.GetPropertyValue(interfaceView, "ShowLevelGoalsAsXp") as CheckButton;
        }
        else
        {
            // No settings window in the tree: use the game's theme, taken from the main view's header.
            Node? view = Util.FindNodeByTypeName(root, "GameView", 20000);
            Node? start = (Util.GetPropertyValue(view, "Header") as Node) ?? view ?? root;
            look.Theme = Util.ThemeOf(start);
        }

        return look;
    }
}
