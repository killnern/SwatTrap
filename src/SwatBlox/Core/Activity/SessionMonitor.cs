using System.Diagnostics;

namespace SwatBlox.Core.Activity;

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
        s.ShowServerLocation || s.KeepHistory || (s.DiscordRpcEnabled && !string.IsNullOrWhiteSpace(s.DiscordClientId));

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

        if (_settings.DiscordRpcEnabled && !string.IsNullOrWhiteSpace(_settings.DiscordClientId))
        {
            _discord = new DiscordRpc(_settings.DiscordClientId.Trim());
            await _discord.ConnectAsync();
        }

        _ = watcher.RunAsync(startedAt);

        try
        {
            await roblox.WaitForExitAsync();
        }
        catch (Exception ex)
        {
            Log.Write($"SessionMonitor: {ex.Message}");
        }

        if (_discord != null)
        {
            await _discord.SetActivityAsync(null);
            _discord.Dispose();
        }
        Log.Write("SessionMonitor: Roblox закрыт");
    }

    private async Task OnJoinedAsync(GameSession session)
    {
        _game = null;
        _location = null;
        _lastLookedUpIp = null;
        _notified = false;
        _history = null;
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

        if (_discord != null && _game != null)
            await _discord.SetActivityAsync(DiscordRpc.BuildGameActivity(_game, session.PlaceId, session.JoinedAt, _location));
    }

    private async Task OnLeftAsync()
    {
        if (_history != null && _settings.KeepHistory)
        {
            _history.LeftAt = DateTime.UtcNow;
            try { GameHistory.Upsert(_history); }
            catch (Exception ex) { Log.Write($"Не удалось записать историю: {ex.Message}"); }
        }
        _history = null;
        _game = null;
        if (_discord != null)
            await _discord.SetActivityAsync(null);
    }
}
