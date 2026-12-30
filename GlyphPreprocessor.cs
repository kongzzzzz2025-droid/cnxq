using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChinaChessAssistant;

internal static class GlyphPreprocessor
{
    internal const int Size = 20;

    internal static bool[] NormalizePoints(
        IReadOnlyCollection<(int X, int Y)> points,
        double maximumExtent = Size * 0.95)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
            return new bool[Size * Size];
        if (maximumExtent is <= 0 or > Size)
            throw new ArgumentOutOfRangeException(nameof(maximumExtent));

        var minX = points.Min(point => point.X);
        var maxX = points.Max(point => point.X);
        var minY = points.Min(point => point.Y);
        var maxY = points.Max(point => point.Y);
        var width = maxX - minX + 1;
        var height = maxY - minY + 1;
        if (width < 3 || height < 3)
            return new bool[Size * Size];

        var scale = maximumExtent / Math.Max(width, height);
        var normalizedWidth = Math.Max(1, (int)Math.Round(width * scale));
        var normalizedHeight = Math.Max(1, (int)Math.Round(height * scale));
        var offsetX = (Size - normalizedWidth) / 2;
        var offsetY = (Size - normalizedHeight) / 2;
        var normalizedPoints = new (int X, int Y)[points.Count];
        var index = 0;
        foreach (var (x, y) in points)
        {
            normalizedPoints[index++] = (
                offsetX + Math.Clamp((int)Math.Round((x - minX) * scale), 0, normalizedWidth - 1),
                offsetY + Math.Clamp((int)Math.Round((y - minY) * scale), 0, normalizedHeight - 1));
        }

        var normalizedMinX = normalizedPoints.Min(point => point.X);
        var normalizedMaxX = normalizedPoints.Max(point => point.X);
        var normalizedMinY = normalizedPoints.Min(point => point.Y);
        var normalizedMaxY = normalizedPoints.Max(point => point.Y);
        var shiftX = (int)Math.Round(
            (Size - 1) / 2.0 - (normalizedMinX + normalizedMaxX) / 2.0,
            MidpointRounding.AwayFromZero);
        var shiftY = (int)Math.Round(
            (Size - 1) / 2.0 - (normalizedMinY + normalizedMaxY) / 2.0,
            MidpointRounding.AwayFromZero);

        var mask = new bool[Size * Size];
        foreach (var (x, y) in normalizedPoints)
        {
            var normalizedX = Math.Clamp(x + shiftX, 0, Size - 1);
            var normalizedY = Math.Clamp(y + shiftY, 0, Size - 1);
            mask[normalizedY * Size + normalizedX] = true;
        }
        return mask;
    }

    internal static byte[] CreateOcrImage(bool[] mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (mask.Length != Size * Size)
            throw new ArgumentException($"A glyph mask must be {Size}x{Size}.", nameof(mask));

        const int scale = 5;
        const int padding = 10;
        var imageSize = Size * scale + padding * 2;
        var pixels = new byte[imageSize * imageSize];
        Array.Fill(pixels, byte.MaxValue);
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
        {
            if (!mask[y * Size + x])
                continue;

            var left = padding + x * scale;
            var top = padding + y * scale;
            for (var dy = 0; dy < scale; dy++)
                Array.Fill(pixels, (byte)0, (top + dy) * imageSize + left, scale);
        }

        var bitmap = BitmapSource.Create(
            imageSize, imageSize, 96, 96, PixelFormats.Gray8, null, pixels, imageSize);
        bitmap.Freeze();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
