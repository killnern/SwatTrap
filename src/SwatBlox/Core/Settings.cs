using System.IO;
using System.Text.Json;

namespace SwatBlox.Core;

public sealed class Settings
{
    /// <summary>FastFlags, которые пишутся в ClientAppSettings.json при каждом запуске.</summary>
    public Dictionary<string, string> FastFlags { get; set; } = new();

    /// <summary>Включённые паки модов (папки внутри Mods).</summary>
    public List<string> EnabledMods { get; set; } = new();

    /// <summary>Закрывать окно SwatBlox после запуска игры.</summary>
    public bool CloseOnLaunch { get; set; } = true;

    /// <summary>Показывать уведомление с городом сервера при входе в игру.</summary>
    public bool ShowServerLocation { get; set; } = true;

    /// <summary>Показывать в Discord, во что играешь.</summary>
    public bool DiscordRpcEnabled { get; set; }

    /// <summary>Application ID приложения Discord (discord.com/developers/applications).</summary>
    public string DiscordClientId { get; set; } = "";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(Paths.SettingsFile))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Paths.SettingsFile)) ?? new Settings();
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

/// <summary>Служебное состояние: какая версия установлена, какие файлы заменены модами.</summary>
public sealed class State
{
    public string? InstalledVersion { get; set; }

    /// <summary>Относительные пути файлов клиента, которые сейчас перезаписаны модами.</summary>
    public List<string> ModdedFiles { get; set; } = new();

    /// <summary>Обработчик протокола roblox-player до того, как SwatBlox стал основным.</summary>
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
