using System.Windows;
using SwatBlox.Core;

namespace SwatBlox;

/// <summary>Маленькое окно с прогрессом — когда игру запускают кнопкой «Играть» на сайте.</summary>
public partial class LaunchWindow : Window
{
    private readonly string _launchUri;

    public LaunchWindow(string launchUri)
    {
        InitializeComponent();
        _launchUri = launchUri;
        Loaded += async (_, _) => await RunAsync();
    }

    private async Task RunAsync()
    {
        var progress = new Progress<LauncherProgress>(p =>
        {
            StatusText.Text = p.Status;
            Progress.Value = p.Percent;
        });

        try
        {
            var started = DateTime.Now;
            var launcher = new Launcher();
            var roblox = await launcher.LaunchAsync(_launchUri, progress);
            App.Current.BeginSessionMonitor(roblox, started);
            if (launcher.Warning != null)
                ToastWindow.Show("Несколько Roblox", launcher.Warning);
            Close();
            App.Current.TryShutdown();
        }
        catch (Exception ex)
        {
            Log.Write($"Ошибка запуска: {ex}");
            MessageBox.Show(this, $"Не удалось запустить Roblox:\n{ex.Message}", "SwatBlox",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }
}
