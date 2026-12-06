using System.IO;

namespace SwatBlox.Core;

/// <summary>Файл клиента, который можно заменить своим без конвертации.</summary>
public sealed record FileSlot(string Id, string Title, string ClientPath, string Filter);

/// <summary>Готовый вариант для слота: файл из самого клиента или из встроенных ресурсов SwatBlox.</summary>
public sealed record SlotPreset(string Title, Func<string, string?> ResolveSource);

public static class FileSlots
{
    private const string SoundFilter = "Звук|*.ogg;*.mp3;*.wav|Все файлы|*.*";
    private const string CursorFilter = "Картинка PNG 64×64, острие в центре|*.png";

    public static readonly FileSlot DeathSound = new("sound-death", "Звук смерти", "content/sounds/ouch.ogg", SoundFilter);

    public static readonly IReadOnlyList<FileSlot> Sounds = new[]
    {
        DeathSound,
        new FileSlot("sound-jump", "Прыжок", "content/sounds/action_jump.mp3", SoundFilter),
        new FileSlot("sound-land", "Приземление", "content/sounds/action_jump_land.mp3", SoundFilter),
        new FileSlot("sound-steps", "Шаги", "content/sounds/action_footsteps_plastic.mp3", SoundFilter),
        new FileSlot("sound-fall", "Падение", "content/sounds/action_falling.ogg", SoundFilter),
        new FileSlot("sound-getup", "Подъём", "content/sounds/action_get_up.mp3", SoundFilter),
        new FileSlot("sound-swim", "Плавание", "content/sounds/action_swim.mp3", SoundFilter),
        new FileSlot("sound-explosion", "Взрыв", "content/sounds/impact_explosion_03.mp3", SoundFilter),
        new FileSlot("sound-water", "Удар о воду", "content/sounds/impact_water.mp3", SoundFilter),
    };

    /// <summary>Курсоры: новый набор (Cursors/KeyboardMouse) и старый (textures/ напрямую) — меняем оба.</summary>
    public static readonly IReadOnlyList<FileSlot> Cursors = new[]
    {
        new FileSlot("cursor-arrow", "Курсор", "content/textures/Cursors/KeyboardMouse/ArrowCursor.png", CursorFilter),
        new FileSlot("cursor-far", "Курсор (вдали от объектов)", "content/textures/Cursors/KeyboardMouse/ArrowFarCursor.png", CursorFilter),
        new FileSlot("cursor-ibeam", "Курсор в поле ввода", "content/textures/Cursors/KeyboardMouse/IBeamCursor.png", CursorFilter),
    };

    /// <summary>Старые пути курсоров, которые повторяют новые.</summary>
    public static readonly IReadOnlyDictionary<string, string> LegacyCursorMirrors = new Dictionary<string, string>
    {
        ["content/textures/Cursors/KeyboardMouse/ArrowCursor.png"] = "content/textures/ArrowCursor.png",
        ["content/textures/Cursors/KeyboardMouse/ArrowFarCursor.png"] = "content/textures/ArrowFarCursor.png",
    };

    /// <summary>Классический «oof» лежит в самом клиенте — копируем его поверх нового звука смерти.</summary>
    public static readonly SlotPreset ClassicOof = new("Классический «oof»", version =>
    {
        var file = Path.Combine(ClientInstaller.VersionDir(version), "content", "sounds", "oof.ogg");
        return File.Exists(file) ? file : null;
    });

    /// <summary>Встроенные наборы курсоров (папки Packs\Cursors\&lt;имя&gt; рядом с exe).</summary>
    public static IReadOnlyList<string> CursorSets()
    {
        var dir = Path.Combine(PackManager.BundledPacksDir, "_cursors");
        return Directory.Exists(dir)
            ? Directory.GetDirectories(dir).Select(Path.GetFileName).OfType<string>().OrderBy(n => n).ToList()
            : new List<string>();
    }

    /// <summary>Ставит набор курсоров: файлы ArrowCursor/ArrowFarCursor/IBeamCursor.png из набора.</summary>
    public static void ApplyCursorSet(string setName)
    {
        var dir = Path.Combine(PackManager.BundledPacksDir, "_cursors", setName);
        foreach (var slot in Cursors)
        {
            var source = Path.Combine(dir, Path.GetFileName(slot.ClientPath));
            if (File.Exists(source))
                SetFile(slot, source);
        }
    }

    /// <summary>Кладёт файл в слот (и в зеркальный старый путь для курсоров).</summary>
    public static void SetFile(FileSlot slot, string source)
    {
        PackManager.SetCustomFile(slot.ClientPath, source);
        if (LegacyCursorMirrors.TryGetValue(slot.ClientPath, out var legacy))
            PackManager.SetCustomFile(legacy, source);
    }

    public static void ResetFile(FileSlot slot)
    {
        PackManager.ResetCustomFile(slot.ClientPath);
        if (LegacyCursorMirrors.TryGetValue(slot.ClientPath, out var legacy))
            PackManager.ResetCustomFile(legacy);
    }
}
