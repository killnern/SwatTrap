namespace SwatBlox.Core.Textures;

/// <summary>Простое изображение RGBA8 в памяти.</summary>
public sealed class RgbaImage
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>Пиксели построчно: R, G, B, A.</summary>
    public byte[] Pixels { get; }

    public RgbaImage(int width, int height, byte[]? pixels = null)
    {
        Width = width;
        Height = height;
        Pixels = pixels ?? new byte[width * height * 4];
        if (Pixels.Length != width * height * 4)
            throw new ArgumentException("Размер массива пикселей не совпадает с размером изображения");
    }

    public int Index(int x, int y) => (y * Width + x) * 4;

    /// <summary>Уменьшение вдвое усреднением 2×2 — для мип-уровней.</summary>
    public RgbaImage HalfSize()
    {
        int w = Math.Max(1, Width / 2), h = Math.Max(1, Height / 2);
        var result = new RgbaImage(w, h);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int x0 = Math.Min(x * 2, Width - 1), x1 = Math.Min(x * 2 + 1, Width - 1);
            int y0 = Math.Min(y * 2, Height - 1), y1 = Math.Min(y * 2 + 1, Height - 1);
            int dst = result.Index(x, y);
            for (int c = 0; c < 4; c++)
            {
                int sum = Pixels[Index(x0, y0) + c] + Pixels[Index(x1, y0) + c]
                        + Pixels[Index(x0, y1) + c] + Pixels[Index(x1, y1) + c];
                result.Pixels[dst + c] = (byte)((sum + 2) / 4);
            }
        }
        return result;
    }

    /// <summary>Масштабирование: усреднение по площади при уменьшении, билинейное при увеличении.</summary>
    public RgbaImage Resize(int newWidth, int newHeight)
    {
        if (newWidth == Width && newHeight == Height)
            return this;

        var current = this;
        // Сначала уменьшаем вдвое, пока можно — так нет «лесенки» и мерцания.
        while (current.Width >= newWidth * 2 && current.Height >= newHeight * 2)
            current = current.HalfSize();
        if (current.Width == newWidth && current.Height == newHeight)
            return current;

        var result = new RgbaImage(newWidth, newHeight);
        double sx = (double)current.Width / newWidth, sy = (double)current.Height / newHeight;
        for (int y = 0; y < newHeight; y++)
        {
            double fy = (y + 0.5) * sy - 0.5;
            int y0 = Math.Clamp((int)Math.Floor(fy), 0, current.Height - 1);
            int y1 = Math.Min(y0 + 1, current.Height - 1);
            double ty = Math.Clamp(fy - y0, 0, 1);
            for (int x = 0; x < newWidth; x++)
            {
                double fx = (x + 0.5) * sx - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(fx), 0, current.Width - 1);
                int x1 = Math.Min(x0 + 1, current.Width - 1);
                double tx = Math.Clamp(fx - x0, 0, 1);
                int dst = result.Index(x, y);
                for (int c = 0; c < 4; c++)
                {
                    double top = current.Pixels[current.Index(x0, y0) + c] * (1 - tx) + current.Pixels[current.Index(x1, y0) + c] * tx;
                    double bottom = current.Pixels[current.Index(x0, y1) + c] * (1 - tx) + current.Pixels[current.Index(x1, y1) + c] * tx;
                    result.Pixels[dst + c] = (byte)Math.Clamp(Math.Round(top * (1 - ty) + bottom * ty), 0, 255);
                }
            }
        }
        return result;
    }
}
