using System.IO;

namespace SwatTrap.Core.Textures;

public enum DdsFormat { Dxt1, Dxt5 }

/// <summary>Пишет DDS с полной цепочкой мип-уровней — в том же виде, что и родные текстуры Roblox.</summary>
public static class DdsWriter
{
    private const uint FlagsDefault = 0x000A1007;   // CAPS | HEIGHT | WIDTH | PIXELFORMAT | MIPMAPCOUNT | LINEARSIZE
    private const uint CapsDefault = 0x00401008;    // COMPLEX | TEXTURE | MIPMAP
    private const uint PfFourCc = 0x4;

    /// <param name="pixelFormatFlags">Флаги pixel format (у карт нормалей пластика Roblox — 0x80000004).</param>
    /// <param name="rgbBitCountMarker">Служебное поле, которое Roblox оставляет у части нормалей.</param>
    public static void Write(string path, RgbaImage image, DdsFormat format,
        uint pixelFormatFlags = PfFourCc, uint rgbBitCountMarker = 0)
    {
        var mips = new List<RgbaImage> { image };
        while (mips[^1].Width > 1 || mips[^1].Height > 1)
            mips.Add(mips[^1].HalfSize());

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        using var w = new BinaryWriter(stream);

        int blockBytes = format == DdsFormat.Dxt1 ? 8 : 16;
        uint linearSize = (uint)(Math.Max(1, (image.Width + 3) / 4) * Math.Max(1, (image.Height + 3) / 4) * blockBytes);

        w.Write(0x20534444u);           // "DDS "
        w.Write(124u);                  // размер заголовка
        w.Write(FlagsDefault);
        w.Write((uint)image.Height);
        w.Write((uint)image.Width);
        w.Write(linearSize);
        w.Write(0u);                    // depth
        w.Write((uint)mips.Count);
        for (int i = 0; i < 11; i++) w.Write(0u);

        // DDS_PIXELFORMAT
        w.Write(32u);
        w.Write(pixelFormatFlags);
        w.Write(format == DdsFormat.Dxt1 ? 0x31545844u : 0x35545844u); // "DXT1" / "DXT5"
        w.Write(rgbBitCountMarker);
        w.Write(0u); w.Write(0u); w.Write(0u); w.Write(0u);

        w.Write(CapsDefault);
        w.Write(0u); w.Write(0u); w.Write(0u); w.Write(0u);

        foreach (var mip in mips)
            w.Write(format == DdsFormat.Dxt1 ? BcEncoder.EncodeDxt1(mip) : BcEncoder.EncodeDxt5(mip));
    }
}
