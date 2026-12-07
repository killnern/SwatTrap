using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SwatTrap.Core;

/// <summary>
/// Каталог Google Fonts внутри SwatTrap: список семейств и скачивание .ttf нужной толщины.
/// Список кэшируется на неделю; без интернета отдаётся старый кэш.
/// </summary>
public static class GoogleFonts
{
    public sealed record Family(string F, string C, int[] W, bool Cy, int P);

    private const string MetadataUrl = "https://fonts.google.com/metadata/fonts";
    private static string CacheFile => Path.Combine(Paths.Base, "Cache", "google-fonts.json");

    // Без заголовка User-Agent Google отдаёт целый .ttf (а не нарезанный woff2) — то, что нужно Roblox.
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(40) };

    private static List<Family>? _memory;

    public static async Task<List<Family>> CatalogAsync()
    {
        if (_memory != null) return _memory;

        var cache = new FileInfo(CacheFile);
        if (cache.Exists && DateTime.UtcNow - cache.LastWriteTimeUtc < TimeSpan.FromDays(7) && ReadCache() is { } fresh)
            return _memory = fresh;

        try
        {
            var raw = await Http.GetStringAsync(MetadataUrl);
            var list = Parse(raw);
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
            await File.WriteAllTextAsync(CacheFile, JsonSerializer.Serialize(list));
            return _memory = list;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Log.Write($"Каталог Google Fonts не скачался: {ex.Message}");
            return ReadCache() ?? throw new InvalidOperationException("Нет связи с Google Fonts. Проверь интернет.");
        }
    }

    private static List<Family>? ReadCache()
    {
        try { return File.Exists(CacheFile) ? JsonSerializer.Deserialize<List<Family>>(File.ReadAllText(CacheFile)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    private static List<Family> Parse(string raw)
    {
        // Ответ начинается с защитного префикса )]}'
        var start = raw.IndexOf('{');
        var root = JsonNode.Parse(raw[start..])!;
        var result = new List<Family>();
        foreach (var node in root["familyMetadataList"]!.AsArray())
        {
            if (node is null) continue;
            var family = (string?)node["family"];
            if (string.IsNullOrEmpty(family) || family.StartsWith("Material ", StringComparison.Ordinal))
                continue; // иконочные шрифты — не текст
            var weights = node["fonts"]?.AsObject()
                .Select(kv => kv.Key)
                .Where(k => !k.EndsWith('i') && int.TryParse(k, out _))
                .Select(int.Parse)
                .OrderBy(w => w)
                .ToArray() ?? Array.Empty<int>();
            if (weights.Length == 0) continue;
            var subsets = node["subsets"]?.AsArray().Select(s => (string?)s).ToList() ?? new();
            result.Add(new Family(
                family,
                Category((string?)node["category"]),
                weights,
                subsets.Contains("cyrillic"),
                (int?)node["popularity"] ?? 99999));
        }
        return result.OrderBy(f => f.P).ToList();
    }

    private static string Category(string? c) => c switch
    {
        "Sans Serif" => "sans",
        "Serif" => "serif",
        "Display" => "display",
        "Handwriting" => "hand",
        "Monospace" => "mono",
        _ => "other",
    };

    private static readonly Dictionary<int, string> WeightNames = new()
    {
        [100] = "Thin", [200] = "ExtraLight", [300] = "Light", [400] = "Regular", [500] = "Medium",
        [600] = "SemiBold", [700] = "Bold", [800] = "ExtraBold", [900] = "Black",
    };

    /// <summary>Скачивает .ttf семейства нужной толщины во временную папку и возвращает путь.</summary>
    public static async Task<string> DownloadAsync(string family, int weight)
    {
        if (string.IsNullOrWhiteSpace(family) || family.Length > 80 || !Regex.IsMatch(family, @"^[\p{L}\p{N} \-]+$"))
            throw new ArgumentException("Странное имя шрифта");
        if (weight is < 100 or > 900) weight = 400;

        var css = await Http.GetStringAsync(
            $"https://fonts.googleapis.com/css2?family={Uri.EscapeDataString(family).Replace("%20", "+")}:wght@{weight}");
        var match = Regex.Match(css, @"url\((https://fonts\.gstatic\.com/[^)]+\.ttf)\)");
        if (!match.Success)
            throw new InvalidOperationException("Google не отдал .ttf для этого шрифта");

        var bytes = await Http.GetByteArrayAsync(match.Groups[1].Value);
        var dir = Path.Combine(Path.GetTempPath(), "SwatTrap-fonts");
        Directory.CreateDirectory(dir);
        var name = family.Replace(" ", "") + "-" + (WeightNames.TryGetValue(weight, out var n) ? n : weight.ToString());
        var file = Path.Combine(dir, name + ".ttf");
        await File.WriteAllBytesAsync(file, bytes);
        Log.Write($"Шрифт из Google Fonts: {name} ({bytes.Length / 1024} КБ)");
        return file;
    }
}
