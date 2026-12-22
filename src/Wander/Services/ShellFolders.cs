using System;
using System.Collections.Generic;
using Microsoft.Win32;
using Wander.Core;

namespace Wander.Services;

/// <summary>
/// Turns Windows "shell:" places (shell:startup, shell:appdata, shell:RecycleBinFolder…) into something Wander opens itself:
/// a real folder, or one of Wander's own places (This PC, Recycle Bin, Network). Read-only: the registry is only read.
/// </summary>
public static class ShellFolders
{
    private static Dictionary<string, Guid>? _byName;

    /// <summary>The path or Wander place for "shell:name", or null if it is not a place Wander can show.</summary>
    public static string? Resolve(string text)
    {
        string name = text.Trim();
        if (name.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) name = name.Substring(6);
        name = name.Trim().TrimEnd('\\');
        if (name.Length == 0) return null;
        switch (name.ToLowerInvariant())
        {
            case "recyclebinfolder": case "recycle bin": return FolderReader.RecycleBin;
            case "networkplacesfolder": case "network": case "nethood": return FolderReader.Network;
            case "mycomputerfolder": case "my computer": return FolderReader.ThisPc;
            case "downloads": case "downloadsfolder": return Known.Downloads;
        }
        // The official names Windows documents for shell: come from the "FolderDescriptions" registry list (one entry per known folder).
        _byName ??= LoadNames();
        if (_byName.TryGetValue(name, out var id) && Known.Folder(id) is { Length: > 0 } p && System.IO.Directory.Exists(p)) return p;
        return null;
    }

    private static Dictionary<string, Guid> LoadNames()
    {
        var d = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FolderDescriptions", false);
            if (root == null) return d;
            foreach (var sub in root.GetSubKeyNames())
            {
                if (!Guid.TryParse(sub, out var g)) continue;
                using var k = root.OpenSubKey(sub, false);
                if (k?.GetValue("Name") is string n && n.Length > 0) d.TryAdd(n, g);
            }
        }
        catch { }
        return d;
    }
}
