using System.Collections.Frozen;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ChinaChessAssistant;

internal static class BoardGlyphTemplates
{
    private static readonly Lazy<FrozenDictionary<(char Glyph, bool IsRed), bool[][]>> CachedTemplates =
        new(CreateTemplates);

    internal static FrozenDictionary<(char Glyph, bool IsRed), bool[][]> Templates =>
        CachedTemplates.Value;

    private static FrozenDictionary<(char Glyph, bool IsRed), bool[][]> CreateTemplates()
    {
        var samples = new Dictionary<(char Glyph, bool IsRed), List<bool[]>>();
        var opening = XiangqiEngine.StartingPosition();
        foreach (var (fileName, reverseSides) in new[]
        {
            ("basic1.png", false),
            ("basic2.png", true)
        })
        {
            var resourceName = $"ChinaChessAssistant.Assets.BoardSamples.{fileName}";
            using var stream = typeof(BoardGlyphTemplates).Assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded board sample: {resourceName}.");
            var bitmap = BitmapFrame.Create(
                stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            bitmap.Freeze();
            var bounds = BoardVision.FindBoardArea(bitmap)
                ?? throw new InvalidOperationException($"Could not find the board in {fileName}.");
            var gridLeft = bounds.Left + bounds.Width * 0.065;
            var gridTop = bounds.Top + bounds.Height * 0.054;
            var gridWidth = bounds.Width * 0.87;
            var gridHeight = bounds.Height * 0.892;
            var cropSize = (int)Math.Round(
                Math.Min(gridWidth / 8, gridHeight / 9) * 0.88);

            for (var square = 0; square < opening.Length; square++)
            {
                var piece = opening[square];
                if (piece == '\0')
                    continue;
                if (reverseSides)
                    piece = char.IsUpper(piece)
                        ? char.ToLowerInvariant(piece)
                        : char.ToUpperInvariant(piece);

                var row = square / 9;
                var column = square % 9;
                var centerX = (int)Math.Round(gridLeft + column * gridWidth / 8);
                var centerY = (int)Math.Round(gridTop + row * gridHeight / 9);
                var cropRect = new Int32Rect(
                    centerX - cropSize / 2, centerY - cropSize / 2, cropSize, cropSize);
                if (cropRect.X < 0 || cropRect.Y < 0 ||
                    cropRect.X + cropRect.Width > bitmap.PixelWidth ||
                    cropRect.Y + cropRect.Height > bitmap.PixelHeight)
                    throw new InvalidOperationException(
                        $"Board sample crop {cropRect} is outside {fileName}.");

                var crop = new CroppedBitmap(bitmap, cropRect);
                crop.Freeze();
                var isRed = char.IsUpper(piece);
                var template = BoardVision.CreateLearnedSampleTemplate(crop, isRed);
                if (template is null)
                    throw new InvalidOperationException(
                        $"The board sample at square {square} in {fileName} contains no usable glyph.");
                foreach (var glyph in PieceGlyphAliases(piece))
                {
                    var key = (glyph, isRed);
                    if (!samples.TryGetValue(key, out var glyphSamples))
                        samples[key] = glyphSamples = [];
                    glyphSamples.Add(template);
                }
            }
        }

        return samples.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    private static char[] PieceGlyphAliases(char piece)
    {
        var isRed = char.IsUpper(piece);
        return char.ToUpperInvariant(piece) switch
        {
            'K' => isRed ? ['帅', '帥'] : ['将', '將'],
            'A' => isRed ? ['仕'] : ['士'],
            'E' => isRed ? ['相'] : ['象'],
            'H' => ['马', '馬'],
            'R' => ['车', '車'],
            'C' => isRed ? ['炮'] : ['炮', '砲'],
            'P' => isRed ? ['兵'] : ['卒'],
            _ => []
        };
    }
}
