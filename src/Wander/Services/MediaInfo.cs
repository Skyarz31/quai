using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Wander.Core;

namespace Wander.Services;

/// <summary>Cheap, lazy file facts for extra columns. Image size is read from the file header only (the picture is not decoded).</summary>
public static class MediaInfo
{
    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp", ".jxr", ".wdp" };

    private static readonly SemaphoreSlim Gate = new(2);
    private static readonly ConcurrentDictionary<FileItem, byte> Requested = new();

    public static bool IsImage(string ext) => ImageExt.Contains(ext);

    /// <summary>"1920 × 1080", or null when the file is not a readable image.</summary>
    public static string? ReadImageSize(string path)
    {
        if (CloudSync.IsOnlineOnly(path)) return null;
        try
        {
            using var fs = new FileStream(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var f = decoder.Frames[0];
            return $"{f.PixelWidth} × {f.PixelHeight}";
        }
        catch { return null; }
    }

    /// <summary>Starts reading the size of an image once; the row refreshes itself when <see cref="FileItem.Dimensions"/> is set.</summary>
    public static void RequestDimensions(FileItem it)
    {
        if (!Requested.TryAdd(it, 0)) return;
        _ = Task.Run(async () =>
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                string text = ReadImageSize(it.FullPath) ?? "";
                Application.Current?.Dispatcher.BeginInvoke(() => { it.Dimensions = text; it.Touch(); });
            }
            finally { Gate.Release(); Requested.TryRemove(it, out _); }
        });
    }
}
