namespace SwatTrap.Core.Textures;

/// <summary>
/// Сжатие блоков 4×4 в DXT1 (BC1) и DXT5 (BC3).
/// Простой, но аккуратный кодер: концы отрезка по главной оси цвета + подбор ближайших индексов.
/// </summary>
public static class BcEncoder
{
    public static byte[] EncodeDxt1(RgbaImage image) => Encode(image, 8, (block, output, offset) => EncodeColorBlock(block, output, offset));

    public static byte[] EncodeDxt5(RgbaImage image) => Encode(image, 16, (block, output, offset) =>
    {
        EncodeAlphaBlock(block, output, offset);
        EncodeColorBlock(block, output, offset + 8);
    });

    private delegate void BlockEncoder(byte[] block, byte[] output, int offset);

    private static byte[] Encode(RgbaImage image, int blockBytes, BlockEncoder encodeBlock)
    {
        int blocksX = Math.Max(1, (image.Width + 3) / 4);
        int blocksY = Math.Max(1, (image.Height + 3) / 4);
        var output = new byte[blocksX * blocksY * blockBytes];

        Parallel.For(0, blocksY, by =>
        {
            var block = new byte[64];
            for (int bx = 0; bx < blocksX; bx++)
            {
                // Собираем блок 4×4 (за краем повторяем последний пиксель).
                for (int py = 0; py < 4; py++)
                for (int px = 0; px < 4; px++)
                {
                    int x = Math.Min(bx * 4 + px, image.Width - 1);
                    int y = Math.Min(by * 4 + py, image.Height - 1);
                    Array.Copy(image.Pixels, image.Index(x, y), block, (py * 4 + px) * 4, 4);
                }
                encodeBlock(block, output, (by * blocksX + bx) * blockBytes);
            }
        });
        return output;
    }

    // ───── Цвет (общая часть DXT1/DXT5) ─────

    private static void EncodeColorBlock(byte[] block, byte[] output, int offset)
    {
        // Главная ось — направление наибольшего разброса цвета (приближение через max-min по каналам).
        double meanR = 0, meanG = 0, meanB = 0;
        for (int i = 0; i < 16; i++)
        {
            meanR += block[i * 4]; meanG += block[i * 4 + 1]; meanB += block[i * 4 + 2];
        }
        meanR /= 16; meanG /= 16; meanB /= 16;

        // Ковариация → главная ось степенным методом.
        double rr = 0, rg = 0, rb = 0, gg = 0, gb = 0, bb = 0;
        for (int i = 0; i < 16; i++)
        {
            double r = block[i * 4] - meanR, g = block[i * 4 + 1] - meanG, b = block[i * 4 + 2] - meanB;
            rr += r * r; rg += r * g; rb += r * b; gg += g * g; gb += g * b; bb += b * b;
        }
        double ax = 1, ay = 1, az = 1;
        for (int iter = 0; iter < 8; iter++)
        {
            double nx = rr * ax + rg * ay + rb * az;
            double ny = rg * ax + gg * ay + gb * az;
            double nz = rb * ax + gb * ay + bb * az;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-9) { ax = ay = az = 0; break; }
            ax = nx / len; ay = ny / len; az = nz / len;
        }

        double minT = double.MaxValue, maxT = double.MinValue;
        for (int i = 0; i < 16; i++)
        {
            double t = (block[i * 4] - meanR) * ax + (block[i * 4 + 1] - meanG) * ay + (block[i * 4 + 2] - meanB) * az;
            minT = Math.Min(minT, t); maxT = Math.Max(maxT, t);
        }

        ushort c0 = To565(meanR + ax * maxT, meanG + ay * maxT, meanB + az * maxT);
        ushort c1 = To565(meanR + ax * minT, meanG + ay * minT, meanB + az * minT);

        // В DXT1 при c0 > c1 — режим 4 цветов (без прозрачности). Нужен именно он.
        if (c0 < c1) (c0, c1) = (c1, c0);

        uint indices = 0;
        if (c0 != c1)
        {
            var palette = new int[4, 3];
            From565(c0, out palette[0, 0], out palette[0, 1], out palette[0, 2]);
            From565(c1, out palette[1, 0], out palette[1, 1], out palette[1, 2]);
            for (int c = 0; c < 3; c++)
            {
                palette[2, c] = (2 * palette[0, c] + palette[1, c]) / 3;
                palette[3, c] = (palette[0, c] + 2 * palette[1, c]) / 3;
            }

            for (int i = 0; i < 16; i++)
            {
                int best = 0, bestDist = int.MaxValue;
                for (int p = 0; p < 4; p++)
                {
                    int dr = block[i * 4] - palette[p, 0], dg = block[i * 4 + 1] - palette[p, 1], db = block[i * 4 + 2] - palette[p, 2];
                    int dist = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                    if (dist < bestDist) { bestDist = dist; best = p; }
                }
                indices |= (uint)best << (i * 2);
            }
        }

        output[offset] = (byte)c0; output[offset + 1] = (byte)(c0 >> 8);
        output[offset + 2] = (byte)c1; output[offset + 3] = (byte)(c1 >> 8);
        output[offset + 4] = (byte)indices; output[offset + 5] = (byte)(indices >> 8);
        output[offset + 6] = (byte)(indices >> 16); output[offset + 7] = (byte)(indices >> 24);
    }

    private static ushort To565(double r, double g, double b)
    {
        int ri = (int)Math.Round(Math.Clamp(r, 0, 255) * 31 / 255.0);
        int gi = (int)Math.Round(Math.Clamp(g, 0, 255) * 63 / 255.0);
        int bi = (int)Math.Round(Math.Clamp(b, 0, 255) * 31 / 255.0);
        return (ushort)((ri << 11) | (gi << 5) | bi);
    }

    private static void From565(ushort c, out int r, out int g, out int b)
    {
        int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
        r = (r5 << 3) | (r5 >> 2);
        g = (g6 << 2) | (g6 >> 4);
        b = (b5 << 3) | (b5 >> 2);
    }

    // ───── Альфа (DXT5) ─────

    private static void EncodeAlphaBlock(byte[] block, byte[] output, int offset)
    {
        byte min = 255, max = 0;
        for (int i = 0; i < 16; i++)
        {
            byte a = block[i * 4 + 3];
            if (a < min) min = a;
            if (a > max) max = a;
        }

        // Режим 8 значений: a0 > a1.
        byte a0 = max, a1 = min;
        var palette = new int[8];
        palette[0] = a0; palette[1] = a1;
        for (int i = 1; i < 7; i++)
            palette[i + 1] = ((7 - i) * a0 + i * a1) / 7;

        ulong bits = 0;
        if (a0 != a1)
        {
            for (int i = 0; i < 16; i++)
            {
                int a = block[i * 4 + 3], best = 0, bestDist = int.MaxValue;
                for (int p = 0; p < 8; p++)
                {
                    int d = Math.Abs(a - palette[p]);
                    if (d < bestDist) { bestDist = d; best = p; }
                }
                bits |= (ulong)best << (i * 3);
            }
        }

        output[offset] = a0;
        output[offset + 1] = a1;
        for (int i = 0; i < 6; i++)
            output[offset + 2 + i] = (byte)(bits >> (i * 8));
    }
}
