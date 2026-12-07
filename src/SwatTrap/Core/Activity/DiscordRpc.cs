using DiscordRPC;
using DiscordRPC.Logging;

namespace SwatTrap.Core.Activity;

/// <summary>
/// Статус в Discord — так же, как в Bloxstrap (Integrations/DiscordRichPresence.cs):
/// библиотека DiscordRichPresence (Lachee), то же публичное приложение «Roblox»,
/// название игры, «от автора», иконка игры, кнопки «Присоединиться» и «Страница игры».
/// Вне игры статус убирается. Игры могут менять строки через BloxstrapRPC.
/// Переподключение к Discord библиотека делает сама.
/// </summary>
public sealed class DiscordRpc : IDisposable
{
    /// <summary>Публичное приложение «Roblox» от Bloxstrap — его же используют Voidstrap и Fishstrap.</summary>
    public const string BuiltInClientId = "1005469189907173486";

    /// <summary>Свой ID из настроек, иначе встроенный.</summary>
    public static string? ClientIdFor(Settings s) =>
        !string.IsNullOrWhiteSpace(s.DiscordClientId) ? s.DiscordClientId.Trim() : BuiltInClientId;

    private readonly DiscordRpcClient _client;
    private readonly object _lock = new();
    private readonly Queue<GamePresence> _queue = new();
    private RichPresence? _current;
    private RichPresence? _original;

    public DiscordRpc(string clientId)
    {
        _client = new DiscordRpcClient(clientId) { Logger = new NullLogger() };
        _client.OnReady += (_, e) => Log.Write($"Discord RPC: подключено, пользователь {e.User?.Username}");
        _client.OnError += (_, e) => Log.Write($"Discord RPC: ошибка {e.Code} — {e.Message}");
        _client.OnClose += (_, e) => Log.Write($"Discord RPC: соединение закрыто — {e.Reason} ({e.Code})");
        _client.OnPresenceUpdate += (_, _) => Log.Write("Discord RPC: статус обновлён");
        _client.Initialize();
    }

    /// <summary>Игрок зашёл в игру: строим статус, как Bloxstrap SetCurrentGame.</summary>
    public void SetGame(GameDetails game, GameSession session)
    {
        lock (_lock)
        {
            var name = game.Name ?? "Roblox";
            if (name.Length < 2) name += "⠀⠀⠀"; // Discord не принимает строки короче 2 символов

            _current = new RichPresence
            {
                Details = Fit(name),
                State = Fit(game.Creator != null ? $"от {game.Creator}" : "Roblox"),
                Timestamps = new Timestamps { Start = session.JoinedAt.ToUniversalTime() },
                Buttons = Buttons(session),
                Assets = new Assets
                {
                    LargeImageKey = game.IconUrl ?? "roblox",
                    LargeImageText = Fit(game.Name ?? "Roblox"),
                    SmallImageKey = "roblox",
                    SmallImageText = "Roblox",
                },
            };
            _original = _current.Clone();

            while (_queue.Count > 0)
                Apply(_queue.Dequeue());
            Update();
        }
    }

    /// <summary>Игра прислала свой статус через BloxstrapRPC. Если статуса ещё нет — ждём в очереди.</summary>
    public void SetFromGame(GamePresence p)
    {
        lock (_lock)
        {
            if (_current == null)
            {
                _queue.Enqueue(p);
                return;
            }
            Apply(p);
            Update();
        }
    }

    /// <summary>Вне игры — без статуса (как в Bloxstrap).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _current = _original = null;
            _queue.Clear();
            _client.ClearPresence();
        }
    }

    // null — не трогать, "<reset>" — вернуть исходное, время 0 — убрать.
    private void Apply(GamePresence p)
    {
        if (_current == null || _original == null) return;
        if (p.Details is { Length: >= 2 and <= 128 } d)
            _current.Details = d == "<reset>" ? _original.Details : d;
        if (p.State is { Length: >= 2 and <= 128 } st)
            _current.State = st == "<reset>" ? _original.State : st;
        _current.Timestamps ??= new Timestamps();
        if (p.TimeStart == 0) _current.Timestamps.Start = null;
        else if (p.TimeStart is { } ts) _current.Timestamps.StartUnixMilliseconds = (ulong)ts * 1000;
        if (p.TimeEnd == 0) _current.Timestamps.End = null;
        else if (p.TimeEnd is { } te) _current.Timestamps.EndUnixMilliseconds = (ulong)te * 1000;
    }

    private void Update()
    {
        if (_current == null) _client.ClearPresence();
        else _client.SetPresence(_current);
    }

    private static Button[] Buttons(GameSession s)
    {
        var list = new List<Button>();
        if (!string.IsNullOrEmpty(s.JobId))
            list.Add(new Button { Label = "Присоединиться", Url = $"https://www.roblox.com/games/start?placeId={s.PlaceId}&gameInstanceId={s.JobId}" });
        list.Add(new Button { Label = "Страница игры", Url = $"https://www.roblox.com/games/{s.PlaceId}" });
        return list.ToArray();
    }

    /// <summary>Discord: не больше 128 байт UTF-8 в строке.</summary>
    private static string Fit(string s)
    {
        while (System.Text.Encoding.UTF8.GetByteCount(s) > 128) s = s[..^2] + "…";
        return s;
    }

    public void Dispose()
    {
        try
        {
            _client.ClearPresence();
            _client.Dispose();
        }
        catch (Exception ex)
        {
            Log.Write($"Discord RPC: {ex.Message}");
        }
    }
}
