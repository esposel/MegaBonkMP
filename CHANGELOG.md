# Changelog

Everyone in a lobby needs the same version. v1.01 was never published. The build after v1.00 was numbered v1.02.

## v1.09

- Test Player [BOT] no longer walks through walls, rocks or steep slopes. It slides along them and only picks stops it can walk to in a straight line.
- Test Player [BOT] no longer turns red when the host takes damage. It flashes red only when enemies hit it.
- Test Player [BOT] fights with its character's starting weapon. The monkey throws bananas at the nearest enemy within 16 m, hitting every enemy along the way out and back.
- Test Player [BOT] is now a protocol guest. It joins through Selected, StageReady and Resume, and follows Advance between stages. Its position, hits, reward screen, death and Retired packets cross a local Steam socket pair into the handler real guests reach. Everything the host sends it, including chest manifests, money and pickup drops, enemies and the clock, comes back over the same pair. The log lists the packet counts every 30 seconds.
- Test Player [BOT] appears as a regular remote player. Enemies target it, its health comes from its poses, the host can spectate it, and it counts in the player total. Like a real player, it stays down for the rest of the run when it dies.
- Test Player [BOT] roams the map on its own and walks up to chests, instead of staying on a leash around the host and teleporting back.
- A dead player's game keeps running. The death slow motion no longer freezes the stage, which the host simulates for everyone, so enemies and teammates keep moving while you spectate.
- Enemies chasing a teammate who leaves, or a bot that is removed, go back to the local player instead of chasing a deleted marker. This ends the endless EnemyMovementRb errors in the log.
- Test Player [BOT]'s model no longer runs the game's own player scripts, so it no longer reacts to the host's damage, status effects or death.
- A lost connection no longer ends a run. If Steam drops or the lobby is lost mid-stage, the host keeps playing the same stage solo instead of being sent to the menu.
- When a guest stops hearing from the host for 5 seconds, its game pauses and it tries to rejoin. If the host left the lobby, Steam's new lobby owner takes over the run when it is in the stage. It adopts its mirrored enemies, republishes its chests, and the other guests follow it. If no one takes over within 45 seconds, each guest keeps playing solo with its enemies turned into ordinary local ones.
- A banner reports a lost connection, a player who disconnects or leaves the run, a paused wait for the host, a reconnection and a new host.
- A host whose Steam connection dropped leaves the old lobby once Steam is back, so a guest can take it over. Players can join a lobby whose host changed.

## v1.08

- Test Player [BOT] stays in the stage. Reading the animation parameter list no longer removes it.
- Test Player [BOT] walks and turns smoothly, plays its run and idle animations, and pauses between stops near the host.
- Enemies chase whoever is nearest, including Test Player [BOT]. Enemies touching the bot lower its health. At zero it gets back up next to the host.
- Other players' markers turn smoothly instead of snapping to each new direction.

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
