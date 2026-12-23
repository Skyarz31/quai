using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>
/// Base of the three presentations of an item (Details row, List cell, Icons tile). Receives its item through the DataContext
/// (virtualized ListBox, recycled containers) and writes straight into its controls: no costly bindings.
/// </summary>
public abstract class FileVisual : Grid, IRenameTarget
{
    protected FileItem? Item;
    protected readonly Image Icon = new();
    protected readonly TextBlock NameText = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Tag = "name" };
    // Rarely used parts (rename box, drop highlight, colour label, OneDrive badge) are built the first time they are needed:
    // a row of a 4,000-file folder is created and laid out thousands of times, and each element costs.
    private TextBox? _edit;
    protected TextBox Edit => _edit ??= MakeEdit();
    private Border? _dropB, _labelB, _cloudB;
    private TextBlock? _cloudGlyphT;

    private TextBox MakeEdit()
    {
        var e = new TextBox { Visibility = Visibility.Collapsed, MinHeight = 0, Padding = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        e.PreviewKeyDown += OnEditKey;
        e.LostKeyboardFocus += (_, _) => FinishRename(true);
        HostEdit(e);
        return e;
    }

    /// <summary>Puts the rename box in the layout (its position depends on the view).</summary>
    protected abstract void HostEdit(TextBox edit);

    private Border DropMark
    {
        get
        {
            if (_dropB != null) return _dropB;
            _dropB = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _dropB.SetResourceReference(Border.BackgroundProperty, "TSelectBrush");
            _dropB.SetResourceReference(Border.BorderBrushProperty, "TAccentBrush");
            SetColumnSpan(_dropB, 100); SetRowSpan(_dropB, 100);
            Children.Add(_dropB);
            return _dropB;
        }
    }

    private Border LabelBar
    {
        get
        {
            if (_labelB != null) return _labelB;
            _labelB = new Border { Width = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(2, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            SetColumnSpan(_labelB, 100); SetRowSpan(_labelB, 100);
            Children.Add(_labelB);
            return _labelB;
        }
    }

    private Border CloudBadge
    {
        get
        {
            if (_cloudB != null) return _cloudB;
            _cloudGlyphT = new TextBlock { FontFamily = Skin.Icons, FontSize = 9, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _cloudB = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), IsHitTestVisible = false, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = _cloudGlyphT, Margin = CloudMargin };
            if (CloudRow > 0) SetRow(_cloudB, CloudRow);
            SetColumn(_cloudB, 0);
            Children.Add(_cloudB);
            return _cloudB;
        }
    }

    /// <summary>The name does not fit and ends with "…": pointing at it then shows it whole.</summary>
    private bool Shortened
    {
        get
        {
            if (NameText.ActualWidth <= 0 || NameText.Visibility != Visibility.Visible) return false;
            var full = new FormattedText(NameText.Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(NameText.FontFamily, NameText.FontStyle, NameText.FontWeight, NameText.FontStretch), NameText.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (NameText.TextWrapping == TextWrapping.NoWrap) return full.Width > NameText.ActualWidth + 0.5;
            full.MaxTextWidth = NameText.ActualWidth;
            return full.Height > NameText.ActualHeight + 2;
        }
    }

    private Action<string>? _commit;
    private Action? _cancel;
    private bool _finishing;

    // Settings and labels can change while a row is out of the window: only then is it filled again when it comes back.
    private int _seen;
    private static int _version;
    static FileVisual() { AppSettings.Changed += () => _version++; LabelStore.Changed += () => _version++; }

    protected FileVisual()
    {
        Background = Brushes.Transparent;
        RenderOptions.SetBitmapScalingMode(Icon, BitmapScalingMode.HighQuality);
        Icon.IsHitTestVisible = false;
        DataContextChanged += (_, e) => Rebind(e.OldValue as FileItem, e.NewValue as FileItem);
        MouseEnter += (_, _) => ToolTip = Shortened ? NameText.Text : null;
        Loaded += (_, _) => { AppSettings.Changed += OnSettingsChanged; LabelStore.Changed += OnSettingsChanged; if (Item != null && _seen != _version) Refresh(); };
        Unloaded += (_, _) => { AppSettings.Changed -= OnSettingsChanged; LabelStore.Changed -= OnSettingsChanged; };
    }

    /// <summary>Where the OneDrive badge sits (over the bottom right corner of the icon).</summary>
    protected virtual Thickness CloudMargin => new(22, 13, 0, 0);
    protected virtual int CloudRow => 0;

    private void ApplyCloud()
    {
        var s = Item?.Cloud ?? CloudState.None;
        if (s == CloudState.None) { if (_cloudB != null) _cloudB.Visibility = Visibility.Collapsed; return; }
        var cloud = CloudBadge;
        // Solid disc with a contrasting glyph (like the Windows badges), readable on any theme and at a glance.
        (string glyph, string fill, string ink) = s switch
        {
            CloudState.OnlineOnly => ("\uE753", "TRaisedBrush", "TTextBrush"),
            CloudState.Pending => ("\uE895", "TAccentBrush", "TOnAccentBrush"),
            _ => ("\uE73E", "TOkBrush", "TBgBrush"),
        };
        _cloudGlyphT!.Text = glyph;
        cloud.SetResourceReference(Border.BackgroundProperty, fill);
        _cloudGlyphT.SetResourceReference(TextBlock.ForegroundProperty, ink);
        cloud.ToolTip = CloudText(s);
        cloud.Visibility = Visibility.Visible;
    }

    public static string CloudText(CloudState s) => s switch
    {
        CloudState.OnlineOnly => Tr("OneDrive: online only"),
        CloudState.Pending => Tr("OneDrive: syncing"),
        CloudState.Pinned => Tr("OneDrive: always kept on this device"),
        CloudState.Synced => Tr("OneDrive: up to date"),
        _ => "",
    };

    private void ApplyLabel()
    {
        int l = Item == null || Item.IsDrive ? 0 : LabelStore.Get(Item.FullPath);
        if (l <= 0) { if (_labelB != null) _labelB.Visibility = Visibility.Collapsed; return; }
        var bar = LabelBar;
        bar.Background = new SolidColorBrush(LabelStore.Palette[l].Color);
        bar.Visibility = Visibility.Visible;
    }

    public void SetDropHighlight(bool on) { if (on || _dropB != null) DropMark.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }

    private void OnSettingsChanged() { if (Item != null) Refresh(); }

    private void Rebind(FileItem? old, FileItem? now)
    {
        if (old != null)
        {
            old.PropertyChanged -= OnItemChanged;
            if (ReferenceEquals(old.Visual, this)) old.Visual = null;
        }
        if (_commit != null) FinishRename(false);
        Item = now;
        if (now == null) return;
        now.PropertyChanged += OnItemChanged;
        now.Visual = this;
        Refresh();
    }

    private void OnItemChanged(object? s, PropertyChangedEventArgs e)
    {
        if (Item == null) return;
        if (e.PropertyName is nameof(FileItem.Icon) or nameof(FileItem.Thumb)) ApplyIcon();
        else Refresh();
    }

    protected virtual int IconRequestSize => 32;
    protected virtual bool WantThumb => false;

    /// <summary>The file has other content now: its picture is read again (the old one stays on screen until then).</summary>
    internal void ReloadPicture() { if (Item is { } it) IconCache.Request(it, IconRequestSize, WantThumb); }

    protected void ApplyIcon()
    {
        var it = Item;
        if (it == null) return;
        ImageSource? img = (WantThumb ? it.Thumb : null) ?? (WantThumb ? IconCache.LargeAsync(it) : null) ?? it.Icon ?? IconCache.GetFastAsync(it);
        Icon.Source = img;
    }

    /// <summary>Fills the controls from the current item.</summary>
    protected virtual void Refresh()
    {
        _seen = _version;
        var it = Item!;
        NameText.Text = it.DisplayName(AppSettings.Current.ShowExtensions);
        Opacity = it.IsHidden ? 0.55 : 1.0;
        ApplyLabel();
        ApplyCloud();
        ApplyIcon();
        if (it.Icon == null || (WantThumb && it.Thumb == null)) IconCache.Request(it, IconRequestSize, WantThumb);
    }

    // ----- In-place rename -----
    public void BeginRename(Action<string> commit, Action cancel)
    {
        if (Item == null) { cancel(); return; }
        _commit = commit; _cancel = cancel; _finishing = false;
        Edit.Text = Item.Name;
        NameText.Visibility = Visibility.Collapsed;
        Edit.Visibility = Visibility.Visible;
        Edit.Focus();
        Keyboard.Focus(Edit);
        int len = Item.IsDir || Item.IsDrive ? Item.Name.Length : Item.Name.Length - Item.Ext.Length;
        Edit.Select(0, len);
        // A click anywhere else in the window ends the rename and keeps the typed name (like Explorer). Focus alone is not enough:
        // a click on empty space or on a part that does not take focus leaves the keyboard in the box.
        _renameWindow = Window.GetWindow(this);
        if (_renameWindow != null) _renameWindow.PreviewMouseDown += OnClickWhileRenaming;
    }

    private Window? _renameWindow;

    /// <summary>Time stamp of the press that ended the last rename: that same press must not start a drag.</summary>
    internal static int RenameEndedAt { get; private set; } = -1;

    /// <summary>Is this the box where a name is typed, or a part of it?</summary>
    internal static bool InNameBox(object source)
    {
        for (var d = source as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d)) if (d is TextBox) return true;
        return false;
    }

    private void OnClickWhileRenaming(object sender, MouseButtonEventArgs e)
    {
        if (_edit == null || _edit.IsMouseOver || InNameBox(e.OriginalSource)) return;   // a click in the box places the caret
        RenameEndedAt = e.Timestamp;
        FinishRename(true);
    }

    private void OnEditKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; FinishRename(true); }
        else if (e.Key == Key.Escape) { e.Handled = true; FinishRename(false); }
    }

    private void FinishRename(bool apply)
    {
        if (_commit == null || _finishing) return;
        _finishing = true;
        var commit = _commit; var cancel = _cancel;
        string text = _edit!.Text;
        _commit = null; _cancel = null;
        if (_renameWindow != null) { _renameWindow.PreviewMouseDown -= OnClickWhileRenaming; _renameWindow = null; }
        _edit!.Visibility = Visibility.Collapsed;
        NameText.Visibility = Visibility.Visible;
        if (apply && Item != null && text != Item.Name) commit!(text);
        else cancel?.Invoke();
        _finishing = false;
    }
}
