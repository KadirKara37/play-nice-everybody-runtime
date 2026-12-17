using System;
using Barotrauma;
using Barotrauma.Plugins;

namespace PlayNice
{
    /// <summary>
    /// Server half of Play Nice Everybody - Runtime. It runs in the server a host starts from the game (that server
    /// uses the host's own mod list) and does three things: Shared/ObeyIgnore.cs and the temporary bridges of Shared/ModBridges.cs, because the
    /// crew's AI runs on the server, and Shared/PatchTargets.cs, because the server loads the other code mods as well. Everything else the plugin does is about what a player sees and stays in the
    /// client half. Only the host needs this half; the other players' games never load it.
    /// </summary>
    public sealed class ServerPlugin : IBarotraumaPlugin
    {
        public void Init()
        {
            try { PatchTargets.Apply(PluginServiceProvider.GetService<IHarmonyProvider>().GetHarmony()); }
            catch (Exception e)
            {
                PluginServiceProvider.GetService<IDebugConsole>().AddWarning("[Play Nice] patch targets could not be applied (the game probably changed): " + e.Message);
            }
            try { ObeyIgnore.Apply(PluginServiceProvider.GetService<IHarmonyProvider>().GetHarmony()); }
            catch (Exception e)
            {
                PluginServiceProvider.GetService<IDebugConsole>().AddWarning("[Play Nice] ignore marks for the crew could not be applied (the game probably changed): " + e.Message);
            }
            try
            {
                ContentPackage own = PluginServiceProvider.GetService<IContentPackageRetrievalService>().ContentPackage;
                string packageDir = own == null ? null : System.IO.Path.GetDirectoryName(own.Path);
                ModBridges.Apply(packageDir);
            }
            catch (Exception e)
            {
                try
                {
                    PluginServiceProvider.GetService<IDebugConsole>().AddWarning(
                        "[Play Nice] mod bridges could not be applied (the game probably changed): " + e.Message);
                }
                catch (Exception) { }
            }
        }

        public void OnContentLoaded() { }

        public void Dispose()
        {
            ModBridges.Remove();
        }
    }
}
