using System.IO;
using SwatTrap.Core.Textures;

namespace SwatTrap.Core;

/// <summary>
/// Встроенные паки (лежат рядом с exe в папке Packs) и пак «Мои моды»,
/// который собирается из картинок пользователя.
/// </summary>
public static class PackManager
{
    public const string CustomPackName = "Мои моды";

    /// <summary>Папка со встроенными паками рядом с SwatTrap.exe.</summary>
    public static string BundledPacksDir => Path.Combine(AppContext.BaseDirectory, "Packs");

    public static string CustomPackDir => Path.Combine(Paths.Mods, CustomPackName);

    /// <summary>Копирует встроенные паки в Mods, если их там ещё нет или они устарели.</summary>
    public static void InstallBundledPacks()
    {
        if (!Directory.Exists(BundledPacksDir))
            return;

        RemoveMisinstalledPacks();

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

    /// <summary>
    /// Одна сборка клала наборы курсоров и экран загрузки прямо в Packs\ без служебной папки,
    /// и они ставились в Mods как текстурные паки. Убираем их оттуда.
    /// </summary>
    private static void RemoveMisinstalledPacks()
    {
        var names = new List<string>();
        var cursors = Path.Combine(BundledPacksDir, "_cursors");
        if (Directory.Exists(cursors))
            names.AddRange(Directory.GetDirectories(cursors).Select(Path.GetFileName)!);
        if (Directory.Exists(Path.Combine(BundledPacksDir, "_loading", "SwatTrap")))
            names.Add("SwatTrap");

        foreach (var name in names)
        {
            var stray = Path.Combine(Paths.Mods, name);
            var bundled = Path.Combine(BundledPacksDir, name);
            if (!Directory.Exists(stray) || Directory.Exists(bundled))
                continue; // настоящий встроенный пак с таким именем не трогаем
            // Только если внутри одни png — так пак пользователя с тем же именем уцелеет.
            if (Directory.EnumerateFiles(stray, "*", SearchOption.AllDirectories).Any(f => !f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
                continue;
            try
            {
                Directory.Delete(stray, true);
                Log.Write($"Убран ошибочно установленный пак «{name}»");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"Не удалось убрать пак «{name}»: {ex.Message}");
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

    /// <summary>Полный путь файла внутри пака «Мои моды» по пути клиента (через /).</summary>
    public static string CustomFile(string clientPath) =>
        Path.Combine(CustomPackDir, clientPath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Кладёт готовый файл (звук, курсор) в пак «Мои моды» без конвертации.</summary>
    public static void SetCustomFile(string clientPath, string sourceFile)
    {
        var target = CustomFile(clientPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(sourceFile, target, overwrite: true);
        Log.Write($"Файл {clientPath} ← {Path.GetFileName(sourceFile)}");
    }

    public static bool HasCustomFile(string clientPath) => File.Exists(CustomFile(clientPath));

    public static void ResetCustomFile(string clientPath)
    {
        var file = CustomFile(clientPath);
        if (File.Exists(file))
            File.Delete(file);
    }

    /// <summary>Конвертирует картинку в слот пака «Мои моды».</summary>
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
