using UnityEngine;

namespace MegaBonkMP;

internal static class LobbyPanel
{
    const int MemberHeight = 20, LobbyBaseHeight = 120, ActionsHeight = 34, FooterHeight = 25;
    internal const int Width = 342, MaxHeight = LobbyBaseHeight + 4 * MemberHeight + ActionsHeight + FooterHeight;
    static readonly string VersionLabel = FormatVersion(new Version(Plugin.ModVersion));
    static readonly Color Ink = Rgb(0x100f0e), Metal = Rgb(0xa39b8c), Shine = Rgb(0xe4decd);
    static readonly Color Paper = Rgb(0xf8f6e8), Muted = Rgb(0xc5c7b9), Gold = Rgb(0xffdf40);
    static readonly Color Pine = Rgb(0x294b3f), Slate = Rgb(0x1c221e);
    static GUIStyle? label;
    internal static bool HostMenu { get; private set; }
    internal static void ToggleHostMenu() => HostMenu = !HostMenu;
    internal static void CloseHostMenu() => HostMenu = false;
    internal static int HostBody(int others) => 76 + Math.Max(1, Math.Min(3, others)) * 48 + 76;
    static bool servers, openGame = true;
    static int page;
    static float nextFetch;
    static bool Paint => Event.current.type == EventType.Repaint;
    static Color Rgb(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);

    static string FormatVersion(Version version) => version.Build > 0
        ? $"v{version.Major}.{version.Minor:D2}.{version.Build}"
        : $"v{version.Major}.{version.Minor:D2}";

    internal static void Draw(bool steamReady, ref bool expanded)
    {
        var previous = GUI.color;
        try
        {
            if (!expanded)
            {
                if (Button(114, 0, 228, 34, "MULTIPLAYER", true, "F6")) expanded = true;
                return;
            }

            var room = Coop.Room;
            bool lobby = steamReady && room.InLobby;
            int count = lobby ? Math.Min(4, room.Members.Count()) : 0;
            int visible = count + (lobby && Coop.BotOnline ? 1 : 0);
            if (lobby) servers = false;
            int rows = servers ? Math.Min(4, Math.Max(1, ServerList.Current.Count)) : 0;
            int bodyHeight = !steamReady || Coop.InStage ? 94 :
                servers ? 118 + rows * 28 :
                !lobby ? 230 : LobbyBaseHeight + MemberHeight * visible + (room.Running ? 0 : ActionsHeight);
            Header(bodyHeight + FooterHeight, count);
            Footer(bodyHeight - 6);
            if (GUI.Button(new Rect(279, 8, 50, 28), "", GUIStyle.none)) expanded = false;

            if (!steamReady) Text(12, 46, 318, 36, "Waiting for Steam...", Muted);
            else if (Coop.InStage)
            {
                bool results = Coop.Ending;
                bool split = results || (room.IsHost && room.Occupied < 4);
                if (split && Button(13, 51, 155, 31, results ? "LOBBY" : "INVITE", results))
                {
                    if (results) Coop.RequestMenu();
                    else room.Invite();
                }
                if (Button(split ? 174 : 13, 51, split ? 155 : 316, 31, split ? "LEAVE" : "LEAVE LOBBY"))
                    Coop.Leave("You left the lobby.");
            }
            else if (lobby) Members(room);
            else if (servers) Servers(room);
            else Home(room);
        }
        finally { GUI.color = previous; }
    }

    internal static void DrawToast(string title, string body)
    {
        if (!Paint) return;
        var previous = GUI.color;
        try
        {
            int h = body.Length == 0 ? 30 : 84;
            int x = (Screen.width - Width) / 2, y = (int)(Screen.height * .12f);
            Fill(x, y, Width, h, Ink);
            Fill(x + 2, y + 2, Width - 4, h - 4, Metal);
            Fill(x + 4, y + 4, Width - 8, h - 8, Slate);
            Fill(x + 5, y + 5, Width - 10, 21, Pine);
            Text(x + 10, y + 4, Width - 20, 22, title, Gold, 13, true);
            if (body.Length != 0) Text(x + 10, y + 28, Width - 20, h - 32, body, Paper, 13);
        }
        finally { GUI.color = previous; }
    }

    internal static void DrawSpectator()
    {
        if (!Paint) return;
        var previous = GUI.color;
        try
        {
            int x = (Screen.width - Width) / 2, y = (int)(Screen.height * .78f) - 34;
            Fill(x, y, Width, 68, Ink);
            Fill(x + 2, y + 2, Width - 4, 64, Metal);
            Fill(x + 4, y + 4, Width - 8, 60, Slate);
            Fill(x + 5, y + 5, Width - 10, 21, Pine);
            Text(x + 10, y + 4, 120, 22, "SPECTATING", Gold, 13, true, false);
            Text(x + 128, y + 4, 210, 22, Coop.IsHost ? "← / →  Switch    Esc  Host menu" : "← / →  Switch    F6  Lobby", Paper, 12);
            if (Coop.Watching == 0)
            {
                Text(x + 10, y + 29, Width - 20, 29, "Waiting for a teammate...", Muted);
                return;
            }
            int hp = Coop.WatchingHealth;
            Text(x + 11, y + 28, 240, 23, Coop.WatchingName, Paper, 16, true, false);
            Text(x + 255, y + 28, 76, 23, $"{hp}% HP", Gold, 14, true);
            Fill(x + 11, y + 53, 320, 6, Ink);
            if (hp > 0) Fill(x + 11, y + 53, 320 * hp / 100, 6, Rgb(0x79cb77));
        }
        finally { GUI.color = previous; }
    }

    static void Home(SteamRoom room)
    {
        Icon("party", 19, 54, 24, 21);
        Text(47, 50, 116, 29, "2–4 players", Paper, 15, true);
        Fill(170, 55, 2, 20, Rgb(0x55584c));
        Icon("chest", 182, 54, 24, 21);
        Text(211, 50, 116, 29, "Personal loot", Paper, 15, true);

        if (Button(23, 82, 296, 36, "CREATE", true))
        {
            Coop.Notice = "";
            room.Create(openGame);
        }
        if (Button(23, 122, 145, 28, "PUBLIC", openGame)) openGame = true;
        if (Button(174, 122, 145, 28, "PRIVATE", !openGame)) openGame = false;
        if (Button(23, 154, 296, 28, "SERVERS")) OpenServers();

        string idle = openGame
            ? "Public game. Anyone with the mod can join."
            : "Private lobby. Invite a friend.";
        bool update = ModUpdate.Notice.Length > 0 && Coop.Notice.Length == 0;
        string message = Coop.Notice.Length > 0 ? Coop.Notice
            : update ? ModUpdate.Notice
            : room.Status is "Or accept a Steam invite." or "Waiting for Steam..." ? idle
            : room.Status;
        Text(12, 184, 318, 20, message, update ? Gold : Paper, 13);
        Fill(20, 204, 302, 1, Rgb(0x5a5a4a));
        Text(12, 206, 318, 16, Isolation.Locked ? "Restart only to play solo outside a lobby."
            : "Co-op progress won't carry over to solo play.", Muted, 12);
    }

    static void OpenServers()
    {
        servers = true;
        page = 0;
        nextFetch = 0;
    }

    static void Servers(SteamRoom room)
    {
        if (UnityEngine.Time.unscaledTime >= nextFetch && room.Build > 0)
        {
            nextFetch = UnityEngine.Time.unscaledTime + 4;
            ServerList.Refresh(room.Build);
        }
        var rows = ServerList.Current;
        string heading = ModUpdate.Notice.Length > 0 ? ModUpdate.Notice
            : ServerList.Notice.Length > 0 ? ServerList.Notice : "Open games";
        int pages = Math.Max(1, (rows.Count + 3) / 4);
        page = Math.Min(page, pages - 1);
        if (pages > 1)
        {
            if (GUI.Button(new Rect(14, 46, 42, 24), "<")) page = (page + pages - 1) % pages;
            if (GUI.Button(new Rect(286, 46, 42, 24), ">")) page = (page + 1) % pages;
            heading = $"Open games  {page + 1}/{pages}";
        }
        Text(12, 46, 318, 24, heading, ModUpdate.Notice.Length > 0 ? Gold : Paper, 14);
        int y = 74;
        int shown = Math.Min(4, rows.Count - page * 4);
        for (int i = 0; i < shown; i++)
        {
            var row = rows[page * 4 + i];
            Fill(13, y, 316, 26, Rgb(0x333935));
            if (Paint) Text(20, y, 106, 26, row.Name, Paper, 13, true, false);
            Text(127, y, 49, 26, row.Running ? "In run" : "Lobby", Muted, 12);
            Text(177, y, 36, 26, $"{row.Players}/4", row.Joinable ? Gold : Muted, 13);
            if (row.Joinable && Button(214, y + 2, 108, 22, "JOIN", true))
            {
                servers = false;
                Coop.Notice = "";
                room.Join(row.Lobby);
            }
            else if (!row.Joinable) Text(214, y, 108, 26, "FULL", Muted, 12);
            y += 28;
        }
        if (shown == 0) y += 28;
        if (Button(23, y + 6, 145, 30, "REFRESH")) nextFetch = 0;
        if (Button(174, y + 6, 145, 30, "RETURN")) servers = false;
    }

    static void Members(SteamRoom room)
    {
        bool update = ModUpdate.Notice.Length > 0 && Coop.Notice.Length == 0;
        string message = Coop.Notice.Length > 0 ? Coop.Notice
            : update ? ModUpdate.Notice : room.Status;
        Text(10, 43, 322, 34, message, update ? Gold : Paper, 13);
        int y = 77;
        foreach (var id in room.Members.Take(4))
        {
            bool ready = room.Running ? room.Linked(id) : room.IsReady(id);
            Fill(13, y, 316, 19, Rgb(0x333935));
            Fill(18, y + 2, 15, 15, Metal);
            Fill(19, y + 3, 13, 13, Ink);
            if (ready) Icon("tick", 19, y, 18, 17);
            Text(40, y, 54, 19, id == room.Host ? "HOST" : "ALLY", id == room.Host ? Gold : Muted, 12, true);
            if (Paint) Text(98, y, 163, 19, id == room.Self ? "You" : room.Name(id), Paper, 14, true, false);
            Text(262, y, 63, 19, ready ? (room.Running ? "Linked" : "Ready") : "Waiting", ready ? Gold : Muted, 13);
            y += MemberHeight;
        }
        if (Coop.BotOnline)
        {
            Fill(13, y, 316, 19, Pine);
            Icon("tick", 19, y, 18, 17);
            Text(40, y, 54, 19, "LOCAL", Gold, 12, true);
            Text(98, y, 163, 19, Coop.BotName, Paper, 14, true, false);
            Text(262, y, 63, 19, "Online", Gold, 13);
            y += MemberHeight;
        }
        y += 3;
        bool invite = room.IsHost && room.Occupied < 4;
        if (!room.Running)
        {
            if (invite && Button(13, y, 155, 30, "INVITE")) room.Invite();
            bool ready = room.IsReady(room.Self);
            if (Button(invite ? 174 : 13, y, invite ? 155 : 316, 30, ready ? "UNREADY" : "READY", !ready))
                room.Ready(!ready);
            y += ActionsHeight;
        }
        bool start = room.IsHost && !room.Running;
        bool inviteDuringRun = room.Running && invite;
        if (inviteDuringRun && Button(174, y, 155, 30, "INVITE")) room.Invite();
        if (start && Button(174, y, 155, 30, "START", true)) room.StartRun();
        if (Button(13, y, start || inviteDuringRun ? 155 : 316, 30, "LEAVE")) Coop.Leave("You left the lobby.");
    }

    internal static void DrawHost(SteamRoom room)
    {
        var others = room.Members.Where(id => id != room.Self).Take(3).ToArray();
        int body = HostBody(others.Length);
        Header(body + FooterHeight, 0);
        Footer(body - 6);
        Text(12, 46, 318, 22, Coop.BotError.Length > 0 ? Coop.BotError : "Esc closes this menu.", Muted, 13);
        int y = 70;
        if (others.Length == 0)
            Text(12, y, 318, 36, Coop.BotOnline ? "Test Player [BOT] • Online locally" : "No other players.", Paper, 15);
        foreach (var id in others)
        {
            if (Paint) Text(16, y, 310, 18, room.Name(id), Paper, 14, true, false);
            if (Button(16, y + 18, 150, 26, "KICK")) room.Moderate(id, false);
            if (Button(176, y + 18, 150, 26, "BAN", true)) room.Moderate(id, true);
            y += 48;
        }
        if (Coop.BotOnline || Coop.CanAddBot)
        {
            if (Button(16, body - 78, 310, 30, Coop.BotOnline ? "REMOVE BOT" : "ADD BOT", true, "F7"))
                Coop.TickBot(toggle: true);
        }
        else Text(16, body - 78, 310, 30, "Test bot unavailable.", Muted, 13);
        bool invite = room.Occupied < 4 && !Coop.Ending;
        if (invite && Button(16, body - 40, 150, 30, "INVITE")) room.Invite();
        if (Button(invite ? 176 : 23, body - 40, invite ? 150 : 296, 30, "CLOSE")) HostMenu = false;
    }

    static void Footer(int y)
    {
        if (!Paint) return;
        Fill(6, y, Width - 12, 1, Rgb(0x5a5a4a));
        Fill(6, y + 1, Width - 12, FooterHeight - 1, Rgb(0x15201b));
        Icon("brazil", 20, y + 5, 24, 16);
        Text(51, y + 1, 203, 23, "Feito no Brasil - by HidDeN", Paper, 13, true, false);
        Fill(262, y + 3, 60, 19, Pine);
        Text(262, y + 3, 60, 19, VersionLabel, Gold, 13, true);
    }

    static void Header(int height, int count)
    {
        if (!Paint) return;
        Fill(3, 4, Width, height, new Color(0, 0, 0, .55f));
        Fill(0, 0, Width, height, Ink);
        Fill(2, 2, Width - 4, height - 4, Metal);
        Fill(2, 2, Width - 4, 2, Shine);
        Fill(4, 4, Width - 8, height - 8, Ink);
        Fill(6, 6, Width - 12, height - 12, Slate);
        Fill(6, 6, Width - 12, 32, Pine);
        Fill(6, 6, Width - 12, 2, Rgb(0x42715b));
        Fill(5, 38, Width - 10, 5, Ink);
        Fill(6, 40, Width - 12, 2, Metal);
        foreach (int x in new[] { 0, Width - 13 })
        {
            Icon("rivet", x, 0, 13, 13);
            Icon("rivet", x, 35, 13, 13);
            Icon("rivet", x, height - 13, 13, 13);
        }
        Icon("swords", 18, 9, 27, 27);
        var title = PanelArt.Title("MULTIPLAYER");
        Image(title, 55, 10, title.width * 2, 24);
        if (count > 0) Text(233, 9, 43, 26, $"{count}/4", Gold, 16, true);
        bool over = new Rect(279, 8, 50, 28).Contains(Event.current.mousePosition);
        Fill(282, 11, 44, 22, Ink);
        Fill(283, 12, 42, 20, over ? Rgb(0x557660) : Rgb(0x1b3029));
        Text(284, 11, 40, 22, "– F6", over ? Gold : Paper, 13, true);
    }

    static bool Button(int x, int y, int w, int h, string text, bool primary = false, string? hint = null)
    {
        var rect = new Rect(x, y, w, h);
        if (Paint)
        {
            bool over = rect.Contains(Event.current.mousePosition);
            Fill(x, y, w, h, Ink);
            Fill(x + 2, y + 2, w - 4, h - 4, over ? Gold : Metal);
            Fill(x + 3, y + 3, w - 6, h - 6, Rgb(0x272522));
            Fill(x + 4, y + 4, w - 8, h - 10, over ? Rgb(0x5c6458) : Rgb(0x484a47));
            Fill(x + 4, y + 4, w - 8, 2, Rgb(0x787870));
            if (over)
            {
                // The four white selection brackets stay inside the lobby hit area.
                foreach (int dx in new[] { 0, w - 10 })
                foreach (int dy in new[] { 0, h - 10 })
                {
                    Fill(x + dx, y + (dy == 0 ? 0 : h - 2), 10, 2, Paper);
                    Fill(x + (dx == 0 ? 0 : w - 2), y + dy, 2, 10, Paper);
                }
            }
            var sprite = PanelArt.Title(text);
            float scale = h >= 38 ? 2 : 1.5f;
            float left = x + (w - sprite.width * scale - (hint == null ? 0 : 34)) / 2;
            Image(sprite, left, y + (h - 12 * scale) / 2, sprite.width * scale, 12 * scale,
                primary || over ? Gold : Paper);
            if (hint != null) Text(x + w - 45, y, 40, h, hint, Paper, 14, true);
        }
        return GUI.Button(rect, "", GUIStyle.none);
    }

    static void Text(int x, int y, int w, int h, string text, Color color, int size = 14,
        bool bold = false, bool center = true)
    {
        if (!Paint) return;
        label ??= new GUIStyle { richText = false, clipping = TextClipping.Clip };
        label.fontSize = size;
        label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        label.wordWrap = h >= 32;
        label.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        GUI.color = Color.white;
        label.normal.textColor = Ink;
        GUI.Label(new Rect(x + 1, y + 1, w, h), text, label);
        label.normal.textColor = color;
        GUI.Label(new Rect(x, y, w, h), text, label);
    }

    static void Fill(int x, int y, int w, int h, Color color)
    {
        if (Paint) Image(Texture2D.whiteTexture, x, y, w, h, color);
    }

    static void Icon(string icon, int x, int y, int w, int h)
    {
        if (Paint) Image(PanelArt.Icon(icon), x, y, w, h);
    }

    static void Image(Texture2D texture, float x, float y, float w, float h, Color? tint = null)
    {
        GUI.color = tint ?? Color.white;
        GUI.DrawTexture(new Rect(x, y, w, h), texture);
    }

    internal static void Dispose()
    {
        label = null;
        PanelArt.Dispose();
    }
}
