using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Quai.Core;

namespace Quai.Views;

public enum ProblemAnswer { Close, Retry, RetryAsAdmin }

/// <summary>Lists, for each item that failed, the reason, why Windows does that, and what to do (with a retry, and a retry as administrator when it can help).</summary>
public static class ProblemDialog
{
    public static ProblemAnswer Show(Window? owner, string title, IReadOnlyList<Problem> problems, bool canRetry, bool canAdmin)
    {
        var w = Dialogs.Create(owner, title, 560);
        var root = new StackPanel { Margin = new Thickness(22, 20, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = problems.Count == 1 ? Tr("One item could not be processed.") : Tr("{0} items could not be processed.", problems.Count),
            FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
        });

        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var p in problems.Take(30))
        {
            var card = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            card.Children.Add(new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = p.Path });
            var reason = new TextBlock { Text = p.Reason, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            reason.SetResourceReference(TextBlock.ForegroundProperty, "TDangerBrush");
            card.Children.Add(reason);
            card.Children.Add(Row(Tr("Why"), p.Why));
            card.Children.Add(Row(Tr("What to do"), p.Suggestion));
            list.Children.Add(card);
        }
        if (problems.Count > 30)
            list.Children.Add(Dialogs.Muted(Tr("… and {0} more", problems.Count - 30), 12.5));
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var answer = ProblemAnswer.Close;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var close = Dialogs.MakeButton(Tr("Close"), (Style)Application.Current.Resources["QuaiButton"], isCancel: true);
        close.Click += (_, _) => w.Close();
        buttons.Children.Add(close);
        if (canRetry)
        {
            var retry = Dialogs.MakeButton(Tr("Try again"), (Style)Application.Current.Resources["QuaiButton"]);
            retry.Click += (_, _) => { answer = ProblemAnswer.Retry; w.Close(); };
            buttons.Children.Add(retry);
        }
        if (canAdmin)
        {
            var admin = Dialogs.MakeButton(Tr("Try again as administrator…"), (Style)Application.Current.Resources["AccentButton"], isDefault: true);
            admin.Click += (_, _) => { answer = ProblemAnswer.RetryAsAdmin; w.Close(); };
            buttons.Children.Add(admin);
        }
        root.Children.Add(buttons);
        w.Content = root;
        w.ShowDialog();
        return answer;
    }

    private static UIElement Row(string label, string text)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0) };
        t.Inlines.Add(new System.Windows.Documents.Run(label + " : ") { FontWeight = FontWeights.SemiBold });
        t.Inlines.Add(new System.Windows.Documents.Run(text));
        t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        return t;
    }
}
