using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ChinaChessAssistant;

internal sealed record RecognitionSampleSaveResult(string Path, string? CleanupWarning);

internal sealed class RecognitionSampleStore
{
    private const int MaximumTemplatesPerPiece = 12;
    private readonly string directory;

    public RecognitionSampleStore(string? directory = null)
    {
        this.directory = directory ?? AppDataStorage.RecognitionSamplesDirectory;
    }

    public RecognitionSampleSaveResult SaveSquare(
        BitmapSource image,
        Rect grid,
        int square,
        char recognizedPiece,
        char correctedPiece,
        bool bottomSideIsBlack)
    {
        if (square is < 0 or >= 90)
            throw new ArgumentOutOfRangeException(nameof(square));
        if (grid.Width <= 0 || grid.Height <= 0)
            throw new ArgumentException("The detected grid must have positive dimensions.", nameof(grid));

        var pitchX = grid.Width / 8;
        var pitchY = grid.Height / 9;
        var centerX = grid.Left + square % 9 * pitchX;
        var centerY = grid.Top + square / 9 * pitchY;
        const double cellRadius = 0.48;
        var left = Math.Clamp((int)Math.Floor(centerX - pitchX * cellRadius), 0, image.PixelWidth - 1);
        var top = Math.Clamp((int)Math.Floor(centerY - pitchY * cellRadius), 0, image.PixelHeight - 1);
        var right = Math.Clamp((int)Math.Ceiling(centerX + pitchX * cellRadius) + 1, left + 1, image.PixelWidth);
        var bottom = Math.Clamp((int)Math.Ceiling(centerY + pitchY * cellRadius) + 1, top + 1, image.PixelHeight);
        var crop = new CroppedBitmap(
            image, new Int32Rect(left, top, right - left, bottom - top));
        crop.Freeze();

        Directory.CreateDirectory(directory);
        var physicalRecognized = bottomSideIsBlack ? SwapSide(recognizedPiece) : recognizedPiece;
        var physicalCorrected = bottomSideIsBlack ? SwapSide(correctedPiece) : correctedPiece;
        var fileName =
            $"{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-sq{square:00}-{Label(physicalRecognized)}-to-{Label(physicalCorrected)}-{Guid.NewGuid():N}.png";
        var path = Path.Combine(directory, fileName);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(crop));
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            encoder.Save(stream);
        string? cleanupWarning = null;
        try
        {
            PruneSamples(physicalCorrected, new[] { path }, fillFromNewest: true);
        }
        catch (Exception ex) when (IsSampleFileException(ex))
        {
            cleanupWarning = ex.Message;
        }
        return new RecognitionSampleSaveResult(path, cleanupWarning);
    }

    public Dictionary<char, BitmapSource[]> LoadSamples(
        out int skippedSamples,
        out string? cleanupWarning)
    {
        skippedSamples = 0;
        cleanupWarning = null;
        var samples = new Dictionary<char, List<BitmapSource>>();
        var loadedPaths = new Dictionary<char, List<string>>();
        if (!Directory.Exists(directory))
            return new Dictionary<char, BitmapSource[]>();

        foreach (var path in Directory.EnumerateFiles(directory, "*.png")
                     .OrderByDescending(file => Path.GetFileName(file), StringComparer.Ordinal))
        {
            if (!TryGetCorrectedPiece(path, out var piece))
                continue;
            if (!samples.TryGetValue(piece, out var pieceSamples))
            {
                pieceSamples = new List<BitmapSource>(MaximumTemplatesPerPiece);
                samples.Add(piece, pieceSamples);
                loadedPaths.Add(piece, new List<string>(MaximumTemplatesPerPiece));
            }
            if (pieceSamples.Count >= MaximumTemplatesPerPiece)
                continue;

            try
            {
                using var stream = File.OpenRead(path);
                var sample = BitmapFrame.Create(
                    stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (sample.PixelWidth < 8 || sample.PixelHeight < 8)
                {
                    skippedSamples++;
                    continue;
                }
                sample.Freeze();
                pieceSamples.Add(sample);
                loadedPaths[piece].Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       NotSupportedException or ArgumentException or FormatException or
                                       System.Runtime.InteropServices.COMException)
            {
                skippedSamples++;
            }
        }

        var cleanupWarnings = new List<string>();
        foreach (var (piece, paths) in loadedPaths)
        {
            try
            {
                PruneSamples(piece, paths);
            }
            catch (Exception ex) when (IsSampleFileException(ex))
            {
                cleanupWarnings.Add(ex.Message);
            }
        }
        if (cleanupWarnings.Count > 0)
            cleanupWarning = string.Join(" ", cleanupWarnings.Distinct(StringComparer.Ordinal));

        return samples
            .Where(pair => pair.Value.Count > 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    private void PruneSamples(
        char piece,
        IReadOnlyCollection<string> retainedPaths,
        bool fillFromNewest = false)
    {
        var candidates = Directory.EnumerateFiles(directory, "*.png")
            .Where(path => TryGetCorrectedPiece(path, out var savedPiece) && savedPiece == piece)
            .OrderByDescending(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();
        var retained = new HashSet<string>(retainedPaths, StringComparer.OrdinalIgnoreCase);
        if (fillFromNewest)
        {
            foreach (var path in candidates)
            {
                if (retained.Count >= MaximumTemplatesPerPiece)
                    break;
                retained.Add(path);
            }
        }

        foreach (var path in candidates)
            if (!retained.Contains(path))
                File.Delete(path);
    }

    private static bool IsSampleFileException(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static bool TryGetCorrectedPiece(string path, out char piece)
    {
        piece = '\0';
        var segments = Path.GetFileNameWithoutExtension(path).Split('-');
        if (segments.Length < 6 || segments[^3] != "to" ||
            segments[^2].Length != 1)
            return false;

        var label = segments[^2][0];
        if (label is not ('K' or 'A' or 'E' or 'H' or 'R' or 'C' or 'P' or
            'k' or 'a' or 'e' or 'h' or 'r' or 'c' or 'p'))
            return false;
        piece = label;
        return true;
    }

    private static char SwapSide(char piece) => piece == '\0' ? piece :
        char.IsUpper(piece) ? char.ToLowerInvariant(piece) : char.ToUpperInvariant(piece);

    private static string Label(char piece) => piece == '\0' ? "empty" : piece.ToString();
}
