using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wander.Core;
using Wander.Services;

namespace Wander.Views;

/// <summary>Operation queue: progress, pause, cancel. Floats at the bottom right and disappears when everything is done.</summary>
public sealed class OperationsPanel : Border
{
    private readonly StackPanel _stack = new();
    private readonly Dictionary<OperationJob, JobRow> _rows = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };

    private readonly OperationQueue _queue;

    public OperationsPanel(OperationQueue queue)
    {
        _queue = queue;
        Style = (Style)Application.Current.Resources["Tile"];
        Width = 360; Padding = new Thickness(14, 12, 14, 12);
        HorizontalAlignment = HorizontalAlignment.Right; VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 22, 44);
        Effect = (System.Windows.Media.Effects.Effect)Application.Current.Resources["SoftShadow"];
        Visibility = Visibility.Collapsed;
        Child = _stack;
        Panel.SetZIndex(this, 50);
        queue.Jobs.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) foreach (OperationJob j in e.NewItems) Add(j);
        };
        _timer.Tick += (_, _) => Tick();
    }

    private void Add(OperationJob job)
    {
        var row = new JobRow(job, _queue, () => Remove(job));
        _rows[job] = row;
        _stack.Children.Add(row);
        if (Visibility != Visibility.Visible) { Visibility = Visibility.Visible; Motion.Enter(this, dy: 18, ms: 200); }
        else Motion.Enter(row, dy: 8);
        if (!_timer.IsEnabled) _timer.Start();
    }

    private void Remove(OperationJob job)
    {
        if (!_rows.Remove(job, out var row)) return;
        if (_rows.Count == 0)
        {
            // the last one takes the panel away with it, unless another operation starts meanwhile
            _timer.Stop();
            Motion.Leave(this, () => { _stack.Children.Remove(row); if (_rows.Count == 0) Visibility = Visibility.Collapsed; }, dy: 12, ms: 160);
            return;
        }
        _stack.Children.Remove(row);
    }

    private void Tick()
    {
        foreach (var (job, row) in _rows.ToList()) row.Update();
    }

    private sealed class JobRow : Grid
    {
        private readonly OperationJob _job;
        private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 13.5 };
        private readonly TextBlock _sub = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ProgressBar _bar = new() { Style = (Style)Application.Current.Resources["Gauge"], Margin = new Thickness(0, 7, 0, 0) };
        private readonly Button _pause = Glyph("", Tr("Pause"));
        private readonly Button _cancel = Glyph("", Tr("Cancel"));
        private readonly Action _remove;
        private DateTime _doneAt;
        private readonly OperationQueue _queue;
        private readonly TranslateTransform _shift = new();
        private double _from;
        private bool _dragged;

        /// <summary>A waiting operation can be dragged above or below another one that waits.</summary>
        private void WireDrag()
        {
            RenderTransform = _shift;
            MouseLeftButtonDown += (_, e) => { if (_job.State == JobState.Queued && Parent is Panel p && CaptureMouse()) { _from = e.GetPosition(p).Y; _dragged = false; SetZIndex(this, 1); } };
            MouseMove += (_, e) =>
            {
                if (!IsMouseCaptured || Parent is not Panel p) return;
                if (_job.State != JobState.Queued) { ReleaseMouseCapture(); return; }
                double by = e.GetPosition(p).Y - _from;
                if (!_dragged && Math.Abs(by) < 4) return;
                _dragged = true;
                _shift.Y = by;
                int at = p.Children.IndexOf(this), side = Math.Sign(by), other = at + side;
                if (side == 0 || other < 0 || other >= p.Children.Count || p.Children[other] is not JobRow next || next._job.State != JobState.Queued) return;
                double step = next.ActualHeight + next.Margin.Top + next.Margin.Bottom;
                if (Math.Abs(by) < step / 2) return;
                // the order shown is the one of the queue: moved there first, and only if it agrees
                var waiting = _queue.Waiting;
                int mine = waiting.ToList().IndexOf(_job);
                if (mine + side < 0 || mine + side >= waiting.Count || waiting[mine + side] != next._job) return;
                if (!_queue.Move(_job, side)) { ReleaseMouseCapture(); Toast.Show(Tr("These two operations use the same files: their order cannot change.")); return; }
                p.Children.RemoveAt(other);
                p.Children.Insert(at, next);
                Motion.Enter(next, dy: side * step, ms: 160, opacity: 1);
                _from += side * step; _shift.Y = by - side * step;
            };
            MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
            LostMouseCapture += (_, _) =>
            {
                SetZIndex(this, 0);
                if (_shift.Y == 0) return;
                var back = new System.Windows.Media.Animation.DoubleAnimation(_shift.Y, 0, TimeSpan.FromMilliseconds(140)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
                _shift.Y = 0;
                if (Skin.AnimationsOn) _shift.BeginAnimation(TranslateTransform.YProperty, back);
            };
        }

        private static Button Glyph(string g, string tip) => new() { Content = g, ToolTip = tip, Style = (Style)Application.Current.Resources["IconButton"], Width = 28, Height = 28, FontSize = 12 };

        public JobRow(OperationJob job, OperationQueue queue, Action remove)
        {
            _job = job; _remove = remove; _queue = queue;
            Background = Brushes.Transparent;
            WireDrag();
            Margin = new Thickness(0, 4, 0, 4);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            _sub.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            left.Children.Add(_title); left.Children.Add(_sub); left.Children.Add(_bar);
            Children.Add(left);
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            SetColumn(right, 1);
            right.Children.Add(_pause); right.Children.Add(_cancel);
            Children.Add(right);
            left.Background = Brushes.Transparent;
            left.MouseLeftButtonUp += (_, _) => { if (_job.IsFinished && CopyReport.Summary(_job).Length > 0) { CopyReport.Show(Window.GetWindow(this), _job); _remove(); } };
            _pause.Click += (_, _) =>
            {
                if (_job.State != JobState.Queued) return;
                if (!queue.StartNow(_job) && _job.State == JobState.Queued) Toast.Show(Tr("It uses the same files as an operation before it: it has to wait for its turn."));
            };
            _pause.Click += (_, _) => { if (_job.State == JobState.Running) _job.Pause(); else if (_job.State == JobState.Paused) _job.Resume(); };
            _cancel.Click += (_, _) => { if (_job.IsFinished) _remove(); else _job.Cancel(); };
            Update();
        }

        public void Update()
        {
            var j = _job;
            _bar.IsIndeterminate = j.State == JobState.Running && j.TotalBytes <= 0 && j.TotalItems <= 0;
            _bar.Value = j.Progress * 100;
            string count = j.Sources.Count == 1 ? System.IO.Path.GetFileName(j.Sources[0]) : Tr("{0} items", j.Sources.Count);
            switch (j.State)
            {
                case JobState.Queued: _title.Text = $"{j.Title} · {count}"; _sub.Text = Tr("Waiting…"); Cursor = _queue.Waiting.Count > 1 ? Cursors.SizeNS : null; ToolTip = _queue.Waiting.Count > 1 ? Tr("Drag it to change the order") : null; _pause.Content = "\uE768"; _pause.ToolTip = Tr("Start now, without waiting for the others"); break;
                case JobState.Running:
                case JobState.Paused:
                    Cursor = null; ToolTip = null;
                    _title.Text = $"{j.Title} · {count}";
                    string speed = j.TotalBytes > 0 && j.BytesPerSecond > 0 ? $" · {Format.Size((long)j.BytesPerSecond)}/s" : "";
                    if (j.EtaSeconds > 1 && j.State == JobState.Running) speed += " · " + Tr("{0} left", Format.Duration(j.EtaSeconds));
                    string state = j.State == JobState.Paused ? Tr("Paused") + " · " : "";
                    _sub.Text = $"{state}{(int)(j.Progress * 100)} %{speed} · {j.Current}";
                    _pause.Content = j.State == JobState.Paused ? "" : "";
                    _pause.ToolTip = j.State == JobState.Paused ? Tr("Resume") : Tr("Pause");
                    _pause.Visibility = Visibility.Visible;
                    break;
                case JobState.Done:
                    _title.Text = Tr("{0} finished", j.Title);
                    string more = CopyReport.Summary(j);
                    _sub.Text = more.Length > 0 ? more : count;
                    _bar.Value = 100;
                    if (more.Length > 0) { Cursor = Cursors.Hand; ToolTip = Tr("Click to see the details"); }
                    Finish(more.Length > 0 ? 9 : 2.5);
                    break;
                case JobState.Canceled:
                    _title.Text = Tr("{0} canceled", j.Title); _sub.TextWrapping = TextWrapping.Wrap; _sub.Text = j.Kind is OpKind.Zip or OpKind.Extract ? Tr("Nothing half done was left behind.") : Tr("Nothing was lost: files already processed stay in place.");
                    Finish(3);
                    break;
                case JobState.Failed:
                    _title.Text = j.Title + ": " + Format.Count(j.Errors.Count + j.RecycleFailures.Count, "problem", "problems");
                    var first = j.Errors.FirstOrDefault() ?? (j.RecycleFailures.Count > 0 ? Tr("{0}: could not be moved to the Recycle Bin", System.IO.Path.GetFileName(j.RecycleFailures[0])) : "");
                    _sub.Text = first;
                    ToolTip = string.Join("\n", j.Errors.Concat(j.RecycleFailures.Select(System.IO.Path.GetFileName!)).Take(15));
                    _bar.SetResourceReference(Control.ForegroundProperty, "TDangerBrush");
                    _pause.Visibility = Visibility.Collapsed;
                    _cancel.ToolTip = Tr("Close");
                    break;
            }
            if (j.IsFinished)
            {
                _pause.Visibility = Visibility.Collapsed;
                _cancel.Content = ""; _cancel.ToolTip = Tr("Close");
            }
        }

        private void Finish(double seconds)
        {
            _pause.Visibility = Visibility.Collapsed;
            if (_doneAt == default) _doneAt = DateTime.UtcNow.AddSeconds(seconds);
            if (DateTime.UtcNow >= _doneAt && !IsMouseOver) _remove();
        }
    }
}
