namespace MegaBonkMP;

internal static partial class Coop
{
    // A local connection, not a Steam user. Never insert the guest into
    // Room.Members, the public count or the run's combat/loot state.
    internal const string BotName = "Test Player [BOT]";
    static SteamLoopback.Pair? botPair;
    static ulong botLobby;
    internal static bool BotOnline => botPair != null;
    internal static bool CanAddBot => Room != null && Room.IsHost && !ending && Room.Occupied < 4;
    internal static string BotError { get; private set; } = "";

    internal static void TickBot(bool toggle = false)
    {
        if (!toggle && !BotOnline) return;
        try
        {
            if (BotOnline && (toggle || !CanAddBot || Room.LobbyId != botLobby))
            {
                StopBot();
                return;
            }
            if (!BotOnline)
            {
                if (!CanAddBot) return;
                BotError = "";
                botPair = new SteamLoopback.Pair();
                botLobby = Room.LobbyId;
                Log("Test Player [BOT] online (local Steam loopback).");
            }
            if (InStage) UpdateBotAvatar(botPair!);
        }
        catch (Exception ex)
        {
            StopBot();
            BotError = "Bot unavailable. Check the log.";
            Log("Local bot stopped: " + ex.Message);
        }
    }

    internal static void StopBot()
    {
        var pair = botPair;
        botPair = null;
        botLobby = 0;
        BotError = "";
        if (pair == null) return;
        ClearBotAvatar();
        try { pair.Dispose(); }
        catch (Exception ex) { Log("Local bot cleanup: " + ex.Message); }
        Log("Test Player [BOT] offline.");
    }
}
