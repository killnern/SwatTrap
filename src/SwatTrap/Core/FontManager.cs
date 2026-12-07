using System.IO;
using System.Text.Json.Nodes;

namespace SwatTrap.Core;

/// <summary>
/// Замена шрифтов Roblox. Шрифт копируется в content/fonts/SwatTrapCustom.*, а описания семейств
/// (content/fonts/families/*.json) переписываются так, чтобы все начертания указывали на него.
/// Всё кладётся в пак «Мои моды», поэтому откатывается как обычный мод.
/// </summary>
public static class FontManager
{
    private const string CustomFontBaseName = "SwatTrapCustom";

    /// <summary>Шрифты интерфейса самого Roblox (меню, чат, таблица игроков и т.д.).</summary>
    private static readonly HashSet<string> InterfaceFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        "BuilderSans", "BuilderExtended", "BuilderMono", "SourceSansPro", "LegacyArial", "LegacyArimo", "Arimo",
    };

    /// <summary>Без этих семейств пропадут иероглифы и эмодзи.</summary>
    private static readonly HashSet<string> NeverReplace = new(StringComparer.OrdinalIgnoreCase)
    {
        "NotoSansCJKFallback",
    };

    public static string FontsStore => Path.Combine(Paths.Base, "Fonts");

    private static string PackFontsDir => Path.Combine(PackManager.CustomPackDir, "content", "fonts");
    private static string PackFamiliesDir => Path.Combine(PackFontsDir, "families");

    /// <summary>Сохраняет выбранный файл шрифта у себя (оригинал пользователя может потом исчезнуть).</summary>
    public static CustomFontSettings Import(string sourceFile, FontScope scope)
    {
        var ext = Path.GetExtension(sourceFile).ToLowerInvariant();
        if (ext != ".ttf" && ext != ".otf")
            throw new InvalidDataException("Нужен шрифт в формате .ttf или .otf");

        Directory.CreateDirectory(FontsStore);
        var stored = Path.Combine(FontsStore, Path.GetFileName(sourceFile));
        File.Copy(sourceFile, stored, overwrite: true);

        return new CustomFontSettings
        {
            FontFile = stored,
            DisplayName = Path.GetFileNameWithoutExtension(sourceFile),
            Scope = scope,
        };
    }

    /// <summary>
    /// Пересобирает файлы шрифта в паке «Мои моды» под текущую версию клиента.
    /// Вызывается при каждом запуске до применения модов.
    /// </summary>
    public static void Apply(string version, CustomFontSettings? font)
    {
        // Старые файлы шрифта из пака убираем всегда — набор семейств мог измениться.
        if (Directory.Exists(PackFamiliesDir))
            Directory.Delete(PackFamiliesDir, true);
        if (Directory.Exists(PackFontsDir))
            foreach (var old in Directory.GetFiles(PackFontsDir, CustomFontBaseName + ".*"))
                File.Delete(old);

        if (font == null || !File.Exists(font.FontFile))
            return;

        var ext = Path.GetExtension(font.FontFile).ToLowerInvariant();
        var fileName = CustomFontBaseName + ext;
        Directory.CreateDirectory(PackFamiliesDir);
        File.Copy(font.FontFile, Path.Combine(PackFontsDir, fileName), overwrite: true);

        int patched = 0;
        foreach (var original in OriginalFamilyFiles(version))
        {
            var family = Path.GetFileNameWithoutExtension(original);
            if (NeverReplace.Contains(family))
                continue;
            if (font.Scope == FontScope.Interface && !InterfaceFamilies.Contains(family))
                continue;

            var json = JsonNode.Parse(File.ReadAllText(original));
            if (json?["faces"] is not JsonArray faces)
                continue;

            foreach (var face in faces.OfType<JsonObject>())
                face["assetId"] = $"rbxasset://fonts/{fileName}";

            File.WriteAllText(Path.Combine(PackFamiliesDir, Path.GetFileName(original)),
                json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            patched++;
        }

        Log.Write($"Шрифт «{font.DisplayName}»: изменено семейств {patched}");
    }

    /// <summary>Нетронутые описания семейств: из бэкапа модов, если файл уже подменялся, иначе из клиента.</summary>
    private static IEnumerable<string> OriginalFamilyFiles(string version)
    {
        var clientFamilies = Path.Combine(ClientInstaller.VersionDir(version), "content", "fonts", "families");
        var backupFamilies = Path.Combine(Paths.Backups, version, "content", "fonts", "families");
        if (!Directory.Exists(clientFamilies))
            yield break;

        foreach (var file in Directory.GetFiles(clientFamilies, "*.json"))
        {
            var backup = Path.Combine(backupFamilies, Path.GetFileName(file));
            yield return File.Exists(backup) ? backup : file;
        }
    }
}
