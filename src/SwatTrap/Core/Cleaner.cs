using System.IO;

namespace SwatTrap.Core;

/// <summary>
/// Очистка мусора: логи и кэш Roblox, старые версии клиента, загрузки и старые логи SwatTrap.
/// Удаляется только содержимое этих папок; занятые файлы пропускаются.
/// </summary>
public static class Cleaner
{
    public sealed record Item(string Id, string Title, string Description, long Bytes, bool NeedsClosedRoblox);

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string RobloxLogs => Path.Combine(LocalAppData, "Roblox", "logs");
    private static string RobloxTemp => Path.Combine(Path.GetTempPath(), "Roblox");

    private static IEnumerable<string> OldVersions()
    {
        var keep = State.Load().InstalledVersion;
        return Directory.Exists(Paths.Versions)
            ? Directory.GetDirectories(Paths.Versions).Where(d => !string.Equals(Path.GetFileName(d), keep, StringComparison.OrdinalIgnoreCase))
            : Enumerable.Empty<string>();
    }

    /// <summary>Логи SwatTrap, кроме текущего и пяти последних.</summary>
    private static IEnumerable<string> OldLogs() =>
        Directory.Exists(Paths.Logs)
            ? new DirectoryInfo(Paths.Logs).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).Skip(5).Select(f => f.FullName)
            : Enumerable.Empty<string>();

    public static List<Item> Scan() => new()
    {
        new("roblox-logs", "Логи Roblox", "Текстовые логи клиента. Нужны только для отладки.", DirSize(RobloxLogs), true),
        new("roblox-cache", "Кэш Roblox", "Временные файлы клиента. Roblox скачает нужное заново.", DirSize(RobloxTemp), true),
        new("old-versions", "Старые версии клиента", "Папки прошлых версий Roblox, кроме текущей.", OldVersions().Sum(DirSize), false),
        new("downloads", "Загрузки SwatTrap", "Скачанные пакеты клиента после установки.", DirSize(Paths.Downloads), false),
        new("swattrap-logs", "Старые логи SwatTrap", "Остаются пять последних.", OldLogs().Sum(f => new FileInfo(f).Length), false),
    };

    /// <summary>Чистит выбранное. Возвращает, сколько байт освобождено.</summary>
    public static long Clean(IEnumerable<string> ids, bool robloxRunning)
    {
        long freed = 0;
        foreach (var id in ids)
        {
            switch (id)
            {
                case "roblox-logs" when !robloxRunning: freed += EmptyDir(RobloxLogs); break;
                case "roblox-cache" when !robloxRunning: freed += EmptyDir(RobloxTemp); break;
                case "old-versions":
                    foreach (var d in OldVersions()) freed += DeleteDir(d);
                    break;
                case "downloads": freed += EmptyDir(Paths.Downloads); break;
                case "swattrap-logs":
                    foreach (var f in OldLogs()) freed += DeleteFile(f);
                    break;
            }
        }
        Log.Write($"Очистка: освобождено {freed / 1024 / 1024} МБ");
        return freed;
    }

    private static long DirSize(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long size = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                try { size += new FileInfo(f).Length; } catch (IOException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return size;
    }

    private static long DeleteFile(string f)
    {
        try
        {
            long len = new FileInfo(f).Length;
            File.Delete(f);
            return len;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0; // файл занят — пропускаем
        }
    }

    /// <summary>Удаляет всё внутри папки, саму папку оставляет.</summary>
    private static long EmptyDir(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long freed = 0;
        foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList())
            freed += DeleteFile(f);
        foreach (var d in Directory.GetDirectories(dir))
        {
            try { Directory.Delete(d, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return freed;
    }

    private static long DeleteDir(string dir)
    {
        long freed = EmptyDir(dir);
        try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return freed;
    }
}
