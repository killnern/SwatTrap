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
