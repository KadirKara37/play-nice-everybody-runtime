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
    /// Tells the player when a newer release of this plugin exists and, when the player says yes, installs it.
    /// A plugin is never downloaded from a server or updated by Steam, so without this nobody would notice a new
    /// version, and everybody would have to fetch and unpack a zip by hand for every release.
    ///
    /// What it does on its own: one HTTPS request per game start to the public GitHub API ("latest release" of
    /// this repository). Nothing about the player, the game or the mod list is sent, and nothing is downloaded.
    /// What it does only after the player pressed "Update now" in the message: see SelfUpdate.
    /// Rules/settings.xml: checkforupdates="false" switches the check off, selfupdate="false" leaves the check on
    /// but only offers to open the release page.
    /// </summary>
    internal static class UpdateCheck
    {
        private const string Repository = "KadirKara37/play-nice-everybody-runtime";
        private const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
        private const string ReleasePage = "https://github.com/" + Repository + "/releases/latest";

        private static volatile string latestTag;
        private static volatile string latestZip;           // download address of the release zip, when it is ours
        private static volatile SelfUpdate.Result finished; // set by the background task, shown on the main thread
        private static volatile string finishedTag;
        private static bool shown;
        private static bool working;
        private static string packageDirectory;
        private static bool selfUpdateAllowed = true;

        private static Version Installed
        {
            get
            {
                Version v = typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
            }
        }

        private static string Agent => "PlayNiceEverybody-Runtime/" + Installed;

        public static void Apply(Harmony harmony, string packageDir)
        {
            packageDirectory = packageDir;
            SelfUpdate.RemoveLeftovers(packageDir);
            if (!Setting(packageDir, "checkforupdates")) { return; }
            selfUpdateAllowed = Setting(packageDir, "selfupdate");
            // Update, not Select: the menu is already open when the game loads the plugin, and Update only runs
            // while the menu is on screen (not during the loading screen), on the main thread.
            MethodInfo menu = AccessTools.Method(AccessTools.TypeByName("Barotrauma.MainMenuScreen"), "Update");
            if (menu == null) { throw new MissingMethodException("MainMenuScreen.Update"); }
            harmony.Patch(menu, postfix: new HarmonyMethod(typeof(UpdateCheck), nameof(MenuPostfix)));
            Task.Run(Ask);
        }

        /// <summary>A switch in Rules/settings.xml; on unless it says "false".</summary>
        private static bool Setting(string packageDir, string name)
        {
            try
            {
                if (packageDir == null) { return true; }
                string file = SysPath.Combine(packageDir, "Rules", "settings.xml");
                if (!SysFile.Exists(file)) { return true; }
                string value = XDocument.Load(file).Root?.Attribute(name)?.Value;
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
                http.DefaultRequestHeaders.UserAgent.ParseAdd(Agent);
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                string json = await http.GetStringAsync(LatestApi).ConfigureAwait(false);
                using JsonDocument doc = JsonDocument.Parse(json);
                string tag = doc.RootElement.GetProperty("tag_name").GetString();
                Version version = ParseTag(tag);
                string zip = null;
                if (version != null && doc.RootElement.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    string wanted = SelfUpdate.AssetName(version);
                    foreach (JsonElement asset in assets.EnumerateArray())
                    {
                        string name = asset.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
                        string url = asset.TryGetProperty("browser_download_url", out JsonElement u) ? u.GetString() : null;
                        if (name == wanted && SelfUpdate.TrustedAddress(url)) { zip = url; }
                    }
                }
                Note("installed " + Installed + ", latest release " + tag + (zip == null ? " (no zip to install from)" : ""));
                latestZip = zip;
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

        private static bool Turkish()
        {
            try { return GameSettings.CurrentConfig.Language.ToString().IndexOf("Turkish", StringComparison.OrdinalIgnoreCase) >= 0; }
            catch (Exception) { return false; }
        }

        /// <summary>Runs on the main thread every frame of the main menu.</summary>
        public static void MenuPostfix()
        {
            try
            {
                if (finished != null && GUIMessageBox.VisibleBox == null) { ShowOutcome(); }
                if (shown) { return; }
                string tag = latestTag;
                if (tag == null || GUIMessageBox.VisibleBox != null) { return; }
                shown = true;
                Version latest = ParseTag(tag);
                if (latest == null || latest <= Installed) { return; }
                bool turkish = Turkish();

                RuntimePlugin.Console.NewMessage(RuntimePlugin.Tag + (turkish
                    ? $"eklentinin yeni sürümü var: {tag} (kurulu: {Installed}). İndirme sayfası: {ReleasePage}"
                    : $"a newer version of the plugin is available: {tag} (installed: {Installed}). Download: {ReleasePage}"),
                    Color.Gold);
                if (string.Equals(ReadSkipped(), tag, StringComparison.OrdinalIgnoreCase)) { return; }

                string zip = selfUpdateAllowed ? latestZip : null;
                if (zip != null && packageDirectory != null) { OfferInstall(tag, latest, zip, turkish); }
                else { OfferPage(tag, turkish); }
            }
            catch (Exception) { /* a notice must never break the menu */ }
        }

        private const string Header = "Play Nice Everybody - Runtime";

        /// <summary>"I can update myself, may I?" Nothing is downloaded unless the first button is pressed.</summary>
        private static void OfferInstall(string tag, Version latest, string zip, bool turkish)
        {
            string text = turkish
                ? $"Eklentinin yeni bir sürümü yayınlandı: {tag}\nKurulu sürüm: {Installed}\n\n"
                  + "İstersen kendimi şimdi güncellerim: yeni sürümü bu eklentinin GitHub sayfasından indirir, yalnızca kendi klasörümdeki dosyaları değiştiririm. "
                  + "Değişen dosyaların eski hali yedeklenir. Sen onaylamadan hiçbir şey inmez.\n\n"
                  + "Sonra oyunu yeniden başlatman gerekir; oyun yeni kod için bir kez onay ister.\n\n"
                  + "Atölye'deki yama (Play Nice Everybody) Steam üzerinden kendiliğinden güncellenir."
                : $"A newer version of the plugin has been released: {tag}\nInstalled version: {Installed}\n\n"
                  + "If you like, I update myself now: I download the new version from this plugin's GitHub page and replace only the files in my own folder. "
                  + "The files that change are backed up first. Nothing is downloaded unless you say so.\n\n"
                  + "After that the game has to be restarted; it asks once to approve the new code.\n\n"
                  + "The Workshop patch (Play Nice Everybody) is updated by Steam on its own.";
            var buttons = turkish
                ? new LocalizedString[] { "Şimdi güncelle", "Sonra", "Bu sürümü atla" }
                : new LocalizedString[] { "Update now", "Later", "Skip this version" };
            var box = new GUIMessageBox(Header, text, buttons);
            box.Buttons[0].OnClicked = (button, obj) =>
            {
                box.Close();
                if (working) { return true; }
                working = true;
                RuntimePlugin.Console.NewMessage(RuntimePlugin.Tag + (turkish ? "güncelleme indiriliyor: " : "downloading the update: ") + zip, Color.Gold);
                string backupRoot = SysPath.Combine(Folder(), "update_backup");
                Task.Run(async () =>
                {
                    SelfUpdate.Result result = await SelfUpdate.DownloadAndInstall(packageDirectory, zip, latest, backupRoot, Agent).ConfigureAwait(false);
                    Note(result.Ok
                        ? "updated " + Installed + " -> " + tag + ", " + result.Replaced + " files replaced, backup: " + (result.Backup ?? "(nothing to back up)")
                        : "update to " + tag + " failed: " + result.Reason + (result.Touched ? " (some files were already replaced; backup: " + result.Backup + ")" : " (nothing was changed)"));
                    finishedTag = tag;
                    finished = result;
                });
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

        /// <summary>The message of the versions before 0.6.0: only a link. Used when self-update is switched off.</summary>
        private static void OfferPage(string tag, bool turkish)
        {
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
            var box = new GUIMessageBox(Header, text, buttons);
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

        private static void ShowOutcome()
        {
            SelfUpdate.Result result = finished;
            string tag = finishedTag;
            finished = null;
            working = false;
            bool turkish = Turkish();
            if (result.Ok)
            {
                string text = turkish
                    ? $"Eklenti {tag} sürümüne güncellendi ({result.Replaced} dosya).\n\nYeni sürüm oyunu yeniden başlatınca çalışır. Oyun açılırken yeni kod için bir kez onay ister."
                      + (result.Backup != null ? "\n\nEski dosyalar: " + result.Backup : "")
                    : $"The plugin was updated to {tag} ({result.Replaced} files).\n\nThe new version runs after you restart the game. On that start the game asks once to approve the new code."
                      + (result.Backup != null ? "\n\nPrevious files: " + result.Backup : "");
                RuntimePlugin.Console.NewMessage(RuntimePlugin.Tag + (turkish
                    ? $"eklenti {tag} sürümüne güncellendi; oyunu yeniden başlat."
                    : $"the plugin was updated to {tag}; restart the game."), Color.Gold);
                var box = new GUIMessageBox(Header, text, new LocalizedString[] { turkish ? "Tamam" : "OK" });
                box.Buttons[0].OnClicked = box.Close;
                return;
            }
            string state = result.Touched
                ? (turkish ? "Bazı dosyalar değişmiş olabilir; eski halleri: " + result.Backup : "Some files may already be new; the previous ones are in: " + result.Backup)
                : (turkish ? "Hiçbir dosya değiştirilmedi." : "No file was changed.");
            string failed = turkish
                ? $"Güncelleme kurulamadı: {result.Reason}\n\n{state}\n\nİstersen indirme sayfasından elle kurabilirsin."
                : $"The update could not be installed: {result.Reason}\n\n{state}\n\nYou can still install it by hand from the download page.";
            RuntimePlugin.Console.AddWarning(RuntimePlugin.Tag + (turkish ? "güncelleme kurulamadı: " : "the update could not be installed: ") + result.Reason);
            var failBox = new GUIMessageBox(Header, failed, turkish
                ? new LocalizedString[] { "İndirme sayfasını aç", "Tamam" }
                : new LocalizedString[] { "Open download page", "OK" });
            failBox.Buttons[0].OnClicked = (button, obj) =>
            {
                try { ToolBox.OpenFileWithShell(ReleasePage); } catch (Exception) { }
                failBox.Close();
                return true;
            };
            failBox.Buttons[1].OnClicked = failBox.Close;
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
