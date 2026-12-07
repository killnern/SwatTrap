using System.IO;
using System.Text.Json;

namespace SwatTrap.Core.Activity;

public sealed class HistoryEntry
{
    public long PlaceId { get; set; }
    public string JobId { get; set; } = "";
    public long? UniverseId { get; set; }
    public string? Name { get; set; }
    public string? Location { get; set; }
    public DateTime JoinedAt { get; set; }
    public DateTime? LeftAt { get; set; }

    /// <summary>Ссылка, которая открывает игру прямо на этом сервере (если он ещё жив).</summary>
    public string RejoinUri => $"roblox://experiences/start?placeId={PlaceId}&gameInstanceId={JobId}";

    public string GameUri => $"roblox://experiences/start?placeId={PlaceId}";
}

/// <summary>История игр в %LocalAppData%\SwatTrap\History.json (последние 100 заходов).</summary>
public static class GameHistory
{
    private const int MaxEntries = 100;
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static string FilePath => Path.Combine(Paths.Base, "History.json");

    public static List<HistoryEntry> Load()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(FilePath)) ?? new();
            }
            catch (Exception ex)
            {
                Log.Write($"История повреждена: {ex.Message}");
            }
            return new();
        }
    }

    /// <summary>Добавляет или обновляет запись (по JobId) и сохраняет.</summary>
    public static void Upsert(HistoryEntry entry)
    {
        lock (Gate)
        {
            var list = Load();
            list.RemoveAll(e => e.JobId == entry.JobId);
            list.Insert(0, entry);
            if (list.Count > MaxEntries)
                list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            Save(list);
        }
    }

    public static void Clear()
    {
        lock (Gate)
            Save(new());
    }

    private static void Save(List<HistoryEntry> list)
    {
        Paths.EnsureCreated();
        File.WriteAllText(FilePath, JsonSerializer.Serialize(list, JsonOptions));
    }
}
