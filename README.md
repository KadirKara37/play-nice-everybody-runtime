# Play Nice Everybody - Runtime

A small client-side plugin for **Barotrauma 1.15** that fixes the things no XML mod can fix.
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
5. **Update notice.** A plugin is not updated by Steam and is never downloaded from a server, so the plugin
   tells you itself when a newer release exists: a message at the main menu with a button that opens the
   release page, and one line in the console. For that it sends one request per game start to the public
   GitHub API (the "latest release" of this repository). Nothing about you, your game or your mods is sent,
   and nothing is downloaded or installed for you. "Skip this version" silences the message until the next
   release; `checkforupdates="false"` in `Rules/settings.xml` switches the check off completely.

## Requirements

- Barotrauma **1.15.34.1** ("DLC Companion Update") or a later 1.15 build, **Windows**.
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

To check that it works: press F3 on the main menu. With broken mods installed you see a green
`[Play Nice] repaired N sprite references ...` line and no red `Could not find the sprite` lines.

### Multiplayer

The plugin is client-side only. The game never downloads mods that contain code from a server, so **every
player installs it themselves** with the steps above. A player without it can still join and play; they only
keep their own sprite errors and the map scrolling bug.

## Uninstall

Disable it in the Mods menu and delete the folder. It changes nothing on disk except the report file above.

## Build from source

```powershell
dotnet build "Source\PlayNiceRuntime.csproj" -c Release "-p:GameDir=C:\Program Files (x86)\Steam\steamapps\common\Barotrauma"
```

Copy the resulting `PlayNiceRuntime.dll` to `Windows\Client\`. The project references the game's own assemblies
from `GameDir`; no game files are part of this repository.

## How it works

A few [Harmony](https://github.com/pardeike/Harmony) patches through the game's plugin API:

- a prefix on `Map.ClampDrawOffset` (`Source/RuntimePlugin.cs`),
- a postfix on `Sprite.ParseTexturePath` that swaps the path when the file does not exist
  (`Source/TextureRepair.cs`),
- a prefix on `TextureLoader.FromStream` that turns compression off for sizes that cannot be compressed, and
  a prefix on the console's `AddWarning` / `NewMessage` that drops the notices listed in
  `Rules/quiet_notices.xml` (`Source/EngineNotices.cs`).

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

**Barotrauma 1.15** için küçük bir istemci eklentisi. XML uyumluluk yaması Steam Atölyesi'nde: [Play Nice Everybody](https://steamcommunity.com/sharedfiles/filedetails/?id=3852309628). XML modlarıyla düzeltilemeyen iki şeyi düzeltir; içinde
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
5. **Yeni sürüm bildirimi.** Eklentiyi Steam güncellemez, sunucudan da inmez; bu yüzden yeni sürüm çıktığında
   eklenti kendisi haber verir: ana menüde, indirme sayfasını açan düğmesi olan bir mesaj ve konsolda tek satır.
   Bunun için oyun her açıldığında GitHub'ın herkese açık API'sine tek bir istek gönderir (bu deponun "son
   sürümü"). Sen, oyunun ya da modların hakkında hiçbir şey gönderilmez; hiçbir şey kendiliğinden indirilmez
   ya da kurulmaz. "Bu sürümü atla" mesajı bir sonraki sürüme kadar susturur; `Rules/settings.xml` içinde
   `checkforupdates="false"` denetimi tamamen kapatır.

### Kurulum

1. [Son sürümden](https://github.com/KadirKara37/play-nice-everybody-runtime/releases/latest)
   **Assets** altındaki `.zip` dosyasını indir.
2. Oyunun `LocalMods` klasörüne aç; sonuç şöyle olmalı:
   `...\Steam\steamapps\common\Barotrauma\LocalMods\Play Nice Everybody - Runtime\filelist.xml`.
3. Oyunu aç, **Modlar** menüsünden **Play Nice Everybody - Runtime**'ı etkinleştir ve listenin **en altına**
   sürükle. Oyun modları alttan yukarı yükler; eklentinin diğer modlardan önce çalışması gerekir.
4. Oyun bir kez "bu mod kod içeriyor" onayı ister; onayla. (Eklenti her güncellendiğinde tekrar sorar.)

Çalıştığını görmek için ana menüde F3'e bas: yeşil `[Play Nice] repaired N sprite references ...` satırı görünür,
kırmızı `Could not find the sprite` satırları olmaz.

### Çok oyunculu

Eklenti yalnızca istemci tarafındadır. Oyun kod içeren modları sunucudan indirmez; bu yüzden **her oyuncu
kendisi kurar**. Kurmayan oyuncu da sunucuya girip oynayabilir; sadece kendi konsolunda sprite hataları ve harita
kaydırma sorunu kalır.

### Kaldırma

Modlar menüsünden kapat ve klasörü sil.
