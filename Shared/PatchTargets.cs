using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Barotrauma;
using Barotrauma.Plugins;
using HarmonyLib;

namespace PlayNice
{
    /// <summary>
    /// Keeps other code mods working when a game update only ADDED optional parameters to the end of a method.
    ///
    /// For ordinary callers such a change is harmless, but a mod that patches the method has to name its full parameter
    /// list, finds nothing any more, and fails as a whole. Game 1.15.40 did this to Character.Create: LuaCsForBarotrauma
    /// 1.0.124 asks for the ten parameters it knew, does not find them, and the game crashes on the main menu.
    ///
    /// This steps in at the one moment Harmony has looked up a patch target and found nothing, i.e. when the patch is
    /// about to fail. It answers with the method of the same name whose parameters start with exactly the ones asked for
    /// and whose remaining parameters are all optional - and only if there is exactly one such method, and only for
    /// methods of the game itself. The mod's own patch then attaches as its author wrote it. Nothing of the other mod is
    /// read, changed or patched, and as soon as the mod asks for the right method this code has nothing to do.
    /// </summary>
    internal static class PatchTargets
    {
        private static readonly HashSet<string> said = new HashSet<string>();

        public static void Apply(Harmony harmony)
        {
            Type tools = typeof(Harmony).Assembly.GetType("HarmonyLib.PatchTools", throwOnError: false);
            MethodInfo lookup = tools == null ? null : AccessTools.Method(tools, "GetOriginalMethod", new[] { typeof(HarmonyMethod) });
            if (lookup == null) { throw new MissingMethodException("HarmonyLib.PatchTools.GetOriginalMethod"); }
            harmony.Patch(lookup, postfix: new HarmonyMethod(typeof(PatchTargets), nameof(LookupPostfix)));
        }

        private static void LookupPostfix(HarmonyMethod attr, ref MethodBase __result)
        {
            if (__result != null) { return; }
            try
            {
                MethodInfo found = Find(attr);
                if (found == null) { return; }
                __result = found;
                Say(found.DeclaringType.Name + "." + found.Name, attr.argumentTypes.Length, found.GetParameters().Length);
            }
            catch (Exception) { /* the lookup stays without a result, exactly as it would without us */ }
        }

        /// <summary>The game's current form of a method that was asked for in an older, shorter form; null if in doubt.</summary>
        internal static MethodInfo Find(HarmonyMethod attr)
        {
            if (attr?.declaringType == null || attr.argumentTypes == null || string.IsNullOrEmpty(attr.methodName)) { return null; }
            if (attr.methodType.HasValue && attr.methodType.Value != MethodType.Normal) { return null; }
            if (attr.declaringType.Assembly != typeof(Character).Assembly) { return null; }

            Type[] asked = attr.argumentTypes;
            List<MethodInfo> fits = AccessTools.GetDeclaredMethods(attr.declaringType).Where(method =>
            {
                if (method.Name != attr.methodName) { return false; }
                ParameterInfo[] now = method.GetParameters();
                if (now.Length <= asked.Length) { return false; }
                for (int i = 0; i < now.Length; i++)
                {
                    if (i < asked.Length ? now[i].ParameterType != asked[i] : !now[i].IsOptional) { return false; }
                }
                return true;
            }).ToList();
            return fits.Count == 1 ? fits[0] : null;
        }

        private static void Say(string method, int asked, int now)
        {
            lock (said)
            {
                if (!said.Add(method + asked)) { return; }
            }
            try
            {
                PluginServiceProvider.GetService<IDebugConsole>().NewMessage("[Play Nice] a mod asked for " + method + " with " + asked +
                    " parameters; the game now has " + now + " (the new ones are optional). The mod's patch was attached to the current method.");
            }
            catch (Exception) { /* works without the line as well */ }
        }
    }
}
