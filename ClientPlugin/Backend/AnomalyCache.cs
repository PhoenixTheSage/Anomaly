using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace ClientPlugin.Backend;

/// <summary>
/// Plugin-owned cache folders under the game's user-data path (<c>Anomaly/Cache</c>), which honors <c>-appdata</c>.
/// Generated shader sources, SPIR-V and pack copies never go to the shared temp folder: on Linux <c>/tmp</c> is
/// writable by every user, so a pre-created folder could plant symlinks or cache hits. SE-Vulkan's compiler
/// stages its DXC jobs under a short per-user folder itself, so a long user-data path does not reach DXC's limit.
/// </summary>
static class AnomalyCache
{
    // Fingerprint-named folders are written once and never reused across content changes; drop old ones.
    static readonly TimeSpan GenerationLifetime = TimeSpan.FromDays(14);
    static readonly string[] GenerationFolders = { "pack-cache", "pack-generations", "owned-generations" };
    // Folders earlier builds left in %TEMP%. Removed only on Windows, where %TEMP% is per-user.
    static readonly string[] LegacyTempFolders =
    {
        "anomaly-guest-spirv", "anomaly-guest-sources", "anomaly-guest-celestial", "anomaly-guest-celestial-probe",
        "anomaly-owned-generations", "anomaly-shared-volume", "anomaly-pack-cache", "anomaly-pack-generations", "AnomalyPacks",
    };

    /// <summary>
    /// Folder names to try for a content hash, shortest first. Cached sources reach DXC through SE-Vulkan's staging
    /// folder, and DXC cannot open paths of 258 characters or more on Windows, so a full 64-digit SHA-256 folder name
    /// costs 48 characters of that budget. Callers check the folder's contents and use the full hash if the 16-digit
    /// prefix is taken by other content.
    /// </summary>
    internal static string[] HashFolders(string hash) =>
        hash.Length > 16 ? new[] { hash.Substring(0, 16), hash } : new[] { hash };

    /// <summary>A short unique suffix for a temporary sibling folder.</summary>
    internal static string TemporarySuffix() => Guid.NewGuid().ToString("N").Substring(0, 8);

    static readonly object Gate = new object();
    static readonly HashSet<string> Prepared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static string root;
    static bool legacyRemoved;

    /// <summary>The cache root, created on first use.</summary>
    internal static string Root
    {
        get
        {
            lock (Gate)
            {
                if (root == null)
                {
                    string userData = UserDataPath();
                    string resolved = string.IsNullOrEmpty(userData)
                        // Outside the game (tests): a per-user folder, never the shared temp folder.
                        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anomaly", "Cache")
                        : Path.Combine(userData, "Anomaly", "Cache");
                    Directory.CreateDirectory(resolved);
                    // Only keep a game-backed root; a fallback chosen before the game set its path is re-resolved.
                    if (!string.IsNullOrEmpty(userData)) root = resolved;
                    else return resolved;
                }
                return root;
            }
        }
    }

    /// <summary>A named cache folder under <see cref="Root"/>, created and (once per session) pruned.</summary>
    internal static string Folder(string name)
    {
        string path = Path.Combine(Root, name);
        lock (Gate)
        {
            Directory.CreateDirectory(path);
            if (Prepared.Add(path))
            {
                if (Array.IndexOf(GenerationFolders, name) >= 0) PruneGenerations(path);
                // Test hosts share the old temp names; only a game-backed root clears them.
                if (root != null) RemoveLegacyTemp();
            }
        }
        return path;
    }

    static void PruneGenerations(string folder)
    {
        DateTime cutoff = DateTime.UtcNow - GenerationLifetime;
        try
        {
            foreach (string child in Directory.GetDirectories(folder))
            {
                try
                {
                    var info = new DirectoryInfo(child);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || info.LastWriteTimeUtc >= cutoff) continue;
                    info.Delete(true);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
            }
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
    }

    static void RemoveLegacyTemp()
    {
        if (legacyRemoved) return;
        legacyRemoved = true;
        if (Path.DirectorySeparatorChar != '\\') return;
        string temp;
        try { temp = Path.GetTempPath(); }
        catch { return; }
        foreach (string name in LegacyTempFolders)
        {
            try
            {
                var info = new DirectoryInfo(Path.Combine(temp, name));
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                info.Delete(true);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
        }
    }

    // Reflection keeps this file usable by test hosts whose MyFileSystem stub has no UserDataPath.
    static string UserDataPath()
    {
        try
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type;
                try { type = assembly.GetType("VRage.FileSystem.MyFileSystem", false); }
                catch { continue; }
                var value = type?.GetProperty("UserDataPath", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string
                    ?? type?.GetField("UserDataPath", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string;
                if (!string.IsNullOrEmpty(value)) return value;
            }
        }
        catch { }
        return null;
    }
}
