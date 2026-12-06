using System.Windows;
using SwatBlox.Core;

namespace SwatBlox;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Paths.EnsureCreated();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write($"Необработанная ошибка: {args.Exception}");
            MessageBox.Show(args.Exception.Message, "SwatBlox — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        // Фоновый процесс мультизапуска: держит «замок» Roblox, пока открыты клиенты. Без окон.
        if (e.Args.Contains(MultiInstance.HolderArg, StringComparer.OrdinalIgnoreCase))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = Task.Run(async () =>
            {
                int code = await MultiInstance.RunHolderAsync();
                await Dispatcher.InvokeAsync(() => Shutdown(code));
            });
            return;
        }

        // Служебный режим: SwatBlox.exe --convert <id слота> <картинка> <выход.dds>
        int convertIndex = Array.FindIndex(e.Args, a => a.Equals("--convert", StringComparison.OrdinalIgnoreCase));
        if (convertIndex >= 0 && convertIndex + 3 < e.Args.Length)
        {
            int code = 0;
            try
            {
                var slot = Core.Textures.TextureSlots.All.First(s => s.Id == e.Args[convertIndex + 1]);
                Core.Textures.TextureConverter.Convert(e.Args[convertIndex + 2], slot, e.Args[convertIndex + 3]);
            }
            catch (Exception ex)
            {
                Log.Write($"convert: ОШИБКА {ex}");
                code = 1;
            }
            Shutdown(code);
            return;
        }

        // Служебный режим для проверки: установить/обновить клиент и применить настройки без запуска игры.
        if (e.Args.Contains("--prepare-only", StringComparer.OrdinalIgnoreCase))
        {
            _ = PrepareOnlyAsync();
            return;
        }

        // Вызов с сайта: SwatBlox.exe -player "roblox-player:1+launchmode:play+..."
        var playerIndex = Array.FindIndex(e.Args, a => a.Equals("-player", StringComparison.OrdinalIgnoreCase));
        if (playerIndex >= 0 && playerIndex + 1 < e.Args.Length)
            MainWindow = new LaunchWindow(e.Args[playerIndex + 1]);
        else
            MainWindow = new MainWindow();

        MainWindow.Show();
    }

    private bool _monitorRunning;

    public static new App Current => (App)Application.Current;

    /// <summary>
    /// Запускает фоновое слежение за игрой (регион сервера, Discord), если оно включено.
    /// Пока Roblox открыт, SwatBlox продолжает работать даже после закрытия своих окон.
    /// </summary>
    public void BeginSessionMonitor(System.Diagnostics.Process? roblox, DateTime startedAt)
    {
        var settings = Settings.Load();
        if (roblox == null || _monitorRunning || !Core.Activity.SessionMonitor.IsNeeded(settings))
            return;

        _monitorRunning = true;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var monitor = new Core.Activity.SessionMonitor(settings,
            (title, body) => Dispatcher.BeginInvoke(() => ToastWindow.Show(title, body)));

        Task.Run(async () =>
        {
            try
            {
                await monitor.RunAsync(roblox, startedAt);
            }
            catch (Exception ex)
            {
                Log.Write($"SessionMonitor упал: {ex}");
            }
            await Dispatcher.InvokeAsync(() =>
            {
                _monitorRunning = false;
                TryShutdown();
            });
        });
    }

    /// <summary>Закрывает приложение, если нет ни видимых окон, ни слежения за игрой.</summary>
    public void TryShutdown()
    {
        // В обычном режиме WPF сам закрывает приложение вместе с главным окном.
        if (_monitorRunning || ShutdownMode != ShutdownMode.OnExplicitShutdown)
            return;
        bool anyWindow = Windows.OfType<Window>().Any(w => w.IsVisible && w is not ToastWindow);
        if (!anyWindow)
            Shutdown();
    }

    private async Task PrepareOnlyAsync()
    {
        int code = 0;
        try
        {
            var progress = new Progress<LauncherProgress>(p => Log.Write($"{p.Percent:0}% {p.Status}"));
            await new Launcher().LaunchAsync(null, progress, startClient: false);
            Log.Write("prepare-only: OK");
        }
        catch (Exception ex)
        {
            Log.Write($"prepare-only: ОШИБКА {ex}");
            code = 1;
        }
        Shutdown(code);
    }
}
