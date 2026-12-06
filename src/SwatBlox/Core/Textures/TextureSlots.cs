using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SwatBlox.Core.Textures;

public enum TextureKind
{
    /// <summary>Обычная цветная текстура → DXT1.</summary>
    Color,

    /// <summary>Карта нормалей (обычная RGB, OpenGL) → DXT5nm: X в альфе, Y в зелёном.</summary>
    Normal,
}

/// <summary>Одна заменяемая текстура клиента.</summary>
public sealed record TextureSlot(
    string Id,
    string Title,
    string Description,
    string ClientPath,
    TextureKind Kind,
    int DefaultSize,
    int MaxSize,
    uint PixelFormatFlags = 0x4,
    uint RgbBitCountMarker = 0);

public static class TextureSlots
{
    private const string Tex = "PlatformContent/pc/textures/";

    public static readonly TextureSlot PlasticDetail = new(
        "plastic-detail", "Пластик: микрорельеф",
        "Мелкая фактура на Plastic и SmoothPlastic. Карта нормалей, лучше бесшовная.",
        Tex + "plastic/normaldetail.dds", TextureKind.Normal, 512, 2048, 0x80000004, 893661761);

    public static readonly IReadOnlyList<TextureSlot> SkyFaces = new[]
    {
        ("bk", "сзади"), ("dn", "низ"), ("ft", "спереди"), ("lf", "слева"), ("rt", "справа"), ("up", "верх"),
    }.Select(f => new TextureSlot(
        "sky-" + f.Item1, $"Небо: {f.Item2}",
        "Грань стандартного неба (видно в играх без своего Sky).",
        Tex + $"sky/sky512_{f.Item1}.tex", TextureKind.Color, 1024, 2048)).ToList();

    public static IReadOnlyList<TextureSlot> WaterFrames { get; } = Enumerable.Range(1, 25).Select(i => new TextureSlot(
        $"water-{i:00}", $"Вода: кадр {i}",
        "Кадр анимации волн (карта нормалей).",
        Tex + $"water/normal_{i:00}.dds", TextureKind.Normal, 256, 1024)).ToList();

    public static IEnumerable<TextureSlot> All => new[] { PlasticDetail }.Concat(SkyFaces).Concat(WaterFrames);
}

/// <summary>Превращает обычную картинку (PNG/JPG) в DDS нужного формата для слота.</summary>
public static class TextureConverter
{
    public static RgbaImage Load(string imagePath)
    {
        var decoder = BitmapDecoder.Create(new Uri(Path.GetFullPath(imagePath)),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        if (frame.Format != PixelFormats.Bgra32)
            frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);

        int w = frame.PixelWidth, h = frame.PixelHeight;
        var bgra = new byte[w * h * 4];
        frame.CopyPixels(bgra, w * 4, 0);

        // BGRA → RGBA
        for (int i = 0; i < bgra.Length; i += 4)
            (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        return new RgbaImage(w, h, bgra);
    }

    /// <summary>Размер: ближайшая степень двойки к исходнику, но не меньше родного и не больше максимума слота.</summary>
    public static int PickSize(TextureSlot slot, RgbaImage source)
    {
        int side = Math.Min(source.Width, source.Height);
        int size = 1;
        while (size * 2 <= side) size *= 2;
        return Math.Clamp(size, slot.DefaultSize, slot.MaxSize);
    }

    public static void Convert(string imagePath, TextureSlot slot, string outputDdsPath) =>
        Convert(Load(imagePath), slot, outputDdsPath);

    public static void Convert(RgbaImage source, TextureSlot slot, string outputDdsPath)
    {
        int size = PickSize(slot, source);
        var image = source.Resize(size, size);

        if (slot.Kind == TextureKind.Normal)
        {
            image = ToDxt5nm(image);
            DdsWriter.Write(outputDdsPath, image, DdsFormat.Dxt5, slot.PixelFormatFlags, slot.RgbBitCountMarker);
        }
        else
        {
            DdsWriter.Write(outputDdsPath, image, DdsFormat.Dxt1, slot.PixelFormatFlags, slot.RgbBitCountMarker);
        }
    }

    /// <summary>Обычная карта нормалей RGB → раскладка Roblox: R=255, G=Y, B=0, A=X.</summary>
    public static RgbaImage ToDxt5nm(RgbaImage normalMap)
    {
        var result = new RgbaImage(normalMap.Width, normalMap.Height);
        var src = normalMap.Pixels;
        var dst = result.Pixels;
        for (int i = 0; i < src.Length; i += 4)
        {
            dst[i] = 255;
            dst[i + 1] = src[i + 1];
            dst[i + 2] = 0;
            dst[i + 3] = src[i];
        }
        return result;
    }
}
