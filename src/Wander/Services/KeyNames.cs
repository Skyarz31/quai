using System;
using System.Linq;

namespace Wander.Services;

/// <summary>Names of the keys as they are printed on the user's keyboard: "Del" is "Suppr" on a French one. Letters and F-keys do not change.</summary>
public static class KeyNames
{
    /// <summary>"Ctrl+Shift+Del" in the app's language.</summary>
    public static string Local(string gesture) =>
        gesture.Length == 0 ? gesture : string.Join("+", gesture.Split('+').Select(One));

    private static string One(string key) => key switch
    {
        "Ctrl" => Tr("Ctrl"),
        "Shift" => Tr("Shift"),
        "Enter" => Tr("Enter"),
        "Del" => Tr("Del"),
        "Esc" => Tr("Esc"),
        "Space" => Tr("Space"),
        "Tab" => Tr("Tab"),
        "Backspace" => Tr("Backspace"),
        "Left" => "←", "Right" => "→", "Up" => "↑", "Down" => "↓",
        _ => key,
    };
}
