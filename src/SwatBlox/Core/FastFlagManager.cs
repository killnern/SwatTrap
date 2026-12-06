using System.IO;
using System.Text.Json;

namespace SwatBlox.Core;

public sealed record FastFlagPreset(string Title, string Description, Dictionary<string, string> Flags);

/// <summary>
/// Пишет FastFlags в ClientSettings\ClientAppSettings.json.
/// С 2025 года Roblox принимает только флаги из своего allowlist — остальные клиент молча игнорирует.
/// </summary>
public static class FastFlagManager
{
    public static string FlagsFile(string version) =>
        Path.Combine(ClientInstaller.VersionDir(version), "ClientSettings", "ClientAppSettings.json");

    public static void Apply(string version, Dictionary<string, string> flags)
    {
        var file = FlagsFile(version);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        // Значения пишем с родными типами JSON: true/false, числа, строки.
        var json = new Dictionary<string, object>();
        foreach (var (name, value) in flags)
            json[name] = ToJsonValue(value);

        File.WriteAllText(file, JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
        Log.Write($"FastFlags: записано {flags.Count}");
    }

    private static object ToJsonValue(string value)
    {
        if (bool.TryParse(value, out var b)) return b;
        if (long.TryParse(value, out var l)) return l;
        return value;
    }

    /// <summary>Готовые наборы. Позже их можно расширить, когда проверим, что именно принимает клиент.</summary>
    public static IReadOnlyList<FastFlagPreset> Presets { get; } = new List<FastFlagPreset>
    {
        new("Без лимита FPS", "Снимает ограничение 60 FPS.",
            new() { ["DFIntTaskSchedulerTargetFps"] = "9999" }),

        new("Vulkan", "Рендер через Vulkan вместо DirectX 11.",
            new() { ["FFlagDebugGraphicsPreferVulkan"] = "true" }),

        new("DirectX 11", "Принудительно DirectX 11 (по умолчанию у Roblox).",
            new() { ["FFlagDebugGraphicsPreferD3D11"] = "true" }),

        new("Сглаживание MSAA x8", "Ровные края у объектов.",
            new() { ["FIntDebugForceMSAASamples"] = "8" }),

        new("Максимум текстур", "Всегда максимальное качество текстур.",
            new()
            {
                ["DFFlagTextureQualityOverrideEnabled"] = "true",
                ["DFIntTextureQualityOverride"] = "3",
            }),

        new("Максимум графики", "Уровень качества 21 независимо от ползунка в игре.",
            new() { ["DFIntDebugFRMQualityLevelOverride"] = "21" }),

        new("Без пост-эффектов", "Убирает Bloom, размытие, SunRays — для FPS.",
            new() { ["FFlagDisablePostFx"] = "true" }),
    };
}
