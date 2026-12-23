using System;
using System.Collections.Generic;
using System.Linq;

namespace Wander.Services;

public enum DialogOptionKind { Check, Radio, Choice }

/// <summary>One control a program added to its Open or Save as window: a box to tick, or a list (the encoding in Notepad).</summary>
public sealed class DialogOption
{
    public DialogOptionKind Kind { get; private init; }
    public string Text { get; private init; } = "";
    public List<string> Choices { get; private init; } = new();
    public int Chosen { get; private set; }
    public bool On { get; private set; }
    public bool Enabled { get; private init; } = true;
    private IntPtr _hwnd;

    /// <param name="own">The controls every such window has.</param>
    /// <param name="more">There is something else, that only the Windows window can show.</param>
    internal static List<DialogOption> Read(IEnumerable<IntPtr> controls, Func<IntPtr, bool> own, out bool more)
    {
        var found = new List<DialogOption>();
        more = false;
        foreach (var h in controls)
        {
            // what a program adds sits in the same kind of frame as the name and the types
            IntPtr frame = OtherWindow.GetParent(h);
            const long shown = 0x10000000, disabled = 0x08000000;
            if (own(h) || OtherWindow.ClassOf(frame) != "FloatNotifySink" || (OtherWindow.StyleOf(frame) & OtherWindow.StyleOf(h) & shown) == 0) continue;
            long style = OtherWindow.StyleOf(h);
            bool enabled = (style & disabled) == 0;
            switch (OtherWindow.ClassOf(h))
            {
                case "Button" when KindOf(style) is { } kind:
                    found.Add(new DialogOption { _hwnd = h, Kind = kind, Text = Label(OtherWindow.Text(h)), Enabled = enabled, On = OtherWindow.Ask(h, 0xF0 /* BM_GETCHECK */, IntPtr.Zero, IntPtr.Zero) == 1 });
                    break;
                case "ComboBox":
                    var lines = OtherWindow.ListOf(h);
                    if (lines.Count > 0) found.Add(new DialogOption { _hwnd = h, Kind = DialogOptionKind.Choice, Choices = lines, Enabled = enabled, Chosen = OtherWindow.ChosenIn(h) });
                    break;
                case "Button" or "Edit":
                    more = true;
                    break;
            }
        }
        return found;
    }

    internal static DialogOptionKind? KindOf(long buttonStyle) => (buttonStyle & 0xF) switch { 2 or 3 or 5 or 6 => DialogOptionKind.Check, 4 or 9 => DialogOptionKind.Radio, _ => null };

    /// <summary>"&amp;Keep a copy" without its underlined letter.</summary>
    internal static string Label(string text) => text.Replace("&&", "\0").Replace("&", "").Replace('\0', '&').Trim();

    /// <summary>Passes the choice to the program at once: some of them change their other options with it.</summary>
    public void Choose(int index) { Chosen = index; OtherWindow.Choose(_hwnd, index); }

    /// <summary>A click on the box of the program.</summary>
    public void Click()
    {
        OtherWindow.Send(_hwnd, 0xF5 /* BM_CLICK */, IntPtr.Zero, IntPtr.Zero);
        On = OtherWindow.Ask(_hwnd, 0xF0, IntPtr.Zero, IntPtr.Zero) == 1;
    }
}
