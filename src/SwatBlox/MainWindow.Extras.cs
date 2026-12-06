using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SwatBlox.Core;
using SwatBlox.Core.Activity;

namespace SwatBlox;

/// <summary>Вкладки «История», «Шрифт и звуки», профили и мультизапуск.</summary>
public partial class MainWindow
{
    private bool _buildingFont;

    private Brush MutedBrush => (Brush)FindResource("Muted");
    private Style ButtonStyle => (Style)FindResource("Button");

    // ───────────── История ─────────────

    private void BuildHistory()
    {
        HistoryPanel.Children.Clear();
        var history = GameHistory.Load();
        if (history.Count == 0)
        {
            HistoryPanel.Children.Add(new TextBlock
            {
                Text = _settings.KeepHistory
                    ? "Пока пусто. Зайди в игру через SwatBlox — она появится здесь."
                    : "История выключена в «Настройках».",
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var entry in history)
        {
            var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel();
            info.Children.Add(new TextBlock
            {
                Text = entry.Name ?? $"Место {entry.PlaceId}",
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

            var joined = entry.JoinedAt.ToLocalTime();
            var details = $"{joined:dd.MM HH:mm}";
            if (entry.LeftAt != null)
                details += $" · {FormatDuration(entry.LeftAt.Value - entry.JoinedAt)}";
            if (!string.IsNullOrEmpty(entry.Location))
                details += $" · {entry.Location}";
            info.Children.Add(new TextBlock { Text = details, Foreground = MutedBrush });
            grid.Children.Add(info);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var rejoin = new Button
            {
                Content = "На тот же сервер",
                Style = ButtonStyle,
                Margin = new Thickness(12, 0, 0, 0),
                ToolTip = "Работает, пока сервер ещё не закрылся",
            };
            rejoin.Click += async (_, _) => await LaunchFromUiAsync(entry.RejoinUri);
            var play = new Button { Content = "Играть", Style = ButtonStyle, Margin = new Thickness(8, 0, 0, 0) };
            play.Click += async (_, _) => await LaunchFromUiAsync(entry.GameUri);
            buttons.Children.Add(rejoin);
            buttons.Children.Add(play);
            Grid.SetColumn(buttons, 1);
            grid.Children.Add(buttons);

            HistoryPanel.Children.Add(grid);
        }
    }

    private static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} ч {t.Minutes} мин" : $"{Math.Max(1, (int)t.TotalMinutes)} мин";

    private void RefreshHistory_Click(object sender, RoutedEventArgs e) => BuildHistory();

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Удалить всю историю игр?", "История", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        GameHistory.Clear();
        BuildHistory();
    }

    private void History_Click(object sender, RoutedEventArgs e)
    {
        _settings.KeepHistory = HistoryBox.IsChecked == true;
        _settings.Save();
        BuildHistory();
    }

    // ───────────── Мультизапуск ─────────────

    private void MultiInstance_Click(object sender, RoutedEventArgs e)
    {
        _settings.MultiInstance = MultiInstanceBox.IsChecked == true;
        _settings.Save();
        if (_settings.MultiInstance && MultiInstance.RunningClients() > 0 && !MultiInstance.IsHolderRunning())
            MessageBox.Show(this, "Сейчас открыт Roblox. Закрой все клиенты — мультизапуск заработает со следующего запуска.",
                "Несколько Roblox", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ───────────── Профили ─────────────

    private void BuildProfiles()
    {
        ProfileBox.ItemsSource = null;
        ProfileBox.ItemsSource = _settings.Profiles;
        if (_settings.Profiles.Count > 0)
            ProfileBox.SelectedIndex = 0;
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptWindow.Ask(this, "Новый профиль", "Название профиля:",
            (ProfileBox.SelectedItem as Profile)?.Name ?? "");
        if (string.IsNullOrWhiteSpace(name))
            return;

        _settings = Settings.Load();
        _settings.Profiles.RemoveAll(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _settings.Profiles.Add(new Profile
        {
            Name = name.Trim(),
            FastFlags = new Dictionary<string, string>(_settings.FastFlags),
            EnabledMods = _settings.EnabledMods.ToList(),
            CustomFont = _settings.CustomFont,
        });
        _settings.Save();
        BuildProfiles();
        ProfileBox.SelectedItem = _settings.Profiles.Last();
    }

    private void ApplyProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileBox.SelectedItem is not Profile profile)
            return;
        _settings = Settings.Load();
        _settings.FastFlags = new Dictionary<string, string>(profile.FastFlags);
        _settings.EnabledMods = profile.EnabledMods.ToList();
        _settings.CustomFont = profile.CustomFont;
        _settings.Save();
        RefreshAll();
        StatusText.Text = $"Профиль «{profile.Name}» применён — сработает при следующем запуске Roblox";
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileBox.SelectedItem is not Profile profile)
            return;
        _settings = Settings.Load();
        _settings.Profiles.RemoveAll(p => p.Name == profile.Name);
        _settings.Save();
        BuildProfiles();
    }

    // ───────────── Шрифт ─────────────

    private void BuildFontAndSounds(string? installedVersion)
    {
        _buildingFont = true;
        var font = _settings.CustomFont;
        FontText.Text = font == null
            ? "Стандартные шрифты Roblox."
            : $"Свой шрифт: {font.DisplayName}.";
        FontScopeBox.SelectedIndex = font?.Scope == FontScope.All ? 1 : 0;
        _buildingFont = false;

        BuildCursors();
        BuildSounds(installedVersion);
    }

    private void PickFont_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Шрифт", Filter = "Шрифты|*.ttf;*.otf" };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            var scope = FontScopeBox.SelectedIndex == 1 ? FontScope.All : FontScope.Interface;
            _settings.CustomFont = FontManager.Import(dialog.FileName, scope);
            _settings.Save();
            BuildFontAndSounds(State.Load().InstalledVersion);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Шрифт", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void FontScope_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_buildingFont || _settings.CustomFont == null)
            return;
        _settings.CustomFont.Scope = FontScopeBox.SelectedIndex == 1 ? FontScope.All : FontScope.Interface;
        _settings.Save();
    }

    private void ResetFont_Click(object sender, RoutedEventArgs e)
    {
        _settings.CustomFont = null;
        _settings.Save();
        BuildFontAndSounds(State.Load().InstalledVersion);
    }

    // ───────────── Курсор ─────────────

    private void BuildCursors()
    {
        CursorSetsPanel.Children.Clear();
        foreach (var set in FileSlots.CursorSets())
        {
            var button = new Button { Content = set, Style = ButtonStyle, Margin = new Thickness(0, 0, 8, 8) };
            button.Click += (_, _) =>
            {
                FileSlots.ApplyCursorSet(set);
                EnableMod(PackManager.CustomPackName);
                BuildMods();
                BuildCursors();
            };
            CursorSetsPanel.Children.Add(button);
        }

        CursorsPanel.Children.Clear();
        foreach (var slot in FileSlots.Cursors)
            CursorsPanel.Children.Add(BuildFileRow(slot, null, null, BuildCursors));
    }

    // ───────────── Звуки ─────────────

    private void BuildSounds(string? installedVersion)
    {
        SoundsPanel.Children.Clear();
        foreach (var slot in FileSlots.Sounds)
        {
            var preset = slot == FileSlots.DeathSound ? FileSlots.ClassicOof : null;
            SoundsPanel.Children.Add(BuildFileRow(slot, preset, installedVersion, () => BuildSounds(installedVersion)));
        }
    }

    /// <summary>Строка «название — статус — [готовый вариант] [Выбрать…] [Сбросить]».</summary>
    private UIElement BuildFileRow(FileSlot slot, SlotPreset? preset, string? installedVersion, Action rebuild)
    {
        bool custom = PackManager.HasCustomFile(slot.ClientPath);

        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = slot.Title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = custom ? "Свой" : "Стандартный", Foreground = MutedBrush });
        grid.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (preset != null && installedVersion != null)
        {
            var presetButton = new Button { Content = preset.Title, Style = ButtonStyle, Margin = new Thickness(8, 0, 0, 0) };
            presetButton.Click += (_, _) =>
            {
                var source = preset.ResolveSource(installedVersion);
                if (source == null)
                {
                    MessageBox.Show(this, "В этой версии клиента нет нужного файла.", slot.Title);
                    return;
                }
                // Копируем во временный файл: исходник в папке клиента могут заменить моды.
                var temp = Path.Combine(Path.GetTempPath(), "swatblox_" + Path.GetFileName(source));
                File.Copy(source, temp, overwrite: true);
                FileSlots.SetFile(slot, temp);
                File.Delete(temp);
                EnableMod(PackManager.CustomPackName);
                BuildMods();
                rebuild();
            };
            buttons.Children.Add(presetButton);
        }

        var pick = new Button { Content = "Выбрать…", Style = ButtonStyle, Margin = new Thickness(8, 0, 0, 0) };
        pick.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = slot.Title, Filter = slot.Filter };
            if (dialog.ShowDialog(this) != true)
                return;
            try
            {
                FileSlots.SetFile(slot, dialog.FileName);
                EnableMod(PackManager.CustomPackName);
                BuildMods();
                rebuild();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, slot.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        buttons.Children.Add(pick);

        if (custom)
        {
            var reset = new Button { Content = "Сбросить", Style = ButtonStyle, Margin = new Thickness(8, 0, 0, 0) };
            reset.Click += (_, _) =>
            {
                FileSlots.ResetFile(slot);
                rebuild();
            };
            buttons.Children.Add(reset);
        }

        Grid.SetColumn(buttons, 1);
        grid.Children.Add(buttons);
        return grid;
    }
}
