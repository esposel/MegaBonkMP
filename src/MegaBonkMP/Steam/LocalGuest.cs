using UnityEngine;

namespace MegaBonkMP;

// Test Player [BOT] is a protocol guest. It is not a Steam user and never takes a
// lobby slot, but every packet it sends goes through a local Steam socket pair
// into Receive, the handler real guests reach. Everything the host sends it
// (Broadcast, SendGuest, Resume, manifests, enemies) crosses the same pair back.
// Only the host's process runs it, so it covers the host side of the protocol.
internal static partial class Coop
{
    internal const string BotName = "Test Player [BOT]";
    // Not a valid SteamID: no universe or account type bits.
    internal const ulong BotPeer = 0x0000_0B07_0B07_0B07;
    const int BotInboxLimit = 4096;
    static SteamLoopback.Pair? botPair;
    static ulong botLobby;
    static readonly Queue<byte[]> botInbox = new();
    static readonly Dictionary<byte, int> botSent = new(), botReceived = new();
    static string? botFault;
    static uint botRound, botSerial;
    static int botStage;
    static bool botJoined;
    static float botNextRequest, botNextReport, botChoiceAt, botChoiceEnd;
    internal static bool BotOnline => botPair != null;
    internal static bool CanAddBot => Room != null && Room.IsHost && !ending && Room.Occupied < 4;
    internal static string BotError { get; private set; } = "";

    // Membership as the host sees it: Steam lobby members plus the protocol bot.
    static bool IsMember(ulong id) => id == BotPeer ? BotOnline && IsHost : Room.Members.Contains(id);
    static bool IsLinked(ulong id) => id == BotPeer ? BotOnline && IsHost : Room.Linked(id);
    static IEnumerable<ulong> Everyone => BotOnline && IsHost ? Room.Members.Append(BotPeer) : Room.Members;
    internal static string NameOf(ulong id) => id == BotPeer ? BotName : Room.Name(id);

    static bool SendTo(ulong id, byte[] bytes, bool reliable) =>
        id == BotPeer ? BotDeliver(bytes, reliable) : Room.Send(id, bytes, reliable);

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
                ResetBotSession();
                Log("Test Player [BOT] online (protocol guest over a local Steam socket pair).");
            }
            if (botFault != null) throw new IOException(botFault);
            TickBotProtocol();
            if (botFault != null) throw new IOException(botFault);
        }
        catch (Exception ex)
        {
            StopBot();
            BotError = "Bot unavailable. Check the log.";
            Log("Local bot stopped: " + ex.Message);
        }
    }

    // The guest's half of the session: join through Selected/StageReady, follow
    // Advance, then play while admitted.
    static void TickBotProtocol()
    {
        if (botRound != round)
        {
            botRound = round;
            ResetBotSession();
        }
        ReadBotInbox();
        if (!Active || ending || Stage == 0) return;
        float now = Time.unscaledTime;
        if (!botJoined)
        {
            // A real guest asks once a second until the host answers.
            if (!InStage || now < botNextRequest) return;
            botNextRequest = now + 1;
            if (botStage == 0) BotSend(Selected, 0, _ => { });
            else BotSend(StageReady, botStage, w => w.Write(signature));
            return;
        }
        if (!InStage) return;
        UpdateBotAvatar();
        if (now >= botNextReport)
        {
            botNextReport = now + 30;
            Log("Test Player [BOT] protocol • sent " + Tally(botSent) + " • received " + Tally(botReceived));
        }
    }

    static void ReadBotInbox()
    {
        while (botInbox.Count > 0)
        {
            var packet = botInbox.Dequeue();
            using var reader = new BinaryReader(new MemoryStream(packet, false));
            if (packet.Length < HeaderSize) throw new InvalidDataException("Short packet from host.");
            uint packetRound = reader.ReadUInt32();
            int packetStage = reader.ReadInt32();
            byte kind = reader.ReadByte();
            if (packetRound != round) continue;
            botReceived[kind] = botReceived.GetValueOrDefault(kind) + 1;
            switch (kind)
            {
                case BeginMap:
                    // The guest launches the host's map and reports stage 1.
                    reader.ReadInt32(); reader.ReadInt32();
                    if (reader.ReadInt32() <= 0) throw new InvalidDataException("Invalid first seed.");
                    botStage = 1;
                    botNextRequest = 0;
                    break;
                case Advance:
                    // Unicast while catching up, or broadcast at a portal: load the next stage.
                    reader.ReadBoolean();
                    if (reader.ReadInt32() <= 0) throw new InvalidDataException("Invalid stage seed.");
                    botStage = packetStage + 1;
                    botJoined = false;
                    botNextRequest = 0;
                    break;
                case Resume:
                    float stageTime = reader.ReadSingle(), runTime = reader.ReadSingle();
                    if (!(stageTime >= 0 && runTime >= 0)) throw new InvalidDataException("Invalid resume clock.");
                    botJoined = true;
                    botStage = packetStage;
                    botChoiceAt = Time.unscaledTime + 20 + (float)botRoute.NextDouble() * 30;
                    Log($"Test Player [BOT] joined stage {packetStage} through StageReady/Resume.");
                    break;
                case MapMismatch:
                    botFault = "Host reported a map mismatch for the bot.";
                    return;
                case Removal:
                    botFault = reader.ReadByte() == 2 ? "Banned by the host." : "Kicked by the host.";
                    return;
                case EndRun:
                case Finish:
                    botJoined = false;
                    break;
            }
        }
    }

    // Host -> bot: the real Steam send path stops here instead of at a remote PC.
    static bool BotDeliver(byte[] bytes, bool reliable)
    {
        var pair = botPair;
        if (pair == null) return false;
        try
        {
            var arrived = pair.ToPeer(bytes, reliable);
            if (botInbox.Count >= BotInboxLimit) botInbox.Dequeue();
            botInbox.Enqueue(arrived);
            return true;
        }
        catch (Exception ex)
        {
            botFault ??= "Steam socket pair failed: " + ex.Message;
            return false;
        }
    }

    // Bot -> host: encode as a guest, cross the Steam pair, then enter Receive.
    static void BotSend(byte kind, int stage, Action<BinaryWriter> write, bool reliable = true)
    {
        var pair = botPair;
        if (pair == null) return;
        var arrived = pair.ToHost(Encode(stage, kind, write), reliable);
        botSent[kind] = botSent.GetValueOrDefault(kind) + 1;
        Receive(BotPeer, arrived);
    }

    // Opens the reward screen now and then and closes it a few seconds later,
    // so the host shows "Choosing" and grants the protection window.
    static void TickBotChoice()
    {
        float now = Time.unscaledTime;
        if (botChoiceEnd > 0)
        {
            if (now < botChoiceEnd) return;
            botChoiceEnd = 0;
            botChoiceAt = now + 30 + (float)botRoute.NextDouble() * 40;
            BotSend(Choice, Stage, w => { w.Write(BotPeer); w.Write(false); });
        }
        else if (botChoiceAt > 0 && now >= botChoiceAt)
        {
            botChoiceEnd = now + 2 + (float)botRoute.NextDouble() * 4;
            BotSend(Choice, Stage, w => { w.Write(BotPeer); w.Write(true); });
        }
    }

    static string Tally(Dictionary<byte, int> counts) =>
        counts.Count == 0 ? "nothing" : string.Join(", ", counts.OrderBy(p => p.Key).Select(p => $"{PacketName(p.Key)}×{p.Value}"));

    static string PacketName(byte kind) => kind switch
    {
        Selected => "Selected", BeginMap => "BeginMap", StageReady => "StageReady", Resume => "Resume",
        Advance => "Advance", Clock => "Clock", EndRun => "EndRun", Finish => "Finish", MapMismatch => "MapMismatch",
        Position => "Position", Choice => "Choice", Death => "Death", Door => "Door", Removal => "Removal", Retired => "Retired",
        20 => "PickupSpawn", 21 => "ChestSpawn", 22 => "MoneySpawn", 23 => "ManifestEnd",
        40 => "EnemySpawn", 41 => "EnemyMove", 42 => "EnemyRemove", 43 => "Hits", 44 => "EnemySpecial",
        _ => "#" + kind
    };

    static void ResetBotSession()
    {
        botInbox.Clear();
        botSent.Clear();
        botReceived.Clear();
        botStage = 0;
        botJoined = false;
        botSerial = 0;
        botNextRequest = botChoiceAt = botChoiceEnd = 0;
        botNextReport = Time.unscaledTime + 30;
    }

    internal static void StopBot()
    {
        var pair = botPair;
        if (pair == null) return;
        // Leave the way a guest leaves: Retired, which the host broadcasts.
        try
        {
            if (Active && Room != null && IsHost && !ending && (run.Playing(BotPeer) || crossing.Contains(BotPeer)))
                BotSend(Retired, Stage, _ => { });
        }
        catch (Exception ex) { Log("Local bot retire: " + ex.Message); }
        botPair = null;
        botLobby = 0;
        botFault = null;
        BotError = "";
        run.Remove(BotPeer);
        RemovePlayer(BotPeer);
        ClearBotAvatar();
        ResetBotSession();
        try { pair.Dispose(); }
        catch (Exception ex) { Log("Local bot cleanup: " + ex.Message); }
        Log("Test Player [BOT] offline.");
    }
}
