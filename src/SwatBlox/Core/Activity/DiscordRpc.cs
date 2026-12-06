using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SwatBlox.Core.Activity;

/// <summary>
/// Минимальный клиент Discord RPC через локальный канал \\.\pipe\discord-ipc-N.
/// Нужен Application ID приложения с https://discord.com/developers/applications
/// (его название Discord показывает как «Играет в …»).
/// </summary>
public sealed class DiscordRpc : IDisposable
{
    private const int OpHandshake = 0;
    private const int OpFrame = 1;

    private readonly string _clientId;
    private NamedPipeClientStream? _pipe;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public DiscordRpc(string clientId) => _clientId = clientId;

    public bool IsConnected => _pipe?.IsConnected == true;

    public async Task<bool> ConnectAsync(CancellationToken ct = default)
    {
        for (int i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(300, ct);
                _pipe = pipe;
                await WriteAsync(OpHandshake, new JsonObject { ["v"] = 1, ["client_id"] = _clientId }, ct);
                var (op, payload) = await ReadAsync(ct);
                if (op == OpFrame && payload.Contains("\"READY\""))
                {
                    Log.Write($"Discord RPC: подключено (discord-ipc-{i})");
                    return true;
                }
                Log.Write($"Discord RPC: неожиданный ответ: {payload}");
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                // Discord не запущен на этом канале — пробуем следующий.
            }
            pipe.Dispose();
            _pipe = null;
        }
        Log.Write("Discord RPC: Discord не найден");
        return false;
    }

    /// <param name="activity">Объект activity по документации Discord или null, чтобы очистить статус.</param>
    public async Task SetActivityAsync(JsonObject? activity, CancellationToken ct = default)
    {
        if (!IsConnected)
            return;

        var message = new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new JsonObject
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = activity,
            },
            ["nonce"] = Guid.NewGuid().ToString(),
        };

        try
        {
            await WriteAsync(OpFrame, message, ct);
            var (_, payload) = await ReadAsync(ct);
            if (payload.Contains("\"ERROR\""))
                Log.Write($"Discord RPC: ошибка SET_ACTIVITY: {payload}");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Log.Write($"Discord RPC: соединение потеряно: {ex.Message}");
            _pipe?.Dispose();
            _pipe = null;
        }
    }

    /// <summary>Статус «играет в игру» с иконкой, временем и кнопкой «Открыть игру».</summary>
    public static JsonObject BuildGameActivity(GameDetails game, long placeId, DateTime joinedAtUtc, string? serverLocation)
    {
        var assets = new JsonObject
        {
            ["large_image"] = game.IconUrl ?? "roblox",
            ["large_text"] = game.Name,
        };

        return new JsonObject
        {
            ["details"] = Truncate(game.Name, 128),
            ["state"] = Truncate(serverLocation != null ? $"Сервер: {serverLocation}" : $"by {game.Creator}", 128),
            ["timestamps"] = new JsonObject { ["start"] = new DateTimeOffset(joinedAtUtc).ToUnixTimeSeconds() },
            ["assets"] = assets,
            ["buttons"] = new JsonArray
            {
                new JsonObject { ["label"] = "Открыть игру", ["url"] = $"https://www.roblox.com/games/{placeId}" },
            },
        };
    }

    private static string Truncate(string? s, int max) =>
        string.IsNullOrEmpty(s) ? "—" : s.Length <= max ? s : s[..(max - 1)] + "…";

    private async Task WriteAsync(int opcode, JsonNode payload, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0), opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame, 8);

        await _gate.WaitAsync(ct);
        try
        {
            await _pipe!.WriteAsync(frame, ct);
            await _pipe.FlushAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(int Opcode, string Payload)> ReadAsync(CancellationToken ct)
    {
        var header = new byte[8];
        await _pipe!.ReadExactlyAsync(header, ct);
        int opcode = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0));
        int length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length < 0 || length > 1 << 20)
            throw new IOException("Слишком большой ответ Discord");

        var body = new byte[length];
        await _pipe.ReadExactlyAsync(body, ct);
        return (opcode, Encoding.UTF8.GetString(body));
    }

    public void Dispose()
    {
        _pipe?.Dispose();
        _gate.Dispose();
    }
}
