using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Quai.Core;
using Quai.Services;

namespace Quai.Views;

/// <summary>
/// Base of the three presentations of an item (Details row, List cell, Icons tile). Receives its item through the DataContext
/// (virtualized ListBox, recycled containers) and writes straight into its controls: no costly bindings.
/// </summary>
public abstract class FileVisual : Grid, IRenameTarget
{
    protected FileItem? Item;
    protected readonly Image Icon = new();
    protected readonly TextBlock NameText = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Tag = "name" };
    protected readonly TextBox Edit = new() { Visibility = Visibility.Collapsed, MinHeight = 0, Padding = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _drop = new()
    {
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly Border _label = new() { Width = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(2, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly TextBlock _cloudGlyph = new() { FontFamily = Skin.Icons, FontSize = 9, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _cloud = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), IsHitTestVisible = false, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private Action<string>? _commit;
    private Action? _cancel;
    private bool _finishing;

    protected FileVisual()
    {
        Background = Brushes.Transparent;
        RenderOptions.SetBitmapScalingMode(Icon, BitmapScalingMode.HighQuality);
        Icon.IsHitTestVisible = false;
        _drop.SetResourceReference(Border.BackgroundProperty, "TSelectBrush");
        _drop.SetResourceReference(Border.BorderBrushProperty, "TAccentBrush");
        SetColumnSpan(_drop, 8);
        SetRowSpan(_drop, 8);
        DataContextChanged += (_, e) => Rebind(e.OldValue as FileItem, e.NewValue as FileItem);
        Loaded += (_, _) => { AppSettings.Changed += OnSettingsChanged; LabelStore.Changed += OnSettingsChanged; if (Item != null) Refresh(); };
        Unloaded += (_, _) => { AppSettings.Changed -= OnSettingsChanged; LabelStore.Changed -= OnSettingsChanged; };
        Edit.PreviewKeyDown += OnEditKey;
        Edit.LostKeyboardFocus += (_, _) => FinishRename(true);
    }

    protected void AddDropMarker()
    {
        Children.Add(_drop);
        SetColumnSpan(_label, 8); SetRowSpan(_label, 8);
        Children.Add(_label);
        _cloud.Child = _cloudGlyph;
        _cloud.Margin = CloudMargin;
        if (CloudRow > 0) SetRow(_cloud, CloudRow);
        SetColumn(_cloud, 0);
        Children.Add(_cloud);
    }

    /// <summary>Where the OneDrive badge sits (over the bottom right corner of the icon).</summary>
    protected virtual Thickness CloudMargin => new(22, 13, 0, 0);
    protected virtual int CloudRow => 0;

    private void ApplyCloud()
    {
        var s = Item?.Cloud ?? CloudState.None;
        if (s == CloudState.None) { _cloud.Visibility = Visibility.Collapsed; return; }
        // Solid disc with a contrasting glyph (like the Windows badges), readable on any theme and at a glance.
        (string glyph, string fill, string ink) = s switch
        {
            CloudState.OnlineOnly => ("\uE753", "TRaisedBrush", "TTextBrush"),
            CloudState.Pending => ("\uE895", "TAccentBrush", "TOnAccentBrush"),
            _ => ("\uE73E", "TOkBrush", "TBgBrush"),
        };
        _cloudGlyph.Text = glyph;
        _cloud.SetResourceReference(Border.BackgroundProperty, fill);
        _cloudGlyph.SetResourceReference(TextBlock.ForegroundProperty, ink);
        _cloud.ToolTip = CloudText(s);
        _cloud.Visibility = Visibility.Visible;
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
        if (l <= 0) { _label.Visibility = Visibility.Collapsed; return; }
        _label.Background = new SolidColorBrush(LabelStore.Palette[l].Color);
        _label.Visibility = Visibility.Visible;
    }

    public void SetDropHighlight(bool on) => _drop.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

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

    protected void ApplyIcon()
    {
        var it = Item;
        if (it == null) return;
        ImageSource? img = (WantThumb ? it.Thumb : null) ?? it.Icon ?? IconCache.GetFastAsync(it);
        Icon.Source = img;
    }

    /// <summary>Fills the controls from the current item.</summary>
    protected virtual void Refresh()
    {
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
        string text = Edit.Text;
        _commit = null; _cancel = null;
        Edit.Visibility = Visibility.Collapsed;
        NameText.Visibility = Visibility.Visible;
        if (apply && Item != null && text != Item.Name) commit!(text);
        else cancel?.Invoke();
        _finishing = false;
    }
}
