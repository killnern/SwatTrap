using System.Net.Http;
using System.Text.Json;

namespace SwatTrap.Core.Activity;

public sealed record GameDetails(string Name, string? Creator, string? IconUrl);

public sealed record ServerLocation(string? City, string? Region, string? Country)
{
    public override string ToString() =>
        string.Join(", ", new[] { City, Region, Country }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
}

/// <summary>Публичные запросы без авторизации: название и иконка игры, город сервера.</summary>
public static class RobloxApi
{
    private static readonly HttpClient Http = CreateHttp();
    private static readonly Dictionary<string, ServerLocation> LocationCache = new();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SwatTrap/0.1");
        return http;
    }

    public static async Task<long?> GetUniverseIdAsync(long placeId, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"https://apis.roblox.com/universes/v1/places/{placeId}/universe", ct);
        return doc.RootElement.TryGetProperty("universeId", out var id) && id.ValueKind == JsonValueKind.Number
            ? id.GetInt64()
            : null;
    }

    public static async Task<GameDetails?> GetGameAsync(long universeId, CancellationToken ct = default)
    {
        string? name = null, creator = null, icon = null;

        using (var doc = await GetJsonAsync($"https://games.roblox.com/v1/games?universeIds={universeId}", ct))
        {
            var data = doc.RootElement.GetProperty("data");
            if (data.GetArrayLength() == 0)
                return null;
            var game = data[0];
            name = game.GetProperty("name").GetString();
            if (game.TryGetProperty("creator", out var c) && c.TryGetProperty("name", out var cn))
                creator = cn.GetString();
        }

        try
        {
            using var doc = await GetJsonAsync(
                $"https://thumbnails.roblox.com/v1/games/icons?universeIds={universeId}&returnPolicy=PlaceHolder&size=512x512&format=Png&isCircular=false", ct);
            var data = doc.RootElement.GetProperty("data");
            if (data.GetArrayLength() > 0 && data[0].TryGetProperty("imageUrl", out var url))
                icon = url.GetString();
        }
        catch (Exception ex)
        {
            Log.Write($"Иконка игры недоступна: {ex.Message}");
        }

        return name == null ? null : new GameDetails(name, creator, icon);
    }

    /// <summary>Город сервера по его IP (ipinfo.io). Отправляется только адрес игрового сервера Roblox.</summary>
    public static async Task<ServerLocation?> GetServerLocationAsync(string serverIp, CancellationToken ct = default)
    {
        lock (LocationCache)
        {
            if (LocationCache.TryGetValue(serverIp, out var cached))
                return cached;
        }

        using var doc = await GetJsonAsync($"https://ipinfo.io/{Uri.EscapeDataString(serverIp)}/json", ct);
        var root = doc.RootElement;
        string? Get(string name) => root.TryGetProperty(name, out var v) ? v.GetString() : null;

        var location = new ServerLocation(Get("city"), Get("region"), Get("country"));
        lock (LocationCache)
            LocationCache[serverIp] = location;
        return location;
    }

    private static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }
}
