using System.IO;
using TesseractOCR;
using TesseractOCR.Enums;
using TesseractOCR.Pix;

namespace ChinaChessAssistant;

internal readonly record struct PieceGlyphRecognition(char Glyph, double Confidence);

internal interface IPieceGlyphRecognizer
{
    bool TryRecognize(
        IReadOnlyCollection<(int X, int Y)> glyphPixels,
        out PieceGlyphRecognition recognition,
        out string recognizedText);
}

internal sealed class PieceGlyphOcr : IPieceGlyphRecognizer
{
    private const string AllowedGlyphs = "帅帥仕相马馬车車俥炮兵将將士象砲卒";
    private static readonly object EngineLock = new();
    private static readonly Lazy<Engine> SharedEngine = new(CreateEngine);

    internal static PieceGlyphOcr Instance { get; } = new();

    private PieceGlyphOcr()
    {
    }

    internal static void Shutdown()
    {
        lock (EngineLock)
        {
            if (SharedEngine.IsValueCreated)
                SharedEngine.Value.Dispose();
        }
    }

    public bool TryRecognize(
        IReadOnlyCollection<(int X, int Y)> glyphPixels,
        out PieceGlyphRecognition recognition,
        out string recognizedText)
    {
        ArgumentNullException.ThrowIfNull(glyphPixels);
        recognition = default;
        recognizedText = string.Empty;
        if (glyphPixels.Count < 8)
            return false;

        var imageBytes = GlyphPreprocessor.CreateOcrImage(glyphPixels);
        lock (EngineLock)
        {
            var engine = SharedEngine.Value;
            using var image = TesseractOCR.Pix.Image.LoadFromMemory(imageBytes);
            using var page = engine.Process(image, PageSegMode.SingleChar);
            var text = page.Text.Trim();
            recognizedText = text;
            if (!TryParseGlyph(text, out var glyph) ||
                !double.IsFinite(page.MeanConfidence))
                return false;

            recognition = new PieceGlyphRecognition(
                glyph, page.MeanConfidence / 100.0);
            return true;
        }
    }

    internal static bool TryParseGlyph(string text, out char glyph)
    {
        ArgumentNullException.ThrowIfNull(text);
        var candidate = text.Trim();
        if (candidate.Length == 1 && AllowedGlyphs.Contains(candidate[0]))
        {
            glyph = candidate[0];
            return true;
        }

        glyph = '\0';
        return false;
    }

    private static Engine CreateEngine()
    {
        var options = new Dictionary<string, object>
        {
            ["load_system_dawg"] = false,
            ["load_freq_dawg"] = false
        };
        return new Engine(
            Path.Combine(AppContext.BaseDirectory, "tessdata"),
            "chi_sim+chi_tra",
            EngineMode.LstmOnly,
            initialValues: options);
    }
}
