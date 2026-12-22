using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Wander.Core;

namespace Wander.Views;

/// <summary>OneDrive status of the open folder, read in the background: browsing never waits for it.</summary>
public sealed partial class FolderView
{
    private CancellationTokenSource? _cloudCts;
    private readonly DispatcherTimer _cloudTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _cloudTimerHooked;

    /// <summary>The OneDrive folder that contains the open folder (null: not a OneDrive folder).</summary>
    public string? CloudRoot { get; private set; }
    /// <summary>Items of the open folder that OneDrive has not finished syncing.</summary>
    public int CloudPending { get; private set; }
    /// <summary>True while the status is being read.</summary>
    public bool CloudBusy { get; private set; }

    /// <summary>Raised on the UI thread when CloudRoot, CloudPending or CloudBusy changed.</summary>
    public event Action? CloudStateChanged;

    private void ResetCloud()
    {
        _cloudCts?.Cancel();
        _cloudTimer.Stop();
        string? root = CloudSync.RootOf(_path);
        if (root == null && CloudRoot == null && CloudPending == 0 && !CloudBusy) return;
        CloudRoot = root; CloudPending = 0; CloudBusy = false;
        CloudStateChanged?.Invoke();
    }

    /// <summary>Reads the status of the items (all of them, or only those still not in sync).</summary>
    private void ScanCloud(bool onlyUnsettled)
    {
        if (CloudRoot == null || !_loaded) return;
        _cloudCts?.Cancel();
        var cts = _cloudCts = new CancellationTokenSource();
        var items = (onlyUnsettled ? _all.Where(i => i.Cloud is CloudState.None or CloudState.Pending) : _all).Where(i => !i.IsDrive).ToList();
        if (!_cloudTimerHooked) { _cloudTimerHooked = true; _cloudTimer.Tick += (_, _) => { _cloudTimer.Stop(); ScanCloud(true); }; }
        CloudBusy = true;
        CloudStateChanged?.Invoke();
        string path = _path;
        _ = Task.Run(() =>
        {
            CloudSync.Scan(items, cts.Token, batch =>
            {
                if (cts.IsCancellationRequested) return;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    if (cts.IsCancellationRequested) return;
                    foreach (var (item, state) in batch) item.SetCloud(state);
                });
            });
            if (cts.IsCancellationRequested) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (cts.IsCancellationRequested || path != _path) return;
                CloudPending = _all.Count(i => i.Cloud == CloudState.Pending);
                CloudBusy = false;
                CloudStateChanged?.Invoke();
                if (CloudPending > 0) _cloudTimer.Start();   // check again until OneDrive is done
            });
        }, cts.Token);
    }
}
