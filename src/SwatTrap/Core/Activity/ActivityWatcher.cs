using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SwatTrap.Core.Activity;

/// <summary>Статус, который игра сама сообщила через BloxstrapRPC (режим, раунд, карта…).</summary>
public sealed record GamePresence(string? Details, string? State, long? TimeStart, long? TimeEnd);

public sealed record GameSession(string JobId, long PlaceId, long? UniverseId, string? ServerIp, DateTime JoinedAt);

/// <summary>
/// Следит за логом клиента Roblox (%LocalAppData%\Roblox\logs) и сообщает о входе в игру и выходе из неё.
/// Строки, на которые опираемся (клиент 0.749):
///   [FLog::Output] ! Joining game '&lt;jobId&gt;' place &lt;placeId&gt; at &lt;ip&gt;
///   [FLog::GameJoinLoadTime] Report game_join_loadtime: placeid:&lt;id&gt;, ..., universeid:&lt;id&gt;, ...
///   [FLog::Network] UDMUX Address = &lt;ip&gt;, Port = &lt;port&gt; | RCC Server Address = ...
///   [DFLog::NetworkClient] Client:Disconnect
/// </summary>
public sealed class ActivityWatcher : IDisposable
{
    private static readonly Regex JoiningRegex = new(@"! Joining game '([0-9a-fA-F\-]+)' place (\d+) at ([0-9\.]+)", RegexOptions.Compiled);
    private static readonly Regex UniverseRegex = new(@"game_join_loadtime: placeid:(\d+).*?universeid:(\d+)", RegexOptions.Compiled);
    private static readonly Regex UdmuxRegex = new(@"UDMUX Address = ([0-9\.]+), Port = \d+", RegexOptions.Compiled);
    // Игры с поддержкой BloxstrapRPC печатают в лог: [BloxstrapRPC] {"command":"SetRichPresence","data":{...}}
    private const string RpcMarker = "[BloxstrapRPC] ";
    private const string DisconnectMarker = "[DFLog::NetworkClient] Client:Disconnect";
    // Те же строки выхода, что ловит Bloxstrap
    private const string DisconnectMarker2 = "[FLog::Network] Time to disconnect replication data:";
    private const string LeavingMarker = "[FLog::SingleSurfaceApp] leaveUGCGameInternal";

    public static string LogsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

    public event Action<GameSession>? GameJoined;

    /// <summary>Вызывается, когда стали известны universeId или реальный адрес сервера (UDMUX).</summary>
    public event Action<GameSession>? GameUpdated;

    public event Action? GameLeft;

    /// <summary>Игра обновила свой статус (BloxstrapRPC).</summary>
    public event Action<GamePresence>? PresenceChanged;

    public GameSession? Current { get; private set; }

    private readonly CancellationTokenSource _cts = new();

    /// <summary>Запускает слежение за логом, созданным после <paramref name="since"/>.</summary>
    public Task RunAsync(DateTime since) => Task.Run(() => WatchAsync(since, _cts.Token));

    private async Task WatchAsync(DateTime since, CancellationToken ct)
    {
        var logFile = await WaitForLogFileAsync(since, ct);
        if (logFile == null)
        {
            Log.Write("ActivityWatcher: лог клиента не найден");
            return;
        }
        Log.Write($"ActivityWatcher: читаю {Path.GetFileName(logFile)}");

        using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null)
            {
                await Task.Delay(500, ct);
                continue;
            }
            try
            {
                HandleLine(line);
            }
            catch (Exception ex)
            {
                Log.Write($"ActivityWatcher: ошибка разбора строки: {ex.Message}");
            }
        }
    }

    private static async Task<string?> WaitForLogFileAsync(DateTime since, CancellationToken ct)
    {
        // Клиенту нужно пару секунд, чтобы создать лог.
        for (int attempt = 0; attempt < 60 && !ct.IsCancellationRequested; attempt++)
        {
            if (Directory.Exists(LogsDir))
            {
                var file = new DirectoryInfo(LogsDir)
                    .GetFiles("*_Player_*_last.log")
                    .Where(f => !f.Name.Contains("CrashHandler", StringComparison.OrdinalIgnoreCase))
                    .Where(f => f.CreationTimeUtc >= since.ToUniversalTime().AddSeconds(-5))
                    .OrderByDescending(f => f.CreationTimeUtc)
                    .FirstOrDefault();
                if (file != null)
                    return file.FullName;
            }
            await Task.Delay(1000, ct);
        }
        return null;
    }

    private void HandleLine(string line)
    {
        var join = JoiningRegex.Match(line);
        if (join.Success)
        {
            // Телепорт между местами тоже начинается с Joining game — считаем это новой игрой.
            if (Current != null)
                GameLeft?.Invoke();

            Current = new GameSession(join.Groups[1].Value, long.Parse(join.Groups[2].Value), null,
                join.Groups[3].Value, DateTime.UtcNow);
            GameJoined?.Invoke(Current);
            return;
        }

        if (Current == null)
            return;

        var universe = UniverseRegex.Match(line);
        if (universe.Success && long.Parse(universe.Groups[1].Value) == Current.PlaceId)
        {
            Current = Current with { UniverseId = long.Parse(universe.Groups[2].Value) };
            GameUpdated?.Invoke(Current);
            return;
        }

        var udmux = UdmuxRegex.Match(line);
        if (udmux.Success)
        {
            Current = Current with { ServerIp = udmux.Groups[1].Value };
            GameUpdated?.Invoke(Current);
            return;
        }

        var rpc = line.IndexOf(RpcMarker, StringComparison.Ordinal);
        if (rpc >= 0)
        {
            HandleRpc(line[(rpc + RpcMarker.Length)..]);
            return;
        }

        if (line.Contains(DisconnectMarker, StringComparison.Ordinal) || line.Contains(DisconnectMarker2, StringComparison.Ordinal)
            || line.Contains(LeavingMarker, StringComparison.Ordinal))
        {
            Current = null;
            GameLeft?.Invoke();
        }
    }

    /// <summary>Как в Bloxstrap: поля, которых нет, — null (не трогать); время 0 — убрать.</summary>
    private void HandleRpc(string json)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(json);
        if ((string?)root?["command"] != "SetRichPresence" || root["data"] is not System.Text.Json.Nodes.JsonObject data)
            return;
        string? Text(string key) => data[key] is { } n && n.GetValueKind() == System.Text.Json.JsonValueKind.String ? (string?)n : null;
        long? Time(string key) => data[key] is { } n && n.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (long)n.GetValue<double>() : null;
        PresenceChanged?.Invoke(new GamePresence(Text("details"), Text("state"), Time("timeStart"), Time("timeEnd")));
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
