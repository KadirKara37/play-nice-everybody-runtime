using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;
using SysDirectory = System.IO.Directory;
using SysFile = System.IO.File;
using SysPath = System.IO.Path;

namespace PlayNice
{
    /// <summary>
    /// Old mods point at textures that a game update moved or removed, or that the mod itself never
    /// shipped. The game logs "Could not find the sprite" for each of them while the mod is parsed and
    /// later draws nothing. This hook runs right after a sprite has worked out its texture path: when
    /// the file does not exist the reference is rewritten to the best existing file.
    ///
    /// Order of the rules (first hit wins):
    ///   1. Rules/texture_fixes.xml  - known moves, may also correct the source rectangle   (exact)
    ///   2. a vanilla sprite inherited by a mod's variant, or a bare file name:
    ///      the same file name in the game (for a bare name: inside the mod first)           (exact)
    ///   3. numbered sibling         - Portrait4.png -> Portrait3/2/1.png -> Portrait.png    (whole images)
    ///   4. same file name in a sibling folder, then anywhere under the same root            (approximate)
    ///   5. a transparent placeholder: the sprite draws nothing, exactly as before, minus the error
    /// </summary>
    internal static class TextureRepair
    {
        private sealed class Fix
        {
            public string Target;
            public string SourceRect;
            public string Kind;
            public int Uses;
            public string Package;
        }

        private sealed class Rule
        {
            public string From;
            public string To;
            public string SourceRect;
        }

        private static readonly object gate = new object();
        private static readonly HashSet<string> existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Fix> fixes = new Dictionary<string, Fix>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ILookup<string, string>> indexes = new Dictionary<string, ILookup<string, string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Rule> rules = new List<Rule>();
        private static readonly Regex trailingNumber = new Regex(@"^(.*?)(\d+)$", RegexOptions.Compiled);
        private static readonly string[] imageExtensions = { ".png", ".jpg", ".jpeg" };

        private static MethodInfo filePathSetter;
        private static string blankPath;
        private static int reportedCount = -1;
        private static int failures;

        public static void Apply(Harmony harmony, string packageDir)
        {
            MethodInfo parse = AccessTools.Method(typeof(Sprite), nameof(Sprite.ParseTexturePath));
            filePathSetter = AccessTools.PropertySetter(typeof(Sprite), nameof(Sprite.FilePath));
            if (parse == null || filePathSetter == null) { throw new MissingMethodException("Sprite.ParseTexturePath / Sprite.FilePath"); }

            if (packageDir != null)
            {
                string blank = SysPath.Combine(packageDir, "Assets", "blank.png");
                if (SysFile.Exists(blank)) { blankPath = Norm(blank); }
                LoadRules(SysPath.Combine(packageDir, "Rules", "texture_fixes.xml"));
            }
            harmony.Patch(parse, postfix: new HarmonyMethod(typeof(TextureRepair), nameof(ParsePostfix)));

            // report once the mod list has finished (re)loading, and again whenever the main menu opens
            MethodInfo sorted = AccessTools.Method(typeof(ContentPackageManager.EnabledPackages), "SortContent");
            if (sorted != null) { harmony.Patch(sorted, postfix: new HarmonyMethod(typeof(TextureRepair), nameof(ReportPostfix))); }
            MethodInfo menu = AccessTools.Method(AccessTools.TypeByName("Barotrauma.MainMenuScreen"), "Select");
            if (menu != null) { harmony.Patch(menu, postfix: new HarmonyMethod(typeof(TextureRepair), nameof(ReportPostfix))); }
        }

        private static void LoadRules(string file)
        {
            if (!SysFile.Exists(file)) { return; }
            foreach (XElement e in XDocument.Load(file).Root.Elements())
            {
                string from = (string)e.Attribute("from"), to = (string)e.Attribute("to");
                if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)) { continue; }
                rules.Add(new Rule { From = Norm(from), To = Norm(to), SourceRect = (string)e.Attribute("sourcerect") });
            }
        }

        private static string Norm(string path) => path.Replace('\\', '/');

        public static void ParsePostfix(Sprite __instance, bool __result)
        {
            if (!__result) { return; }
            try
            {
                ContentPath current = __instance.FilePath;
                if ((object)current == null) { return; }
                string value = current.Value;
                if (string.IsNullOrEmpty(value)) { return; }
                Fix fix;
                lock (gate)
                {
                    if (existing.Contains(value)) { return; }
                    if (!fixes.TryGetValue(value, out fix))
                    {
                        if (SysFile.Exists(value)) { existing.Add(value); return; }
                        fix = Resolve(Norm(value), current.ContentPackage);
                        fixes[value] = fix;
                    }
                    if (fix == null) { return; }
                    fix.Uses++;
                }
                if (fix.SourceRect != null && __instance.SourceElement != null)
                {
                    XElement element = __instance.SourceElement.Element;
                    XAttribute rect = element.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("sourcerect", StringComparison.OrdinalIgnoreCase));
                    if (rect != null) { rect.SetValue(fix.SourceRect); } else { element.SetAttributeValue("sourcerect", fix.SourceRect); }
                }
                filePathSetter.Invoke(__instance, new object[] { ContentPath.FromRaw(current.ContentPackage, fix.Target) });
            }
            catch (Exception)
            {
                failures++;     // never let a repair attempt break content loading
            }
        }

        private static Fix Resolve(string value, ContentPackage package)
        {
            string packageName = package?.Name ?? "?";
            string packageDir = package == null ? null : Norm(SysPath.GetDirectoryName(package.Path) ?? "");
            Fix Make(string target, string kind, string rect = null) => new Fix { Target = target, Kind = kind, SourceRect = rect, Package = packageName };

            // 1. known moves
            foreach (Rule rule in rules)
            {
                if (value.Equals(rule.From, StringComparison.OrdinalIgnoreCase) && SysFile.Exists(rule.To)) { return Make(rule.To, "rule", rule.SourceRect); }
            }

            string fileName = SysPath.GetFileName(value);
            string dir = Norm(SysPath.GetDirectoryName(value) ?? "");
            string ext = SysPath.GetExtension(fileName);
            if (string.IsNullOrEmpty(fileName) || !imageExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) { return null; }
            bool insidePackage = !string.IsNullOrEmpty(packageDir) && value.StartsWith(packageDir + "/", StringComparison.OrdinalIgnoreCase);
            string root = insidePackage ? packageDir : "Content";

            // 2a. the sprite belongs to a vanilla prefab that a mod's variant inherits: the game looked for the
            //     vanilla sheet next to the MOD's file. The vanilla sheet of that name is the intended one.
            if (package != null && package == ContentPackageManager.VanillaCorePackage)
            {
                string vanilla = FindByName("Content", fileName);
                if (vanilla != null) { return Make(vanilla, "same file"); }
            }

            // 2b. bare file name: the mod meant "next to my XML" or a vanilla sheet
            if (dir.Length == 0)
            {
                string hit = (packageDir != null ? FindByName(packageDir, fileName) : null) ?? FindByName("Content", fileName);
                if (hit != null) { return Make(hit, "same file"); }
            }

            // 3. numbered sibling in the same folder
            if (dir.Length > 0 && SysDirectory.Exists(dir))
            {
                Match m = trailingNumber.Match(SysPath.GetFileNameWithoutExtension(fileName));
                if (m.Success && int.TryParse(m.Groups[2].Value, out int number))
                {
                    for (int n = number - 1; n >= 0; n--)
                    {
                        string candidate = dir + "/" + m.Groups[1].Value + (n == 0 ? "" : n.ToString()) + ext;
                        if (SysFile.Exists(candidate)) { return Make(candidate, "numbered sibling"); }
                    }
                }
            }

            // 4. same file name in a sibling folder, then anywhere under the same root
            if (dir.Length > 0)
            {
                string parent = Norm(SysPath.GetDirectoryName(dir) ?? "");
                if (parent.Length > 0 && SysDirectory.Exists(parent))
                {
                    foreach (string sub in SysDirectory.GetDirectories(parent).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    {
                        string candidate = Norm(sub) + "/" + fileName;
                        if (SysFile.Exists(candidate)) { return Make(candidate, "same name, other folder"); }
                    }
                }
                string anywhere = FindByName(root, fileName);
                if (anywhere != null) { return Make(anywhere, "same name, other folder"); }
            }

            // 5. nothing usable: draw nothing, quietly
            return blankPath == null ? null : Make(blankPath, "placeholder");
        }

        private static string FindByName(string root, string fileName)
        {
            if (!indexes.TryGetValue(root, out ILookup<string, string> index))
            {
                IEnumerable<string> files = SysDirectory.Exists(root)
                    ? SysDirectory.EnumerateFiles(root, "*", System.IO.SearchOption.AllDirectories).Where(f => imageExtensions.Contains(SysPath.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                    : Enumerable.Empty<string>();
                index = files.Select(Norm).ToLookup(f => SysPath.GetFileName(f), StringComparer.OrdinalIgnoreCase);
                indexes[root] = index;
            }
            return index[fileName].OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        }

        /// <summary>One quiet line in the console when the main menu opens, details in a text file.</summary>
        public static void ReportPostfix()
        {
            try { QuietNotices.Report(); } catch (Exception) { }
            try
            {
                List<KeyValuePair<string, Fix>> done;
                lock (gate)
                {
                    done = fixes.Where(f => f.Value != null).ToList();
                    if (done.Count == reportedCount) { return; }
                    reportedCount = done.Count;
                }
                if (done.Count == 0) { return; }
                int uses = done.Sum(f => f.Value.Uses);
                int placeholders = done.Count(f => f.Value.Kind == "placeholder");
                string file = WriteReport(done);
                RuntimePlugin.Console.NewMessage(
                    RuntimePlugin.Tag + $"repaired {uses} sprite references to {done.Count} missing texture files ({placeholders} had no usable replacement and draw nothing)."
                    + (TextureCompression.Skipped > 0 ? $" {TextureCompression.Skipped} odd-sized textures are loaded uncompressed without a warning." : "")
                    + (file == null ? "" : " Details: " + file) + (failures > 0 ? $" ({failures} could not be processed)" : ""),
                    Color.LightGreen);
            }
            catch (Exception) { /* reporting must never break the menu */ }
        }

        private static string WriteReport(List<KeyValuePair<string, Fix>> done)
        {
            try
            {
                string folder = SysPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daedalic Entertainment GmbH", "Barotrauma", "PlayNice");
                SysDirectory.CreateDirectory(folder);
                string file = SysPath.Combine(folder, "texture_repairs.txt");
                var text = new StringBuilder();
                text.AppendLine("Play Nice Everybody - missing textures repaired while loading (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ")");
                text.AppendLine("uses | mod | missing file -> used instead (rule)");
                foreach (var f in done.OrderBy(f => f.Value.Package).ThenBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
                {
                    text.AppendLine($"{f.Value.Uses,4} | {f.Value.Package} | {f.Key} -> {f.Value.Target}{(f.Value.SourceRect == null ? "" : " @" + f.Value.SourceRect)} ({f.Value.Kind})");
                }
                SysFile.WriteAllText(file, text.ToString());
                return file;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
