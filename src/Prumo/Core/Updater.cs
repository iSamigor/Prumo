using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Prumo.Core;

/// <summary>What a GitHub release newer than the running version offers.</summary>
public sealed record UpdateInfo(Version Version, string Tag, string Notes, string AssetName, string AssetUrl, long AssetSize);

/// <summary>
/// In-app updater: asks GitHub for the latest release, downloads its zip and swaps the running
/// Prumo.exe for the new one. Releases are published by tools\release.ps1 with Prumo.exe inside
/// Prumo-<versão>-win-x64.zip, the same format as the older releases.
/// </summary>
public static class Updater
{
    public const string LatestReleaseUrl = "https://api.github.com/repos/iSamigor/Prumo/releases/latest";

    static Version? _current;

    /// <summary>Version of the running Prumo (major.minor.build).</summary>
    public static Version Current => _current ??= Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Drops the revision part so 0.4.0.0 compares equal to 0.4.0.</summary>
    public static Version Normalize(Version v) => new(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    /// <summary>"v0.4.0" (or "0.4.0-beta") -> Version; null when it is not a version.</summary>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim().TrimStart('v', 'V');
        int cut = t.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) t = t[..cut];
        return Version.TryParse(t, out var v) ? Normalize(v) : null;
    }

    /// <summary>
    /// Reads the JSON of /releases/latest and returns the update when its version is newer than
    /// <paramref name="current"/> and the release has a .zip asset; null when already up to date.
    /// </summary>
    public static UpdateInfo? ParseRelease(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return null;
        string tag = root.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        var ver = ParseVersion(tag);
        if (ver is null || ver <= Normalize(current)) return null;

        string? name = null, url = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                string? an = a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                string? au = a.TryGetProperty("browser_download_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                if (string.IsNullOrEmpty(an) || string.IsNullOrEmpty(au) || !an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                bool winX64 = an.Contains("win-x64", StringComparison.OrdinalIgnoreCase);
                // Prefer the win-x64 zip when a release ships more than one.
                if (name is null || winX64)
                {
                    name = an; url = au;
                    size = a.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var l) ? l : 0;
                }
                if (winX64) break;
            }
        }
        if (name is null || url is null) return null;

        string notes = root.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
        notes = notes.Trim();
        if (notes.Length > 3000) notes = notes[..3000] + "…";
        return new UpdateInfo(ver, tag, notes, name, url, size);
    }

    /// <summary>Asks GitHub for the latest release. Null = already on the newest version. Throws on network/API errors.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var http = Client();
        using var resp = await http.GetAsync(LatestReleaseUrl, ct).ConfigureAwait(false);
        if ((int)resp.StatusCode == 404) return null;   // no release published yet
        resp.EnsureSuccessStatusCode();
        return ParseRelease(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false), Current);
    }

    static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Prumo/{Current}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>Downloads the release zip into a folder in %TEMP% and returns its path.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, CancellationToken ct = default)
    {
        using var http = Client();
        http.Timeout = TimeSpan.FromMinutes(5);
        var dir = Path.Combine(Path.GetTempPath(), "Prumo-update-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, info.AssetName);
        using (var resp = await http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            using var fs = new FileStream(zip, FileMode.Create, FileAccess.Write, FileShare.None);
            await resp.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
        }
        return zip;
    }

    /// <summary>
    /// Extracts Prumo.exe from the release zip and puts it in place of <paramref name="exePath"/>. The running exe is
    /// renamed to Prumo.exe.old first (Windows allows renaming a running exe); the old name comes back if anything fails.
    /// </summary>
    public static void ApplyUpdate(string zipPath, string exePath)
    {
        var next = exePath + ".new";
        var old = exePath + ".old";
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var entry = zip.Entries.FirstOrDefault(e => string.Equals(Path.GetFileName(e.FullName), Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("o zip não tem " + Path.GetFileName(exePath));
                entry.ExtractToFile(next, overwrite: true);
            }
            if (new FileInfo(next).Length < 100_000) throw new InvalidDataException("o Prumo.exe do zip parece incompleto");
            using (var fs = File.OpenRead(next))
                if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') throw new InvalidDataException("o Prumo.exe do zip não é um executável");

            try { File.Delete(old); } catch { }
            File.Move(exePath, old);
            try { File.Move(next, exePath); }
            catch { try { File.Move(old, exePath); } catch { } throw; }
        }
        finally
        {
            try { if (File.Exists(next)) File.Delete(next); } catch { }
        }
    }

    /// <summary>Starts the new exe with --update-wait so it waits for this process to exit before taking the single-instance mutex.</summary>
    public static void RestartInto(string exePath, int oldPid)
    {
        var psi = new ProcessStartInfo(exePath, $"--update-wait {oldPid}")
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
        };
        Process.Start(psi);
    }

    /// <summary>Deletes the Prumo.exe.old left by a previous update (best effort: fails harmlessly while it is still in use).</summary>
    public static void CleanupOldExe(string? exePath)
    {
        try { if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath + ".old")) File.Delete(exePath + ".old"); } catch { }
    }
}
