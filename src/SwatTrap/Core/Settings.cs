using System.IO;
using System.Text.Json;

namespace SwatTrap.Core;

public sealed class Settings
{
    /// <summary>FastFlags, которые пишутся в ClientAppSettings.json при каждом запуске.</summary>
    public Dictionary<string, string> FastFlags { get; set; } = new();

    /// <summary>Включённые паки модов (папки внутри Mods).</summary>
    public List<string> EnabledMods { get; set; } = new();

    /// <summary>Закрывать окно SwatTrap после запуска игры.</summary>
    public bool CloseOnLaunch { get; set; } = true;

    /// <summary>Показывать уведомление с городом сервера при входе в игру.</summary>
    public bool ShowServerLocation { get; set; } = true;

    /// <summary>SwatTrap — основной Roblox: null — ещё не спрашивали, true — держать ссылки за собой, false — отказался.</summary>
    public bool? KeepDefaultRoblox { get; set; }

    /// <summary>Макрос: пока в Roblox зажата клавиша-триггер, по кругу нажимать MacroKeys.</summary>
    public bool MacroEnabled { get; set; }

    /// <summary>Виртуальный код клавиши-триггера (0x58 — X).</summary>
    public int MacroTriggerKey { get; set; } = 0x58;

    /// <summary>Какие клавиши нажимать по кругу, например "io".</summary>
    public string MacroKeys { get; set; } = "io";

    /// <summary>Пауза после каждого нажатия и отпускания, мс.</summary>
    public int MacroDelayMs { get; set; } = 5;

    /// <summary>Показывать в Discord, во что играешь.</summary>
    public bool DiscordRpcEnabled { get; set; } = true;

    /// <summary>Discord включён по умолчанию с версии 0.3 — старым настройкам включаем один раз.</summary>
    public bool DiscordDefaultApplied { get; set; } = true;

    /// <summary>Application ID приложения Discord (discord.com/developers/applications).</summary>
    public string DiscordClientId { get; set; } = "";

    /// <summary>Разрешить несколько клиентов Roblox одновременно.</summary>
    public bool MultiInstance { get; set; }

    /// <summary>Свой шрифт (файл лежит в папке SwatTrap) или null — стандартные шрифты.</summary>
    public CustomFontSettings? CustomFont { get; set; }

    /// <summary>Записывать историю игр (нужна для «Перезайти на сервер»).</summary>
    public bool KeepHistory { get; set; } = true;

    /// <summary>Считать наигранное время (экран «Статистика»).</summary>
    public bool TrackPlaytime { get; set; } = true;

    /// <summary>Режим игры: после запуска Roblox окно SwatTrap прячется в трей и почти не тратит ресурсы.</summary>
    public bool HideToTray { get; set; } = true;

    /// <summary>Повышенный приоритет процесса Roblox.</summary>
    public bool BoostPriority { get; set; } = true;

    /// <summary>Сохранённые наборы настроек.</summary>
    public List<Profile> Profiles { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(Paths.SettingsFile))
            {
                var json = File.ReadAllText(Paths.SettingsFile);
                var s = JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
                if (!json.Contains("\"DiscordDefaultApplied\"", StringComparison.Ordinal))
                {
                    s.DiscordRpcEnabled = true;
                    s.Save();
                }
                return s;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Не удалось прочитать настройки: {ex.Message}");
        }
        return new Settings();
    }

    public void Save()
    {
        Paths.EnsureCreated();
        File.WriteAllText(Paths.SettingsFile, JsonSerializer.Serialize(this, JsonOptions));
    }
}

public enum FontScope
{
    /// <summary>Только шрифты интерфейса Roblox (Builder, Source Sans, Legacy Arial).</summary>
    Interface,

    /// <summary>Все встроенные шрифты, кроме запасного для иероглифов.</summary>
    All,
}

public sealed class CustomFontSettings
{
    /// <summary>Копия шрифта в %LocalAppData%\SwatTrap\Fonts.</summary>
    public string FontFile { get; set; } = "";

    /// <summary>Имя, под которым шрифт показывается в интерфейсе SwatTrap.</summary>
    public string DisplayName { get; set; } = "";

    public FontScope Scope { get; set; } = FontScope.Interface;
}

/// <summary>Сохранённый набор: FastFlags, моды и шрифт.</summary>
public sealed class Profile
{
    public string Name { get; set; } = "";
    public Dictionary<string, string> FastFlags { get; set; } = new();
    public List<string> EnabledMods { get; set; } = new();
    public CustomFontSettings? CustomFont { get; set; }
}

/// <summary>Служебное состояние: какая версия установлена, какие файлы заменены модами.</summary>
public sealed class State
{
    public string? InstalledVersion { get; set; }

    /// <summary>Относительные пути файлов клиента, которые сейчас перезаписаны модами.</summary>
    public List<string> ModdedFiles { get; set; } = new();

    /// <summary>Обработчик протокола roblox-player до того, как SwatTrap стал основным.</summary>
    public string? PreviousProtocolCommand { get; set; }
    public string? PreviousProtocolCommandRoblox { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static State Load()
    {
        try
        {
            if (File.Exists(Paths.StateFile))
                return JsonSerializer.Deserialize<State>(File.ReadAllText(Paths.StateFile)) ?? new State();
        }
        catch (Exception ex)
        {
            Log.Write($"Не удалось прочитать состояние: {ex.Message}");
        }
        return new State();
    }

    public void Save()
    {
        Paths.EnsureCreated();
        File.WriteAllText(Paths.StateFile, JsonSerializer.Serialize(this, JsonOptions));
    }
}
