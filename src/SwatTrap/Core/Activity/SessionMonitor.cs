using System.Diagnostics;

namespace SwatTrap.Core.Activity;

/// <summary>
/// Работает, пока запущен Roblox: показывает регион сервера и обновляет статус в Discord.
/// </summary>
public sealed class SessionMonitor
{
    private readonly Settings _settings;
    private readonly Action<string, string> _notify;
    private DiscordRpc? _discord;
    private GameDetails? _game;
    private string? _location;
    private string? _lastLookedUpIp;
    private bool _notified;
    private Task _queue = Task.CompletedTask;
    private DateTime _robloxStarted;
    private readonly object _queueLock = new();

    private void Enqueue(Func<Task> work)
    {
        lock (_queueLock)
        {
            _queue = _queue.ContinueWith(async _ =>
            {
                try { await work(); }
                catch (Exception ex) { Log.Write($"SessionMonitor: {ex.Message}"); }
            }, TaskScheduler.Default).Unwrap();
        }
    }

    /// <param name="notify">Показ уведомления (заголовок, текст). Вызывается из фонового потока.</param>
    public SessionMonitor(Settings settings, Action<string, string> notify)
    {
        _settings = settings;
        _notify = notify;
    }

    public static bool IsNeeded(Settings s) =>
        s.TrackPlaytime || s.ShowServerLocation || s.KeepHistory || (s.DiscordRpcEnabled && DiscordRpc.ClientIdFor(s) != null);

    // ── Учёт времени: текущая игра и момент последней записи ──
    private GameSession? _playing;
    private DateTime _playTick;

    /// <summary>Записывает время с прошлой записи до сейчас в Playtime.json.</summary>
    private void FlushPlaytime()
    {
        if (_playing == null || !_settings.TrackPlaytime)
            return;
        var now = DateTime.UtcNow;
        try
        {
            Playtime.Add(Playtime.Key(_playing.PlaceId, _playing.UniverseId), _game?.Name, _playing.PlaceId, _playTick, now);
        }
        catch (Exception ex)
        {
            Log.Write($"Не удалось записать время игры: {ex.Message}");
        }
        _playTick = now;
    }

    private HistoryEntry? _history;

    private void SaveHistory(GameSession session)
    {
        if (!_settings.KeepHistory)
            return;
        _history ??= new HistoryEntry { PlaceId = session.PlaceId, JobId = session.JobId, JoinedAt = session.JoinedAt };
        _history.UniverseId = session.UniverseId ?? _history.UniverseId;
        _history.Name = _game?.Name ?? _history.Name;
        _history.Location = _location ?? _history.Location;
        try
        {
            GameHistory.Upsert(_history);
        }
        catch (Exception ex)
        {
            Log.Write($"Не удалось записать историю: {ex.Message}");
        }
    }

    public async Task RunAsync(Process roblox, DateTime startedAt)
    {
        using var watcher = new ActivityWatcher();
        // События приходят из потока чтения лога; обрабатываем строго по очереди.
        watcher.GameJoined += session => Enqueue(() => OnJoinedAsync(session));
        watcher.GameUpdated += session => Enqueue(() => OnUpdatedAsync(session));
        watcher.GameLeft += () => Enqueue(OnLeftAsync);
        watcher.PresenceChanged += presence => Enqueue(() => OnPresenceAsync(presence));

        _robloxStarted = startedAt;
        using var stop = new CancellationTokenSource();
        if (_settings.DiscordRpcEnabled && DiscordRpc.ClientIdFor(_settings) is { } clientId)
        {
            // Подключение и переподключение к Discord библиотека делает сама.
            _discord = new DiscordRpc(clientId);
        }

        _ = watcher.RunAsync(startedAt);

        // Раз в минуту дописываем наигранное время, чтобы вылет игры терял не больше минуты.
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromMinutes(1), stop.Token); } catch (OperationCanceledException) { break; }
                Enqueue(() => { FlushPlaytime(); return Task.CompletedTask; });
            }
        });

        try
        {
            await roblox.WaitForExitAsync();
        }
        catch (Exception ex)
        {
            Log.Write($"SessionMonitor: {ex.Message}");
        }

        stop.Cancel();
        // Roblox закрыли прямо в игре — строки о выходе в логе нет, закрываем запись сами.
        Enqueue(() =>
        {
            FlushPlaytime();
            _playing = null;
            if (_history != null && _settings.KeepHistory && _history.LeftAt == null)
            {
                _history.LeftAt = DateTime.UtcNow;
                try { GameHistory.Upsert(_history); } catch (Exception ex) { Log.Write($"Не удалось записать историю: {ex.Message}"); }
            }
            return Task.CompletedTask;
        });
        if (_discord != null)
        {
            var discord = _discord;
            Enqueue(() => { discord.Dispose(); return Task.CompletedTask; });
        }
        await _queue;
        Log.Write("SessionMonitor: Roblox закрыт");
    }

    private async Task OnJoinedAsync(GameSession session)
    {
        FlushPlaytime();
        _playing = session;
        _playTick = session.JoinedAt;
        _game = null;
        _location = null;
        _lastLookedUpIp = null;
        _notified = false;
        _history = null;
        _discordSet = false;
        try
        {
            var universeId = session.UniverseId ?? await RobloxApi.GetUniverseIdAsync(session.PlaceId);
            if (universeId != null)
                _game = await RobloxApi.GetGameAsync(universeId.Value);
        }
        catch (Exception ex)
        {
            Log.Write($"Не удалось получить данные игры {session.PlaceId}: {ex.Message}");
        }
        await OnUpdatedAsync(session);
    }

    private async Task OnUpdatedAsync(GameSession session)
    {
        if (_playing != null && _playing.JobId == session.JobId)
            _playing = session;
        if (session.ServerIp != null && session.ServerIp != _lastLookedUpIp)
        {
            _lastLookedUpIp = session.ServerIp;
            try
            {
                // Адрес из строки Joining бывает внутренним (10.x) — тогда города нет, ждём UDMUX.
                var location = (await RobloxApi.GetServerLocationAsync(session.ServerIp))?.ToString();
                if (!string.IsNullOrEmpty(location))
                    _location = location;
            }
            catch (Exception ex)
            {
                Log.Write($"Не удалось определить регион сервера: {ex.Message}");
            }

            if (_settings.ShowServerLocation && !_notified && !string.IsNullOrEmpty(_location))
            {
                _notified = true;
                _notify(_game?.Name ?? "Подключено к серверу", $"Сервер: {_location}");
            }
        }

        SaveHistory(session);

        // Статус ставится один раз на вход в игру (город сервера в Discord не пишем — как Bloxstrap).
        if (_discord != null && _game != null && !_discordSet)
        {
            _discordSet = true;
            _discord.SetGame(_game, session);
        }
    }

    private bool _discordSet;

    /// <summary>Игра сама сообщила режим/раунд (BloxstrapRPC) — показываем это в Discord.</summary>
    private Task OnPresenceAsync(GamePresence presence)
    {
        _discord?.SetFromGame(presence);
        return Task.CompletedTask;
    }

    private async Task OnLeftAsync()
    {
        FlushPlaytime();
        _playing = null;
        if (_history != null && _settings.KeepHistory)
        {
            _history.LeftAt = DateTime.UtcNow;
            try { GameHistory.Upsert(_history); }
            catch (Exception ex) { Log.Write($"Не удалось записать историю: {ex.Message}"); }
        }
        _history = null;
        _game = null;
        _discordSet = false;
        _discord?.Clear();
        await Task.CompletedTask;
    }
}
