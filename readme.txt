MegaBonk MP v1.09 | Experimental Steam co-op for 2-4 players
Mod by HidDeN

Thank you for trying MegaBonk MP! I hope you and your friends enjoy the
extra chaos. If you find a bug, please tell me what happened and whether
you were hosting or joining. Your feedback helps make the next run better.

BEFORE YOU PLAY

This unofficial mod is experimental. Online play between separate PCs has
not been fully tested. Back up your saves before using mods.

Each player needs:
  - MegaBonk on Steam for Windows x64, Steam build 21750826.
  - A separate Steam account, online, with the Steam Overlay enabled.
  - The same version of MegaBonk MP and BepInEx 6 Unity IL2CPP x64.

This Nexus archive contains only the plugin and this guide. It does NOT
include BepInEx. No PowerShell, dedicated server or port setup is required.

INSTALL ON EVERY PC

1. Close MegaBonk. In your Steam Library, right-click MegaBonk and select
   Manage > Browse local files. The folder containing Megabonk.exe is
   the game folder. Leave it open.

2. If BepInEx 6 Unity IL2CPP x64 build 794 is already installed, skip to
   step 3. Otherwise download the Windows x64 IL2CPP package here:
   https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip

   Extract the contents next to Megabonk.exe. The BepInEx and dotnet
   folders, winhttp.dll and doorstop_config.ini should be beside the EXE.
   Do not mix different loaders. Launch the game from Steam once and wait
   for the main menu. The first launch can take a few minutes. Close it.

3. Extract this mod's ZIP. Copy its BepInEx folder into the game folder
   from step 1, merging the folders. Replace only an older copy of this
   mod. The final path should look like this:

   ...\steamapps\common\Megabonk\BepInEx\plugins\MegaBonkMP\MegaBonkMP.dll

   If copying just the DLL, create the MegaBonkMP folder under plugins
   first. Keep only one copy of MegaBonkMP.dll. Do not put the ZIP itself
   in plugins or create a second BepInEx folder inside the first one.

4. Start MegaBonk through Steam. Look for MULTIPLAYER at the top right
   of the main menu. Press F6 to collapse or expand the panel. Check
   the version at the bottom right of the panel before joining friends.
   The mod checks farmar.online at startup. A newer build downloads
   itself and is used the next time you launch the game.

HOST AND JOIN A RUN

1. Everyone: launch the modded game and stay at the main menu.
2. Host: click CREATE. The lobby is public and appears under SERVERS.
   Click PRIVATE before CREATE for an invite-only lobby. INVITE still
   opens the Steam Overlay. The host counts toward the four-player limit.
3. Host: click START, or use Play and CONFIRM a normal map directly.
   You can start alone. READY is optional and never blocks the host.
4. Friends: accept the Steam invite or use SERVERS > JOIN, even after
   the run starts. Use the same mod version. Full games have no slots.
5. Everyone: choose your own character and CONFIRM a normal map without
   a challenge. The host's map and tier are used. Late arrivals may see
   extra loading screens while catching up to the current stage.

LOCAL PLAYER TEST

Host: press F7 or use Esc > ADD BOT in the lobby or during a run.
Test Player [BOT] is a protocol guest. It joins like a guest (Selected,
StageReady, Resume) and sends a guest's packets (position, hits, reward
screen, death, leaving) through a local Steam socket pair into the same
handler real guests reach. It uses your character model and starting
weapon, and enemies chase it. Every 30 s the log lists the packets sent
and received. Press F7 again to remove it. Only the host sees it. It does
not collect loot or occupy a Steam slot. It tests the host's side only,
not a guest's game, a remote PC or an actual Steam invite.

DURING A RUN

  - Each player can open the same chest once, paying their own price
    and rolling their own reward. Collect your own XP and coins.
  - The world keeps moving during chest and level-up choices. You stop
    attacking and receive up to 15 seconds of protection while choosing.
  - If you die while a teammate is alive, you watch their camera.
    Use the Left and Right arrow keys to switch players. The host can
    still press Esc to manage the lobby. The team follows the survivors
    through portals. The run ends when everyone is down.
  - Press F6 and click LEAVE LOBBY during a run, or click LEAVE in the
    lobby. If the host leaves, the session ends for everyone.
  - The host can press Esc and choose KICK or BAN. A kicked player can
    join again. A ban lasts until that lobby closes.
  - After a team run, everyone returns to the lobby after 12 seconds.
    Click LOBBY to return sooner and keep your group.
    The host can click START or confirm a new map. Use LEAVE to close
    the lobby and create or join another one without restarting.
  - Co-op does not save official progress, achievements or leaderboard
    scores. Relaunch only to play solo outside a lobby.

TROUBLESHOOTING AND REMOVAL

No panel? Check the DLL path, the game build and BepInEx\LogOutput.log.
No invite? Check that Shift+Tab opens the Steam Overlay on both PCs and
that everyone has the same versions. Restart the game and invite again.
If reporting a problem, remove personal information from any logs first.

To uninstall, close the game and remove BepInEx\plugins\MegaBonkMP.
Leave BepInEx in place if other mods depend on it.

Feito no Brasil - by HidDeN
Thanks to the BepInEx, Il2CppInterop and HarmonyX contributors.
This is a fan-made mod, not an official MegaBonk release.
