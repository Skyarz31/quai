using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Wander.Services;

/// <summary>One published release of Wander (stable only: drafts and pre-releases are ignored).</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Name, DateTime Published, string Body, string HtmlUrl,
    string? AssetUrl, long AssetSize, string? AssetDigest, string? ChecksumsUrl, string? NotesUrl)
{
    public bool HasAsset => AssetUrl != null && AssetSize > 0;
}

/// <summary>
/// Looks for new versions and installs any version, older ones included (rollback).
/// Safety rules: stable releases of the project's own repository only; every URL must be https on a GitHub host;
/// the download must match the published size and SHA-256 (the asset digest or SHA256SUMS.txt) and report the expected version
/// before it replaces anything; the previous exe is kept as Wander.exe.old until the next start. Nothing is ever elevated.
/// </summary>
public sealed class Updater
{
    public const string Repo = "Skyarz31/wander";   // "Skyarz31/quai" up to 1.0.0: GitHub redirects it, so never create another repository with that name
    public const long MaxApiResponse = 4 * 1024 * 1024;
    public const long MaxNotes = 256 * 1024;
    private static readonly Regex TagRx = new(@"^v?(\d+)\.(\d+)\.(\d+)$", RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly string _apiUrl;

    public Updater(HttpMessageHandler? handler = null, string? apiUrl = null)
    {
        _http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Wander/" + Current);   // no machine or user identifier
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        _apiUrl = apiUrl ?? $"https://api.github.com/repos/{Repo}/releases?per_page=100";
    }

    /// <summary>The running version (the assembly's informational version without the build metadata).</summary>
    public static Version Current
    {
        get
        {
            string v = typeof(Updater).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0";
            int plus = v.IndexOf('+'); if (plus >= 0) v = v.Substring(0, plus);
            return Version.TryParse(v, out var r) ? r : new Version(0, 0, 0);
        }
    }

    /// <summary>"Wander-autonome.exe" when the running copy bundles .NET (a very large exe), "Wander.exe" otherwise: an update keeps the edition.</summary>
    public static string EditionAsset(string? exePath = null)
    {
        try { return new FileInfo(exePath ?? Environment.ProcessPath!).Length > 100L * 1024 * 1024 ? "Wander-autonome.exe" : "Wander.exe"; }
        catch { return "Wander.exe"; }
    }

    public static bool IsAllowedUrl(Uri u) =>
        u.Scheme == Uri.UriSchemeHttps && (u.Host is "github.com" or "api.github.com" || u.Host.EndsWith(".githubusercontent.com") || u.Host.EndsWith(".github.com"));

    // ------------------------------------------------------------------------------------------------ releases

    public async Task<List<ReleaseInfo>> ListReleasesAsync(CancellationToken ct = default)
    {
        // Screenshot/test hook, only honored in the --secondary test mode: a local JSON file in the GitHub API shape.
        string? sample = App.Secondary ? Environment.GetEnvironmentVariable("WANDER_SAMPLE_RELEASES") : null;
        string json = sample != null && File.Exists(sample) ? await File.ReadAllTextAsync(sample, ct) : await GetStringAsync(_apiUrl, MaxApiResponse, ct);
        return ParseReleases(json, EditionAsset());
    }

    /// <summary>Stable releases with a version tag, newest first. Releases without the edition's asset are kept (shown as unavailable).</summary>
    public static List<ReleaseInfo> ParseReleases(string json, string assetName)
    {
        var list = new List<ReleaseInfo>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Unexpected release list.");
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            if (r.TryGetProperty("prerelease", out var p) && p.GetBoolean()) continue;
            string tag = Str(r, "tag_name");
            var m = TagRx.Match(tag);
            if (!m.Success) continue;
            var version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            string? url = null, digest = null, sums = null, notes = null; long size = 0;
            string former = assetName.Replace("Wander", FormerName.Name);   // releases up to 0.3.36
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    string name = Str(a, "name"), dl = Str(a, "browser_download_url");
                    if (dl.Length == 0 || !Uri.TryCreate(dl, UriKind.Absolute, out var u) || !IsAllowedUrl(u)) continue;
                    bool exact = name.Equals(assetName, StringComparison.OrdinalIgnoreCase);
                    if (exact || url == null && name.Equals(former, StringComparison.OrdinalIgnoreCase))
                    {
                        url = dl; size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                        string dg = Str(a, "digest");
                        if (dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = dg.Substring(7).ToLowerInvariant();
                    }
                    else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) sums = dl;
                    else if (name.Equals("release-notes.json", StringComparison.OrdinalIgnoreCase)) notes = dl;
                }
            DateTime.TryParse(Str(r, "published_at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var when);
            list.Add(new ReleaseInfo(version, tag, Str(r, "name"), when.ToLocalTime(), Str(r, "body"), Str(r, "html_url"), url, size, digest, sums, notes));
        }
        list.Sort((a, b) => b.Version.CompareTo(a.Version));
        return list;
    }

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // ------------------------------------------------------------------------------------------------ notes

    /// <summary>
    /// Release notes in <paramref name="lang"/>. Releases publish a <c>release-notes.json</c> asset ({"en": "...", "fr": "..."}); without it,
    /// or without that language, the English body of the release is used.
    /// </summary>
    public async Task<string> NotesAsync(ReleaseInfo r, string lang, CancellationToken ct = default)
    {
        if (r.NotesUrl != null && lang != "en")
        {
            try
            {
                string json = await GetStringAsync(r.NotesUrl, MaxNotes, ct);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null && dict.TryGetValue(lang, out var t) && t.Trim().Length > 0) return t;
            }
            catch (OperationCanceledException) { throw; }
            catch { /* fall back to English */ }
        }
        return r.Body;
    }

    // ------------------------------------------------------------------------------------------------ download

    /// <summary>
    /// Downloads the edition's exe of <paramref name="r"/> next to <paramref name="targetExe"/> and verifies it (size, SHA-256, version).
    /// Returns the path of the verified file. Throws <see cref="InvalidDataException"/> with a readable message when anything does not match.
    /// </summary>
    public async Task<string> DownloadAsync(ReleaseInfo r, string targetExe, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        if (!r.HasAsset) throw new InvalidDataException(Tr("This release has no file for your edition of Wander."));
        string expected = r.AssetDigest ?? await ChecksumFromSumsAsync(r, ct)
            ?? throw new InvalidDataException(Tr("This release publishes no checksum, so its integrity cannot be verified."));

        string tmp = targetExe + ".download";
        try { File.Delete(tmp); } catch { }
        using var resp = await _http.GetAsync(r.AssetUrl!, HttpCompletionOption.ResponseHeadersRead, ct);
        EnsureOk(resp);
        if (resp.RequestMessage?.RequestUri is { } final && !IsAllowedUrl(final)) throw new InvalidDataException(Tr("The download was redirected to an unexpected host."));
        long total = resp.Content.Headers.ContentLength ?? r.AssetSize;
        if (total != r.AssetSize) throw new InvalidDataException(Tr("The file size differs from the published size."));

        using var sha = SHA256.Create();
        try
        {
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
            {
                var buf = new byte[1 << 16];
                long done = 0; int n;
                while ((n = await ReadAsync(src, buf, ct)) > 0)
                {
                    done += n;
                    if (done > r.AssetSize) throw new InvalidDataException(Tr("The download is larger than announced."));
                    sha.TransformBlock(buf, 0, n, null, 0);
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    progress?.Report((done, total));
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                if (done != r.AssetSize) throw new InvalidDataException(Tr("The download is incomplete."));
            }
            string actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(Tr("The checksum does not match: the file is corrupted or has been tampered with."));
            VerifyExecutable(tmp, r.Version);
            return tmp;
        }
        catch { try { File.Delete(tmp); } catch { } throw; }
    }

    private async Task<string?> ChecksumFromSumsAsync(ReleaseInfo r, CancellationToken ct)
    {
        if (r.ChecksumsUrl == null) return null;
        string text = await GetStringAsync(r.ChecksumsUrl, 64 * 1024, ct);
        string file = Path.GetFileName(new Uri(r.AssetUrl!).AbsolutePath);   // the file really downloaded (its name was Quai.exe up to 0.3.36)
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[^1].Equals(file, StringComparison.OrdinalIgnoreCase) && parts[0].Length == 64) return parts[0].ToLowerInvariant();
        }
        return null;
    }

    /// <summary>A Windows executable whose product version is the one announced. Refuses anything else.</summary>
    public static void VerifyExecutable(string path, Version expected)
    {
        using (var fs = File.OpenRead(path))
        {
            int a = fs.ReadByte(), b = fs.ReadByte();
            if (a != 'M' || b != 'Z') throw new InvalidDataException(Tr("The downloaded file is not a Windows program."));
        }
        string? pv = FileVersionInfo.GetVersionInfo(path).ProductVersion;
        // the whole number: 1.2.10 is not 1.2.1
        if (pv?.Split('+', '-')[0] != expected.ToString()) throw new InvalidDataException(Tr("The downloaded program reports another version ({0}).", pv ?? "?"));
    }

    // ------------------------------------------------------------------------------------------------ install

    /// <summary>True when Wander can replace its own exe (the folder is writable by the current user).</summary>
    public static bool CanWriteNextTo(string exePath)
    {
        try
        {
            string probe = exePath + ".probe";
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Swaps the verified file in: the running exe is renamed to <c>.old</c> (Windows allows renaming a running program), the new one takes its name.
    /// If the second step fails, the first is undone.
    /// </summary>
    public static void Install(string verifiedFile, string exePath)
    {
        string old = FreeOldName(exePath);
        File.Move(exePath, old);
        try { File.Move(verifiedFile, exePath); }
        catch { try { File.Move(old, exePath); } catch { } throw; }
    }

    /// <summary><c>Wander.exe.old</c>, or <c>.old2</c>, <c>.old3</c>… when a Wander started before the last update still runs from that file.</summary>
    private static string FreeOldName(string exePath)
    {
        for (int i = 1; ; i++)
        {
            string old = exePath + ".old" + (i == 1 ? "" : i.ToString());
            try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (!File.Exists(old) || i == 99) return old;
        }
    }

    /// <summary>Removes the previous exes left by updates, once the new one has started successfully.</summary>
    public static void CleanupOld(string exePath)
    {
        try
        {
            foreach (var old in Directory.GetFiles(Path.GetDirectoryName(exePath)!, Path.GetFileName(exePath) + ".old*"))
                try { File.Delete(old); } catch { }      // still running: next time
        }
        catch { }
        try { string part = exePath + ".download"; if (File.Exists(part)) File.Delete(part); } catch { }
    }

    /// <summary>Starts the freshly installed exe, which waits for this process to exit before taking the single-instance lock.</summary>
    public static void Relaunch(string exePath)
    {
        Process.Start(new ProcessStartInfo(exePath, $"--wait-pid {Environment.ProcessId} --updated") { UseShellExecute = false });
    }

    // ------------------------------------------------------------------------------------------------ http

    private async Task<string> GetStringAsync(string url, long max, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !IsAllowedUrl(u)) throw new InvalidDataException(Tr("Refusing a download from an unknown host."));
        using var resp = await _http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct);
        EnsureOk(resp);
        if (resp.Content.Headers.ContentLength > max) throw new InvalidDataException(Tr("The response is too large."));
        await using var s = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024]; int n;
        while ((n = await ReadAsync(s, buf, ct)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new InvalidDataException(Tr("The response is too large."));
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>A connection that goes silent ends with an error: the download would otherwise wait for ever.</summary>
    internal static async Task<int> ReadAsync(Stream s, byte[] buf, CancellationToken ct, int silenceMs = 45000)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
        quiet.CancelAfter(silenceMs);
        try { return await s.ReadAsync(buf, quiet.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException(Tr("The connection stopped answering. Try again.")); }
    }

    private static void EnsureOk(HttpResponseMessage resp)
    {
        if (resp.IsSuccessStatusCode) return;
        if ((int)resp.StatusCode == 404) throw new InvalidDataException(Tr("No public releases found (GitHub answered 404). The repository may be private."));
        if ((int)resp.StatusCode is 403 or 429) throw new InvalidDataException(Tr("GitHub is limiting requests right now. Try again in a few minutes."));
        throw new InvalidDataException(Tr("GitHub answered with an error ({0}).", (int)resp.StatusCode));
    }
}
