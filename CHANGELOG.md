# Changelog

Changes since v1.00. Everyone in a lobby needs the same version.

## v1.07

### Play again without restarting

- Dying no longer closes the lobby or blocks the next run.
- **LOBBY** returns to the same group immediately. After a team run, everyone returns automatically after 12 seconds.
- The host can start again with **START** or by confirming a new map.
- **LEAVE** closes the lobby, so another public or private game can be created in the same session.
- Restart the game only to play solo outside a lobby. Co-op still does not write official progress, achievements, or leaderboard scores.
- A player who leaves during a run is removed from that run. Messages from a finished run cannot end the next one.

### Spectating

- A player who dies while a teammate is alive watches that teammate's camera, including its angle and zoom.
- **Left** and **Right** switch between living teammates.
- The host remains the host and can still press **Esc** to invite, kick, or ban.
- Survivors carry the team through portals. The run ends when everyone is down.

### Local test player

- Press **F7**, or use **Esc > ADD BOT**, to add Test Player [BOT].
- The bot uses the host's character model and walks around the stage on its own.
- It is visible only to the host. It does not fight, collect loot, or use one of the four Steam slots.

### Public games

- A new lobby is public. Choose **PRIVATE** before **CREATE** for an invite-only lobby.
- Public games appear in the in-game **SERVERS** list and at farmar.online/megabonk.
- The list can be sorted by latency and filtered by player count. **JOIN** opens the Steam lobby.
- The host can start alone. **READY** is optional and never blocks the start.
- Friends can join after the run has started, until the lobby is full.
- The host can also start directly from the map confirmation screen.

### Updates and hosting

- On startup the mod checks farmar.online. A newer build downloads itself and loads the next time the game starts.
- The host can kick or ban players from the **Esc** menu. A kick allows the player to join again. A ban lasts until that lobby closes.
- The version shown by the mod matches the installed build.
