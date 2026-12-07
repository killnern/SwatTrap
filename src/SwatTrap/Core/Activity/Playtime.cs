using System.IO;
using System.Text.Json;

namespace SwatTrap.Core.Activity;

/// <summary>
/// Учёт наигранного времени: минуты по дням и по играм в %LocalAppData%\SwatTrap\Playtime.json.
/// Время добавляется кусками раз в минуту, пока ты в игре, поэтому вылет Roblox теряет не больше минуты.
/// В отличие от истории (последние 100 заходов) здесь ничего не обрезается.
/// </summary>
public static class Playtime
{
    public sealed class Data
    {
        /// <summary>«2026-12-07» → (ключ игры → минуты).</summary>
        public Dictionary<string, Dictionary<string, double>> Days { get; set; } = new();
        public Dictionary<string, string> Names { get; set; } = new();
        public Dictionary<string, long> Places { get; set; } = new();
        public bool ImportedHistory { get; set; }
    }

    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static string FilePath => Path.Combine(Paths.Base, "Playtime.json");

    public static string Key(long placeId, long? universeId) => universeId is > 0 ? "u" + universeId : "p" + placeId;

    private static Data Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) ?? new Data();
        }
        catch (Exception ex)
        {
            Log.Write($"Playtime.json повреждён: {ex.Message}");
        }
        return new Data();
    }

    private static void Save(Data d)
    {
        Paths.EnsureCreated();
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(d, JsonOptions));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Добавляет отрезок игры [fromUtc, toUtc), разбивая его по местным суткам.</summary>
    public static void Add(string key, string? name, long placeId, DateTime fromUtc, DateTime toUtc)
    {
        if (toUtc <= fromUtc) return;
        lock (Gate)
        {
            var d = Load();
            AddTo(d, key, name, placeId, fromUtc, toUtc);
            Save(d);
        }
    }

    private static void AddTo(Data d, string key, string? name, long placeId, DateTime fromUtc, DateTime toUtc)
    {
        var from = fromUtc.ToLocalTime();
        var to = toUtc.ToLocalTime();
        while (from < to)
        {
            var dayEnd = from.Date.AddDays(1);
            var end = to < dayEnd ? to : dayEnd;
            var day = from.ToString("yyyy-MM-dd");
            if (!d.Days.TryGetValue(day, out var games))
                d.Days[day] = games = new Dictionary<string, double>();
            games[key] = games.GetValueOrDefault(key) + (end - from).TotalMinutes;
            from = end;
        }
        if (!string.IsNullOrWhiteSpace(name)) d.Names[key] = name;
        d.Places[key] = placeId;
    }

    /// <summary>Один раз переносит завершённые заходы из истории, чтобы статистика не начиналась с нуля.</summary>
    private static void ImportHistory(Data d)
    {
        if (d.ImportedHistory) return;
        d.ImportedHistory = true;
        foreach (var h in GameHistory.Load())
        {
            if (h.LeftAt is not { } left || left <= h.JoinedAt || (left - h.JoinedAt).TotalHours > 24) continue;
            AddTo(d, Key(h.PlaceId, h.UniverseId), h.Name, h.PlaceId, h.JoinedAt, left);
        }
        Save(d);
    }

    public sealed record Game(string Name, long PlaceId, int Minutes);
    public sealed record Day(string Date, string Label, int Minutes);

    public sealed record Summary(int Today, int Week, int Month, int Total, int Streak, int DaysPlayed,
        List<Day> Days, List<Game> TopWeek, List<Game> TopAll);

    public static Summary GetSummary()
    {
        lock (Gate)
        {
            var d = Load();
            ImportHistory(d);
            var today = DateTime.Now.Date;
            int Sum(int daysBack) => (int)Math.Round(d.Days
                .Where(kv => DateTime.TryParse(kv.Key, out var day) && day > today.AddDays(-daysBack) && day <= today)
                .Sum(kv => kv.Value.Values.Sum()));

            var days = new List<Day>();
            string[] week = { "вс", "пн", "вт", "ср", "чт", "пт", "сб" };
            for (int i = 13; i >= 0; i--)
            {
                var day = today.AddDays(-i);
                var key = day.ToString("yyyy-MM-dd");
                int m = d.Days.TryGetValue(key, out var g) ? (int)Math.Round(g.Values.Sum()) : 0;
                days.Add(new Day(key, i == 0 ? "сег" : week[(int)day.DayOfWeek], m));
            }

            // Серия: сколько дней подряд (до сегодня или вчера) была хоть минута игры
            int streak = 0;
            var cursor = d.Days.TryGetValue(today.ToString("yyyy-MM-dd"), out var t0) && t0.Values.Sum() >= 1 ? today : today.AddDays(-1);
            while (d.Days.TryGetValue(cursor.ToString("yyyy-MM-dd"), out var g) && g.Values.Sum() >= 1)
            {
                streak++;
                cursor = cursor.AddDays(-1);
            }

            List<Game> Top(int daysBack) => d.Days
                .Where(kv => daysBack == 0 || (DateTime.TryParse(kv.Key, out var day) && day > today.AddDays(-daysBack)))
                .SelectMany(kv => kv.Value)
                .GroupBy(kv => kv.Key)
                .Select(g => new Game(d.Names.GetValueOrDefault(g.Key) ?? $"Место {d.Places.GetValueOrDefault(g.Key)}",
                    d.Places.GetValueOrDefault(g.Key), (int)Math.Round(g.Sum(x => x.Value))))
                .Where(g => g.Minutes > 0)
                .OrderByDescending(g => g.Minutes)
                .Take(8)
                .ToList();

            return new Summary(Sum(1), Sum(7), Sum(30), (int)Math.Round(d.Days.Sum(kv => kv.Value.Values.Sum())), streak,
                d.Days.Count(kv => kv.Value.Values.Sum() >= 1), days, Top(7), Top(0));
        }
    }

    public static void Clear()
    {
        lock (Gate)
            Save(new Data { ImportedHistory = true });
    }
}
