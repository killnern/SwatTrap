using System.Windows;
using SwatTrap.Core;

namespace SwatTrap;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Paths.MigrateFromSwatBlox();
        Paths.EnsureCreated();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write($"Необработанная ошибка: {args.Exception}");
            MessageBox.Show(args.Exception.Message, "SwatTrap — ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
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

        // Служебный режим: SwatTrap.exe --convert <id слота> <картинка> <выход.dds>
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

        // Если SwatTrap — основной Roblox, держим ссылки за собой: путь мог смениться,
        // а официальный лаунчер или другой бутстраппер мог перехватить их себе.
        ProtocolRegistrar.EnsureDefault();

        // Вызов с сайта: SwatTrap.exe -player "roblox-player:1+launchmode:play+..."
        var playerIndex = Array.FindIndex(e.Args, a => a.Equals("-player", StringComparison.OrdinalIgnoreCase));
        MainWindow = playerIndex >= 0 && playerIndex + 1 < e.Args.Length
            ? new ShellWindow(e.Args[playerIndex + 1])
            : new ShellWindow();

        MainWindow.Show();
        Tray = new TrayIcon();
        KeyMacro.Configure(Settings.Load());
    }

    private bool _monitorRunning;

    public TrayIcon? Tray { get; private set; }

    protected override void OnExit(ExitEventArgs e)
    {
        Tray?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Показывает главное окно (или создаёт новое, если его закрыли).</summary>
    public void ShowMain()
    {
        var w = Windows.OfType<ShellWindow>().FirstOrDefault();
        if (w == null)
        {
            w = new ShellWindow();
            MainWindow = w;
            w.Show();
        }
        else
        {
            w.RestoreFromTray();
        }
        w.Activate();
    }

    /// <summary>Запуск игры из меню трея, без окна.</summary>
    public async Task LaunchFromTrayAsync(string? uri)
    {
        try
        {
            Tray?.Notify("SwatTrap", "Запускаю Roblox…");
            var started = DateTime.Now;
            var launcher = new Launcher();
            var roblox = await launcher.LaunchAsync(uri, new Progress<LauncherProgress>(_ => { }));
            BoostPriority(roblox);
            BeginSessionMonitor(roblox, started);
        }
        catch (Exception ex)
        {
            Log.Write($"Запуск из трея: {ex}");
            ToastWindow.Show("Не удалось запустить", ex.Message);
        }
    }

    /// <summary>Повышенный приоритет Roblox, если он включён в настройках.</summary>
    public static void BoostPriority(System.Diagnostics.Process? roblox)
    {
        if (roblox == null || !Settings.Load().BoostPriority)
            return;
        try
        {
            roblox.PriorityClass = System.Diagnostics.ProcessPriorityClass.AboveNormal;
        }
        catch (Exception ex)
        {
            Log.Write($"Не удалось поднять приоритет Roblox: {ex.Message}");
        }
    }

    /// <summary>«Выйти» из трея: закрыть окна без анимации и завершить процесс.</summary>
    public void ExitAll()
    {
        foreach (var w in Windows.OfType<ShellWindow>().ToList())
            w.ForceClose();
        Shutdown();
    }

    public static new App Current => (App)Application.Current;

    /// <summary>
    /// Запускает фоновое слежение за игрой (регион сервера, Discord), если оно включено.
    /// Пока Roblox открыт, SwatTrap продолжает работать даже после закрытия своих окон.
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
        // Окно, спрятанное в трей на время игры, не закрыто — приложение продолжает жить в трее.
        bool anyWindow = Windows.OfType<Window>().Any(w => (w.IsVisible || w is ShellWindow) && w is not ToastWindow);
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
