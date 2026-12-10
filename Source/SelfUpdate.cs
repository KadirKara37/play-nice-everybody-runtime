using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PlayNice
{
    /// <summary>
    /// Installs a newer release of this plugin over the installed one, after the player said yes in the message of
    /// UpdateCheck. Nothing here runs on its own.
    ///
    /// What it does: downloads the release zip of THIS repository (the address is checked), checks every entry
    /// (only files inside the plugin's own folder, only the kinds of file the plugin ships, the version the
    /// player was told about), keeps a copy of every file it is about to replace, then replaces the plugin's own
    /// files. Rules/settings.xml is the player's and is never replaced.
    ///
    /// The game keeps a loaded plugin DLL open: such a file cannot be overwritten, but it can be renamed. So the
    /// old DLL is renamed to "*.old" and the new one is written under its name; the leftover is deleted at the
    /// next start. The new code only runs after a restart, when the game itself asks the player to approve it.
    /// That approval is the game's and is not touched.
    /// </summary>
    internal static class SelfUpdate
    {
        internal const string TopFolder = "Play Nice Everybody - Runtime";
        private const string DownloadPrefix = "https://github.com/KadirKara37/play-nice-everybody-runtime/releases/download/";
        private const long MaxBytes = 8L * 1024 * 1024;
        private static readonly HashSet<string> AllowedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".dll", ".xml", ".md", ".png", ".txt", "" };
        private static readonly string[] Required = { "filelist.xml", "PluginInfo.xml", "Windows/Client/PlayNiceRuntime.dll" };
        private static readonly string[] PlayersOwn = { "Rules/settings.xml" };

        internal sealed class Result
        {
            public bool Ok;
            public string Reason;       // why it failed
            public int Replaced;        // files written
            public string Backup;       // folder with the files that were replaced
            public bool Touched;        // false = nothing in the plugin folder was changed
        }

        internal static string AssetName(Version v)
        {
            return "PlayNiceEverybody-Runtime-v" + v.Major + "." + v.Minor + "." + Math.Max(v.Build, 0) + ".zip";
        }

        internal static bool TrustedAddress(string url)
        {
            return url != null && url.StartsWith(DownloadPrefix, StringComparison.Ordinal);
        }

        /// <summary>Deletes the "*.old" files a previous update left behind (they were in use then).</summary>
        internal static void RemoveLeftovers(string packageDir)
        {
            try
            {
                if (string.IsNullOrEmpty(packageDir) || !Directory.Exists(packageDir)) { return; }
                foreach (string pattern in new[] { "*.old", "*.new" })
                {
                    foreach (string file in Directory.GetFiles(packageDir, pattern, SearchOption.AllDirectories))
                    {
                        // only this plugin's own leftovers, never a build folder of a source checkout
                        string relative = file.Substring(packageDir.Length).Replace('\\', '/').TrimStart('/');
                        if (relative.StartsWith("Source", StringComparison.OrdinalIgnoreCase) || relative.StartsWith(".git", StringComparison.OrdinalIgnoreCase)) { continue; }
                        try { File.Delete(file); } catch (Exception) { /* still in use: next time */ }
                    }
                }
            }
            catch (Exception) { }
        }

        internal static async Task<Result> DownloadAndInstall(string packageDir, string url, Version expected, string backupRoot, string userAgent)
        {
            var result = new Result();
            try
            {
                if (string.IsNullOrEmpty(packageDir) || !File.Exists(Path.Combine(packageDir, "filelist.xml")))
                {
                    result.Reason = "the plugin's own folder was not found";
                    return result;
                }
                if (!TrustedAddress(url))
                {
                    result.Reason = "the download address is not this plugin's release page";
                    return result;
                }

                byte[] zip;
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = MaxBytes })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
                    zip = await http.GetByteArrayAsync(url).ConfigureAwait(false);
                }

                // 1. read and check everything before a single file is touched
                var files = new List<KeyValuePair<string, byte[]>>();
                using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string name = entry.FullName.Replace('\\', '/');
                        if (name.EndsWith("/", StringComparison.Ordinal)) { continue; }
                        if (!name.StartsWith(TopFolder + "/", StringComparison.Ordinal))
                        {
                            result.Reason = "the zip holds something outside the plugin folder: " + name;
                            return result;
                        }
                        string relative = name.Substring(TopFolder.Length + 1);
                        string[] parts = relative.Split('/');
                        if (relative.Length == 0 || relative.Contains(':') || parts.Any(p => p.Length == 0 || p == "." || p == ".."))
                        {
                            result.Reason = "the zip holds an unsafe path: " + name;
                            return result;
                        }
                        if (!AllowedExtensions.Contains(Path.GetExtension(relative)))
                        {
                            result.Reason = "the zip holds a kind of file the plugin does not ship: " + name;
                            return result;
                        }
                        if (entry.Length > MaxBytes)
                        {
                            result.Reason = "a file in the zip is too large: " + name;
                            return result;
                        }
                        using (var stream = entry.Open())
                        using (var buffer = new MemoryStream())
                        {
                            stream.CopyTo(buffer);
                            files.Add(new KeyValuePair<string, byte[]>(relative, buffer.ToArray()));
                        }
                    }
                }
                foreach (string needed in Required)
                {
                    if (!files.Any(f => string.Equals(f.Key, needed, StringComparison.OrdinalIgnoreCase)))
                    {
                        result.Reason = "the zip is not a complete plugin (no " + needed + ")";
                        return result;
                    }
                }
                byte[] list = files.First(f => string.Equals(f.Key, "filelist.xml", StringComparison.OrdinalIgnoreCase)).Value;
                XElement root = XDocument.Load(new MemoryStream(list)).Root;
                string packageName = (string)root.Attribute("name");
                string packageVersion = (string)root.Attribute("modversion");
                if (packageName != TopFolder || UpdateCheck.ParseTag(packageVersion) != expected)
                {
                    result.Reason = "the zip is not version " + expected + " of this plugin (it says " + packageName + " " + packageVersion + ")";
                    return result;
                }

                // 2. replace the plugin's own files, keeping a copy of each one that changes
                string fullPackage = Path.GetFullPath(packageDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string backup = Path.Combine(backupRoot, "before_" + expected + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                foreach (KeyValuePair<string, byte[]> file in files)
                {
                    string target = Path.GetFullPath(Path.Combine(packageDir, file.Key.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(fullPackage, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Reason = "a file would land outside the plugin folder: " + file.Key;
                        return result;
                    }
                    bool exists = File.Exists(target);
                    if (exists && PlayersOwn.Any(p => string.Equals(p, file.Key, StringComparison.OrdinalIgnoreCase))) { continue; }
                    if (exists && File.ReadAllBytes(target).AsSpan().SequenceEqual(file.Value)) { continue; }

                    if (exists)
                    {
                        string copy = Path.Combine(backup, file.Key.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(copy));
                        File.Copy(target, copy, true);
                        result.Backup = backup;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    string fresh = target + ".new";
                    File.WriteAllBytes(fresh, file.Value);
                    result.Touched = true;
                    try
                    {
                        File.Move(fresh, target, true);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        // in use by the running game: a loaded file can be renamed, not overwritten
                        string old = target + ".old";
                        if (File.Exists(old)) { File.Delete(old); }
                        File.Move(target, old);
                        File.Move(fresh, target);
                    }
                    result.Replaced++;
                }
                result.Ok = true;
                return result;
            }
            catch (Exception e)
            {
                result.Reason = e.GetType().Name + ": " + e.Message;
                return result;
            }
        }
    }
}
