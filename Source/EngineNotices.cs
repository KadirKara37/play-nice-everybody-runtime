using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Xml.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using SysDirectory = System.IO.Directory;
using SysFile = System.IO.File;
using SysPath = System.IO.Path;

namespace PlayNice
{
    /// <summary>
    /// The game compresses textures to DXT5, which needs width and height to be multiples of 4. For any
    /// other size it logs "Could not compress a texture because the dimensions aren't a multiple of 4" and
    /// loads the texture uncompressed. This asks for exactly that outcome up front (compress = false) when
    /// the PNG header says the size does not fit, so the result is identical and nothing is logged.
    /// </summary>
    internal static class TextureCompression
    {
        private static readonly ConcurrentDictionary<string, bool> oddSized = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        internal static int Skipped;

        public static void Apply(Harmony harmony)
        {
            MethodInfo load = AccessTools.Method(AccessTools.TypeByName("Barotrauma.TextureLoader"), "FromStream");
            if (load == null) { throw new MissingMethodException("TextureLoader.FromStream"); }
            harmony.Patch(load, prefix: new HarmonyMethod(typeof(TextureCompression), nameof(Prefix)));
        }

        public static void Prefix(string path, ref bool compress)
        {
            if (!compress || string.IsNullOrEmpty(path)) { return; }
            try
            {
                if (oddSized.GetOrAdd(path, IsOddSized)) { compress = false; }
            }
            catch (Exception) { /* leave the game's own behaviour */ }
        }

        private static bool IsOddSized(string path)
        {
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !SysFile.Exists(path)) { return false; }
            byte[] head = new byte[24];
            using (var stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
            {
                if (stream.Read(head, 0, head.Length) < head.Length) { return false; }
            }
            // PNG signature, then the IHDR chunk: width and height as big-endian integers at offset 16 and 20
            if (head[0] != 0x89 || head[1] != 0x50 || head[12] != (byte)'I' || head[13] != (byte)'H' || head[14] != (byte)'D' || head[15] != (byte)'R') { return false; }
            int width = (head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19];
            int height = (head[20] << 24) | (head[21] << 16) | (head[22] << 8) | head[23];
            bool odd = (width & 3) != 0 || (height & 3) != 0;
            if (odd) { Interlocked.Increment(ref Skipped); }
            return odd;
        }
    }

    /// <summary>
    /// A few console lines are not problems but the engine reporting that one of its own automatic
    /// fallbacks worked (for example an old outpost module that still lists a decoration as a "structure"
    /// which the current game ships as an item: the game converts it and says so, every time). No mod can
    /// make the engine stop saying it, because the cause sits inside other mods' submarine files. The notices
    /// listed in Rules/quiet_notices.xml are therefore not printed; they are counted, and the totals are
    /// written to quiet_notices.txt next to the texture report. Nothing else is filtered, and deleting a line
    /// from that file brings the notice back.
    /// </summary>
    internal static class QuietNotices
    {
        private sealed class Notice
        {
            public string Contains;
            public string Why;
            public int Count;
        }

        private static readonly List<Notice> notices = new List<Notice>();
        private static int reported = -1;

        public static void Apply(Harmony harmony, string packageDir)
        {
            if (packageDir == null) { return; }
            string file = SysPath.Combine(packageDir, "Rules", "quiet_notices.xml");
            if (!SysFile.Exists(file)) { return; }
            foreach (XElement e in XDocument.Load(file).Root.Elements())
            {
                string contains = (string)e.Attribute("contains");
                if (!string.IsNullOrWhiteSpace(contains)) { notices.Add(new Notice { Contains = contains, Why = (string)e.Attribute("why") ?? "" }); }
            }
            if (notices.Count == 0) { return; }
            // the public entry points are tiny and may be inlined into each other: hook every level
            Type console = AccessTools.TypeByName("Barotrauma.DebugConsole");
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(console))
            {
                if (m.Name != "AddWarning" && m.Name != "NewMessage") { continue; }
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType != typeof(string)) { continue; }
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(QuietNotices), nameof(Prefix)));
            }
        }

        public static bool Prefix(string __0)
        {
            if (__0 == null) { return true; }
            for (int i = 0; i < notices.Count; i++)
            {
                if (__0.IndexOf(notices[i].Contains, StringComparison.Ordinal) >= 0)
                {
                    Interlocked.Increment(ref notices[i].Count);
                    return false;
                }
            }
            return true;
        }

        /// <summary>Called when the main menu opens or the mod list finishes loading.</summary>
        public static void Report()
        {
            int total = notices.Sum(n => n.Count);
            if (total == reported || total == 0) { return; }
            reported = total;
            string file = null;
            try
            {
                string folder = SysPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daedalic Entertainment GmbH", "Barotrauma", "PlayNice");
                SysDirectory.CreateDirectory(folder);
                file = SysPath.Combine(folder, "quiet_notices.txt");
                var text = new StringBuilder();
                text.AppendLine("Play Nice Everybody - engine notices not printed in this session (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ")");
                text.AppendLine("times | notice | why it is harmless");
                foreach (Notice n in notices) { text.AppendLine($"{n.Count,5} | {n.Contains} | {n.Why}"); }
                SysFile.WriteAllText(file, text.ToString());
            }
            catch (Exception) { file = null; }
            RuntimePlugin.Console.NewMessage(RuntimePlugin.Tag + $"{total} harmless engine notices were not printed (list: Rules/quiet_notices.xml)."
                + (file == null ? "" : " Counts: " + file), Color.LightGreen);
        }
    }
}
