using System.IO;
using System.Text.RegularExpressions;

namespace SwatTrap.Core;

/// <summary>
/// Родные шрифты Roblox из установленного клиента (content\fonts): Builder Sans, классический Source Sans Pro и другие.
/// Их можно поставить вместо стандартного так же, как шрифт из Google Fonts.
/// </summary>
public static class RobloxFonts
{
    public sealed record Family(string F, string C, int[] W, bool Cy, int P, Dictionary<int, string> Files, string? Note);

    // Семейства с русскими буквами (проверено по файлам клиента).
    private static readonly HashSet<string> Cyrillic = new(StringComparer.OrdinalIgnoreCase)
    {
        "BuilderSans", "BuilderExtended", "BuilderMono", "SourceSansPro", "Roboto", "RobotoCondensed", "RobotoMono",
        "Montserrat", "Ubuntu", "Arimo", "Oswald", "Merriweather", "Nunito", "PressStart2P", "AmaticSC", "Jura", "Kalam",
    };

    private static readonly Dictionary<string, string> Notes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BuilderSans"] = "Оригинал — сейчас в Roblox",
        ["SourceSansPro"] = "Классический Roblox 2016–2022",
        ["Arimo"] = "Старый Arial из Roblox",
        ["BuilderExtended"] = "Широкий из новых меню Roblox",
    };

    private static readonly Regex FileRegex = new(@"^([A-Za-z0-9]+?)(?:-([A-Za-z\-]+))?\.(ttf|otf)$", RegexOptions.Compiled);

    private static readonly Dictionary<string, int> Weights = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Thin"] = 100, ["ExtraLight"] = 200, ["Light"] = 300, ["Regular"] = 400, ["Medium"] = 500,
        ["SemiBold"] = 600, ["Semibold"] = 600, ["Bold"] = 700, ["ExtraBold"] = 800, ["Black"] = 900,
    };

    private static readonly string[] Skip = { "Noto", "RobloxEmoji", "TwemojiMozilla", "SwatTrapCustom", "HWYGOTH", "zekton", "Guru" };

    public static string? Dir
    {
        get
        {
            var version = State.Load().InstalledVersion;
            if (string.IsNullOrEmpty(version)) return null;
            var dir = Path.Combine(Paths.Versions, version, "content", "fonts");
            return Directory.Exists(dir) ? dir : null;
        }
    }

    public static List<Family> List()
    {
        var dir = Dir;
        if (dir == null) return new();
        var map = new Dictionary<string, Dictionary<int, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(path);
            if (Skip.Any(s => name.StartsWith(s, StringComparison.OrdinalIgnoreCase))) continue;
            var m = FileRegex.Match(name);
            if (!m.Success) continue;
            var style = m.Groups[2].Success ? m.Groups[2].Value : "Regular";
            if (style.Contains("Angular")) style = style.Replace("Angular-", "").Replace("Angular", "Regular");
            if (!Weights.TryGetValue(style, out var w)) continue; // курсив и прочее
            var family = m.Groups[1].Value;
            if (!map.TryGetValue(family, out var files)) map[family] = files = new();
            files.TryAdd(w, name);
        }

        int Order(string f) => f.Equals("BuilderSans", StringComparison.OrdinalIgnoreCase) ? 0
            : f.Equals("SourceSansPro", StringComparison.OrdinalIgnoreCase) ? 1
            : Notes.ContainsKey(f) ? 2 : 3;

        return map
            .OrderBy(kv => Order(kv.Key)).ThenBy(kv => kv.Key)
            .Select((kv, i) => new Family(
                Pretty(kv.Key), "roblox", kv.Value.Keys.OrderBy(x => x).ToArray(), Cyrillic.Contains(kv.Key), i,
                kv.Value, Notes.TryGetValue(kv.Key, out var note) ? note : null))
            .ToList();
    }

    /// <summary>BuilderSans → Builder Sans, PressStart2P → Press Start 2P.</summary>
    private static string Pretty(string s) => Regex.Replace(Regex.Replace(s, "([a-z])([A-Z0-9])", "$1 $2"), "([0-9])([A-Z])", "$1$2");

    /// <summary>Полный путь к файлу шрифта клиента; только имена из папки fonts.</summary>
    public static string FilePath(string file)
    {
        var dir = Dir ?? throw new InvalidOperationException("Клиент Roblox ещё не установлен — запусти игру один раз.");
        if (string.IsNullOrEmpty(file) || file != Path.GetFileName(file) || !FileRegex.IsMatch(file))
            throw new ArgumentException("Странное имя файла");
        var path = Path.Combine(dir, file);
        return File.Exists(path) ? path : throw new FileNotFoundException("Такого шрифта в клиенте нет", file);
    }
}
