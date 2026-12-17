using System;
using Barotrauma;
using Barotrauma.Plugins;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace PlayNice
{
    /// <summary>
    /// Client-side half of Play Nice Everybody: the fixes that cannot be expressed as XML overrides.
    /// The package must sit at the BOTTOM of the mod list: the game loads regular packages bottom-up,
    /// so only there the plugin is active before the other mods are parsed.
    /// </summary>
    public sealed class RuntimePlugin : IBarotraumaPlugin
    {
        internal const string Tag = "[Play Nice] ";
        private Harmony harmony;
        internal static IDebugConsole Console => PluginServiceProvider.GetService<IDebugConsole>();

        public void Init()
        {
            try
            {
                harmony = PluginServiceProvider.GetService<IHarmonyProvider>().GetHarmony();
            }
            catch (Exception e)
            {
                Console.AddWarning(Tag + "no Harmony instance, nothing was patched: " + e.Message);
                return;
            }
            string packageDir = null;
            try
            {
                ContentPackage own = PluginServiceProvider.GetService<IContentPackageRetrievalService>().ContentPackage;
                packageDir = own == null ? null : System.IO.Path.GetDirectoryName(own.Path);
            }
            catch (Exception) { /* the fixes that need files are skipped below */ }

            Apply("patch targets", () => PatchTargets.Apply(harmony));     // first: other code mods load right after this plugin
            Apply("campaign map scrolling", () => MapFix.Apply(harmony));
            Apply("missing texture repair", () => TextureRepair.Apply(harmony, packageDir));
            Apply("odd-sized texture handling", () => TextureCompression.Apply(harmony));
            Apply("quiet engine notices", () => QuietNotices.Apply(harmony, packageDir));
            Apply("update notice", () => UpdateCheck.Apply(harmony, packageDir));
            Apply("mod bridges", () => ModBridges.Apply(packageDir));
            Apply("ignore marks for the crew", () => ObeyIgnore.Apply(harmony));      // the bots of a single-player game
        }

        private static void Apply(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Console.AddWarning(Tag + what + " could not be applied (the game probably changed): " + e.Message);
            }
        }

        public void OnContentLoaded() { }

        public void Dispose()
        {
            harmony = null;     // the game's harmony provider unpatches when the plugin is unloaded
            ModBridges.Remove();
        }
    }

    /// <summary>
    /// Barotrauma 1.15 clamps the campaign map view with the axes mixed up (the horizontal limit is
    /// computed from the map HEIGHT). With the vanilla map size nobody notices, but any mod that makes
    /// the map taller or allows more zoom (DynamicEuropa, large map patches) leaves parts of the map
    /// impossible to reach. This restores the intended clamp.
    /// </summary>
    internal static class MapFix
    {
        public static void Apply(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(Map), "ClampDrawOffset");
            if (target == null) { throw new MissingMethodException("Map.ClampDrawOffset"); }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(MapFix), nameof(ClampPrefix)));
        }

        private static float Limit(float value, float min, float max)
        {
            // when the view is larger than the map on this axis there is nothing to scroll: centre it
            return min > max ? (min + max) * 0.5f : MathHelper.Clamp(value, min, max);
        }

        public static bool ClampPrefix(Map __instance, Rectangle mapRect, float ___zoom, ref Vector2 __result)
        {
            if (___zoom <= 0.0001f) { return true; }
            float viewW = mapRect.Width / ___zoom;
            float viewH = mapRect.Height / ___zoom;
            float edge = mapRect.Width * 0.05f;
            Vector2 offset = __instance.DrawOffset;
            offset.X = Limit(offset.X, -__instance.Width - edge + viewW / 2f, edge - viewW / 2f);
            offset.Y = Limit(offset.Y, -__instance.Height - edge + viewH / 2f, edge - viewH / 2f);
            __result = offset;
            return false;
        }
    }
}
