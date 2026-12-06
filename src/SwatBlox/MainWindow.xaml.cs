using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using SwatBlox.Core;

namespace SwatBlox;

public partial class MainWindow : Window
{
    private Settings _settings = Settings.Load();
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshAll();
        Closed += (_, _) => App.Current.TryShutdown();
    }

    private void RefreshAll()
    {
        _settings = Settings.Load();
        var state = State.Load();

        VersionText.Text = state.InstalledVersion != null && ClientInstaller.IsInstalled(state.InstalledVersion)
            ? $"Установлен клиент {state.InstalledVersion}"
            : "Клиент ещё не установлен — скачается при первом запуске";

        CloseOnLaunchBox.IsChecked = _settings.CloseOnLaunch;
        ServerLocationBox.IsChecked = _settings.ShowServerLocation;
        DiscordBox.IsChecked = _settings.DiscordRpcEnabled;
        DiscordIdBox.Text = _settings.DiscordClientId;
        HistoryBox.IsChecked = _settings.KeepHistory;
        MultiInstanceBox.IsChecked = _settings.MultiInstance;
        FlagsEditor.Text = FlagsToText(_settings.FastFlags);
        BuildPresets();
        PackManager.InstallBundledPacks();
        BuildMods();
        BuildTextures();
        BuildProfiles();
        BuildHistory();
        BuildFontAndSounds(state.InstalledVersion);
        RefreshProtocol();
    }

    // ───────────── Запуск ─────────────

    private async void Play_Click(object sender, RoutedEventArgs e) => await LaunchFromUiAsync(null);

    /// <param name="uri">null — открыть приложение Roblox; иначе ссылка roblox://… (например, перезаход на сервер).</param>
    private async Task LaunchFromUiAsync(string? uri)
    {
        if (_busy) return;
        _busy = true;
        PlayButton.IsEnabled = false;

        var progress = new Progress<LauncherProgress>(p =>
        {
            StatusText.Text = p.Status;
            Progress.Value = p.Percent;
        });

        try
        {
            var started = DateTime.Now;
            var launcher = new Launcher();
            var roblox = await launcher.LaunchAsync(uri, progress);
            App.Current.BeginSessionMonitor(roblox, started);
            if (launcher.Warning != null)
                ToastWindow.Show("Несколько Roblox", launcher.Warning);
            StatusText.Text = "Roblox запущен";
            if (_settings.CloseOnLaunch)
                Close();
            else
                RefreshAll();
        }
        catch (Exception ex)
        {
            Log.Write($"Ошибка запуска: {ex}");
            StatusText.Text = "Ошибка: " + ex.Message;
        }
        finally
        {
            _busy = false;
            PlayButton.IsEnabled = true;
        }
    }

    // ───────────── FastFlags ─────────────

    private static string FlagsToText(Dictionary<string, string> flags) =>
        JsonSerializer.Serialize(flags, new JsonSerializerOptions { WriteIndented = true });

    private bool TryReadEditor(out Dictionary<string, string> flags)
    {
        flags = new();
        var text = FlagsEditor.Text.Trim();
        if (text.Length == 0) return true;
        try
        {
            using var doc = JsonDocument.Parse(text);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                flags[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? "",
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => prop.Value.GetRawText(),
                };
            }
            return true;
        }
        catch (Exception ex)
        {
            FlagsStatus.Text = "Ошибка в JSON: " + ex.Message;
            return false;
        }
    }

    private void BuildPresets()
    {
        PresetPanel.Children.Clear();
        PresetPanel.Children.Add(new TextBlock { Text = "Готовые наборы", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });

        foreach (var preset in FastFlagManager.Presets)
        {
            var box = new CheckBox
            {
                Content = preset.Title,
                ToolTip = preset.Description,
                IsChecked = preset.Flags.All(f => _settings.FastFlags.TryGetValue(f.Key, out var v)
                                                  && string.Equals(v, f.Value, StringComparison.OrdinalIgnoreCase)),
            };
            box.Click += (_, _) =>
            {
                if (!TryReadEditor(out var flags)) { box.IsChecked = !box.IsChecked; return; }
                foreach (var (name, value) in preset.Flags)
                {
                    if (box.IsChecked == true) flags[name] = value;
                    else flags.Remove(name);
                }
                FlagsEditor.Text = FlagsToText(flags);
                FlagsStatus.Text = "Не сохранено";
            };
            PresetPanel.Children.Add(box);
        }
    }

    private void SaveFlags_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadEditor(out var flags)) return;
        _settings.FastFlags = flags;
        _settings.Save();
        FlagsEditor.Text = FlagsToText(flags);
        BuildPresets();
        FlagsStatus.Text = $"Сохранено: {flags.Count} флагов. Применится при следующем запуске.";
    }

    // ───────────── Моды ─────────────

    private void BuildMods()
    {
        ModsPanel.Children.Clear();
        var mods = ModManager.AvailableMods();
        if (mods.Count == 0)
        {
            ModsPanel.Children.Add(new TextBlock
            {
                Text = "Модов пока нет. Открой папку модов и положи туда папку с паком.",
                Foreground = (System.Windows.Media.Brush)FindResource("Muted"),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var mod in mods)
        {
            var box = new CheckBox { Content = mod, IsChecked = _settings.EnabledMods.Contains(mod) };
            box.Click += (_, _) =>
            {
                _settings.EnabledMods.Remove(mod);
                if (box.IsChecked == true) _settings.EnabledMods.Add(mod);
                _settings.Save();
            };
            ModsPanel.Children.Add(box);
        }
    }

    private void OpenMods_Click(object sender, RoutedEventArgs e) => OpenFolder(Paths.Mods);
    private void RefreshMods_Click(object sender, RoutedEventArgs e) => BuildMods();

    private void ImportPack_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка с паком (структура как у клиента Roblox)" };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            var name = PackManager.ImportPack(dialog.FolderName);
            EnableMod(name);
            BuildMods();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Импорт пака", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void EnableMod(string name)
    {
        if (!_settings.EnabledMods.Contains(name))
        {
            _settings.EnabledMods.Add(name);
            _settings.Save();
        }
    }

    // ───────────── Текстуры ─────────────

    private void BuildTextures()
    {
        TexturesPanel.Children.Clear();
        var slots = new[] { Core.Textures.TextureSlots.PlasticDetail }.Concat(Core.Textures.TextureSlots.SkyFaces);
        foreach (var slot in slots)
            TexturesPanel.Children.Add(BuildTextureRow(slot));
    }

    private UIElement BuildTextureRow(Core.Textures.TextureSlot slot)
    {
        bool custom = PackManager.HasCustomTexture(slot);
        var muted = (System.Windows.Media.Brush)FindResource("Muted");

        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = slot.Title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock
        {
            Text = (custom ? "Своя текстура. " : "Стандартная. ") + slot.Description,
            Foreground = muted,
            TextWrapping = TextWrapping.Wrap,
        });
        grid.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var pick = new Button { Content = "Выбрать…", Style = (Style)FindResource("Button"), Margin = new Thickness(12, 0, 0, 0) };
        pick.Click += async (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = slot.Title,
                Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.tif;*.tiff|Все файлы|*.*",
            };
            if (dialog.ShowDialog(this) != true)
                return;

            pick.IsEnabled = false;
            try
            {
                // Сжатие DXT занимает секунду-другую — не блокируем окно.
                await Task.Run(() => PackManager.SetCustomTexture(slot, dialog.FileName));
                EnableMod(PackManager.CustomPackName);
                BuildMods();
                BuildTextures();
            }
            catch (Exception ex)
            {
                Log.Write($"Ошибка конвертации {slot.Id}: {ex}");
                MessageBox.Show(this, ex.Message, slot.Title, MessageBoxButton.OK, MessageBoxImage.Error);
                pick.IsEnabled = true;
            }
        };
        buttons.Children.Add(pick);

        if (custom)
        {
            var reset = new Button { Content = "Сбросить", Style = (Style)FindResource("Button"), Margin = new Thickness(8, 0, 0, 0) };
            reset.Click += (_, _) =>
            {
                PackManager.ResetCustomTexture(slot);
                BuildTextures();
            };
            buttons.Children.Add(reset);
        }

        Grid.SetColumn(buttons, 1);
        grid.Children.Add(buttons);
        return grid;
    }

    // ───────────── Настройки ─────────────

    private void RefreshProtocol()
    {
        var self = Environment.ProcessPath ?? "";
        var current = ProtocolRegistrar.GetCurrentCommand("roblox-player");
        bool ours = ProtocolRegistrar.IsRegistered(self);
        var state = State.Load();

        ProtocolText.Text = ours
            ? "Сейчас игры с сайта открывает SwatBlox."
              + (state.PreviousProtocolCommand != null ? $"\nДо этого был: {state.PreviousProtocolCommand}" : "")
            : $"Сейчас игры с сайта открывает: {current ?? "никто (обработчик не задан)"}";

        RegisterButton.IsEnabled = !ours;
        RestoreButton.IsEnabled = ours && state.PreviousProtocolCommand != null;
    }

    private void Register_Click(object sender, RoutedEventArgs e)
    {
        var self = Environment.ProcessPath;
        if (self == null) return;
        ProtocolRegistrar.Register(self, State.Load());
        RefreshProtocol();
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        ProtocolRegistrar.Restore(State.Load());
        RefreshProtocol();
    }

    private void CloseOnLaunch_Click(object sender, RoutedEventArgs e)
    {
        _settings.CloseOnLaunch = CloseOnLaunchBox.IsChecked == true;
        _settings.Save();
    }

    private void ServerLocation_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowServerLocation = ServerLocationBox.IsChecked == true;
        _settings.Save();
    }

    private void Discord_Click(object sender, RoutedEventArgs e)
    {
        _settings.DiscordRpcEnabled = DiscordBox.IsChecked == true;
        _settings.Save();
    }

    private void DiscordId_LostFocus(object sender, RoutedEventArgs e)
    {
        var id = DiscordIdBox.Text.Trim();
        if (id.Length > 0 && !id.All(char.IsDigit))
        {
            DiscordIdBox.Text = _settings.DiscordClientId;
            MessageBox.Show(this, "Application ID состоит только из цифр.", "Discord", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _settings.DiscordClientId = id;
        _settings.Save();
    }

    private void OpenBase_Click(object sender, RoutedEventArgs e) => OpenFolder(Paths.Base);
    private void OpenLogs_Click(object sender, RoutedEventArgs e) => OpenFolder(Paths.Logs);

    private static void OpenFolder(string path)
    {
        Paths.EnsureCreated();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }
}
