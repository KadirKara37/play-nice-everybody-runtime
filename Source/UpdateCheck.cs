using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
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
    /// Tells the player when a newer release of this plugin exists. A plugin is never downloaded from a
    /// server or updated by Steam, so without this nobody would notice a new version.
    ///
    /// What it does: one HTTPS request per game start to the public GitHub API ("latest release" of this
    /// repository). Nothing about the player, the game or the mod list is sent. Nothing is downloaded or
    /// installed: the message only offers to open the release page in the browser.
    /// Switch it off with checkforupdates="false" in Rules/settings.xml.
    /// </summary>
    internal static class UpdateCheck
    {
        private const string Repository = "KadirKara37/play-nice-everybody-runtime";
        private const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
        private const string ReleasePage = "https://github.com/" + Repository + "/releases/latest";

        private static volatile string latestTag;
        private static bool shown;

        private static Version Installed
        {
            get
            {
                Version v = typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
            }
        }

        public static void Apply(Harmony harmony, string packageDir)
        {
            if (!Enabled(packageDir)) { return; }
            // Update, not Select: the menu is already open when the game loads the plugin, and Update only runs
            // while the menu is on screen (not during the loading screen), on the main thread.
            MethodInfo menu = AccessTools.Method(AccessTools.TypeByName("Barotrauma.MainMenuScreen"), "Update");
            if (menu == null) { throw new MissingMethodException("MainMenuScreen.Update"); }
            harmony.Patch(menu, postfix: new HarmonyMethod(typeof(UpdateCheck), nameof(MenuPostfix)));
            Task.Run(Ask);
        }

        private static bool Enabled(string packageDir)
        {
            try
            {
                if (packageDir == null) { return true; }
                string file = SysPath.Combine(packageDir, "Rules", "settings.xml");
                if (!SysFile.Exists(file)) { return true; }
                string value = XDocument.Load(file).Root?.Attribute("checkforupdates")?.Value;
                return !string.Equals(value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static async Task Ask()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PlayNiceEverybody-Runtime/" + Installed);
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                string json = await http.GetStringAsync(LatestApi).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(json);
                string tag = doc.RootElement.GetProperty("tag_name").GetString();
                Note("installed " + Installed + ", latest release " + tag);
                latestTag = tag;
            }
            catch (Exception e)
            {
                // offline, blocked or rate-limited: not worth a console line
                Note("installed " + Installed + ", the check failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        internal static Version ParseTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) { return null; }
            string s = tag.Trim().TrimStart('v', 'V');
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) { s = s.Substring(0, cut); }
            if (!Version.TryParse(s.Contains('.') ? s : s + ".0", out Version v)) { return null; }
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }

        /// <summary>Runs on the main thread every frame of the main menu; shows the message once per game start.</summary>
        public static void MenuPostfix()
        {
            if (shown) { return; }
            try
            {
                string tag = latestTag;
                if (tag == null || GUIMessageBox.VisibleBox != null) { return; }
                shown = true;
                Version latest = ParseTag(tag);
                if (latest == null || latest <= Installed) { return; }
                bool turkish = false;
                try { turkish = GameSettings.CurrentConfig.Language.ToString().IndexOf("Turkish", StringComparison.OrdinalIgnoreCase) >= 0; }
                catch (Exception) { }

                RuntimePlugin.Console.NewMessage(RuntimePlugin.Tag + (turkish
                    ? $"eklentinin yeni sürümü var: {tag} (kurulu: {Installed}). İndirme sayfası: {ReleasePage}"
                    : $"a newer version of the plugin is available: {tag} (installed: {Installed}). Download: {ReleasePage}"),
                    Color.Gold);
                if (string.Equals(ReadSkipped(), tag, StringComparison.OrdinalIgnoreCase)) { return; }

                string header = "Play Nice Everybody - Runtime";
                string text = turkish
                    ? $"Eklentinin yeni bir sürümü yayınlandı: {tag}\nKurulu sürüm: {Installed}\n\n"
                      + "İndirme sayfasında zip dosyası ve kurulum adımları var: LocalMods içindeki \"Play Nice Everybody - Runtime\" klasörünü yenisiyle değiştirmen yeterli. "
                      + "Oyun yeni eklenti için bir kez onay ister.\n\nAtölye'deki yama (Play Nice Everybody) Steam üzerinden kendiliğinden güncellenir."
                    : $"A newer version of the plugin has been released: {tag}\nInstalled version: {Installed}\n\n"
                      + "The download page has the zip and the install steps: replace the \"Play Nice Everybody - Runtime\" folder in LocalMods with the new one. "
                      + "The game asks once to approve the new plugin.\n\nThe Workshop patch (Play Nice Everybody) is updated by Steam on its own.";
                var buttons = turkish
                    ? new LocalizedString[] { "İndirme sayfasını aç", "Sonra", "Bu sürümü atla" }
                    : new LocalizedString[] { "Open download page", "Later", "Skip this version" };
                var box = new GUIMessageBox(header, text, buttons);
                box.Buttons[0].OnClicked = (button, obj) =>
                {
                    try { ToolBox.OpenFileWithShell(ReleasePage); } catch (Exception) { }
                    box.Close();
                    return true;
                };
                box.Buttons[1].OnClicked = box.Close;
                box.Buttons[2].OnClicked = (button, obj) =>
                {
                    WriteSkipped(tag);
                    box.Close();
                    return true;
                };
            }
            catch (Exception) { /* a notice must never break the menu */ }
        }

        private static string Folder()
        {
            string folder = SysPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Daedalic Entertainment GmbH", "Barotrauma", "PlayNice");
            SysDirectory.CreateDirectory(folder);
            return folder;
        }

        private static void Note(string line)
        {
            try { SysFile.WriteAllText(SysPath.Combine(Folder(), "update_check.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " " + line + Environment.NewLine); }
            catch (Exception) { }
        }

        private static string ReadSkipped()
        {
            try
            {
                string file = SysPath.Combine(Folder(), "update_skip.txt");
                return SysFile.Exists(file) ? SysFile.ReadAllText(file).Trim() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void WriteSkipped(string tag)
        {
            try { SysFile.WriteAllText(SysPath.Combine(Folder(), "update_skip.txt"), tag); }
            catch (Exception) { }
        }
    }
}
