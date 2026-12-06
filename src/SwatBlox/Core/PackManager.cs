using System.IO;
using SwatBlox.Core.Textures;

namespace SwatBlox.Core;

/// <summary>
/// Встроенные паки (лежат рядом с exe в папке Packs) и пак «Мои текстуры»,
/// который собирается из картинок пользователя.
/// </summary>
public static class PackManager
{
    public const string CustomPackName = "Мои текстуры";

    /// <summary>Папка со встроенными паками рядом с SwatBlox.exe.</summary>
    public static string BundledPacksDir => Path.Combine(AppContext.BaseDirectory, "Packs");

    public static string CustomPackDir => Path.Combine(Paths.Mods, CustomPackName);

    /// <summary>Копирует встроенные паки в Mods, если их там ещё нет или они устарели.</summary>
    public static void InstallBundledPacks()
    {
        if (!Directory.Exists(BundledPacksDir))
            return;

        foreach (var source in Directory.GetDirectories(BundledPacksDir))
        {
            var name = Path.GetFileName(source);
            if (name.StartsWith('_'))
                continue; // служебные папки (превью и т.п.)

            var target = Path.Combine(Paths.Mods, name);
            try
            {
                CopyNewer(source, target);
            }
            catch (Exception ex)
            {
                Log.Write($"Не удалось установить встроенный пак «{name}»: {ex.Message}");
            }
        }
    }

    /// <summary>Импорт пака из любой папки (структура как у клиента).</summary>
    public static string ImportPack(string folder)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Не удалось определить имя пака");

        var target = Path.Combine(Paths.Mods, name);
        CopyNewer(folder, target);
        Log.Write($"Импортирован пак «{name}»");
        return name;
    }

    /// <summary>Конвертирует картинку в слот пака «Мои текстуры».</summary>
    public static void SetCustomTexture(TextureSlot slot, string imagePath)
    {
        var output = Path.Combine(CustomPackDir, slot.ClientPath.Replace('/', Path.DirectorySeparatorChar));
        TextureConverter.Convert(imagePath, slot, output);
        Log.Write($"Текстура «{slot.Title}» ← {Path.GetFileName(imagePath)}");
    }

    public static bool HasCustomTexture(TextureSlot slot) =>
        File.Exists(Path.Combine(CustomPackDir, slot.ClientPath.Replace('/', Path.DirectorySeparatorChar)));

    public static void ResetCustomTexture(TextureSlot slot)
    {
        var file = Path.Combine(CustomPackDir, slot.ClientPath.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(file))
            File.Delete(file);
    }

    private static void CopyNewer(string sourceDir, string targetDir)
    {
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(targetDir, rel);
            if (File.Exists(dest) && File.GetLastWriteTimeUtc(dest) >= File.GetLastWriteTimeUtc(file)
                                  && new FileInfo(dest).Length == new FileInfo(file).Length)
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }
}
