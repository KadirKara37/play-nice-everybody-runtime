using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Plugins;

namespace PlayNice
{
    /// <summary>
    /// Temporary bridges for other people's code mods that a game update broke.
    ///
    /// A bridge never copies, replaces or changes anything of the other mod. It only hands the mod's own code the
    /// piece of the GAME it can no longer find, so that the mod's own rule runs exactly as its author wrote it.
    /// Every bridge is listed in Rules/mod_bridges.xml with the versions of the mod it was made for. For any other
    /// version nothing is touched: when the author ships an update, the bridge is off and their code is on its own.
    /// Deleting the line in that file switches a bridge off for good.
    ///
    /// advanced-ai-friendly (Advanced AI - Smarter Bots, Workshop 3822006749):
    /// game 1.15.38 gave HumanAIController.IsFriendly a fifth parameter. Version 3.5.6 of the mod asks the game for
    /// the method with four, gets nothing and leaves its "allied characters are friendly" rule off ("... the C# rule
    /// did not install. This rule stays off."). The bridge finds the method under its current signature and puts it
    /// into the place where the mod's installer keeps its answer. The installer then attaches the mod's own rule
    /// itself, and the mod removes it again itself.
    /// </summary>
    internal static class ModBridges
    {
        private const string Tag = "[Play Nice] ";
        private const string FriendlyBridge = "advanced-ai-friendly";

        private sealed class Rule
        {
            public string WorkshopId;
            public HashSet<string> Versions;
        }

        private static readonly object gate = new object();
        private static Dictionary<string, Rule> rules;
        private static bool listening;
        private static readonly HashSet<string> said = new HashSet<string>();

        public static void Apply(string packageDir)
        {
            lock (gate)
            {
                rules = Load(packageDir);
                if (rules.Count == 0 || listening) { return; }
                listening = true;
            }
            // Code mods are compiled and loaded when a server is started or joined, long after this plugin.
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) { Offer(assembly); }
        }

        public static void Remove()
        {
            lock (gate)
            {
                if (!listening) { return; }
                listening = false;
            }
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
        }

        private static Dictionary<string, Rule> Load(string packageDir)
        {
            var found = new Dictionary<string, Rule>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(packageDir)) { return found; }
            string file = System.IO.Path.Combine(packageDir, "Rules", "mod_bridges.xml");
            if (!System.IO.File.Exists(file)) { return found; }
            foreach (XElement element in XDocument.Load(file).Root.Elements())
            {
                string name = (string)element.Attribute("name");
                string id = (string)element.Attribute("workshopid");
                string versions = (string)element.Attribute("versions");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(versions)) { continue; }
                found[name.Trim()] = new Rule
                {
                    WorkshopId = id.Trim(),
                    Versions = new HashSet<string>(versions.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0), StringComparer.OrdinalIgnoreCase)
                };
            }
            return found;
        }

        /// <summary>Is there a line for this bridge in Rules/mod_bridges.xml?</summary>
        internal static bool Has(string name)
        {
            lock (gate) { return rules != null && rules.ContainsKey(name); }
        }

        /// <summary>Is this bridge listed for exactly this version of the other mod?</summary>
        internal static bool MadeFor(string name, string version)
        {
            lock (gate)
            {
                return version != null && rules != null && rules.TryGetValue(name, out Rule rule) && rule.Versions.Contains(version);
            }
        }

        /// <summary>The modversion in the filelist.xml of the package an assembly was loaded from, or null.</summary>
        internal static string VersionNextTo(Assembly assembly)
        {
            try
            {
                string folder = System.IO.Path.GetDirectoryName(assembly.Location);
                for (int up = 0; up < 5 && !string.IsNullOrEmpty(folder); up++)
                {
                    string list = System.IO.Path.Combine(folder, "filelist.xml");
                    if (System.IO.File.Exists(list)) { return (string)XDocument.Load(list).Root.Attribute("modversion"); }
                    folder = System.IO.Path.GetDirectoryName(folder);
                }
            }
            catch (Exception) { }
            return null;
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            Offer(args.LoadedAssembly);
        }

        private static void Offer(Assembly assembly)
        {
            try
            {
                if (assembly == null) { return; }
                Type gates = assembly.GetType("Barotrauma.KAIO.Gates", false);
                if (gates != null) { AdvancedAiFriendly(gates); }
            }
            catch (Exception e)
            {
                Say("bridge-error", "a mod bridge was skipped: " + e.Message);
            }
        }

        private static void AdvancedAiFriendly(Type gates)
        {
            Rule rule;
            lock (gate)
            {
                if (rules == null || !rules.TryGetValue(FriendlyBridge, out rule)) { return; }
            }
            string version = EnabledVersion(rule.WorkshopId);
            if (version == null || !rule.Versions.Contains(version))
            {
                // Not a version the bridge was made for: the author's own code decides. Nothing is touched.
                Say("friendly-other-" + version, "Advanced AI " + (version ?? "(version unknown)") +
                    " is not a version the temporary bridge was made for; it is left alone (Rules/mod_bridges.xml).");
                return;
            }

            const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo slot = gates.GetField("friendlyTarget", AnyStatic);
            if (slot == null || slot.FieldType != typeof(MethodInfo))
            {
                Say("friendly-shape", "Advanced AI " + version + " changed inside; the temporary bridge does nothing.");
                return;
            }
            if (slot.GetValue(null) != null) { return; }     // the mod already has its method

            Type ai = typeof(HumanAIController);
            Type[] asked = { typeof(Character), typeof(Character), typeof(bool), typeof(bool) };
            if (ai.GetMethod("IsFriendly", BindingFlags.Static | BindingFlags.Public, null, asked, null) != null)
            {
                return;                                      // this game still has the method the mod asks for
            }

            MethodInfo[] current = ai.GetMethods(BindingFlags.Static | BindingFlags.Public)
                .Where(m => m.Name == "IsFriendly" && m.ReturnType == typeof(bool))
                .Where(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length >= 3 &&
                        p[0].ParameterType == typeof(Character) && p[0].Name == "me" &&
                        p[1].ParameterType == typeof(Character) && p[1].Name == "other" &&
                        p[2].ParameterType == typeof(bool) && p[2].Name == "onlySameTeam";
                })
                .ToArray();
            if (current.Length != 1)
            {
                Say("friendly-game", "the game's IsFriendly method was not found in a usable form; Advanced AI's rule stays off.");
                return;
            }
            slot.SetValue(null, current[0]);
            Say("friendly-on-" + gates.Assembly.GetHashCode(), "Advanced AI " + version +
                ": its own \"allied characters are friendly\" rule can install again (temporary bridge for game 1.15.38, " +
                "off as soon as the mod is updated; Rules/mod_bridges.xml).");
        }

        private static string EnabledVersion(string workshopId)
        {
            try
            {
                foreach (ContentPackage package in ContentPackageManager.EnabledPackages.All)
                {
                    if (package.UgcId.TryUnwrap(out ContentPackageId id) && id.StringRepresentation == workshopId)
                    {
                        return package.ModVersion;
                    }
                }
            }
            catch (Exception) { /* the list is being changed: treated as unknown, nothing is touched */ }
            return null;
        }

        private static void Say(string key, string message)
        {
            lock (gate)
            {
                if (!said.Add(key)) { return; }
            }
            try
            {
                PluginServiceProvider.GetService<IDebugConsole>().NewMessage(Tag + message);
            }
            catch (Exception) { /* no console service: the bridge works without the line */ }
        }
    }
}
