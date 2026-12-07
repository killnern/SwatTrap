using System.IO;

namespace SwatTrap.Core;

/// <summary>Все пути SwatTrap. Своя папка, отдельно от Roblox и Voidstrap.</summary>
public static class Paths
{
    public static string Base { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SwatTrap");

    public static string Versions => Path.Combine(Base, "Versions");
    public static string Downloads => Path.Combine(Base, "Downloads");
    public static string Mods => Path.Combine(Base, "Mods");
    public static string Backups => Path.Combine(Base, "Backups");
    public static string Logs => Path.Combine(Base, "Logs");
    public static string SettingsFile => Path.Combine(Base, "Settings.json");
    public static string StateFile => Path.Combine(Base, "State.json");

    /// <summary>Переносит данные из папки времён SwatBlox (клиент, настройки, моды), если она осталась.</summary>
    public static void MigrateFromSwatBlox()
    {
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SwatBlox");
        if (!Directory.Exists(old) || Directory.Exists(Base))
            return;
        try
        {
            Directory.Move(old, Base);
        }
        catch (IOException)
        {
            // Папка занята (например, открыт старый клиент) — начнём с чистой, клиент скачается заново.
        }
    }

    public static void EnsureCreated()
    {
        foreach (var dir in new[] { Base, Versions, Downloads, Mods, Backups, Logs })
            Directory.CreateDirectory(dir);
    }
}
