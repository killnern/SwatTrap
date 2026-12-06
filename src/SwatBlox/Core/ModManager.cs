using System.IO;

namespace SwatBlox.Core;

/// <summary>
/// Моды — это папки в %LocalAppData%\SwatBlox\Mods\&lt;имя пака&gt;, повторяющие структуру клиента.
/// Например: Mods\HDPlastic\PlatformContent\pc\textures\plastic\diffuse.dds
/// Перед заменой оригинал сохраняется в Backups, поэтому любой мод можно выключить без переустановки.
/// </summary>
public static class ModManager
{
    /// <summary>Эти файлы принадлежат другим частям SwatBlox — моды их не трогают.</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        Normalize(Path.Combine("ClientSettings", "ClientAppSettings.json")),
        "AppSettings.xml",
    };

    public static IReadOnlyList<string> AvailableMods()
    {
        Paths.EnsureCreated();
        return Directory.GetDirectories(Paths.Mods).Select(Path.GetFileName).OfType<string>().OrderBy(n => n).ToList();
    }

    public static void Apply(string version, IReadOnlyList<string> enabledMods, State state)
    {
        var clientDir = ClientInstaller.VersionDir(version);
        var backupDir = Path.Combine(Paths.Backups, version);

        // 1. Откатываем всё, что меняли в прошлый раз.
        foreach (var rel in state.ModdedFiles)
        {
            var target = Path.Combine(clientDir, rel);
            var backup = Path.Combine(backupDir, rel);
            try
            {
                if (File.Exists(backup))
                    File.Copy(backup, target, overwrite: true);
                else if (File.Exists(target))
                    File.Delete(target); // Файл добавлен модом — оригинала не было.
            }
            catch (Exception ex)
            {
                Log.Write($"Не удалось откатить {rel}: {ex.Message}");
            }
        }
        state.ModdedFiles.Clear();

        // 2. Накатываем включённые моды по порядку (поздние перекрывают ранние).
        var modded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in enabledMods)
        {
            var modDir = Path.Combine(Paths.Mods, mod);
            if (!Directory.Exists(modDir))
            {
                Log.Write($"Мод «{mod}» не найден, пропускаю");
                continue;
            }

            foreach (var source in Directory.EnumerateFiles(modDir, "*", SearchOption.AllDirectories))
            {
                var rel = Normalize(Path.GetRelativePath(modDir, source));
                if (Protected.Contains(rel) || rel.StartsWith(".."))
                    continue;

                var target = Path.Combine(clientDir, rel);
                var backup = Path.Combine(backupDir, rel);

                // Бэкапим оригинал только один раз — пока он ещё не тронут.
                if (!modded.Contains(rel) && File.Exists(target) && !File.Exists(backup))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Copy(target, backup);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
                modded.Add(rel);
            }
            Log.Write($"Мод «{mod}» применён");
        }

        state.ModdedFiles = modded.ToList();
        state.Save();
        CleanupOldBackups(version);
    }

    private static string Normalize(string rel) => rel.Replace('/', Path.DirectorySeparatorChar);

    private static void CleanupOldBackups(string version)
    {
        foreach (var dir in Directory.GetDirectories(Paths.Backups))
        {
            if (string.Equals(Path.GetFileName(dir), version, StringComparison.OrdinalIgnoreCase))
                continue;
            try { Directory.Delete(dir, true); } catch { /* в следующий раз */ }
        }
    }
}
