using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Quai.Views;

/// <summary>
/// Panneau virtualisé en grille, pour les vues Icônes (lignes qui se remplissent de gauche à droite, défilement vertical)
/// et Liste (colonnes qui se remplissent de haut en bas, défilement horizontal). Seuls les éléments visibles sont créés.
/// </summary>
public sealed class VirtualWrapPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(VirtualWrapPanel),
            new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ItemHeightProperty =
        DependencyProperty.Register(nameof(ItemHeight), typeof(double), typeof(VirtualWrapPanel),
            new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ColumnFlowProperty =
        DependencyProperty.Register(nameof(ColumnFlow), typeof(bool), typeof(VirtualWrapPanel),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ItemWidth { get => (double)GetValue(ItemWidthProperty); set => SetValue(ItemWidthProperty, value); }
    public double ItemHeight { get => (double)GetValue(ItemHeightProperty); set => SetValue(ItemHeightProperty, value); }
    /// <summary>Vrai : les éléments se rangent par colonnes (vue Liste) ; faux : par lignes (vue Icônes).</summary>
    public bool ColumnFlow { get => (bool)GetValue(ColumnFlowProperty); set => SetValue(ColumnFlowProperty, value); }

    private Size _extent, _viewport;
    private Point _offset;
    private int _perLine = 1;
    private int _count;

    public int ItemsPerLine => _perLine;
    public int FirstVisibleIndex { get; private set; }
    public int LastVisibleIndex { get; private set; }

    private int ItemCount => ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren; // initialise le générateur
        _count = ItemCount;
        double iw = Math.Max(1, ItemWidth), ih = Math.Max(1, ItemHeight);
        double vw = double.IsInfinity(availableSize.Width) ? iw * 6 : availableSize.Width;
        double vh = double.IsInfinity(availableSize.Height) ? ih * 6 : availableSize.Height;

        int first, last;
        if (!ColumnFlow)
        {
            _perLine = Math.Max(1, (int)Math.Floor(vw / iw));
            int lines = (_count + _perLine - 1) / _perLine;
            _extent = new Size(vw, lines * ih);
            ClampOffset(vw, vh);
            int firstLine = (int)Math.Floor(_offset.Y / ih);
            int lastLine = (int)Math.Ceiling((_offset.Y + vh) / ih);
            first = Math.Max(0, firstLine * _perLine);
            last = Math.Min(_count - 1, lastLine * _perLine + _perLine - 1);
        }
        else
        {
            _perLine = Math.Max(1, (int)Math.Floor(vh / ih));
            int lines = (_count + _perLine - 1) / _perLine;
            _extent = new Size(lines * iw, vh);
            ClampOffset(vw, vh);
            int firstLine = (int)Math.Floor(_offset.X / iw);
            int lastLine = (int)Math.Ceiling((_offset.X + vw) / iw);
            first = Math.Max(0, firstLine * _perLine);
            last = Math.Min(_count - 1, lastLine * _perLine + _perLine - 1);
        }
        _viewport = new Size(vw, vh);
        FirstVisibleIndex = first; LastVisibleIndex = last;
        _scroll?.InvalidateScrollInfo();

        if (_count > 0 && last >= first) Realize(first, last, new Size(iw, ih));
        Cleanup(first, last);

        return new Size(double.IsInfinity(availableSize.Width) ? _extent.Width : vw,
                        double.IsInfinity(availableSize.Height) ? _extent.Height : vh);
    }

    private void ClampOffset(double vw, double vh)
    {
        double maxX = Math.Max(0, _extent.Width - vw), maxY = Math.Max(0, _extent.Height - vh);
        _offset = new Point(Math.Min(Math.Max(0, _offset.X), maxX), Math.Min(Math.Max(0, _offset.Y), maxY));
    }

    private void Realize(int first, int last, Size itemSize)
    {
        var children = InternalChildren;
        var gen = ItemContainerGenerator;
        GeneratorPosition start = gen.GeneratorPositionFromIndex(first);
        int childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
        using (gen.StartAt(start, GeneratorDirection.Forward, true))
        {
            for (int i = first; i <= last; i++, childIndex++)
            {
                if (gen.GenerateNext(out bool isNew) is not UIElement child) break;
                if (isNew)
                {
                    if (childIndex >= children.Count) AddInternalChild(child);
                    else InsertInternalChild(childIndex, child);
                    gen.PrepareItemContainer(child);
                }
                child.Measure(itemSize);
            }
        }
    }

    private void Cleanup(int first, int last)
    {
        var children = InternalChildren;
        var gen = ItemContainerGenerator;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var pos = new GeneratorPosition(i, 0);
            int idx = gen.IndexFromGeneratorPosition(pos);
            if (idx < first || idx > last)
            {
                gen.Remove(pos, 1);
                RemoveInternalChildRange(i, 1);
            }
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double iw = Math.Max(1, ItemWidth), ih = Math.Max(1, ItemHeight);
        var gen = ItemContainerGenerator;
        var children = InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            int idx = gen.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (idx < 0) continue;
            int line = idx / _perLine, pos = idx % _perLine;
            double x, y;
            if (!ColumnFlow) { x = pos * iw; y = line * ih - _offset.Y; }
            else { x = line * iw - _offset.X; y = pos * ih; }
            children[i].Arrange(new Rect(x, y, iw, ih));
        }
        return finalSize;
    }

    protected override void OnClearChildren()
    {
        base.OnClearChildren();
        if (InternalChildren.Count > 0) RemoveInternalChildRange(0, InternalChildren.Count);
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
            case NotifyCollectionChangedAction.Move:
                RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
        }
        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index)
    {
        if (index < 0 || index >= _count) return;
        double iw = Math.Max(1, ItemWidth), ih = Math.Max(1, ItemHeight);
        int line = index / _perLine;
        if (!ColumnFlow)
        {
            double top = line * ih, bottom = top + ih;
            if (top < _offset.Y) SetVerticalOffset(top);
            else if (bottom > _offset.Y + _viewport.Height) SetVerticalOffset(bottom - _viewport.Height);
        }
        else
        {
            double left = line * iw, right = left + iw;
            if (left < _offset.X) SetHorizontalOffset(left);
            else if (right > _offset.X + _viewport.Width) SetHorizontalOffset(right - _viewport.Width);
        }
        UpdateLayout();
    }

    // ---------- IScrollInfo ----------
    private ScrollViewer? _scroll;
    public ScrollViewer? ScrollOwner { get => _scroll; set => _scroll = value; }
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => _offset.X;
    public double VerticalOffset => _offset.Y;

    public void SetHorizontalOffset(double offset)
    {
        offset = Math.Max(0, Math.Min(offset, Math.Max(0, _extent.Width - _viewport.Width)));
        if (offset == _offset.X) return;
        _offset.X = offset; _scroll?.InvalidateScrollInfo(); InvalidateMeasure();
    }

    public void SetVerticalOffset(double offset)
    {
        offset = Math.Max(0, Math.Min(offset, Math.Max(0, _extent.Height - _viewport.Height)));
        if (offset == _offset.Y) return;
        _offset.Y = offset; _scroll?.InvalidateScrollInfo(); InvalidateMeasure();
    }

    public void LineUp() => SetVerticalOffset(_offset.Y - ItemHeight / 2);
    public void LineDown() => SetVerticalOffset(_offset.Y + ItemHeight / 2);
    public void LineLeft() => SetHorizontalOffset(_offset.X - ItemWidth / 2);
    public void LineRight() => SetHorizontalOffset(_offset.X + ItemWidth / 2);
    public void PageUp() => SetVerticalOffset(_offset.Y - _viewport.Height);
    public void PageDown() => SetVerticalOffset(_offset.Y + _viewport.Height);
    public void PageLeft() => SetHorizontalOffset(_offset.X - _viewport.Width);
    public void PageRight() => SetHorizontalOffset(_offset.X + _viewport.Width);
    public void MouseWheelUp() { if (ColumnFlow) SetHorizontalOffset(_offset.X - ItemWidth); else SetVerticalOffset(_offset.Y - ItemHeight * 0.75); }
    public void MouseWheelDown() { if (ColumnFlow) SetHorizontalOffset(_offset.X + ItemWidth); else SetVerticalOffset(_offset.Y + ItemHeight * 0.75); }
    public void MouseWheelLeft() => SetHorizontalOffset(_offset.X - ItemWidth);
    public void MouseWheelRight() => SetHorizontalOffset(_offset.X + ItemWidth);

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (visual is UIElement el)
        {
            int ci = InternalChildren.IndexOf(el);
            if (ci >= 0)
            {
                int idx = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(ci, 0));
                if (idx >= 0) BringIndexIntoView(idx);
            }
        }
        return rectangle;
    }
}
