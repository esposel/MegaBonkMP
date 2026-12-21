# Changelog

Everyone in a lobby needs the same version. v1.01 was never published. The build after v1.00 was numbered v1.02.

## v1.07

- Test Player [BOT] uses the host's character model instead of the blue marker.
- The bot walks its own route around the stage. It no longer follows the camera.
- It is still visible only to the host. It does not fight, collect loot, or use a Steam slot.

## v1.06

- A player who dies while a teammate is alive watches that teammate's camera, including its angle and zoom. No video is streamed.
- **Left** and **Right** switch between living teammates. A panel shows the watched player's name and health.
- The host remains the host and can still press **Esc** to invite, kick, or ban.
- Dead players do not move, attack, collect loot, or take damage.
- Spectators follow the survivors through portals.
- The run ends when everyone is down. After a team run, the group returns to the lobby after 12 seconds. **LOBBY** returns sooner.
- A guest who leaves during the run is removed from the spectator list.

## v1.05

- Dying no longer closes the lobby or blocks another co-op run.
- **LOBBY** keeps the same group. **START**, or confirming a new map, begins another run.
- **LEAVE** closes the lobby, so another public or private game can be created without restarting.
- A public lobby is listed again when it reopens. A private lobby stays private.
- Restart the game only to play solo outside a lobby. Co-op still does not save official progress, achievements, or leaderboard scores.

## v1.04

- Players who join during a run receive the current stage, enemies, opened chests, and timer.
- Fixed players being disconnected before the Steam connection finished.
- The host no longer waits for someone who has not chosen a character.
- Improved the public server list and the automatic update check.
- Fixed **INVITE** and **LEAVE** drawing on top of each other.
- Added Test Player [BOT]. Press **F7** or use **Esc > ADD BOT**. In this version it was a local marker near the host and did not affect the public player count.

## v1.03

- The host can start alone. **READY** is optional and never blocks the start.
- **START** and the map **CONFIRM** button both start the run. The lobby screen no longer has to be closed first.
- The lobby stays open after the run starts. Friends can join from **SERVERS** or farmar.online/megabonk while there is room.

## v1.02

- New lobbies are public. Choose **PRIVATE** before **CREATE** for an invite-only lobby.
- Added the in-game **SERVERS** list and the browser at farmar.online/megabonk.
- Games can be sorted by latency and filtered by player count. **JOIN** opens the Steam lobby.
- The host can press **Esc** to kick or ban a player. A kick allows another join. A ban lasts until that lobby closes.
- On startup the mod checks farmar.online. A newer build downloads itself and loads the next time the game starts.
- The panel shows the installed version. The old build kept showing v1.00 after an update.

## v1.01

Not released.

## v1.00

- Added experimental Steam co-op for 2–4 players, including the host.
- Added private lobbies and invites through the Steam Overlay. No dedicated server or port setup is required.
- Added personal loot, XP, and coins. Each player can open the same chest once and roll a separate reward.
- The world keeps moving while someone chooses a reward. That player stops attacking and receives up to 15 seconds of protection.
- The host's map and tier are used for the run.
- Co-op does not save official progress, achievements, or leaderboard scores.
- Added the in-game **MULTIPLAYER** panel. Press **F6** to hide or show it.
- Added the credit line: Feito no Brasil - by HidDeN.
