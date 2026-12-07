using System.IO;
using System.Text.Json;

namespace SwatTrap.Core;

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

        // Как Bloxstrap: все значения строками, логические — "True"/"False".
        var json = new Dictionary<string, string>();
        foreach (var (name, value) in flags)
            json[name] = bool.TryParse(value, out var b) ? (b ? "True" : "False") : value;

        File.WriteAllText(file, JsonSerializer.Serialize(json, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        var allowed = flags.Keys.Where(Allowlist.Contains).ToList();
        Log.Write($"FastFlags: записано {flags.Count} в {file}; Roblox примет {allowed.Count}: {string.Join(", ", allowed.Select(k => $"{k}={json[k]}"))}");
    }


    /// <summary>Официальный список Roblox (devforum, 29.09.2025) — только эти флаги клиент принимает.</summary>
    public static readonly HashSet<string> Allowlist = new()
    {
        "DFIntCSGLevelOfDetailSwitchingDistance", "DFIntCSGLevelOfDetailSwitchingDistanceL12",
        "DFIntCSGLevelOfDetailSwitchingDistanceL23", "DFIntCSGLevelOfDetailSwitchingDistanceL34",
        "FFlagHandleAltEnterFullscreenManually", "DFFlagTextureQualityOverrideEnabled", "DFIntTextureQualityOverride",
        "FIntDebugForceMSAASamples", "DFFlagDisableDPIScale", "FFlagDebugGraphicsPreferD3D11", "FFlagDebugSkyGray",
        "DFFlagDebugPauseVoxelizer", "DFIntDebugFRMQualityLevelOverride", "FIntFRMMaxGrassDistance", "FIntFRMMinGrassDistance",
        "FFlagDebugGraphicsPreferVulkan", "FFlagDebugGraphicsPreferOpenGL", "FIntGrassMovementReducedMotionFactor",
    };

    /// <summary>
    /// Готовые наборы. Только флаги из официального списка Roblox (allowlist, сентябрь 2025) —
    /// остальные клиент молча игнорирует (например, DFIntTaskSchedulerTargetFps: лимит FPS теперь в настройках Roblox).
    /// </summary>
    public static IReadOnlyList<FastFlagPreset> Presets { get; } = new List<FastFlagPreset>
    {
        new("Vulkan", "Рендер через Vulkan вместо DirectX 11. Часто плавнее на AMD.",
            new() { ["FFlagDebugGraphicsPreferVulkan"] = "true" }),

        new("DirectX 11", "Принудительно DirectX 11 (по умолчанию у Roblox).",
            new() { ["FFlagDebugGraphicsPreferD3D11"] = "true" }),

        new("OpenGL", "Старый рендер. Иногда помогает на очень слабых видеокартах.",
            new() { ["FFlagDebugGraphicsPreferOpenGL"] = "true" }),

        new("Сглаживание MSAA x4", "Ровные края у объектов.",
            new() { ["FIntDebugForceMSAASamples"] = "4" }),

        new("Максимум текстур", "Всегда максимальное качество текстур.",
            new()
            {
                ["DFFlagTextureQualityOverrideEnabled"] = "true",
                ["DFIntTextureQualityOverride"] = "3",
            }),

        new("Максимум графики", "Уровень качества 21 независимо от ползунка в игре.",
            new() { ["DFIntDebugFRMQualityLevelOverride"] = "21" }),

        new("Без травы", "Трава не рисуется — плюс FPS на картах с землёй.",
            new() { ["FIntFRMMinGrassDistance"] = "0", ["FIntFRMMaxGrassDistance"] = "0" }),

        new("Серое небо", "Вместо скайбокса — ровный серый цвет.",
            new() { ["FFlagDebugSkyGray"] = "true" }),
    };
}
