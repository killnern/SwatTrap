using System.Diagnostics;
using System.IO;

namespace SwatBlox.Core;

/// <summary>Полный цикл запуска: версия → установка → FastFlags → моды → старт клиента.</summary>
public sealed class Launcher
{
    private readonly ClientInstaller _installer = new();

    /// <summary>Предупреждение после запуска (например, мультизапуск сейчас невозможен).</summary>
    public string? Warning { get; private set; }

    /// <param name="launchUri">Ссылка с сайта (roblox-player:… или roblox://…). null — просто открыть приложение Roblox.</param>
    /// <param name="startClient">false — только подготовить клиент (для проверки), не запуская игру.</param>
    /// <returns>Процесс клиента Roblox (null, если запуск не требовался).</returns>
    public async Task<Process?> LaunchAsync(string? launchUri, IProgress<LauncherProgress> progress,
        CancellationToken ct = default, bool startClient = true)
    {
        Paths.EnsureCreated();
        var settings = Settings.Load();
        var state = State.Load();

        progress.Report(new("Проверяю версию Roblox…", 0));
        string version;
        try
        {
            version = await _installer.GetLatestVersionAsync(ct);
        }
        catch (Exception ex) when (state.InstalledVersion != null && ClientInstaller.IsInstalled(state.InstalledVersion))
        {
            // Нет интернета до сервера версий — запускаем то, что есть.
            Log.Write($"Не удалось узнать версию, запускаю установленную: {ex.Message}");
            version = state.InstalledVersion;
        }

        bool freshInstall = await _installer.EnsureInstalledAsync(version, progress, ct);
        if (freshInstall || state.InstalledVersion != version)
        {
            // Новая папка версии — старых модов в ней нет.
            state.InstalledVersion = version;
            state.ModdedFiles.Clear();
            state.Save();
        }

        // Если уже открыт клиент этой версии, его файлы заняты — настройки и моды уже применены им.
        bool clientRunning = MultiInstance.RunningClients() > 0 && !freshInstall;
        if (!clientRunning)
        {
            progress.Report(new("Применяю FastFlags…", 100));
            FastFlagManager.Apply(version, settings.FastFlags);

            progress.Report(new("Применяю моды…", 100));
            PackManager.InstallBundledPacks();
            FontManager.Apply(version, settings.CustomFont);

            // Шрифт живёт в паке «Мои моды» — без него замена не применится.
            var mods = settings.EnabledMods.ToList();
            if (settings.CustomFont != null && !mods.Contains(PackManager.CustomPackName))
                mods.Add(PackManager.CustomPackName);
            ModManager.Apply(version, mods, state);
        }
        else
        {
            Log.Write("Roblox уже открыт — FastFlags и моды не трогаю");
        }

        if (startClient && settings.MultiInstance)
        {
            Warning = await MultiInstance.EnsureHolderAsync();
            if (Warning != null)
                Log.Write($"Мультизапуск: {Warning}");
        }

        // Если SwatBlox — основной лаунчер, держим регистрацию свежей.
        var self = Environment.ProcessPath;
        if (self != null && ProtocolRegistrar.IsRegistered(self))
            ProtocolRegistrar.Register(self, state);

        Process? client = null;
        if (startClient)
        {
            progress.Report(new("Запускаю Roblox…", 100));
            client = StartClient(version, launchUri);
        }

        ClientInstaller.CleanupOldVersions(version);
        return client;
    }

    private static Process? StartClient(string version, string? launchUri)
    {
        var exe = ClientInstaller.PlayerExe(version);
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
        };

        if (!string.IsNullOrWhiteSpace(launchUri))
            info.ArgumentList.Add(launchUri);
        else
            info.ArgumentList.Add("--app");

        Log.Write($"Старт: {exe} {(launchUri == null ? "--app" : "<ссылка запуска>")}");
        return Process.Start(info);
    }
}
