using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace SwatBlox.Core;

public sealed record LauncherProgress(string Status, double Percent);

public sealed record PackageInfo(string Name, string Md5, long PackedSize, long UnpackedSize);

/// <summary>Скачивает и обновляет официальный клиент Roblox в папку SwatBlox.</summary>
public sealed class ClientInstaller
{
    private const string VersionUrl = "https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer";
    private const string CdnBase = "https://setup.rbxcdn.com/";

    /// <summary>Куда распаковывается каждый пакет внутри папки версии.</summary>
    private static readonly Dictionary<string, string> PackageDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RobloxApp.zip"] = "",
        ["WebView2.zip"] = "",
        ["WebView2RuntimeInstaller.zip"] = "WebView2RuntimeInstaller",
        ["shaders.zip"] = "shaders",
        ["ssl.zip"] = "ssl",

        ["content-avatar.zip"] = "content/avatar",
        ["content-configs.zip"] = "content/configs",
        ["content-fonts.zip"] = "content/fonts",
        ["content-sky.zip"] = "content/sky",
        ["content-sounds.zip"] = "content/sounds",
        ["content-textures2.zip"] = "content/textures",
        ["content-models.zip"] = "content/models",

        ["content-platform-fonts.zip"] = "PlatformContent/pc/fonts",
        ["content-platform-dictionaries.zip"] = "PlatformContent/pc/shared_compression_dictionaries",
        ["content-terrain.zip"] = "PlatformContent/pc/terrain",
        ["content-textures3.zip"] = "PlatformContent/pc/textures",

        ["extracontent-luapackages.zip"] = "ExtraContent/LuaPackages",
        ["extracontent-translations.zip"] = "ExtraContent/translations",
        ["extracontent-models.zip"] = "ExtraContent/models",
        ["extracontent-textures.zip"] = "ExtraContent/textures",
        ["extracontent-places.zip"] = "ExtraContent/places",
    };

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SwatBlox/0.1");
        return http;
    }

    public static string VersionDir(string version) => Path.Combine(Paths.Versions, version);

    public static string PlayerExe(string version) => Path.Combine(VersionDir(version), "RobloxPlayerBeta.exe");

    public async Task<string> GetLatestVersionAsync(CancellationToken ct = default)
    {
        using var stream = await Http.GetStreamAsync(VersionUrl, ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var version = doc.RootElement.GetProperty("clientVersionUpload").GetString();
        if (string.IsNullOrWhiteSpace(version) || !version.StartsWith("version-"))
            throw new InvalidDataException($"Странный ответ сервера версий: {version}");
        return version;
    }

    public async Task<List<PackageInfo>> GetManifestAsync(string version, CancellationToken ct = default)
    {
        var text = await Http.GetStringAsync($"{CdnBase}{version}-rbxPkgManifest.txt", ct);
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines[0] != "v0")
            throw new InvalidDataException("Неизвестный формат rbxPkgManifest");

        var packages = new List<PackageInfo>();
        // После "v0" идут блоки по 4 строки: имя, md5, размер в архиве, размер распакованный.
        for (int i = 1; i + 3 < lines.Length; i += 4)
        {
            packages.Add(new PackageInfo(lines[i], lines[i + 1], long.Parse(lines[i + 2]), long.Parse(lines[i + 3])));
        }
        return packages;
    }

    /// <summary>Проверяет, что версия установлена и цела (exe на месте).</summary>
    public static bool IsInstalled(string version) => File.Exists(PlayerExe(version));

    /// <summary>Устанавливает версию, если её ещё нет. Возвращает true, если была установка.</summary>
    public async Task<bool> EnsureInstalledAsync(string version, IProgress<LauncherProgress> progress, CancellationToken ct = default)
    {
        if (IsInstalled(version))
            return false;

        Paths.EnsureCreated();
        progress.Report(new("Получаю список файлов клиента…", 0));
        var manifest = await GetManifestAsync(version, ct);

        var packages = manifest.Where(p => p.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        var unknown = packages.Where(p => !PackageDirs.ContainsKey(p.Name)).Select(p => p.Name).ToList();
        if (unknown.Count > 0)
            Log.Write($"Неизвестные пакеты (пропущены): {string.Join(", ", unknown)}");
        packages = packages.Where(p => PackageDirs.ContainsKey(p.Name)).ToList();

        long total = packages.Sum(p => p.PackedSize);
        long done = 0;

        var tempDir = VersionDir(version) + ".partial";
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
        Directory.CreateDirectory(tempDir);

        // Скачиваем параллельно (до 4 одновременно).
        using var gate = new SemaphoreSlim(4);
        var downloads = packages.Select(async pkg =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var file = await DownloadPackageAsync(version, pkg, bytes =>
                {
                    var now = Interlocked.Add(ref done, bytes);
                    progress.Report(new($"Скачиваю клиент Roblox… {now / 1048576} / {total / 1048576} МБ",
                        total == 0 ? 0 : now * 85.0 / total));
                }, ct);
                return (pkg, file);
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        var files = await Task.WhenAll(downloads);

        int extracted = 0;
        foreach (var (pkg, file) in files)
        {
            ct.ThrowIfCancellationRequested();
            progress.Report(new($"Распаковываю {pkg.Name}…", 85 + extracted * 14.0 / files.Length));
            ExtractSafe(file, Path.Combine(tempDir, PackageDirs[pkg.Name]));
            extracted++;
        }

        File.WriteAllText(Path.Combine(tempDir, "AppSettings.xml"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n\t<ContentFolder>content</ContentFolder>\r\n\t<BaseUrl>http://www.roblox.com</BaseUrl>\r\n</Settings>\r\n");

        if (!File.Exists(Path.Combine(tempDir, "RobloxPlayerBeta.exe")))
            throw new InvalidDataException("После распаковки нет RobloxPlayerBeta.exe");

        var finalDir = VersionDir(version);
        if (Directory.Exists(finalDir))
            Directory.Delete(finalDir, true);
        Directory.Move(tempDir, finalDir);

        // Скачанные zip больше не нужны.
        foreach (var (_, file) in files)
            TryDelete(file);

        progress.Report(new("Клиент установлен", 100));
        Log.Write($"Установлена версия {version}");
        return true;
    }

    private async Task<string> DownloadPackageAsync(string version, PackageInfo pkg, Action<long> onBytes, CancellationToken ct)
    {
        var target = Path.Combine(Paths.Downloads, pkg.Md5 + ".zip");

        // Уже скачан и цел — не качаем заново.
        if (File.Exists(target) && await Md5Async(target, ct) == pkg.Md5)
        {
            onBytes(pkg.PackedSize);
            return target;
        }

        const int attempts = 3;
        for (int attempt = 1; ; attempt++)
        {
            long reported = 0;
            try
            {
                using (var response = await Http.GetAsync($"{CdnBase}{version}-{pkg.Name}", HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();
                    await using var input = await response.Content.ReadAsStreamAsync(ct);
                    await using var output = File.Create(target);
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await input.ReadAsync(buffer, ct)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), ct);
                        reported += read;
                        onBytes(read);
                    }
                }

                var actual = await Md5Async(target, ct);
                if (actual != pkg.Md5)
                    throw new InvalidDataException($"{pkg.Name}: MD5 не совпал ({actual} вместо {pkg.Md5})");
                return target;
            }
            catch (Exception ex) when (attempt < attempts && ex is not OperationCanceledException)
            {
                Log.Write($"Ошибка скачивания {pkg.Name} (попытка {attempt}): {ex.Message}");
                onBytes(-reported);
                TryDelete(target);
                await Task.Delay(1000 * attempt, ct);
            }
        }
    }

    /// <summary>Распаковка с защитой от путей вида ..\..\ внутри архива.</summary>
    private static void ExtractSafe(string zipFile, string destination)
    {
        var root = Path.GetFullPath(destination);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
            root += Path.DirectorySeparatorChar;

        using var zip = ZipFile.OpenRead(zipFile);
        foreach (var entry in zip.Entries)
        {
            // В архивах Roblox пути с обратными слешами, бывают и пустые записи вида "\".
            var relative = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (relative.Length == 0)
                continue;

            var target = Path.GetFullPath(Path.Combine(root, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Подозрительный путь в архиве: {entry.FullName}");

            if (relative.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static async Task<string> Md5Async(string file, CancellationToken ct)
    {
        await using var stream = File.OpenRead(file);
        var hash = await MD5.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>Удаляет старые версии, кроме текущей.</summary>
    public static void CleanupOldVersions(string keepVersion)
    {
        if (!Directory.Exists(Paths.Versions))
            return;
        foreach (var dir in Directory.GetDirectories(Paths.Versions))
        {
            var name = Path.GetFileName(dir);
            if (string.Equals(name, keepVersion, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                Directory.Delete(dir, true);
                Log.Write($"Удалена старая версия {name}");
            }
            catch (Exception ex)
            {
                // Может быть занята запущенным клиентом — удалим в следующий раз.
                Log.Write($"Не удалось удалить {name}: {ex.Message}");
            }
        }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch { /* не критично */ }
    }
}
