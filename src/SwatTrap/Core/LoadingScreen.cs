using System.IO;

namespace SwatTrap.Core;

/// <summary>
/// Экран загрузки Roblox в стиле SwatTrap: логотип, крутилки и тёмный фон из Packs\_loading\SwatTrap
/// кладутся в пак «Мои моды» по тем же путям, что в клиенте. Если у игры свой экран загрузки — Roblox покажет его.
/// </summary>
public static class LoadingScreen
{
    private static string SourceDir => Path.Combine(PackManager.BundledPacksDir, "_loading", "SwatTrap");

    private static IEnumerable<(string ClientPath, string File)> Files() =>
        Directory.Exists(SourceDir)
            ? Directory.EnumerateFiles(SourceDir, "*.png", SearchOption.AllDirectories)
                .Select(f => (Path.GetRelativePath(SourceDir, f).Replace('\\', '/'), f))
            : Enumerable.Empty<(string, string)>();

    public static bool Available => Files().Any();

    /// <summary>Включён, если все файлы набора лежат в «Моих модах».</summary>
    public static bool IsOn
    {
        get
        {
            var files = Files().ToList();
            return files.Count > 0 && files.All(x => PackManager.HasCustomFile(x.ClientPath));
        }
    }

    public static void Apply()
    {
        foreach (var (clientPath, file) in Files())
            PackManager.SetCustomFile(clientPath, file);
    }

    public static void Reset()
    {
        foreach (var (clientPath, _) in Files())
            PackManager.ResetCustomFile(clientPath);
    }
}
