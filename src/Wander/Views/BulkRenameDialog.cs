using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wander.Core;

namespace Wander.Views;

/// <summary>Bulk rename with a live preview. Nothing is renamed until the user confirms, and never when there is a conflict.</summary>
public static class BulkRenameDialog
{
    public static List<RenamePlan>? Show(Window owner, IReadOnlyList<RenameEntry> items)
    {
        var o = new BulkRenameOptions();
        Action Update = () => { };
        var w = Dialogs.Create(owner, Tr("Rename {0} items", items.Count), 640);
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        TextBox Field(string label, Action<string> set, string hint = "", double width = double.NaN)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var tb = new TextBox { Height = 32, MinHeight = 32, ToolTip = hint.Length > 0 ? hint : null };
            if (!double.IsNaN(width)) { tb.Width = width; tb.HorizontalAlignment = HorizontalAlignment.Left; }
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);
            tb.TextChanged += (_, _) => { set(tb.Text); Update(); };
            root.Children.Add(g);
            return tb;
        }

        CheckBox Check(string text, Action<bool> set)
        {
            var c = new CheckBox { Content = text, Margin = new Thickness(0, 0, 18, 8) };
            c.Click += (_, _) => { set(c.IsChecked == true); Update(); };
            return c;
        }

        Button Cycle(string label, string[] ids, string[] names, Action<string> set)
        {
            int i = 0;
            var b = new Button { Style = (Style)Application.Current.Resources["WanderButton"], MinWidth = 150, Margin = new Thickness(0, 0, 8, 8) };
            void Show() => b.Content = label + " : " + names[i];
            Show();
            b.Click += (_, _) => { i = (i + 1) % ids.Length; set(ids[i]); Show(); Update(); };
            return b;
        }

        var find = Field(Tr("Find"), v => o.Find = v);
        Field(Tr("Replace with"), v => o.Replace = v);
        var checks = new WrapPanel();
        checks.Children.Add(Check(Tr("Regular expression (advanced)"), v => o.UseRegex = v));
        checks.Children.Add(Check(Tr("Match case"), v => o.CaseSensitive = v));
        checks.Children.Add(Check(Tr("Remove extra spaces"), v => o.TrimSpaces = v));
        checks.Children.Add(Check(Tr("Number the names already taken"), v => o.NumberTaken = v));
        root.Children.Add(checks);
        Field(Tr("New name"), v => o.Mask = v, Tr("Example: Holiday_{n:3}   —   {name} original name, {n} counter, {date} date, {parent} folder, {ext} extension"));
        var num = new StackPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(Dialogs.Muted(Tr("Pattern: {name} · {n} · {n:3} (3 digits) · {date} · {parent}"), 12));
        ((TextBlock)root.Children[^1]).Margin = new Thickness(150, -4, 0, 10);
        Field(Tr("First number"), v => o.Start = int.TryParse(v, out var n) ? n : 1, "", 80).Text = "1";
        Field(Tr("Add each time"), v => o.Step = int.TryParse(v, out var n) && n != 0 ? n : 1, "", 80).Text = "1";
        Field(Tr("Add before the name"), v => o.Prefix = v);
        Field(Tr("Add after the name"), v => o.Suffix = v);
        var opts = new WrapPanel();
        opts.Children.Add(Cycle(Tr("Case"), new[] { "none", "lower", "upper", "title", "sentence" }, new[] { Tr("unchanged"), Tr("lowercase"), Tr("UPPERCASE"), Tr("Capitalized Words"), Tr("First letter") }, v => o.CaseMode = v));
        opts.Children.Add(Cycle(Tr("Extension"), new[] { "keep", "lower", "upper" }, new[] { Tr("unchanged"), Tr("lowercase"), Tr("UPPERCASE") }, v => o.ExtMode = v));
        root.Children.Add(opts);

        var list = new ListBox { MaxHeight = 220, Style = (Style)Application.Current.Resources["WanderList"], Margin = new Thickness(0, 4, 0, 0) };
        root.Children.Add(list);
        var status = Dialogs.Muted("", 12);
        status.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(status);

        List<RenamePlan> plan = new();
        List<RenamePlan>? result = null;
        var ok = Dialogs.MakeButton(Tr("Rename"), (Style)Application.Current.Resources["AccentButton"], true);
        var cancel = Dialogs.MakeButton(Tr("Cancel"), (Style)Application.Current.Resources["WanderButton"], false, true);
        cancel.Click += (_, _) => w.Close();
        ok.Click += (_, _) => { result = plan; w.Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(cancel); buttons.Children.Add(ok);
        root.Children.Add(buttons);

        Update = () =>
        {
            plan = BulkRename.Plan(items, o);
            list.Items.Clear();
            foreach (var p in plan)
            {
                var t = new TextBlock { Margin = new Thickness(8, 3, 8, 3), TextTrimming = TextTrimming.CharacterEllipsis };
                bool changed = p.NewName != p.Entry.OldName;
                t.Text = changed ? $"{p.Entry.OldName}   →   {p.NewName}" + (p.Problem != null ? $"   ({p.Problem})" : "") : p.Entry.OldName;
                if (p.Problem != null) t.SetResourceReference(TextBlock.ForegroundProperty, "TDangerBrush");
                else if (!changed) t.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
                list.Items.Add(t);
            }
            int changes = plan.Count(p => p.NewName != p.Entry.OldName), bad = plan.Count(p => p.Problem != null);
            ok.IsEnabled = changes > 0 && bad == 0;
            status.Text = bad > 0 ? Tr("{0} to fix before renaming.", Format.Count(bad, "conflict", "conflicts")) : changes == 0 ? Tr("No changes.") : Tr("{0} will be renamed.", Format.Count(changes, "item", "items"));
        };

        w.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 80 };
        Update();
        w.Loaded += (_, _) => find.Focus();
        w.ShowDialog();
        return result;
    }
}
