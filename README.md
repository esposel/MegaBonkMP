# MegaBonk MP

**Experimental Steam co-op for 2–4 players.**  
Feito no Brasil — by **HidDeN**

[![Version](https://img.shields.io/badge/version-v1.00-C9A227)](https://github.com/esposel/MegaBonkMP/releases/tag/v1.00)
[![Players](https://img.shields.io/badge/players-2--4-2F6F4E)](https://github.com/esposel/MegaBonkMP)
[![Platform](https://img.shields.io/badge/Windows-x64-4C566A)](https://github.com/esposel/MegaBonkMP)
[![BepInEx](https://img.shields.io/badge/BepInEx-6%20IL2CPP-E67E22)](https://github.com/esposel/MegaBonkMP)

Create a private lobby, invite friends through the Steam Overlay, and play the same run together. Loot, XP, and coins stay with each player.

<p align="center">
  <img src="docs/images/menu-home.png" width="420" alt="Multiplayer menu">
  <img src="docs/images/menu-room.png" width="420" alt="Private lobby">
</p>

> Unofficial and experimental. Play between separate PCs has not been fully tested. Back up your saves before installing. This is a fan-made mod, not an official MegaBonk release.

## Features

- Private Steam lobbies for **2–4 players**, including the host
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
| Mod | MegaBonk MP **v1.00** |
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

4. Start MegaBonk through Steam. **MULTIPLAYER** appears at the top right. Press **F6** to hide or show it, and confirm that everyone is on **v1.00**.

To remove the mod, close the game and delete `BepInEx\plugins\MegaBonkMP`.

## Play with friends

1. The host clicks **CREATE LOBBY**, then **INVITE**, and chooses friends in the Steam Overlay.
2. Friends accept the invite. They should not create another lobby.
3. Everyone, including the host, clicks **READY**.
4. The host clicks **START**. The lobby then closes to new players.
5. Everyone uses the game's **Play** button, picks a character, and confirms a normal map without a challenge. The host's map and tier are used.

Press **F6** and choose **LEAVE LOBBY** to leave during a run. If the host leaves, the session ends for everyone. Fully exit and relaunch the game before playing solo.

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
