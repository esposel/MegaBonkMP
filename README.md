# MegaBonk MP

**Experimental Steam co-op for 2–4 players.**  
Feito no Brasil — by **HidDeN**

[![Version](https://img.shields.io/badge/version-v1.07-C9A227)](https://github.com/esposel/MegaBonkMP/releases)
[![Players](https://img.shields.io/badge/players-2--4-2F6F4E)](https://github.com/esposel/MegaBonkMP)
[![Platform](https://img.shields.io/badge/Windows-x64-4C566A)](https://github.com/esposel/MegaBonkMP)
[![BepInEx](https://img.shields.io/badge/BepInEx-6%20IL2CPP-E67E22)](https://github.com/esposel/MegaBonkMP)

Start a public run or invite friends to a private lobby through the Steam Overlay. Loot, XP, and coins stay with each player.

<p align="center">
  <img src="docs/images/menu-home.png" width="420" alt="Multiplayer menu">
  <img src="docs/images/menu-room.png" width="420" alt="Private lobby">
</p>

> Unofficial and experimental. Play between separate PCs has not been fully tested. Back up your saves before installing. This is a fan-made mod, not an official MegaBonk release.

## Features

- Public and private Steam lobbies for up to **4 players**, including the host
- Invites through the **Steam Overlay**, with no dedicated server or port setup
- **Personal loot:** every player can open the same chest once, pay their own price, and roll their own reward
- Personal XP and coins
- The world keeps moving during a reward choice. That player stops attacking and gets up to **15 seconds** of protection
- Co-op does not save official progress, achievements, or leaderboard scores

## Requirements

Every player needs the same setup:

| | |
|---|---|
| Game | MegaBonk on Steam, Windows x64, build **21750826** |
| Account | A separate Steam account, online, with the Steam Overlay enabled |
| Mod | MegaBonk MP **v1.07** |
| Loader | [BepInEx 6 Unity IL2CPP x64, build 794](https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip) |

BepInEx is not included in the mod download.

## Install

Do this on every PC.

1. Close MegaBonk. In Steam, right-click the game and choose **Manage → Browse local files**.
2. If BepInEx 6 IL2CPP x64 build 794 is missing, download the package above and extract it next to `Megabonk.exe`. Launch the game once from Steam, wait for the main menu, then close it.
3. Download the mod and copy its `BepInEx` folder into the game folder. The plugin must end up here:

   ```text
   steamapps\common\Megabonk\BepInEx\plugins\MegaBonkMP\MegaBonkMP.dll
   ```

4. Start MegaBonk through Steam. **MULTIPLAYER** appears at the top right. Press **F6** to hide or show it, and confirm that everyone is on **v1.07**. On startup the mod checks farmar.online. A newer build downloads itself and loads the next time you launch the game.

To remove the mod, close the game and delete `BepInEx\plugins\MegaBonkMP`.

## Play with friends

1. The host clicks **CREATE**. The lobby is public and listed under **SERVERS**. Click **PRIVATE** before creating for an invite-only lobby. **INVITE** still opens the Steam Overlay.
2. The host clicks **START** or confirms a normal map directly. **READY** is optional. The host can start alone.
3. Friends accept the invite or use **SERVERS → JOIN**, even during a run, until the lobby is full.
4. Everyone uses **Play**, picks a character, and confirms a normal map without a challenge. The host's map and tier are used. Late arrivals may see extra loading screens while catching up to the current stage.

If you die while a teammate is still alive, you watch their camera. Use **←** and **→** to switch players. The host keeps the lobby and can still press **Esc** to manage it. The run ends when everyone is down.

After a team run, everyone returns to the lobby after 12 seconds. Choose **LOBBY** to return sooner and keep the same group. The host can start again by confirming a map or clicking **START**.

Press **F6** and choose **LEAVE** to leave the lobby. If the host leaves, the session ends for everyone. Create or join another lobby immediately. Relaunch only to play solo outside a lobby.

## Build

The game must already have generated the BepInEx interop assemblies.

```powershell
dotnet test tests/MegaBonkMP.Tests -c Release
dotnet build src/MegaBonkMP -c Release -p:GameDir="C:\Path\To\Megabonk"
```

`scripts/Pack.ps1 -Nexus` creates a ZIP with only the plugin and `readme.txt`.

## Credits

**Feito no Brasil - by HidDeN**

Thanks to the BepInEx, Il2CppInterop, and HarmonyX contributors.
