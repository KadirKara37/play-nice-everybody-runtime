# Play Nice Everybody - Runtime

A small plugin for **Barotrauma 1.15** that fixes the things no XML mod can fix.
It contains no content from other mods and does not depend on your mod list.

**[Download the latest release](https://github.com/KadirKara37/play-nice-everybody-runtime/releases/latest)** · [Türkçe](#türkçe)

Companion mod: the XML compatibility patch **[Play Nice Everybody on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852309628)**. The plugin works on its own; the patch works without the plugin.

## What it fixes

1. **Campaign map scrolling.** Barotrauma 1.15 clamps the campaign map view with the axes mixed up (the
   horizontal limit is computed from the map *height*). With the vanilla map size nobody notices, but any mod
   that makes the map taller or allows more zoom (DynamicEuropa, large map patches) leaves part of the map
   impossible to reach or select. The plugin restores the intended clamp.
2. **Missing textures of old mods.** Old mods point at textures that a game update moved or removed, or that
   the mod itself never shipped. The game logs `Could not find the sprite defined in ...` for every one of them
   while the mod is loading, even when another mod overrides that item. The plugin rewrites the reference to the
   best existing file at load time, so the errors never happen:
   1. known moves listed in `Rules/texture_fixes.xml` (can also correct the source rectangle),
   2. a vanilla sprite inherited by a mod's item variant, or a bare file name → the file of that name in the game,
   3. numbered sibling (`Portrait4.png` → `Portrait3/2/1.png` → `Portrait.png`),
   4. the same file name in a neighbouring folder,
   5. otherwise a transparent placeholder (the sprite was not being drawn anyway; only the error goes away).

   What was repaired is written to
   `%LocalAppData%\Daedalic Entertainment GmbH\Barotrauma\PlayNice\texture_repairs.txt`, and one green line in
   the debug console (F3) gives the totals.

3. **Odd-sized textures.** The game can only compress textures whose width and height are multiples of 4;
   for any other size it prints `Could not compress a texture ...` and loads the texture uncompressed. The
   plugin reads the size from the PNG header first and asks for the uncompressed load directly: same result,
   no warning.
4. **Engine notices that are not problems.** A handful of console lines only report that one of the engine's
   own automatic fallbacks worked, or repeat harmless information for every mod on every start (an old outpost
   module whose decoration became an item in 1.15 and is converted on load, a mod without a translation falling
   back to English, ...). They are listed, each with the reason, in `Rules/quiet_notices.xml`; the plugin does
   not print them and counts them in `quiet_notices.txt` (same folder as the texture report). Nothing else is
   filtered, and deleting a line from that file brings the notice back.
5. **Updates itself, but only when you say yes.** A plugin is not updated by Steam and is never downloaded
   from a server. So the plugin tells you itself when a newer release exists: a message at the main menu and
   one line in the console. For that it sends one request per game start to the public GitHub API (the
   "latest release" of this repository). Nothing about you, your game or your mods is sent.
   The message asks whether the plugin may update itself. **Nothing is downloaded unless you press "Update
   now".** If you do, it downloads the release zip from this repository's release page, checks it (only files
   inside the plugin's own folder, only the kinds of file the plugin ships, the version you were told about),
   keeps a copy of every file it replaces in
   `%LocalAppData%\Daedalic Entertainment GmbH\Barotrauma\PlayNice\update_backup`, and replaces its own files.
   Your `Rules/settings.xml` is never replaced. The new version runs after you restart the game, and on that
   start **the game itself asks you once to approve the new code**; the plugin does not and cannot skip that.
   "Skip this version" silences the message until the next release. In `Rules/settings.xml`,
   `selfupdate="false"` turns the message back into a plain link to the release page and
   `checkforupdates="false"` switches the check off completely.
6. **Temporary bridges for other code mods.** When a game update breaks a single lookup in somebody else's
   code mod, the plugin can hand that mod the piece of the *game* it no longer finds, so the mod's own rule
   runs again exactly as its author wrote it. Nothing of the other mod is copied, replaced or changed. Each
   bridge is listed in `Rules/mod_bridges.xml` with the versions of the mod it was made for; **with any other
   version the bridge does nothing**, so it is off the moment the author updates the mod. Delete its line to
   switch it off yourself. One bridge exists today:
   - *Advanced AI - Smarter Bots* 3.5.6 on game 1.15.38: the game's `HumanAIController.IsFriendly` got a fifth
     parameter, the mod asks for the method with four and leaves its "allied characters are friendly" rule
     off (`... the C# rule did not install`). With the bridge the mod's own log says `Allied IsFriendly runs in
     C#.` again. This is a stopgap until the mod is updated, not a fork of it and not affiliated with it.
7. **LuaCs crash on game 1.15.40.0 (temporary, until LuaCs is updated).** Game 1.15.40.0 added an optional
   parameter to the end of `Character.Create`. LuaCsForBarotrauma 1.0.124 still asks for the method with its old
   ten parameters, finds nothing, and the game crashes on the main menu. When a mod's patch asks for a game method
   that only *gained optional parameters at its end*, the plugin answers with the current method, so the mod's own
   patch attaches as its author wrote it. It steps in only where the patch would fail anyway, only for methods of
   the game, and only if there is exactly one match. No file or method of LuaCs is touched, and once LuaCs asks for
   the right method this has nothing left to do. The console (F3) shows `[Play Nice] a mod asked for
   Character.Create with 10 parameters; the game now has 11 ...` while it is in use.
8. **The crew ignoring your "ignore" order.** The game looks at the mark only while a bot *chooses* what to fetch.
   Mark an item or its cabinet when the bot is already on the way, and it takes the item anyway. When water comes
   in, the whole crew choose their diving suits within a second, so the mark always came too late. The plugin looks
   at the mark again on every step of the way: the bot gives the item up and looks for another one. What a bot
   already wears or carries is left alone, and the mark of a cabinet does not cover an item lying on the floor.

## Requirements

- Barotrauma **1.15.40.0** or a later 1.15 build, **Windows**.
- No other mod is required (it uses the game's built-in plugin system, not LuaCs).

## Install

1. Download the `.zip` file listed under **Assets** in the
   [latest release](https://github.com/KadirKara37/play-nice-everybody-runtime/releases/latest).
2. Extract it into the game's `LocalMods` folder, so that you end up with
   `...\Steam\steamapps\common\Barotrauma\LocalMods\Play Nice Everybody - Runtime\filelist.xml`.
3. Start the game, open **Mods**, enable **Play Nice Everybody - Runtime** and drag it to the **bottom** of the
   list. The game loads mods from the bottom up, and the plugin has to be running before the other mods are read.
4. The game asks once to confirm that the mod contains code. Confirm it. (It asks again after every update of
   the plugin.)

You do this once. Later versions are offered at the main menu and installed for you when you agree (fix 5).

To check that it works: press F3 on the main menu. With broken mods installed you see a green
`[Play Nice] repaired N sprite references ...` line and no red `Could not find the sprite` lines.

### Multiplayer

The game never downloads mods that contain code from a server, so **every player installs it themselves**
with the steps above. A player without it can still join and play; they only keep their own sprite errors and
the map scrolling bug.

The plugin has a small server half that only carries fixes 6, 7 and 8, because the crew's AI runs on the server
and the server loads LuaCs as well. A server started from the game uses the host's mod list, so **only the host needs it**,
and it is in the same folder: nothing extra to install.

## Uninstall

Disable it in the Mods menu and delete the folder. Outside its own folder it only writes its report files and
update backups to `%LocalAppData%\Daedalic Entertainment GmbH\Barotrauma\PlayNice`; delete that folder too if
you like.

## Build from source

```powershell
dotnet build "Source\PlayNiceRuntime.csproj" -c Release "-p:GameDir=C:\Program Files (x86)\Steam\steamapps\common\Barotrauma"
```

```powershell
dotnet build "SourceServer\PlayNiceRuntimeServer.csproj" -c Release "-p:GameDir=C:\Program Files (x86)\Steam\steamapps\common\Barotrauma"
```

Copy the resulting `PlayNiceRuntime.dll` to `Windows\Client\` and `PlayNiceRuntimeServer.dll` to
`Windows\Server\`. The projects reference the game's own assemblies from `GameDir`; no game files are part of
this repository.

## How it works

A few [Harmony](https://github.com/pardeike/Harmony) patches through the game's plugin API:

- a prefix on `Map.ClampDrawOffset` (`Source/RuntimePlugin.cs`),
- a postfix on `Sprite.ParseTexturePath` that swaps the path when the file does not exist
  (`Source/TextureRepair.cs`),
- a prefix on `TextureLoader.FromStream` that turns compression off for sizes that cannot be compressed, and
  a prefix on the console's `AddWarning` / `NewMessage` that drops the notices listed in
  `Rules/quiet_notices.xml` (`Source/EngineNotices.cs`),
- a postfix on `MainMenuScreen.Update` that shows the update message (`Source/UpdateCheck.cs`). The
  installer behind its "Update now" button is plain file code in `Source/SelfUpdate.cs`: a loaded DLL cannot
  be overwritten on Windows, so the old one is renamed to `*.old`, the new one takes its name, and the
  leftover is deleted at the next start.

The temporary bridges patch nothing: when another mod's code is loaded, `Shared/ModBridges.cs` looks up a game
method by reflection and stores it in the field where that mod keeps the result of its own lookup. Fix 7
(`Shared/PatchTargets.cs`) is a postfix on Harmony's own lookup of a patch target, `PatchTools.GetOriginalMethod`,
and changes its answer only when that answer was "not found". Fix 8 (`Shared/ObeyIgnore.cs`) is a prefix on
`AIObjectiveGetItem.Act` and `AIObjectiveGoTo.Act`.

Nothing else in the game is touched. If a game update renames these methods the plugin prints a warning and
skips that fix instead of breaking the game.

## Credits

Part of the *Play Nice Everybody* compatibility project, made for the Steam Workshop collection
[TGH - Barotrauma Pack](https://steamcommunity.com/sharedfiles/filedetails/?id=3852301619). Built with the
assistance of AI. Barotrauma is a game by FakeFish and Undertow Games; this is an unofficial mod.

## License

[MIT](LICENSE)

---

## Türkçe

**Barotrauma 1.15** için küçük bir eklenti. XML uyumluluk yaması Steam Atölyesi'nde: [Play Nice Everybody](https://steamcommunity.com/sharedfiles/filedetails/?id=3852309628). XML modlarıyla düzeltilemeyen iki şeyi düzeltir; içinde
başka modların içeriği yoktur ve mod listene bağlı değildir.

### Ne düzeltir?

1. **Mücadele haritası kaydırma.** Oyunun 1.15 sürümü harita görünümünü yanlış eksenle sınırlıyor. Haritayı
   büyüten modlarla (DynamicEuropa, büyük harita yamaları) haritanın bir kısmına ulaşılamıyor, konum
   seçilemiyor. Eklenti doğru sınırı geri getirir.
2. **Eski modların eksik görselleri.** Eski modlar, oyun güncellemesiyle taşınmış ya da silinmiş görsellere
   işaret ediyor; oyun her biri için `Could not find the sprite` hatası yazıyor. Eklenti yükleme anında yolu var
   olan en uygun dosyaya çevirir, hata hiç oluşmaz. Ne onarıldığı
   `%LocalAppData%\Daedalic Entertainment GmbH\Barotrauma\PlayNice\texture_repairs.txt` dosyasına yazılır.

3. **Boyutu 4'ün katı olmayan görseller.** Oyun bunları sıkıştıramıyor, uyarı yazıp sıkıştırmadan yüklüyor.
   Eklenti boyutu önceden okuyup doğrudan sıkıştırmasız yükletir: sonuç aynı, uyarı yok.
4. **Sorun olmayan motor bildirimleri.** Oyunun kendi otomatik dönüşümünün çalıştığını söyleyen ya da her
   açılışta her mod için tekrarlanan birkaç satır (eski karakol modülündeki süsün eşyaya çevrilmesi, çevirisi
   olmayan modun İngilizce metne düşmesi vb.) `Rules/quiet_notices.xml` içinde nedenleriyle listelidir. Eklenti
   bunları yazdırmaz, `quiet_notices.txt` içinde sayar. Başka hiçbir şey süzülmez; dosyadan bir satırı silersen
   o bildirim geri gelir.
5. **Kendini günceller, ama yalnızca sen evet dersen.** Eklentiyi Steam güncellemez, sunucudan da inmez; bu
   yüzden yeni sürüm çıktığında eklenti kendisi haber verir: ana menüde bir mesaj ve konsolda tek satır. Bunun
   için oyun her açıldığında GitHub'ın herkese açık API'sine tek bir istek gönderir (bu deponun "son sürümü").
   Sen, oyunun ya da modların hakkında hiçbir şey gönderilmez.
   Mesaj, eklentinin kendini güncelleyip güncellemeyeceğini sorar. **"Şimdi güncelle"ye basmadıkça hiçbir şey
   inmez.** Basarsan zip'i bu deponun yayın sayfasından indirir, denetler (yalnızca eklentinin kendi klasörüne
   ait dosyalar, yalnızca eklentinin taşıdığı dosya türleri, sana söylenen sürüm), değiştireceği her dosyanın
   eski halini `%LocalAppData%\Daedalic Entertainment GmbH\Barotrauma\PlayNice\update_backup` içine yedekler ve
   kendi dosyalarını değiştirir. `Rules/settings.xml` senindir, hiç değiştirilmez. Yeni sürüm oyunu yeniden
   başlatınca çalışır; o açılışta **oyunun kendisi yeni kod için bir kez onay ister**, eklenti bunu atlamaz,
   atlayamaz. "Bu sürümü atla" mesajı bir sonraki sürüme kadar susturur. `Rules/settings.xml` içinde
   `selfupdate="false"` mesajı yeniden yalnızca indirme sayfası bağlantısına çevirir, `checkforupdates="false"`
   denetimi tamamen kapatır.
6. **Başka kod modları için geçici köprüler.** Bir oyun güncellemesi başkasının kod modundaki tek bir aramayı
   bozduğunda eklenti o moda, artık bulamadığı *oyun* parçasını gösterir; modun kendi kuralı yazarının yazdığı
   haliyle yeniden çalışır. Öteki moddan hiçbir şey kopyalanmaz, değiştirilmez. Her köprü, hangi mod sürümleri
   için yapıldığıyla birlikte `Rules/mod_bridges.xml` içinde yazar; **başka bir sürümde köprü hiçbir şey
   yapmaz**, yani yazar modu güncellediği anda kapanır. Satırı silersen kendin kapatırsın. Bugün tek köprü var:
   - *Advanced AI - Smarter Bots* 3.5.6, oyun 1.15.38: oyunun `HumanAIController.IsFriendly` yöntemine beşinci
     bir parametre eklendi; mod yöntemi dört parametreyle arıyor ve "müttefikler dost sayılır" kuralını kapalı
     bırakıyor (`... the C# rule did not install`). Köprüyle modun kendi günlüğü yine `Allied IsFriendly runs
     in C#.` yazar. Mod güncellenene kadar geçici bir çözümdür; modun bir kopyası değildir, yazarıyla bağı yoktur.
7. **Oyun 1.15.40.0'daki LuaCs çökmesi (geçici, LuaCs güncellenene kadar).** Oyun 1.15.40.0, `Character.Create`
   yönteminin sonuna isteğe bağlı bir parametre ekledi. LuaCsForBarotrauma 1.0.124 yöntemi hâlâ eski on
   parametresiyle arıyor, bulamıyor ve oyun ana menüde çöküyor. Bir modun yaması, oyunun yalnızca *sonuna isteğe
   bağlı parametre eklenmiş* bir yöntemini ararsa eklenti ona yöntemin bugünkü halini gösterir; modun kendi yaması
   yazarının yazdığı gibi bağlanır. Yalnızca yama zaten başarısız olacakken, yalnızca oyunun kendi yöntemleri için
   ve tek bir eşleşme varsa devreye girer. LuaCs'in hiçbir dosyasına ya da yöntemine dokunulmaz; LuaCs doğru
   yöntemi istemeye başladığında bu düzeltmeye iş kalmaz. Çalışırken konsolda (F3) `[Play Nice] a mod asked for
   Character.Create with 10 parameters; the game now has 11 ...` satırı görünür.
8. **"Görmezden gel" emrini dinlemeyen mürettebat.** Oyun bu işarete yalnızca bot alacağı eşyayı *seçerken* bakar.
   Eşyayı ya da dolabını bot yola çıktıktan sonra işaretlersen yine de alır. Su basınca bütün mürettebat bir saniyede
   dalış giysisi seçtiği için işaret hep geç kalırdı. Eklenti işarete yolun her adımında yeniden bakar: bot vazgeçer ve
   başka bir tane arar. Botun giydiği ya da taşıdığı eşyaya dokunulmaz; dolabın işareti yerde duran eşyayı kapsamaz.

### Kurulum

1. [Son sürümden](https://github.com/KadirKara37/play-nice-everybody-runtime/releases/latest)
   **Assets** altındaki `.zip` dosyasını indir.
2. Oyunun `LocalMods` klasörüne aç; sonuç şöyle olmalı:
   `...\Steam\steamapps\common\Barotrauma\LocalMods\Play Nice Everybody - Runtime\filelist.xml`.
3. Oyunu aç, **Modlar** menüsünden **Play Nice Everybody - Runtime**'ı etkinleştir ve listenin **en altına**
   sürükle. Oyun modları alttan yukarı yükler; eklentinin diğer modlardan önce çalışması gerekir.
4. Oyun bir kez "bu mod kod içeriyor" onayı ister; onayla. (Eklenti her güncellendiğinde tekrar sorar.)

Bunu bir kez yaparsın. Sonraki sürümler ana menüde sorulur ve sen onaylayınca kendiliğinden kurulur (5. madde).

Çalıştığını görmek için ana menüde F3'e bas: yeşil `[Play Nice] repaired N sprite references ...` satırı görünür,
kırmızı `Could not find the sprite` satırları olmaz.

### Çok oyunculu

Oyun kod içeren modları sunucudan indirmez; bu yüzden **her oyuncu kendisi kurar**. Eklentinin yalnızca 6., 7.
ve 8. maddeyi taşıyan küçük bir sunucu yarısı vardır (mürettebatın yapay zekâsı sunucuda çalışır, LuaCs sunucuda da yüklenir); oyundan açılan
sunucu ev sahibinin mod listesini kullandığı için **bu yarı yalnızca sunucuyu açana lazımdır** ve aynı klasördedir. Kurmayan oyuncu da sunucuya girip oynayabilir; sadece kendi konsolunda sprite hataları ve harita
kaydırma sorunu kalır.

### Kaldırma

Modlar menüsünden kapat ve klasörü sil.
