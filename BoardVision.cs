using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brushes = System.Windows.Media.Brushes;
using FlowDirection = System.Windows.FlowDirection;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;

namespace ChinaChessAssistant;

internal enum PieceClassificationStrategy
{
    VisualGlyphOnly,
    VisualGlyphWithPieceCountConstraints,
    OcrVisualWithPieceCountConstraints
}

internal sealed class BoardVision
{
    private sealed class RentedPixelBuffer : IDisposable
    {
        private byte[]? pixels;

        public byte[] Pixels =>
            pixels ?? throw new ObjectDisposedException(nameof(RentedPixelBuffer));

        public RentedPixelBuffer(BitmapSource image)
        {
            var length = checked(image.PixelWidth * image.PixelHeight * 4);
            var rented = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                image.CopyPixels(rented, image.PixelWidth * 4, 0);
                pixels = rented;
            }
            catch
            {
                ArrayPool<byte>.Shared.Return(rented, clearArray: true);
                throw;
            }
        }

        public void Dispose()
        {
            if (pixels is not { } rented)
                return;
            pixels = null;
            ArrayPool<byte>.Shared.Return(rented, clearArray: true);
        }
    }

    private static readonly char[] PieceTypes = ['K', 'A', 'E', 'H', 'R', 'C', 'P'];
    private static readonly int[] PieceLimits = [1, 2, 2, 2, 2, 2, 5];
    internal const int GlyphTemplateSize = GlyphPreprocessor.Size;
    private const double FontTemplateNormalizationExtent = GlyphTemplateSize * 0.9;
    private const double GlyphNormalizationExtent = GlyphTemplateSize * 0.95;
    private const int MinimumGlyphForegroundPoints = 8;
    private const int MinimumColorSignalPixels = 12;
    private const double StandardGlyphMatchThreshold = 0.34;
    private const double OpeningGlyphMatchThreshold = 0.38;
    private const double MaximumUncertainGlyphDistance = 0.45;
    private const double MinimumRedChannel = 75;
    private const double MinimumRedGreenDifference = 40;
    private const double MinimumRedGreenRatio = 1.5;
    private const double MinimumRedBlueRatio = 1.3;
    private const double MinimumDarkForegroundContrast = 24;
    private const double RelativeDarkForegroundContrast = 0.16;
    private const double MinimumRedForegroundContrast = 12;
    private const double RelativeRedForegroundContrast = 0.08;
    private const int MaximumLearnedSampleImprovement = 16;
    private const double MinimumRimRemovedScoreImprovement = 0.05;
    private const int RimAngles = 32;
    private static readonly (double Cos, double Sin)[] RimAngleVectors =
        Enumerable.Range(0, RimAngles)
            .Select(angle =>
            {
                var radians = angle * Math.PI * 2 / RimAngles;
                return (Math.Cos(radians), Math.Sin(radians));
            })
            .ToArray();
    private const double MinRimContrast = 28;
    private const int GlyphRimProbeAngles = 64;
    private const int MinimumGlyphRimProbeCoverage = 8;
    private const double GlyphRimRadiusRatio = 0.60;
    private const double MinimumGlyphRimRadiusRatio = 0.30;
    private const double MaximumGlyphRimRadiusRatio = 0.98;
    private const double GlyphRimProbeOffset = 0.04;
    private const double GlyphRimMinimumValleyContrast = 4;
    private const double GlyphRimRemovalHalfWidth = 0.018;
    private const double GlyphCoreRadiusFactor = 0.26;
    private static readonly FrozenDictionary<char, char> RedPieces = new Dictionary<char, char>
    {
        ['帅'] = 'K', ['帥'] = 'K', ['仕'] = 'A', ['相'] = 'E', ['马'] = 'H', ['馬'] = 'H',
        ['车'] = 'R', ['車'] = 'R', ['俥'] = 'R', ['炮'] = 'C', ['兵'] = 'P'
    }.ToFrozenDictionary();
    private static readonly FrozenDictionary<char, char> BlackPieces = new Dictionary<char, char>
    {
        ['将'] = 'k', ['將'] = 'k', ['士'] = 'a', ['象'] = 'e', ['马'] = 'h', ['馬'] = 'h',
        ['车'] = 'r', ['車'] = 'r', ['炮'] = 'c', ['砲'] = 'c', ['卒'] = 'p'
    }.ToFrozenDictionary();
    private static readonly Lazy<FrozenDictionary<char, bool[][]>> BaseTemplates =
        new(CreateBaseTemplates);
    private readonly FrozenDictionary<char, bool[][]> templates;
    private readonly Dictionary<(char Glyph, bool IsRed), bool[][]> learnedSampleTemplates;
    private readonly IPieceGlyphRecognizer? glyphRecognizer;
    internal readonly record struct DiscRim(
        double Radius, double CenterOffsetX, double CenterOffsetY, int Coverage, bool Found);
    private readonly record struct ForegroundPixels(
        List<(int X, int Y)> Red,
        List<(int X, int Y)> Black,
        List<(int X, int Y)> OriginalRed,
        List<(int X, int Y)> OriginalBlack,
        List<(int X, int Y)> CoreRed,
        List<(int X, int Y)> CoreBlack);
    private static readonly ForegroundPixels EmptyForeground = new([], [], [], [], [], []);
    internal readonly record struct GlyphMaskQuality(
        int ForegroundPixels,
        int CropEdgePixels,
        int CropEdgeSectors,
        int RimResidualPixels,
        int RimResidualSectors,
        bool MayBeClipped,
        bool HasCircularRimResidual);

    public BoardVision(IReadOnlyDictionary<char, BitmapSource[]>? learnedSamples = null)
        : this(learnedSamples, PieceGlyphOcr.Instance)
    {
    }

    internal BoardVision(
        IReadOnlyDictionary<char, BitmapSource[]>? learnedSamples,
        IPieceGlyphRecognizer? glyphRecognizer)
    {
        templates = BaseTemplates.Value;
        this.glyphRecognizer = glyphRecognizer;
        learnedSampleTemplates = new Dictionary<(char Glyph, bool IsRed), bool[][]>();
        if (learnedSamples is null)
            return;

        foreach (var (piece, images) in learnedSamples)
        {
            var glyph = PieceGlyph(piece);
            if (glyph == '\0')
                continue;
            var key = (glyph, char.IsUpper(piece));
            var templates = images
                .Select(image => CreateLearnedSampleTemplate(image, key.Item2))
                .Where(template => template is not null)
                .Select(template => template!)
                .ToArray();
            if (templates.Length > 0)
                learnedSampleTemplates[key] = templates;
        }
    }

    private static FrozenDictionary<char, bool[][]> CreateBaseTemplates()
    {
        var fonts = new[]
        {
            "Microsoft YaHei", "KaiTi", "SimSun", "MingLiU", "STKaiti",
            "SimHei", "FangSong", "DengXian", "STSong"
        };
        return RedPieces.Keys.Concat(BlackPieces.Keys).Distinct()
            .ToFrozenDictionary(
                glyph => glyph,
                glyph => fonts
                    .SelectMany(font => new[]
                    {
                        CreateTemplate(glyph, font, false),
                        CreateTemplate(glyph, font, true)
                    })
                    .ToArray());
    }

    public static Rect? FindBoardArea(BitmapSource bitmap)
    {
        var image = EnsureBgra32(bitmap);
        using var pixelBuffer = new RentedPixelBuffer(image);
        var pixels = pixelBuffer.Pixels;
        var warmRows = new int[image.PixelHeight];
        var warmColumns = new int[image.PixelWidth];
        var neutralRows = new int[image.PixelHeight];
        var neutralColumns = new int[image.PixelWidth];
        for (var y = 0; y < image.PixelHeight; y++)
        for (var x = 0; x < image.PixelWidth; x++)
        {
            var at = (y * image.PixelWidth + x) * 4;
            var red = pixels[at + 2];
            var green = pixels[at + 1];
            var blue = pixels[at];
            if (red > 165 && green > 115 && blue > 65 &&
                red > green * 1.08 && green > blue * 1.08)
            {
                warmRows[y]++;
                warmColumns[x]++;
            }
            if (red > 140 && green > 140 && blue > 140 &&
                Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue)) < 25)
            {
                neutralRows[y]++;
                neutralColumns[x]++;
            }
        }

        var warmArea = FindColorArea(warmRows, warmColumns, image.PixelWidth, image.PixelHeight);
        if (warmArea is Rect area)
            return area;
        var neutralArea = FindColorArea(neutralRows, neutralColumns, image.PixelWidth, image.PixelHeight);
        if (neutralArea is Rect grayArea && grayArea.Width < image.PixelWidth * 0.92 &&
            grayArea.Height < image.PixelHeight * 0.98)
            return grayArea;

        if (FindGridBounds(image, pixels) is Rect detectedGrid)
        {
            var gridPitchX = detectedGrid.Width / 8;
            var gridPitchY = detectedGrid.Height / 9;
            const double gridMargin = 0.36;
            var gridLeft = Math.Max(0, detectedGrid.Left - gridMargin * gridPitchX);
            var gridTop = Math.Max(0, detectedGrid.Top - gridMargin * gridPitchY);
            var gridRight = Math.Min(image.PixelWidth, detectedGrid.Right + gridMargin * gridPitchX);
            var gridBottom = Math.Min(image.PixelHeight, detectedGrid.Bottom + gridMargin * gridPitchY);
            return new Rect(gridLeft, gridTop, gridRight - gridLeft, gridBottom - gridTop);
        }

        var horizontal = new double[image.PixelHeight];
        var vertical = new double[image.PixelWidth];
        for (var y = 0; y < image.PixelHeight; y++)
        for (var x = 0; x < image.PixelWidth; x++)
        {
            var at = (y * image.PixelWidth + x) * 4;
            if (pixels[at + 2] < 145 && pixels[at + 1] < 145 && pixels[at] < 155)
            {
                horizontal[y]++;
                vertical[x]++;
            }
        }

        for (var y = 0; y < horizontal.Length; y++) horizontal[y] /= image.PixelWidth;
        for (var x = 0; x < vertical.Length; x++) vertical[x] /= image.PixelHeight;

        var rows = FindGridLines(horizontal, 10);
        var columns = FindGridLines(vertical, 9);
        if (rows is null || columns is null) return null;
        var pitchX = (columns.Value.End - columns.Value.Start) / 8.0;
        var pitchY = (rows.Value.End - rows.Value.Start) / 9.0;
        const double margin = 0.36;
        var left = columns.Value.Start - margin * pitchX;
        var top = rows.Value.Start - margin * pitchY;
        var right = columns.Value.End + margin * pitchX;
        var bottom = rows.Value.End + margin * pitchY;
        return new Rect(
            Math.Max(0, left),
            Math.Max(0, top),
            Math.Min(image.PixelWidth, right) - Math.Max(0, left),
            Math.Min(image.PixelHeight, bottom) - Math.Max(0, top));
    }

    public char[] Read(
        BitmapSource bitmap,
        out int pieces,
        out Rect? gridBounds,
        out int uncertainPieces,
        out int[] uncertainSquares,
        out bool[] occupiedSquares,
        out bool bottomSideIsBlack,
        char[]? trustedBaseline = null,
        bool? bottomSideIsBlackOverride = null) =>
        Read(bitmap, out pieces, out gridBounds, out uncertainPieces, out uncertainSquares,
            out occupiedSquares, out bottomSideIsBlack, out _, trustedBaseline,
            bottomSideIsBlackOverride);

    public char[] Read(
        BitmapSource bitmap,
        out int pieces,
        out Rect? gridBounds,
        out int uncertainPieces,
        out int[] uncertainSquares,
        out bool[] occupiedSquares,
        out bool bottomSideIsBlack,
        out Dictionary<int, Dictionary<char, double>> classificationScores,
        char[]? trustedBaseline = null,
        bool? bottomSideIsBlackOverride = null) =>
        Read(bitmap, out pieces, out gridBounds, out uncertainPieces, out uncertainSquares,
            out occupiedSquares, out bottomSideIsBlack, out classificationScores, out _,
            trustedBaseline, bottomSideIsBlackOverride);

    public char[] Read(
        BitmapSource bitmap,
        out int pieces,
        out Rect? gridBounds,
        out int uncertainPieces,
        out int[] uncertainSquares,
        out bool[] occupiedSquares,
        out bool bottomSideIsBlack,
        out Dictionary<int, Dictionary<char, double>> classificationScores,
        out bool sideOrientationIsReliable,
        char[]? trustedBaseline = null,
        bool? bottomSideIsBlackOverride = null,
        bool allowOrientationInference = false,
        Action<int, bool[]>? glyphMaskObserver = null,
        Action<int, bool[], bool[], bool[]>? glyphMaskCandidatesObserver = null,
        PieceClassificationStrategy classificationStrategy =
            PieceClassificationStrategy.OcrVisualWithPieceCountConstraints,
        Action<int, string, string>? glyphQualityObserver = null,
        Action<int, string>? uncertaintyReasonObserver = null,
        Action<int, string, PieceGlyphRecognition?, char>? glyphOcrObserver = null)
    {
        var usePieceCountConstraints = classificationStrategy switch
        {
            PieceClassificationStrategy.VisualGlyphOnly => false,
            PieceClassificationStrategy.VisualGlyphWithPieceCountConstraints or
                PieceClassificationStrategy.OcrVisualWithPieceCountConstraints => true,
            _ => throw new ArgumentOutOfRangeException(nameof(classificationStrategy))
        };
        var useOcr = classificationStrategy ==
            PieceClassificationStrategy.OcrVisualWithPieceCountConstraints;
        classificationScores = new Dictionary<int, Dictionary<char, double>>();
        sideOrientationIsReliable = false;
        var image = EnsureBgra32(bitmap);
        using var pixelBuffer = new RentedPixelBuffer(image);
        var pixels = pixelBuffer.Pixels;
        var board = new char[90];
        var physicalPieces = new char[90];
        var kingScores = Enumerable.Repeat(double.MaxValue, 90).ToArray();
        var kingCandidateSides = new char[90];
        var pieceScores = new Dictionary<int, Dictionary<char, double>>();
        var physicalPieceScores = new Dictionary<int, Dictionary<char, double>>();
        var unresolvedSquares = new HashSet<int>();
        var classificationUncertaintyReasons = new Dictionary<int, HashSet<string>>();
        var maskQualityIssues = new Dictionary<int, string>();
        var maskQualityVariantCandidates = new Dictionary<int, char>();
        void MarkUncertain(int square, string reason)
        {
            unresolvedSquares.Add(square);
            if (!classificationUncertaintyReasons.TryGetValue(square, out var reasons))
                classificationUncertaintyReasons[square] = reasons = new HashSet<string>();
            reasons.Add(reason);
        }
        var glyphDiagnosticsRequested =
            glyphMaskObserver is not null || glyphMaskCandidatesObserver is not null;
        pieces = 0;
        gridBounds = FindGridBounds(image, pixels);
        const double pieceMargin = 0.36;
        var pitchX = (image.PixelWidth - 1.0) / (8 + 2 * pieceMargin);
        var pitchY = (image.PixelHeight - 1.0) / (9 + 2 * pieceMargin);
        var rimBySquare = new DiscRim[90];
        var foregroundBySquare = new ForegroundPixels[90];
        var diagnosticForegroundBySquare = glyphDiagnosticsRequested
            ? new ForegroundPixels[90]
            : null;
        var centerEvidenceBySquare = new ForegroundPixels[90];
        var offsetX = pieceMargin * pitchX;
        var offsetY = pieceMargin * pitchY;
        if (gridBounds is Rect detectedGrid)
        {
            pitchX = detectedGrid.Width / 8;
            pitchY = detectedGrid.Height / 9;
            offsetX = detectedGrid.Left;
            offsetY = detectedGrid.Top;
        }
        var minPitch = Math.Min(pitchX, pitchY);
        var minRedPixels = Math.Max(8, (int)Math.Round(pitchX * pitchY * 0.003));
        var minBlackPixels = Math.Max(12, (int)Math.Round(pitchX * pitchY * 0.004));
        for (var row = 0; row < 10; row++)
        for (var col = 0; col < 9; col++)
        {
            var x = (int)Math.Round(offsetX + col * pitchX);
            var y = (int)Math.Round(offsetY + row * pitchY);
            var square = row * 9 + col;
            var centerX = x;
            var centerY = y;
            var evidenceRadius = Math.Max(5, minPitch * 0.30);
            centerEvidenceBySquare[square] = CollectForegroundPixels(
                pixels, image.PixelWidth, image.PixelHeight, centerX, centerY,
                evidenceRadius, minPitch * 0.035);
            if (!HasForeground(centerEvidenceBySquare[square], minRedPixels, minBlackPixels))
                continue;
            rimBySquare[square] = FindDiscRim(
                pixels, image.PixelWidth, image.PixelHeight, x, y, minPitch);
        }
        var referenceRadii = Enumerable.Range(0, 90)
            .Where(square => rimBySquare[square].Found &&
                             HasForeground(centerEvidenceBySquare[square], minRedPixels, minBlackPixels))
            .Select(square => rimBySquare[square].Radius)
            .ToArray();
        var referenceRadius = referenceRadii.Length == 0 ? 0.39 : Median(referenceRadii);
        for (var row = 0; row < 10; row++)
        for (var col = 0; col < 9; col++)
        {
            var square = row * 9 + col;
            if (!rimBySquare[square].Found) continue;
            var x = (int)Math.Round(offsetX + col * pitchX);
            var y = (int)Math.Round(offsetY + row * pitchY);
            var previousRim = rimBySquare[square];
            var refinedRim = FindDiscRim(
                pixels, image.PixelWidth, image.PixelHeight, x, y, minPitch,
                referenceRadius, (0, 0));
            if (refinedRim.Found)
                rimBySquare[square] = refinedRim;
            else if (Math.Abs(previousRim.Radius - referenceRadius) > 0.06)
                rimBySquare[square] = previousRim with { Found = false };
            var rim = rimBySquare[square];
            var centerX = (int)Math.Round(x + rim.CenterOffsetX);
            var centerY = (int)Math.Round(y + rim.CenterOffsetY);
            if (centerX != x || centerY != y)
                centerEvidenceBySquare[square] = CollectForegroundPixels(
                    pixels, image.PixelWidth, image.PixelHeight, centerX, centerY,
                    Math.Max(5, minPitch * 0.30), minPitch * 0.035);
            if (!HasForeground(centerEvidenceBySquare[square], minRedPixels, minBlackPixels))
            {
                foregroundBySquare[square] = EmptyForeground;
                if (diagnosticForegroundBySquare is not null)
                    diagnosticForegroundBySquare[square] = EmptyForeground;
                continue;
            }
            var glyphRadius = Math.Max(5, minPitch * (minPitch < 70 ? 0.36 : 0.30));
            foregroundBySquare[square] = CollectForegroundPixels(
                pixels, image.PixelWidth, image.PixelHeight, centerX, centerY, glyphRadius,
                glyphPitch: minPitch, expectedDiscRadius: rim.Radius);
            if (diagnosticForegroundBySquare is not null)
                diagnosticForegroundBySquare[square] = CollectForegroundPixels(
                    pixels, image.PixelWidth, image.PixelHeight, centerX, centerY,
                    GetExpandedGlyphCropRadius(minPitch, rim.Radius),
                    glyphPitch: minPitch, expectedDiscRadius: rim.Radius,
                    useLocalRimContrast: true);
        }
        var occupiedByDisc = new bool[90];
        for (var square = 0; square < 90; square++)
        {
            var rim = rimBySquare[square];
            occupiedByDisc[square] = rim.Found &&
                HasForeground(centerEvidenceBySquare[square], minRedPixels, minBlackPixels);
        }
        occupiedSquares = occupiedByDisc;
        pieces = occupiedByDisc.Count(occupied => occupied);
        var incremental = trustedBaseline is { Length: 90 } &&
                          XiangqiEngine.IsValidPosition(trustedBaseline);
        var squaresToClassify = incremental
            ? FindIncrementalSquares(trustedBaseline!, occupiedByDisc)
            : null;
        var standardOpeningLayout = OpeningPositionDetector.MatchesOpeningOccupancy(occupiedByDisc);
        var openingLikeLayout = standardOpeningLayout ||
                                OpeningPositionDetector.IsPotentialOpeningLineOccupancy(occupiedByDisc);
        var exactOpeningLayout = OpeningPositionDetector.MatchesExactOpeningOccupancy(occupiedByDisc);
        var bottomRedPieces = 0;
        var bottomBlackPieces = 0;
        var topRedPieces = 0;
        var topBlackPieces = 0;
        for (var square = 0; square < 90; square++)
        {
            if (!occupiedByDisc[square]) continue;
            var foreground = PreferClassifiableForeground(foregroundBySquare[square]);
            var row = square / 9;
            if (!TryClassifyPieceColor(foreground, out var isRed))
                continue;
            if (row >= 5)
            {
                if (isRed) bottomRedPieces++;
                else bottomBlackPieces++;
            }
            else
            {
                if (isRed) topRedPieces++;
                else topBlackPieces++;
            }
        }
        var colorInferredBottomIsBlack = InferBottomSideIsBlackFromColorEvidence(
            topRedPieces, topBlackPieces, bottomRedPieces, bottomBlackPieces);
        bottomSideIsBlack = bottomSideIsBlackOverride ?? colorInferredBottomIsBlack ?? false;

        for (var row = 0; row < 10; row++)
        for (var col = 0; col < 9; col++)
        {
            var gridX = (int)Math.Round(offsetX + col * pitchX);
            var gridY = (int)Math.Round(offsetY + row * pitchY);
            var square = row * 9 + col;
            var rim = rimBySquare[square];
            if (!rim.Found) continue;
            var x = (int)Math.Round(gridX + rim.CenterOffsetX);
            var y = (int)Math.Round(gridY + rim.CenterOffsetY);
            if (incremental && !squaresToClassify!.Contains(square))
            {
                var trustedPiece = trustedBaseline![square];
                var physicalPiece = bottomSideIsBlack ? SwapSide(trustedPiece) : trustedPiece;
                physicalPieces[square] = physicalPiece;
                physicalPieceScores[square] = new Dictionary<char, double>
                {
                    [physicalPiece] = 0
                };
                kingCandidateSides[square] = char.IsUpper(trustedPiece) ? 'K' : 'k';
                if (char.ToUpperInvariant(trustedPiece) == 'K')
                    kingScores[square] = 0;
                continue;
            }
            if (!HasForeground(centerEvidenceBySquare[square], minRedPixels, minBlackPixels))
            {
                glyphQualityObserver?.Invoke(square, "未生成字形", "棋子前景证据不足");
                MarkUncertain(square, "无法确认棋子前景或颜色信号");
                continue;
            }
            var cleanedForegroundPixels = foregroundBySquare[square];
            var foregroundPixels = PreferClassifiableForeground(cleanedForegroundPixels);
            var redPixels = foregroundPixels.Red;
            var blackPixels = foregroundPixels.Black;
            var hasRedSignal = redPixels.Count >= MinimumColorSignalPixels;
            var hasBlackSignal = blackPixels.Count >= MinimumColorSignalPixels;
            if (!hasRedSignal && !hasBlackSignal)
            {
                glyphQualityObserver?.Invoke(square, "未生成字形", "字形颜色证据不足");
                MarkUncertain(square, "字形颜色证据不足");
                continue;
            }
            if (hasRedSignal && hasBlackSignal &&
                Math.Min(redPixels.Count, blackPixels.Count) * 2 > Math.Max(redPixels.Count, blackPixels.Count))
            {
                glyphQualityObserver?.Invoke(square, "未生成字形", "红黑前景混杂");
                MarkUncertain(square, "红黑前景混杂，颜色归属不明确");
                continue;
            }
            var isRed = hasRedSignal && (!hasBlackSignal || redPixels.Count > blackPixels.Count);
            var glyphPixels = isRed ? redPixels : blackPixels;
            var cleanGlyphPixels = isRed
                ? cleanedForegroundPixels.Red
                : cleanedForegroundPixels.Black;
            var originalGlyphPixels = isRed
                ? cleanedForegroundPixels.OriginalRed
                : cleanedForegroundPixels.OriginalBlack;
            var coreGlyphPixels = isRed
                ? cleanedForegroundPixels.CoreRed
                : cleanedForegroundPixels.CoreBlack;
            var glyphRadius = Math.Max(5, minPitch * (minPitch < 70 ? 0.36 : 0.30));
            var expandedRadius = GetExpandedGlyphCropRadius(minPitch, rim.Radius);
            var expandedForeground = diagnosticForegroundBySquare is not null
                ? diagnosticForegroundBySquare[square]
                : CollectForegroundPixels(
                    pixels, image.PixelWidth, image.PixelHeight, x, y,
                    expandedRadius,
                    glyphPitch: minPitch, expectedDiscRadius: rim.Radius,
                    useLocalRimContrast: true);
            var expandedGlyphPixels = isRed ? expandedForeground.Red : expandedForeground.Black;
            var baseQuality = AssessGlyphMaskQuality(
                cleanGlyphPixels, glyphRadius, rim.Radius, minPitch);
            var originalQuality = AssessGlyphMaskQuality(
                originalGlyphPixels, glyphRadius, rim.Radius, minPitch);
            var coreQuality = AssessGlyphMaskQuality(
                coreGlyphPixels, glyphRadius, rim.Radius, minPitch);
            var expandedQuality = AssessGlyphMaskQuality(
                expandedGlyphPixels, expandedRadius, rim.Radius, minPitch);
            var expansionEvidence = expandedRadius > glyphRadius
                ? MeasureGlyphExpansionEvidence(
                    expandedGlyphPixels, glyphRadius, expandedRadius, rim.Radius, minPitch)
                : (PixelCount: 0, SectorCount: 0);
            var expandForCompleteness = ShouldExpandGlyphForCompleteness(
                expansionEvidence.PixelCount, expansionEvidence.SectorCount, minPitch);
            // A near-opening occupancy lets the opening priors survive a few missed discs.
            var glyphThreshold = usePieceCountConstraints && openingLikeLayout
                ? OpeningGlyphMatchThreshold
                : StandardGlyphMatchThreshold;
            var glyphCenter = Math.Max(5, (int)Math.Ceiling(glyphRadius));
            var rimRemovedGlyph = MatchGlyph(
                glyphPixels, isRed ? RedPieces.Keys : BlackPieces.Keys, isRed, glyphThreshold,
                glyphCenter, glyphCenter, minPitch, rim.Radius,
                out _, out var rimRemovedKingDistance,
                out var rimRemovedBestDistance, out var rimRemovedScores);
            var cleanedGlyph = MatchGlyph(
                cleanGlyphPixels, isRed ? RedPieces.Keys : BlackPieces.Keys, isRed, glyphThreshold,
                glyphCenter, glyphCenter, minPitch, rim.Radius,
                out var normalizedGlyphMask, out _, out _, out _);
            var originalGlyph = MatchGlyph(
                originalGlyphPixels, isRed ? RedPieces.Keys : BlackPieces.Keys, isRed, glyphThreshold,
                glyphCenter, glyphCenter, minPitch, rim.Radius,
                out var originalGlyphMask, out var originalKingDistance,
                out var originalBestDistance, out var originalScores);
            var coreGlyph = MatchGlyph(
                coreGlyphPixels, isRed ? RedPieces.Keys : BlackPieces.Keys, isRed, glyphThreshold,
                glyphCenter, glyphCenter, minPitch, rim.Radius,
                out var coreGlyphMask, out var coreKingDistance,
                out var coreBestDistance, out var coreScores);
            var hasExpandedGlyphCandidate =
                ShouldUseExpandedGlyphMask(originalGlyphPixels.Count, expandedGlyphPixels.Count) ||
                expandForCompleteness &&
                expandedGlyphPixels.Count >= MinimumGlyphForegroundPoints;
            var expandedGlyph = '\0';
            var expandedKingDistance = double.MaxValue;
            var expandedBestDistance = double.MaxValue;
            var expandedScores = new Dictionary<char, double>();
            var expandedGlyphMask = new bool[GlyphTemplateSize * GlyphTemplateSize];
            if (hasExpandedGlyphCandidate)
            {
                var expandedCenter = Math.Max(5, (int)Math.Ceiling(expandedRadius));
                expandedGlyph = MatchGlyph(
                    expandedGlyphPixels, isRed ? RedPieces.Keys : BlackPieces.Keys, isRed, glyphThreshold,
                    expandedCenter, expandedCenter, minPitch, rim.Radius,
                    out expandedGlyphMask, out expandedKingDistance,
                    out expandedBestDistance, out expandedScores);
            }
            glyphMaskCandidatesObserver?.Invoke(
                square,
                (bool[])(hasExpandedGlyphCandidate ? expandedGlyphMask : normalizedGlyphMask).Clone(),
                (bool[])originalGlyphMask.Clone(),
                (bool[])coreGlyphMask.Clone());
            var useRimRemovedMatch = ShouldUseRimRemovedMatch(
                rimRemovedGlyph, rimRemovedBestDistance,
                originalGlyph, originalBestDistance);
            var selectedVariant = useRimRemovedMatch ? "rim-removed" : "original";
            var glyph = useRimRemovedMatch ? rimRemovedGlyph : originalGlyph;
            var kingDistance = useRimRemovedMatch ? rimRemovedKingDistance : originalKingDistance;
            var bestDistance = useRimRemovedMatch ? rimRemovedBestDistance : originalBestDistance;
            var glyphScores = useRimRemovedMatch ? rimRemovedScores : originalScores;
            var selectedGlyphMask = normalizedGlyphMask;
            var selectedGlyphPixels = useRimRemovedMatch ? glyphPixels : originalGlyphPixels;
            if (ShouldUseRimRemovedMatch(
                    coreGlyph, coreBestDistance, glyph, bestDistance))
            {
                glyph = coreGlyph;
                kingDistance = coreKingDistance;
                bestDistance = coreBestDistance;
                glyphScores = coreScores;
                selectedGlyphMask = coreGlyphMask;
                selectedGlyphPixels = coreGlyphPixels;
                selectedVariant = "core";
            }
            if (hasExpandedGlyphCandidate &&
                ShouldUseRimRemovedMatch(
                    expandedGlyph, expandedBestDistance, glyph, bestDistance))
            {
                glyph = expandedGlyph;
                kingDistance = expandedKingDistance;
                bestDistance = expandedBestDistance;
                glyphScores = expandedScores;
                selectedGlyphMask = expandedGlyphMask;
                selectedGlyphPixels = expandedGlyphPixels;
                selectedVariant = "expanded";
            }
            if (selectedVariant == "original" && originalQuality.HasCircularRimResidual)
            {
                glyph = rimRemovedGlyph;
                kingDistance = rimRemovedKingDistance;
                bestDistance = rimRemovedBestDistance;
                glyphScores = rimRemovedScores;
                selectedGlyphMask = normalizedGlyphMask;
                selectedGlyphPixels = glyphPixels;
                selectedVariant = "rim-removed";
            }
            if (selectedVariant == "core" && coreQuality.MayBeClipped)
            {
                glyph = rimRemovedGlyph;
                kingDistance = rimRemovedKingDistance;
                bestDistance = rimRemovedBestDistance;
                glyphScores = rimRemovedScores;
                selectedGlyphMask = normalizedGlyphMask;
                selectedGlyphPixels = glyphPixels;
                selectedVariant = "rim-removed";
            }
            if (expandForCompleteness && hasExpandedGlyphCandidate &&
                baseQuality.MayBeClipped && !expandedQuality.HasCircularRimResidual)
            {
                glyph = expandedGlyph;
                kingDistance = expandedKingDistance;
                bestDistance = expandedBestDistance;
                glyphScores = expandedScores;
                selectedGlyphMask = expandedGlyphMask;
                selectedGlyphPixels = expandedGlyphPixels;
                selectedVariant = "expanded";
            }
            else if (selectedVariant == "expanded" &&
                     !baseQuality.MayBeClipped &&
                     !baseQuality.HasCircularRimResidual)
            {
                glyph = rimRemovedGlyph;
                kingDistance = rimRemovedKingDistance;
                bestDistance = rimRemovedBestDistance;
                glyphScores = rimRemovedScores;
                selectedGlyphMask = normalizedGlyphMask;
                selectedGlyphPixels = glyphPixels;
                selectedVariant = "rim-removed";
            }
            var selectedQuality = selectedVariant switch
            {
                "core" => coreQuality,
                "expanded" => expandedQuality,
                _ => baseQuality
            };
            var qualityIssues = new List<string>();
            if (selectedQuality.MayBeClipped)
                qualityIssues.Add(
                    $"裁切边缘笔画 {selectedQuality.CropEdgePixels}px/{selectedQuality.CropEdgeSectors} 扇区");
            if (selectedQuality.HasCircularRimResidual)
                qualityIssues.Add(
                    $"圆边残留 {selectedQuality.RimResidualPixels}px/{selectedQuality.RimResidualSectors} 扇区");
            if (selectedQuality.ForegroundPixels < MinimumGlyphForegroundPoints)
                qualityIssues.Add($"有效字形像素不足 {selectedQuality.ForegroundPixels}px");
            var hasGlyphVariantDisagreement = cleanedGlyph != '\0' &&
                ((glyph != '\0' &&
                  !GlyphsRepresentSamePiece(cleanedGlyph, glyph, isRed)) ||
                 (originalGlyph != '\0' &&
                  !GlyphsRepresentSamePiece(cleanedGlyph, originalGlyph, isRed)) ||
                 (rimRemovedGlyph != '\0' &&
                  !GlyphsRepresentSamePiece(cleanedGlyph, rimRemovedGlyph, isRed)));
            if (hasGlyphVariantDisagreement)
                qualityIssues.Add($"圆边清理后候选变为 {cleanedGlyph}，字形归属不稳定");
            var qualityDetail = qualityIssues.Count == 0
                ? expandForCompleteness && selectedVariant == "expanded"
                    ? $"完整度检查通过；外侧新增 {expansionEvidence.PixelCount}px/{expansionEvidence.SectorCount} 扇区，已扩大裁切"
                    : "完整度检查通过"
                : string.Join("；", qualityIssues);
            glyphQualityObserver?.Invoke(square, selectedVariant, qualityDetail);
            if (qualityIssues.Count > 0)
                maskQualityIssues[square] = qualityDetail;
            if (!selectedGlyphMask.Any(pixel => pixel))
            {
                selectedGlyphMask = coreGlyphMask;
                selectedGlyphPixels = coreGlyphPixels;
            }
            glyphMaskObserver?.Invoke(square, (bool[])selectedGlyphMask.Clone());
            var visualBestCandidate = glyphScores
                .OrderBy(candidate => candidate.Value)
                .FirstOrDefault();
            var shouldTryOcr = useOcr && !openingLikeLayout && glyphRecognizer is not null &&
                (glyph == '\0' || qualityIssues.Count > 0 ||
                 glyphScores.Count > 1 &&
                 glyphScores.OrderBy(candidate => candidate.Value).Take(2)
                     .Select(candidate => candidate.Value).Last() - visualBestCandidate.Value < 0.08);
            var ocrMatched = false;
            var ocrRecognition = default(PieceGlyphRecognition);
            if (shouldTryOcr)
            {
                ocrMatched = glyphRecognizer!.TryRecognize(
                    selectedGlyphPixels, out ocrRecognition, out var recognizedText);
                glyphOcrObserver?.Invoke(
                    square, recognizedText, ocrMatched ? ocrRecognition : null, visualBestCandidate.Key);
            }
            if (ocrMatched && ocrRecognition.Confidence >= 0.45)
            {
                var ocrSideMap = isRed ? RedPieces : BlackPieces;
                if (ocrSideMap.TryGetValue(ocrRecognition.Glyph, out var ocrPiece))
                {
                    var visualOcrDistance = glyphScores.TryGetValue(
                        ocrRecognition.Glyph, out var existingOcrDistance)
                        ? existingOcrDistance
                        : bestDistance;
                    var fusedDistance = visualOcrDistance * 0.30 +
                        (1.0 - ocrRecognition.Confidence) * 0.70;
                    if (!glyphScores.TryGetValue(ocrRecognition.Glyph, out existingOcrDistance) ||
                        fusedDistance < existingOcrDistance)
                        glyphScores[ocrRecognition.Glyph] = fusedDistance;

                    if (fusedDistance < bestDistance || glyph == '\0')
                    {
                        glyph = ocrRecognition.Glyph;
                        bestDistance = fusedDistance;
                        if (char.ToUpperInvariant(ocrPiece) == 'K')
                            kingDistance = fusedDistance;
                    }
                    if (ocrRecognition.Glyph != visualBestCandidate.Key &&
                        ocrRecognition.Confidence < 0.85)
                        MarkUncertain(square, "OCR 与视觉字形候选不一致");
                }
            }

            var wasInferred = glyph == '\0';
            if (glyph == '\0')
            {
                var bestCandidate = glyphScores.OrderBy(score => score.Value).FirstOrDefault();
                if (glyphScores.Count == 0 ||
                    bestCandidate.Value > MaximumUncertainGlyphDistance)
                {
                    MarkUncertain(square, "字形与模板匹配分数过低");
                    continue;
                }
                glyph = bestCandidate.Key;
            }
            var sideMap = isRed ? RedPieces : BlackPieces;
            if (!sideMap.TryGetValue(glyph, out var piece))
            {
                MarkUncertain(square, "候选字形无法映射为棋子");
                continue;
            }
            if (qualityIssues.Count == 1 &&
                hasGlyphVariantDisagreement &&
                sideMap.TryGetValue(cleanedGlyph, out var variantPiece))
                maskQualityVariantCandidates[square] = variantPiece;
            physicalPieces[square] = piece;
            var scores = new Dictionary<char, double>();
            foreach (var (candidateGlyph, distance) in glyphScores)
            {
                if (!sideMap.TryGetValue(candidateGlyph, out var candidatePiece)) continue;
                if (!scores.TryGetValue(candidatePiece, out var previousDistance) || distance < previousDistance)
                    scores[candidatePiece] = distance;
            }
            physicalPieceScores[square] = scores;
            kingScores[square] = kingDistance;
            kingCandidateSides[square] = char.IsUpper(piece) ? 'K' : 'k';
            if (wasInferred)
                MarkUncertain(square, "未达到直接匹配阈值，采用了最佳候选");
        }

        var redKingSquare = Enumerable.Range(0, 90)
            .Where(square => kingCandidateSides[square] == 'K' && IsPalaceSquare(square))
            .OrderBy(square => kingScores[square])
            .FirstOrDefault(-1);
        var blackKingSquare = Enumerable.Range(0, 90)
            .Where(square => kingCandidateSides[square] == 'k' && IsPalaceSquare(square))
            .OrderBy(square => kingScores[square])
            .FirstOrDefault(-1);
        bool? kingInferredBottomIsBlack = null;
        if (redKingSquare >= 0 && blackKingSquare >= 0 &&
            kingScores[redKingSquare] < 0.45 && kingScores[blackKingSquare] < 0.45 &&
            (redKingSquare / 9 >= 5) != (blackKingSquare / 9 >= 5))
            kingInferredBottomIsBlack = blackKingSquare / 9 >= 5;
        var orientation = ResolveBottomSideOrientation(
            colorInferredBottomIsBlack, kingInferredBottomIsBlack,
            bottomSideIsBlackOverride,
            ShouldAllowOrientationReinference(
                bottomSideIsBlackOverride.HasValue, allowOrientationInference,
                exactOpeningLayout, partialOpeningLayout: openingLikeLayout));
        bottomSideIsBlack = orientation.BottomSideIsBlack;
        sideOrientationIsReliable = orientation.IsReliable;
        var canConfirmExactOpeningFromLayout =
            !incremental && usePieceCountConstraints && exactOpeningLayout && sideOrientationIsReliable;

        for (var square = 0; square < board.Length; square++)
        {
            if (physicalPieces[square] == '\0') continue;
            var internalPiece = bottomSideIsBlack
                ? SwapSide(physicalPieces[square])
                : physicalPieces[square];
            board[square] = internalPiece;
            var scores = new Dictionary<char, double>();
            foreach (var (candidatePiece, distance) in physicalPieceScores[square])
            {
                var normalizedPiece = bottomSideIsBlack ? SwapSide(candidatePiece) : candidatePiece;
                var adjustedDistance = distance;
                if (!XiangqiPieceRules.IsValidSquare(normalizedPiece, square))
                    adjustedDistance += 1.0;
                if (!scores.TryGetValue(normalizedPiece, out var previousDistance) ||
                    adjustedDistance < previousDistance)
                    scores[normalizedPiece] = adjustedDistance;
            }
            pieceScores[square] = scores;
            kingCandidateSides[square] = char.IsUpper(internalPiece) ? 'K' : 'k';
        }

        var visuallyClassifiedPieces = (char[])board.Clone();
        var visualPieceScores = pieceScores.ToDictionary(
            pair => pair.Key, pair => new Dictionary<char, double>(pair.Value));
        if (!incremental && standardOpeningLayout && usePieceCountConstraints)
        {
            var startingPosition = XiangqiEngine.StartingPosition();
            board = (char[])startingPosition.Clone();
            pieceScores.Clear();
            unresolvedSquares.Clear();
            classificationUncertaintyReasons.Clear();
            for (var square = 0; square < board.Length; square++)
            {
                var piece = board[square];
                if ((piece != '\0') != occupiedByDisc[square])
                    MarkUncertain(square, "棋盘占位与标准开局先验不一致");
                if (piece == '\0' || !occupiedByDisc[square])
                {
                    board[square] = '\0';
                    continue;
                }
                pieceScores[square] = new Dictionary<char, double> { [piece] = 0.0 };
            }
            visualPieceScores.Clear();
            foreach (var (square, scores) in pieceScores)
                visualPieceScores[square] = new Dictionary<char, double>(scores);
            uncertainSquares = unresolvedSquares.ToArray();
        }
        var ambiguousGlobalAssignments = new HashSet<int>();
        if (!incremental && !standardOpeningLayout && usePieceCountConstraints)
            ambiguousGlobalAssignments = AssignPieceTypesWithConfidence(board, pieceScores);
        else if (!incremental && !usePieceCountConstraints)
            AssignBestVisualPieceTypes(board, visualPieceScores);
        var assignedCounts = new int[2, PieceTypes.Length];
        for (var square = 0; square < board.Length; square++)
        {
            if (board[square] == '\0') continue;
            var type = Array.IndexOf(PieceTypes, char.ToUpperInvariant(board[square]));
            if (type >= 0)
                assignedCounts[char.IsUpper(board[square]) ? 0 : 1, type]++;
        }
        foreach (var king in new[] { 'K', 'k' })
        {
            if (board.Count(piece => piece == king) != 0) continue;
            var candidate = Enumerable.Range(0, 90)
                .Where(square => kingCandidateSides[square] == king && kingScores[square] < double.MaxValue)
                .OrderBy(square => kingScores[square])
                .FirstOrDefault(-1);
            if (candidate >= 0)
                MarkUncertain(candidate, "未找到可靠的将/帅候选");
        }

        foreach (var square in ambiguousGlobalAssignments)
            MarkUncertain(square, "棋规约束下存在分数接近的合法全局分配");

        for (var square = 0; square < board.Length; square++)
        {
            if (board[square] == '\0') continue;
            if (!visualPieceScores.TryGetValue(square, out var scores) ||
                !scores.TryGetValue(board[square], out var assignedScore))
            {
                MarkUncertain(square, "当前棋子没有可用的视觉候选分数");
                continue;
            }

            if (assignedScore > MaximumUncertainGlyphDistance)
                MarkUncertain(square, "最佳候选距离超过可信阈值");
            if (standardOpeningLayout && usePieceCountConstraints) continue;
            var sideIndex = char.IsUpper(board[square]) ? 0 : 1;
            var assignedType = char.ToUpperInvariant(board[square]);
            if (usePieceCountConstraints)
            {
                if (assignedType == 'K' &&
                    IsPalaceSquare(square) &&
                    assignedCounts[sideIndex, 0] == 1 &&
                    visuallyClassifiedPieces[square] == board[square])
                    continue;
                if (WasGlyphAssignmentOverridden(board[square], square, scores))
                    MarkUncertain(square, "全局棋子数量约束覆盖了单格视觉首选");
            }
            if (!IsPlausiblePieceTypeAt(assignedType, square, sideIndex == 0))
                MarkUncertain(square, "棋子类型与所在位置规则冲突");
            foreach (var (candidatePiece, candidateScore) in scores)
            {
                var candidateType = char.ToUpperInvariant(candidatePiece);
                var candidateTypeIndex = Array.IndexOf(PieceTypes, candidateType);
                if (candidateTypeIndex < 0 || candidateType == assignedType)
                    continue;
                if (!IsPlausiblePieceTypeAt(candidateType, square, sideIndex == 0))
                    continue;
                var ambiguityMargin = AreConfusablePieceTypes(assignedType, candidateType) ? 0.07 : 0.03;
                if (!usePieceCountConstraints)
                {
                    if (Math.Abs(candidateScore - assignedScore) < ambiguityMargin)
                    {
                        MarkUncertain(square, $"与候选 {candidatePiece} 的视觉分差过小");
                        break;
                    }
                    continue;
                }
                if (assignedCounts[sideIndex, candidateTypeIndex] < PieceLimits[candidateTypeIndex])
                {
                    if (Math.Abs(candidateScore - assignedScore) < ambiguityMargin)
                    {
                        MarkUncertain(square, $"与候选 {candidatePiece} 的视觉分差过小");
                        break;
                    }
                    continue;
                }

                var swappableSquare = Enumerable.Range(0, board.Length)
                    .FirstOrDefault(otherSquare =>
                        otherSquare != square &&
                        board[otherSquare] != '\0' &&
                        (char.IsUpper(board[otherSquare]) ? 0 : 1) == sideIndex &&
                        char.ToUpperInvariant(board[otherSquare]) == candidateType &&
                        pieceScores.TryGetValue(otherSquare, out var otherScores) &&
                        otherScores.TryGetValue(board[square], out var otherAssignedScore) &&
                        otherScores.TryGetValue(candidatePiece, out var otherCandidateScore) &&
                        Math.Abs(candidateScore - assignedScore +
                                 otherAssignedScore - otherCandidateScore) < ambiguityMargin,
                    -1);
                if (swappableSquare >= 0)
                {
                    MarkUncertain(square, "数量约束下存在等价的棋子分配");
                    MarkUncertain(swappableSquare, "数量约束下存在等价的棋子分配");
                    break;
                }
            }
        }

        if (!canConfirmExactOpeningFromLayout)
        {
            foreach (var square in maskQualityIssues.Keys)
            {
                var canDismissVariantDisagreement =
                    maskQualityVariantCandidates.TryGetValue(square, out var physicalVariantPiece) &&
                    visualPieceScores.TryGetValue(square, out var scores) &&
                    CanDismissImpossibleMaskVariant(
                        square,
                        board[square],
                        bottomSideIsBlack ? SwapSide(physicalVariantPiece) : physicalVariantPiece,
                        sideOrientationIsReliable,
                        scores);
                if (!canDismissVariantDisagreement)
                    unresolvedSquares.Add(square);
            }
        }
        uncertainSquares = unresolvedSquares.OrderBy(square => square).ToArray();
        uncertainPieces = uncertainSquares.Length;
        classificationScores = visualPieceScores;
        if (uncertaintyReasonObserver is not null)
        {
            foreach (var square in uncertainSquares)
            {
                var reasons = classificationUncertaintyReasons.TryGetValue(square, out var foundReasons)
                    ? new List<string>(foundReasons)
                    : new List<string>();
                if (maskQualityIssues.TryGetValue(square, out var qualityIssue))
                    reasons.Add(qualityIssue);
                if (reasons.Count == 0)
                    reasons.Add("视觉候选分数或全局约束不足以确认");
                uncertaintyReasonObserver(square, string.Join("；", reasons));
            }
        }
        return board;
    }

    private static HashSet<int> FindIncrementalSquares(char[] previous, bool[] occupiedSquares)
    {
        var changedSquares = new HashSet<int>();
        var removedSquares = new List<int>();
        for (var square = 0; square < previous.Length; square++)
        {
            var wasOccupied = previous[square] != '\0';
            var isOccupied = occupiedSquares[square];
            if (wasOccupied == isOccupied) continue;
            changedSquares.Add(square);
            if (wasOccupied)
                removedSquares.Add(square);
        }

        if (removedSquares.Count == 0)
            return changedSquares;

        foreach (var side in new[] { 1, -1 })
        foreach (var move in XiangqiEngine.LegalMoves(previous, side))
            if (removedSquares.Contains(move.From) &&
                previous[move.To] != '\0' &&
                occupiedSquares[move.To])
                changedSquares.Add(move.To);

        return changedSquares;
    }

    internal static DiscRim FindDiscRim(
        byte[] pixels,
        int imageWidth,
        int imageHeight,
        int x,
        int y,
        double pitch,
        double? expectedRadius = null,
        (double X, double Y)? expectedCenterOffset = null)
    {
        const double innerOffset = 0.025;
        const double outerOffset = 0.025;
        const double minSearchRadius = 0.18;
        const double maxSearchRadius = 0.49;
        const double radiusStep = 0.02;
        const int angleCount = RimAngles;
        const int sectorsPerCircle = 20;
        var minimumCoverage = (int)Math.Ceiling(sectorsPerCircle * 0.62);
        var minRadius = expectedRadius is double expected
            ? Math.Max(minSearchRadius, expected - 0.06)
            : minSearchRadius;
        var maxRadius = expectedRadius is double target
            ? Math.Min(maxSearchRadius, target + 0.06)
            : maxSearchRadius;
        var centerStep = Math.Max(1.0, pitch * 0.02);
        var centerSteps = expectedCenterOffset.HasValue ? 1 : 3;
        var seedOffsetX = expectedCenterOffset?.X ?? 0;
        var seedOffsetY = expectedCenterOffset?.Y ?? 0;
        var bestRadius = 0.0;
        var bestOffsetX = 0.0;
        var bestOffsetY = 0.0;
        var bestCoverage = 0;
        var bestContrast = 0.0;
        var bestRadiusDistance = double.MaxValue;
        var bestCenterDistance = double.MaxValue;
        var baselineRadius = 0.0;
        var baselineCoverage = 0;
        var baselineContrast = 0.0;

        for (var offsetYIndex = -centerSteps; offsetYIndex <= centerSteps; offsetYIndex++)
        for (var offsetXIndex = -centerSteps; offsetXIndex <= centerSteps; offsetXIndex++)
        {
            var offsetX = seedOffsetX + offsetXIndex * centerStep;
            var offsetY = seedOffsetY + offsetYIndex * centerStep;
            for (var radius = minRadius; radius <= maxRadius; radius += radiusStep)
            {
                var coverage = 0;
                var totalContrast = 0.0;
                for (var angle = 0; angle < angleCount; angle++)
                {
                    var axisOffset = angle % 8;
                    if (Math.Min(axisOffset, 8 - axisOffset) <= 1) continue;
                    var cos = RimAngleVectors[angle].Cos;
                    var sin = RimAngleVectors[angle].Sin;
                    var inside = PixelAt(
                        pixels, imageWidth, imageHeight,
                        x + offsetX + cos * pitch * (radius - innerOffset),
                        y + offsetY + sin * pitch * (radius - innerOffset));
                    var outside = PixelAt(
                        pixels, imageWidth, imageHeight,
                        x + offsetX + cos * pitch * (radius + outerOffset),
                        y + offsetY + sin * pitch * (radius + outerOffset));
                    if (inside is not (int Inside) || outside is not (int Outside)) continue;
                    var blue = pixels[Inside] - pixels[Outside];
                    var green = pixels[Inside + 1] - pixels[Outside + 1];
                    var red = pixels[Inside + 2] - pixels[Outside + 2];
                    var squaredContrast = red * red + green * green + blue * blue;
                    if (squaredContrast < MinRimContrast * MinRimContrast) continue;
                    var contrast = Math.Sqrt(squaredContrast);
                    coverage++;
                    totalContrast += contrast;
                }

                if (coverage < minimumCoverage) continue;
                var averageContrast = totalContrast / coverage;
                var radiusDistance = expectedRadius is double expectedRadiusValue
                    ? Math.Abs(radius - expectedRadiusValue)
                    : 0;
                var centerDistance = Math.Pow(offsetX - seedOffsetX, 2) +
                                     Math.Pow(offsetY - seedOffsetY, 2);
                if (centerDistance < 0.001 &&
                    (coverage > baselineCoverage ||
                     coverage == baselineCoverage && averageContrast > baselineContrast))
                {
                    baselineRadius = radius;
                    baselineCoverage = coverage;
                    baselineContrast = averageContrast;
                }
                if (coverage < bestCoverage ||
                    coverage == bestCoverage &&
                    (averageContrast < bestContrast ||
                     Math.Abs(averageContrast - bestContrast) < 0.001 &&
                     (radiusDistance > bestRadiusDistance ||
                      Math.Abs(radiusDistance - bestRadiusDistance) < 0.001 &&
                      centerDistance >= bestCenterDistance)))
                    continue;

                bestRadius = radius;
                bestOffsetX = offsetX;
                bestOffsetY = offsetY;
                bestCoverage = coverage;
                bestContrast = averageContrast;
                bestRadiusDistance = radiusDistance;
                bestCenterDistance = centerDistance;
            }
        }

        var significantCenterGain =
            bestCoverage >= baselineCoverage + 4 ||
            bestCoverage == baselineCoverage &&
            bestContrast - baselineContrast >= Math.Max(20, MinRimContrast * 0.7) &&
            bestContrast >= baselineContrast * 1.5;
        if (bestCenterDistance > 0.001 && !significantCenterGain)
        {
            bestRadius = baselineRadius;
            bestOffsetX = seedOffsetX;
            bestOffsetY = seedOffsetY;
            bestCoverage = baselineCoverage;
        }

        return new DiscRim(
            bestRadius, bestOffsetX, bestOffsetY, bestCoverage, bestCoverage >= minimumCoverage);
    }

    private static int? PixelAt(byte[] pixels, int width, int height, double x, double y)
    {
        var px = (int)Math.Round(x);
        var py = (int)Math.Round(y);
        if (px < 0 || px >= width || py < 0 || py >= height) return null;
        return (py * width + px) * 4;
    }

    private static ForegroundPixels CollectForegroundPixels(
        byte[] pixels,
        int imageWidth,
        int imageHeight,
        int centerX,
        int centerY,
        double radius,
        double gridMaskWidth = 0,
        double? glyphPitch = null,
        double? expectedDiscRadius = null,
        bool removeRadialRim = true,
        bool useLocalRimContrast = false)
    {
        var redPixels = new List<(int X, int Y)>();
        var blackPixels = new List<(int X, int Y)>();
        var integerRadius = Math.Max(5, (int)Math.Ceiling(radius));
        var mask = gridMaskWidth > 0
            ? Math.Max(1, (int)Math.Round(gridMaskWidth))
            : 0;
        var sampleSide = checked(integerRadius * 2 + 1);
        var lumas = ArrayPool<double>.Shared.Rent(checked(sampleSide * sampleSide));
        double backgroundLuma;
        try
        {
            var sampleCount = 0;
            for (var py = Math.Max(0, centerY - integerRadius);
                 py <= Math.Min(imageHeight - 1, centerY + integerRadius);
                 py++)
            for (var px = Math.Max(0, centerX - integerRadius);
                 px <= Math.Min(imageWidth - 1, centerX + integerRadius);
                 px++)
            {
                if (mask > 0 &&
                    (Math.Abs(px - centerX) <= mask || Math.Abs(py - centerY) <= mask))
                    continue;
                var dx = (px - centerX) / radius;
                var dy = (py - centerY) / radius;
                if (dx * dx + dy * dy > 0.82) continue;
                var at = (py * imageWidth + px) * 4;
                lumas[sampleCount++] = GrayLevel(pixels, at);
            }

            Array.Sort(lumas, 0, sampleCount);
            var middle = sampleCount / 2;
            backgroundLuma = sampleCount == 0
                ? 0
                : sampleCount % 2 == 0
                    ? (lumas[middle - 1] + lumas[middle]) / 2
                    : lumas[middle];
        }
        finally
        {
            ArrayPool<double>.Shared.Return(lumas, clearArray: true);
        }

        var darkThreshold = Math.Max(
            MinimumDarkForegroundContrast,
            backgroundLuma * RelativeDarkForegroundContrast);
        var redThreshold = Math.Max(
            MinimumRedForegroundContrast,
            backgroundLuma * RelativeRedForegroundContrast);
        for (var py = Math.Max(0, centerY - integerRadius);
             py <= Math.Min(imageHeight - 1, centerY + integerRadius);
             py++)
        for (var px = Math.Max(0, centerX - integerRadius);
             px <= Math.Min(imageWidth - 1, centerX + integerRadius);
             px++)
        {
            if (mask > 0 &&
                (Math.Abs(px - centerX) <= mask || Math.Abs(py - centerY) <= mask))
                continue;
            var dx = (px - centerX) / radius;
            var dy = (py - centerY) / radius;
            if (dx * dx + dy * dy > 0.82) continue;
            var at = (py * imageWidth + px) * 4;
            var luma = GrayLevel(pixels, at);
            var blue = pixels[at];
            var green = pixels[at + 1];
            var red = pixels[at + 2];
            var darkerThanFace = backgroundLuma - luma;
            var position = (px - (centerX - integerRadius), py - (centerY - integerRadius));
            if (IsRedPiecePixel(red, green, blue) && darkerThanFace >= redThreshold)
                redPixels.Add(position);
            else if (darkerThanFace >= darkThreshold)
                blackPixels.Add(position);
        }
        RemoveIsolatedForegroundPixels(redPixels);
        RemoveIsolatedForegroundPixels(blackPixels);
        var originalRedPixels = redPixels;
        var originalBlackPixels = blackPixels;
        var coreRedPixels = redPixels;
        var coreBlackPixels = blackPixels;
        if (glyphPitch is double pitch)
        {
            originalRedPixels = new List<(int X, int Y)>(redPixels);
            originalBlackPixels = new List<(int X, int Y)>(blackPixels);
            coreRedPixels = new List<(int X, int Y)>(redPixels);
            coreBlackPixels = new List<(int X, int Y)>(blackPixels);
            if (expectedDiscRadius is double discRadius)
            {
                RemoveCircularRimComponents(
                    redPixels, integerRadius, integerRadius, pitch);
                RemoveCircularRimComponents(
                    blackPixels, integerRadius, integerRadius, pitch);
                if (removeRadialRim)
                {
                    RemoveCircularRimPixels(
                        redPixels, pixels, imageWidth, imageHeight,
                        centerX, centerY, integerRadius, integerRadius, pitch, discRadius,
                        useLocalRimContrast);
                    RemoveCircularRimPixels(
                        blackPixels, pixels, imageWidth, imageHeight,
                        centerX, centerY, integerRadius, integerRadius, pitch, discRadius,
                        useLocalRimContrast);
                }
            }
            RemoveIsolatedForegroundPixels(redPixels);
            RemoveIsolatedForegroundPixels(blackPixels);
            TrimToGlyphCore(coreRedPixels, integerRadius, integerRadius, pitch);
            TrimToGlyphCore(coreBlackPixels, integerRadius, integerRadius, pitch);
            RemoveIsolatedForegroundPixels(coreRedPixels);
            RemoveIsolatedForegroundPixels(coreBlackPixels);
        }
        return new ForegroundPixels(
            redPixels, blackPixels, originalRedPixels, originalBlackPixels,
            coreRedPixels, coreBlackPixels);
    }

    private static ForegroundPixels PreferClassifiableForeground(ForegroundPixels foreground)
    {
        var redCount = foreground.Red.Count;
        var blackCount = foreground.Black.Count;
        var hasRedSignal = redCount >= MinimumColorSignalPixels;
        var hasBlackSignal = blackCount >= MinimumColorSignalPixels;
        if ((hasRedSignal || hasBlackSignal) &&
            !(hasRedSignal && hasBlackSignal &&
              Math.Min(redCount, blackCount) * 2 > Math.Max(redCount, blackCount)))
            return foreground;

        // Raw pixels may preserve a usable glyph decision, but are never emitted as the selected mask.
        return new ForegroundPixels(
            foreground.OriginalRed,
            foreground.OriginalBlack,
            foreground.OriginalRed,
            foreground.OriginalBlack,
            foreground.CoreRed,
            foreground.CoreBlack);
    }

    internal static void TrimToGlyphCore(
        List<(int X, int Y)> points,
        int centerX,
        int centerY,
        double pitch)
    {
        if (pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));

        var maximumRadiusSquared = pitch * pitch *
                                   GlyphCoreRadiusFactor * GlyphCoreRadiusFactor;
        points.RemoveAll(point =>
        {
            var dx = point.X - centerX;
            var dy = point.Y - centerY;
            return dx * dx + dy * dy > maximumRadiusSquared;
        });
    }

    internal static int RemoveIsolatedForegroundPixels(List<(int X, int Y)> points)
    {
        var foreground = points.ToHashSet();
        if (foreground.Count <= MinimumGlyphForegroundPoints)
            return 0;

        var isolated = new HashSet<(int X, int Y)>();
        foreach (var point in foreground)
        {
            var hasNeighbor = false;
            for (var y = point.Y - 1; y <= point.Y + 1 && !hasNeighbor; y++)
            for (var x = point.X - 1; x <= point.X + 1; x++)
            {
                if ((x != point.X || y != point.Y) && foreground.Contains((x, y)))
                {
                    hasNeighbor = true;
                    break;
                }
            }

            if (!hasNeighbor)
                isolated.Add(point);
        }

        if (isolated.Count == 0 ||
            foreground.Count - isolated.Count < MinimumGlyphForegroundPoints)
            return 0;

        points.RemoveAll(isolated.Contains);
        return isolated.Count;
    }

    internal static int RemoveCircularRimComponents(
        List<(int X, int Y)> points,
        int centerX,
        int centerY,
        double pitch)
    {
        if (pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));
        if (points.Count == 0)
            return 0;
        if (points.Any(point => point.X < 0 || point.Y < 0))
            throw new ArgumentOutOfRangeException(nameof(points));

        var imageWidth = Math.Max(points.Max(point => point.X), centerX) + 1;
        var imageHeight = Math.Max(points.Max(point => point.Y), centerY) + 1;
        var remaining = new HashSet<int>(points.Select(point => point.Y * imageWidth + point.X));
        var rimComponents = new HashSet<int>();
        var minimumPoints = Math.Max(12, (int)Math.Round(pitch * 1.2));
        var maximumPoints = pitch * pitch * 0.18;
        var minimumRadius = pitch * 0.18;
        var maximumRadius = pitch * 0.34;
        var maximumRadialDeviation = pitch * 0.055;
        var minimumAngularCoverage = (int)Math.Ceiling(GlyphRimProbeAngles * 0.40);

        while (remaining.Count > 0)
        {
            var start = remaining.First();
            remaining.Remove(start);
            var component = new List<int> { start };
            var pending = new Queue<int>();
            pending.Enqueue(start);
            var radiusSum = 0.0;
            var radiusSquaredSum = 0.0;
            var minimumComponentRadius = double.MaxValue;
            var maximumComponentRadius = 0.0;
            var coveredAngles = new bool[GlyphRimProbeAngles];

            while (pending.Count > 0)
            {
                var index = pending.Dequeue();
                var x = index % imageWidth;
                var y = index / imageWidth;
                var dx = x - centerX;
                var dy = y - centerY;
                var radius = Math.Sqrt(dx * dx + dy * dy);
                radiusSum += radius;
                radiusSquaredSum += radius * radius;
                minimumComponentRadius = Math.Min(minimumComponentRadius, radius);
                maximumComponentRadius = Math.Max(maximumComponentRadius, radius);
                var angle = Math.Atan2(dy, dx);
                if (angle < 0)
                    angle += Math.PI * 2;
                var angleIndex = (int)(angle * GlyphRimProbeAngles / (Math.PI * 2));
                coveredAngles[angleIndex] = true;

                for (var neighborY = Math.Max(0, y - 1);
                     neighborY <= Math.Min(imageHeight - 1, y + 1);
                     neighborY++)
                for (var neighborX = Math.Max(0, x - 1);
                     neighborX <= Math.Min(imageWidth - 1, x + 1);
                     neighborX++)
                {
                    if (neighborX == x && neighborY == y)
                        continue;
                    var neighbor = neighborY * imageWidth + neighborX;
                    if (remaining.Remove(neighbor))
                    {
                        component.Add(neighbor);
                        pending.Enqueue(neighbor);
                    }
                }
            }

            if (component.Count < minimumPoints || component.Count > maximumPoints)
                continue;
            var meanRadius = radiusSum / component.Count;
            var radialDeviation = Math.Sqrt(
                Math.Max(0, radiusSquaredSum / component.Count - meanRadius * meanRadius));
            if (meanRadius < minimumRadius || meanRadius > maximumRadius ||
                radialDeviation > maximumRadialDeviation ||
                maximumComponentRadius - minimumComponentRadius > pitch * 0.16 ||
                coveredAngles.Count(covered => covered) < minimumAngularCoverage)
                continue;

            rimComponents.UnionWith(component);
        }

        if (rimComponents.Count == 0)
            return 0;

        var originalCount = points.Count;
        points.RemoveAll(point => rimComponents.Contains(point.Y * imageWidth + point.X));
        return originalCount - points.Count;
    }

    internal static void RemoveCircularRimPixels(
        List<(int X, int Y)> points,
        byte[] pixels,
        int imageWidth,
        int imageHeight,
        int centerX,
        int centerY,
        int pointCenterX,
        int pointCenterY,
        double pitch,
        double expectedDiscRadius,
        bool useLocalRimContrast = false)
    {
        if (pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));
        if (expectedDiscRadius <= 0 || expectedDiscRadius >= 0.5)
            throw new ArgumentOutOfRangeException(nameof(expectedDiscRadius));

        // The inner face ring sits within the detected outer-disc radius.
        var targetRadius = expectedDiscRadius * pitch * GlyphRimRadiusRatio;
        var minimumRadius = Math.Max(
            expectedDiscRadius * pitch * MinimumGlyphRimRadiusRatio,
            targetRadius - pitch * 0.18);
        var maximumRadius = Math.Min(
            pitch * 0.43,
            Math.Min(
                expectedDiscRadius * pitch * MaximumGlyphRimRadiusRatio,
                targetRadius + pitch * 0.18));
        if (maximumRadius <= minimumRadius)
            return;

        var sampleOffset = Math.Max(1.5, pitch * GlyphRimProbeOffset);
        var bestRadius = 0.0;
        var bestCoverage = 0;
        var bestTargetDistance = double.MaxValue;
        var bestCoveredAngles = new bool[GlyphRimProbeAngles];
        var bestRadiusIndex = -1;
        var radiusSamples = new List<(double Radius, int Coverage)>();

        for (var radius = minimumRadius;
             radius <= maximumRadius;
             radius += Math.Max(0.5, pitch * 0.005))
        {
            var coveredAngles = new bool[GlyphRimProbeAngles];
            for (var angle = 0; angle < GlyphRimProbeAngles; angle++)
            {
                var radians = angle * Math.PI * 2 / GlyphRimProbeAngles;
                var cos = Math.Cos(radians);
                var sin = Math.Sin(radians);
                var inner = PixelLuma(
                    pixels, imageWidth, imageHeight,
                    centerX + cos * (radius - sampleOffset),
                    centerY + sin * (radius - sampleOffset));
                var center = PixelLuma(
                    pixels, imageWidth, imageHeight,
                    centerX + cos * radius,
                    centerY + sin * radius);
                var outer = PixelLuma(
                    pixels, imageWidth, imageHeight,
                    centerX + cos * (radius + sampleOffset),
                    centerY + sin * (radius + sampleOffset));
                if (inner is not double innerLuma ||
                    center is not double centerLuma ||
                    outer is not double outerLuma)
                    continue;

                if (Math.Min(innerLuma, outerLuma) - centerLuma >= GlyphRimMinimumValleyContrast)
                    coveredAngles[angle] = true;
            }

            var coverage = coveredAngles.Count(covered => covered);
            radiusSamples.Add((radius, coverage));
            var targetDistance = Math.Abs(radius - targetRadius);
            if (coverage > bestCoverage ||
                coverage == bestCoverage && targetDistance < bestTargetDistance)
            {
                bestCoverage = coverage;
                bestRadius = radius;
                bestTargetDistance = targetDistance;
                bestRadiusIndex = radiusSamples.Count - 1;
                Array.Copy(coveredAngles, bestCoveredAngles, coveredAngles.Length);
            }
        }

        if (bestCoverage < Math.Max(
                MinimumGlyphRimProbeCoverage,
                GlyphRimProbeAngles / 4))
            return;

        var fullRimConfirmed = bestCoverage >= Math.Max(
            MinimumGlyphRimProbeCoverage,
            GlyphRimProbeAngles / 4);
        var minimumSupport = Math.Max(
            MinimumGlyphRimProbeCoverage,
            (int)Math.Ceiling(bestCoverage * 0.60));
        var firstSupportIndex = bestRadiusIndex;
        var lastSupportIndex = bestRadiusIndex;
        while (firstSupportIndex > 0 &&
               radiusSamples[firstSupportIndex - 1].Coverage >= minimumSupport)
            firstSupportIndex--;
        while (lastSupportIndex + 1 < radiusSamples.Count &&
               radiusSamples[lastSupportIndex + 1].Coverage >= minimumSupport)
            lastSupportIndex++;

        var supportWidth = radiusSamples[lastSupportIndex].Radius -
                           radiusSamples[firstSupportIndex].Radius;
        var ringHalfWidth = Math.Clamp(
            supportWidth / 2 + pitch * 0.02,
            Math.Max(0.8, pitch * GlyphRimRemovalHalfWidth),
            pitch * (useLocalRimContrast ? 0.09 : 0.05));
        var foregroundPoints = fullRimConfirmed
            ? points.ToHashSet()
            : null;
        points.RemoveAll(point =>
        {
            var dx = point.X - pointCenterX;
            var dy = point.Y - pointCenterY;
            var radius = Math.Sqrt(dx * dx + dy * dy);
            if (Math.Abs(radius - bestRadius) > ringHalfWidth)
                return false;

            var angle = Math.Atan2(dy, dx);
            if (angle < 0)
                angle += Math.PI * 2;
            var angleIndex = (int)Math.Round(angle * GlyphRimProbeAngles / (Math.PI * 2)) %
                             GlyphRimProbeAngles;
            if (fullRimConfirmed)
                return !HasRadialGlyphContinuation(
                    foregroundPoints!, point, pointCenterX, pointCenterY, pitch);
            if (!useLocalRimContrast)
                return bestCoveredAngles[angleIndex];

            var cos = dx / radius;
            var sin = dy / radius;
            var localSampleOffset = Math.Max(sampleOffset, pitch * 0.07);
            var innerLuma = PixelLuma(
                pixels, imageWidth, imageHeight,
                centerX + cos * (radius - localSampleOffset),
                centerY + sin * (radius - localSampleOffset));
            var centerLuma = PixelLuma(
                pixels, imageWidth, imageHeight,
                centerX + cos * radius,
                centerY + sin * radius);
            var outerLuma = PixelLuma(
                pixels, imageWidth, imageHeight,
                centerX + cos * (radius + localSampleOffset),
                centerY + sin * (radius + localSampleOffset));
            return innerLuma is double inner &&
                   centerLuma is double center &&
                   outerLuma is double outer &&
                   Math.Min(inner, outer) - center >= GlyphRimMinimumValleyContrast;
        });
    }

    private static bool HasRadialGlyphContinuation(
        HashSet<(int X, int Y)> foreground,
        (int X, int Y) point,
        int centerX,
        int centerY,
        double pitch)
    {
        var dx = point.X - centerX;
        var dy = point.Y - centerY;
        var radius = Math.Sqrt(dx * dx + dy * dy);
        var offset = Math.Max(2, pitch * 0.055);
        if (radius <= offset * 1.7)
            return false;

        var unitX = dx / radius;
        var unitY = dy / radius;
        return HasNearbyForeground(foreground,
                   centerX + unitX * (radius - offset),
                   centerY + unitY * (radius - offset)) &&
               HasNearbyForeground(foreground,
                   centerX + unitX * (radius - offset * 1.7),
                   centerY + unitY * (radius - offset * 1.7)) &&
               HasNearbyForeground(foreground,
                   centerX + unitX * (radius + offset),
                   centerY + unitY * (radius + offset)) &&
               HasNearbyForeground(foreground,
                   centerX + unitX * (radius + offset * 1.7),
                   centerY + unitY * (radius + offset * 1.7));
    }

    private static bool HasNearbyForeground(
        HashSet<(int X, int Y)> foreground,
        double x,
        double y)
    {
        var centerX = (int)Math.Round(x);
        var centerY = (int)Math.Round(y);
        for (var offsetY = -1; offsetY <= 1; offsetY++)
        for (var offsetX = -1; offsetX <= 1; offsetX++)
            if (offsetX * offsetX + offsetY * offsetY <= 1 &&
                foreground.Contains((centerX + offsetX, centerY + offsetY)))
                return true;
        return false;
    }

    private static double? PixelLuma(
        byte[] pixels,
        int imageWidth,
        int imageHeight,
        double x,
        double y)
    {
        var offset = PixelAt(pixels, imageWidth, imageHeight, x, y);
        return offset is int at ? GrayLevel(pixels, at) : null;
    }

    private static bool HasForeground(ForegroundPixels pixels, int minRedPixels, int minBlackPixels) =>
        pixels.Red.Count >= minRedPixels || pixels.Black.Count >= minBlackPixels;

    internal static GlyphMaskQuality AssessGlyphMaskQuality(
        IReadOnlyCollection<(int X, int Y)> points,
        double cropRadius,
        double expectedDiscRadius,
        double pitch)
    {
        if (cropRadius <= 0)
            throw new ArgumentOutOfRangeException(nameof(cropRadius));
        if (expectedDiscRadius <= 0 || expectedDiscRadius >= 0.5)
            throw new ArgumentOutOfRangeException(nameof(expectedDiscRadius));
        if (pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));

        const int angularSectors = 16;
        var center = (int)Math.Ceiling(cropRadius);
        var effectiveCropRadius = cropRadius * Math.Sqrt(0.82);
        var edgeStart = effectiveCropRadius - Math.Max(1.0, pitch * 0.01);
        var outerDiscRadius = expectedDiscRadius * pitch;
        var targetRimRadius = expectedDiscRadius * pitch * GlyphRimRadiusRatio;
        var edgeSectors = new bool[angularSectors];
        var edgeCount = 0;
        foreach (var point in points)
        {
            var dx = point.X - center;
            var dy = point.Y - center;
            var radius = Math.Sqrt(dx * dx + dy * dy);
            var angle = Math.Atan2(dy, dx);
            if (angle < 0)
                angle += Math.PI * 2;
            var sector = Math.Min(
                angularSectors - 1,
                (int)(angle * angularSectors / (Math.PI * 2)));
            var overlapsOuterDiscRim =
                Math.Abs(radius - outerDiscRadius) <= Math.Max(2, pitch * 0.05);
            if (radius >= edgeStart && !overlapsOuterDiscRim)
            {
                edgeCount++;
                edgeSectors[sector] = true;
            }
        }

        var edgeCoverage = edgeSectors.Count(covered => covered);
        var residualCandidate = points.ToList();
        RemoveCircularRimComponents(residualCandidate, center, center, pitch);
        var residualPoints = points.Except(residualCandidate)
            .Where(point =>
            {
                var dx = point.X - center;
                var dy = point.Y - center;
                return Math.Abs(Math.Sqrt(dx * dx + dy * dy) - targetRimRadius) <= pitch * 0.08;
            })
            .ToArray();
        var residualSectors = new bool[angularSectors];
        foreach (var point in residualPoints)
        {
            var angle = Math.Atan2(point.Y - center, point.X - center);
            if (angle < 0)
                angle += Math.PI * 2;
            residualSectors[Math.Min(
                angularSectors - 1,
                (int)(angle * angularSectors / (Math.PI * 2)))] = true;
        }
        var rimCoverage = residualSectors.Count(covered => covered);
        var mayBeClipped = edgeCount >= Math.Max(4, (int)Math.Ceiling(pitch * 0.05)) &&
                           edgeCoverage >= 2;
        var hasCircularRimResidual = residualPoints.Length > 0;
        return new GlyphMaskQuality(
            points.Count, edgeCount, edgeCoverage, residualPoints.Length, rimCoverage,
            mayBeClipped, hasCircularRimResidual);
    }

    internal static (int PixelCount, int SectorCount) MeasureGlyphExpansionEvidence(
        IReadOnlyCollection<(int X, int Y)> expandedPoints,
        double baseCropRadius,
        double expandedCropRadius,
        double expectedDiscRadius,
        double pitch)
    {
        if (baseCropRadius <= 0 || expandedCropRadius <= baseCropRadius)
            throw new ArgumentOutOfRangeException(nameof(expandedCropRadius));
        if (expectedDiscRadius <= 0 || expectedDiscRadius >= 0.5)
            throw new ArgumentOutOfRangeException(nameof(expectedDiscRadius));
        if (pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));

        const int angularSectors = 16;
        var center = (int)Math.Ceiling(expandedCropRadius);
        var innerRadius = baseCropRadius * Math.Sqrt(0.82) + Math.Max(1.5, pitch * 0.02);
        var outerRadius = expandedCropRadius * Math.Sqrt(0.82) - Math.Max(1.5, pitch * 0.02);
        var ringRadius = expectedDiscRadius * pitch * GlyphRimRadiusRatio;
        var outerDiscRadius = expectedDiscRadius * pitch;
        var ringHalfWidth = Math.Max(3, pitch * 0.06);
        var sectors = new bool[angularSectors];
        var count = 0;
        foreach (var point in expandedPoints)
        {
            var dx = point.X - center;
            var dy = point.Y - center;
            var radius = Math.Sqrt(dx * dx + dy * dy);
            if (radius <= innerRadius || radius >= outerRadius ||
                Math.Abs(radius - ringRadius) <= ringHalfWidth ||
                Math.Abs(radius - outerDiscRadius) <= Math.Max(2, pitch * 0.05))
                continue;

            var angle = Math.Atan2(dy, dx);
            if (angle < 0)
                angle += Math.PI * 2;
            var sector = Math.Min(
                angularSectors - 1,
                (int)(angle * angularSectors / (Math.PI * 2)));
            sectors[sector] = true;
            count++;
        }

        return (count, sectors.Count(covered => covered));
    }

    internal static bool ShouldExpandGlyphForCompleteness(
        int addedPixelCount,
        int angularSectorCount,
        double pitch) =>
        pitch > 0 &&
        addedPixelCount >= Math.Max(4, (int)Math.Round(pitch * 0.04)) &&
        angularSectorCount >= 2;

    internal static double GetExpandedGlyphCropRadius(double pitch, double expectedDiscRadius)
    {
        if (pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));
        if (expectedDiscRadius <= 0 || expectedDiscRadius >= 0.5)
            throw new ArgumentOutOfRangeException(nameof(expectedDiscRadius));

        var baseCropRadius = Math.Max(5, pitch * (pitch < 70 ? 0.36 : 0.30));
        var maximumSafeRadius =
            (expectedDiscRadius * pitch * 0.98 - Math.Max(1.5, pitch * 0.02)) /
            Math.Sqrt(0.82);
        return Math.Max(baseCropRadius, Math.Min(pitch * 0.46, maximumSafeRadius));
    }

    private static double Median(double[] values)
    {
        var ordered = (double[])values.Clone();
        Array.Sort(ordered);
        var middle = ordered.Length / 2;
        return ordered.Length % 2 == 0
            ? (ordered[middle - 1] + ordered[middle]) / 2
            : ordered[middle];
    }

    internal static bool? InferBottomSideIsBlackFromColorEvidence(
        int topRedPieces,
        int topBlackPieces,
        int bottomRedPieces,
        int bottomBlackPieces)
    {
        var blackAtBottomEvidence = topRedPieces + bottomBlackPieces;
        var redAtBottomEvidence = bottomRedPieces + topBlackPieces;
        var totalEvidence = blackAtBottomEvidence + redAtBottomEvidence;
        var margin = Math.Abs(blackAtBottomEvidence - redAtBottomEvidence);
        var strongestPairedEvidence = Math.Max(
            Math.Min(topRedPieces, bottomBlackPieces),
            Math.Min(topBlackPieces, bottomRedPieces));
        if (strongestPairedEvidence < 2 ||
            margin < Math.Max(2, Math.Ceiling(totalEvidence * 0.25)))
            return null;
        return blackAtBottomEvidence > redAtBottomEvidence;
    }

    internal static (bool BottomSideIsBlack, bool IsReliable) ResolveBottomSideOrientation(
        bool? colorEvidence,
        bool? kingEvidence,
        bool? trustedOrientation,
        bool allowReinference)
    {
        if (trustedOrientation.HasValue && !allowReinference)
        {
            if (kingEvidence == trustedOrientation)
                return (trustedOrientation.Value, true);

            var contradictsTrustedOrientation =
                colorEvidence.HasValue && colorEvidence.Value != trustedOrientation.Value ||
                kingEvidence.HasValue && kingEvidence.Value != trustedOrientation.Value;
            return (trustedOrientation.Value, !contradictsTrustedOrientation);
        }

        if (colorEvidence.HasValue && kingEvidence.HasValue)
        {
            if (colorEvidence.Value != kingEvidence.Value)
                return (kingEvidence.Value, true);
            return (colorEvidence.Value, true);
        }

        if (trustedOrientation.HasValue)
        {
            var availableEvidence = colorEvidence ?? kingEvidence;
            if (availableEvidence.HasValue &&
                availableEvidence.Value != trustedOrientation.Value)
                return (trustedOrientation.Value, false);
            return (trustedOrientation.Value, true);
        }

        var singleStrongEvidence = colorEvidence ?? kingEvidence;
        if (singleStrongEvidence.HasValue)
            return (singleStrongEvidence.Value, true);

        return (false, false);
    }

    internal static bool ShouldAllowOrientationReinference(
        bool hasTrustedOrientation,
        bool allowOrientationInference,
        bool exactOpeningLayout,
        bool partialOpeningLayout = false) =>
        allowOrientationInference &&
        (!hasTrustedOrientation || exactOpeningLayout || partialOpeningLayout);

    private static bool TryClassifyPieceColor(ForegroundPixels foreground, out bool isRed)
    {
        var redPixels = foreground.Red.Count;
        var blackPixels = foreground.Black.Count;
        var hasRedSignal = redPixels >= MinimumColorSignalPixels;
        var hasBlackSignal = blackPixels >= MinimumColorSignalPixels;
        if (!hasRedSignal && !hasBlackSignal ||
            hasRedSignal && hasBlackSignal &&
            Math.Min(redPixels, blackPixels) * 2 > Math.Max(redPixels, blackPixels))
        {
            isRed = false;
            return false;
        }

        isRed = hasRedSignal && (!hasBlackSignal || redPixels > blackPixels);
        return true;
    }

    internal static bool GlyphsRepresentSamePiece(char firstGlyph, char secondGlyph, bool isRed)
    {
        var sidePieces = isRed ? RedPieces : BlackPieces;
        return sidePieces.TryGetValue(firstGlyph, out var firstPiece) &&
               sidePieces.TryGetValue(secondGlyph, out var secondPiece) &&
               firstPiece == secondPiece;
    }

    private static Rect? FindGridBounds(BitmapSource image, byte[] pixels)
    {
        var horizontal = new double[image.PixelHeight];
        var vertical = new double[image.PixelWidth];
        for (var y = 0; y < image.PixelHeight; y++)
        for (var x = 0; x < image.PixelWidth; x++)
        {
            var at = (y * image.PixelWidth + x) * 4;
            var red = pixels[at + 2];
            var green = pixels[at + 1];
            var blue = pixels[at];
            if (red < 190 && green < 180 && blue < 170 && red >= blue * 0.88)
            {
                horizontal[y]++;
                vertical[x]++;
            }

        }

        for (var y = 0; y < horizontal.Length; y++) horizontal[y] /= image.PixelWidth;
        for (var x = 0; x < vertical.Length; x++) vertical[x] /= image.PixelHeight;
        var rows = FindGridLines(horizontal, 10, 0.02, 0.98);
        var columns = FindGridLines(vertical, 9, 0.02, 0.98);
        var bounds = CreateGridBounds(rows, columns);
        if (bounds is not null) return bounds;

        Array.Clear(horizontal);
        Array.Clear(vertical);
        for (var y = 1; y < image.PixelHeight - 1; y++)
        for (var x = 1; x < image.PixelWidth - 1; x++)
        {
            var at = (y * image.PixelWidth + x) * 4;
            var gray = GrayLevel(pixels, at);
            var verticalNeighbors = (GrayLevel(pixels, at - image.PixelWidth * 4) +
                                     GrayLevel(pixels, at + image.PixelWidth * 4)) / 2.0;
            var horizontalNeighbors = (GrayLevel(pixels, at - 4) + GrayLevel(pixels, at + 4)) / 2.0;
            horizontal[y] += Math.Abs(gray - verticalNeighbors) / 255.0;
            vertical[x] += Math.Abs(gray - horizontalNeighbors) / 255.0;
        }
        for (var y = 0; y < horizontal.Length; y++) horizontal[y] /= image.PixelWidth;
        for (var x = 0; x < vertical.Length; x++) vertical[x] /= image.PixelHeight;

        rows = FindGridLines(horizontal, 10, 0.02, 0.98, 0.01, 0.015);
        columns = FindGridLines(vertical, 9, 0.02, 0.98, 0.01, 0.015);
        return CreateGridBounds(rows, columns);
    }

    private static bool IsRedPiecePixel(byte red, byte green, byte blue) =>
        red > MinimumRedChannel &&
        red - green > MinimumRedGreenDifference &&
        red > green * MinimumRedGreenRatio &&
        red > blue * MinimumRedBlueRatio;

    private static double GrayLevel(byte[] pixels, int at) =>
        pixels[at] * 0.114 + pixels[at + 1] * 0.587 + pixels[at + 2] * 0.299;

    private static Rect? CreateGridBounds(
        (double Start, double End)? rows,
        (double Start, double End)? columns)
    {
        if (rows is null || columns is null) return null;
        return new Rect(
            columns.Value.Start,
            rows.Value.Start,
            columns.Value.End - columns.Value.Start,
            rows.Value.End - rows.Value.Start);
    }

    internal static void AssignPieceTypes(
        char[] board,
        Dictionary<int, Dictionary<char, double>> pieceScores)
    {
        _ = AssignPieceTypesWithConfidence(board, pieceScores);
    }

    internal static HashSet<int> AssignPieceTypesWithConfidence(
        char[] board,
        Dictionary<int, Dictionary<char, double>> pieceScores)
    {
        var redAssignments = FindPieceTypeAssignmentsForSide(board, pieceScores, isBottomSide: true);
        var blackAssignments = FindPieceTypeAssignmentsForSide(board, pieceScores, isBottomSide: false);
        if (redAssignments.Count == 0 || blackAssignments.Count == 0)
        {
            if (redAssignments.Count == 0 && blackAssignments.Count == 0)
            {
                AssignBestVisualPieceTypes(board, pieceScores);
                return [];
            }

            var availableAssignments = redAssignments.Count > 0
                ? redAssignments
                : blackAssignments;
            var bestAvailableAssignment = availableAssignments.MinBy(assignment => assignment.Cost)
                ?? throw new InvalidOperationException("The available side assignment list is unexpectedly empty.");
            foreach (var (square, piece) in bestAvailableAssignment.Pieces)
                board[square] = piece;
            return [];
        }

        var validAssignments = new List<CompletePieceAssignment>(
            redAssignments.Count * blackAssignments.Count);
        foreach (var redAssignment in redAssignments)
        foreach (var blackAssignment in blackAssignments)
        {
            var candidateBoard = (char[])board.Clone();
            foreach (var (square, piece) in redAssignment.Pieces)
                candidateBoard[square] = piece;
            foreach (var (square, piece) in blackAssignment.Pieces)
                candidateBoard[square] = piece;

            if (!XiangqiEngine.IsValidPosition(candidateBoard))
                continue;
            validAssignments.Add(new CompletePieceAssignment(
                candidateBoard, redAssignment.Cost + blackAssignment.Cost));
        }

        if (validAssignments.Count == 0)
        {
            var bestRed = redAssignments.MinBy(assignment => assignment.Cost)
                ?? throw new InvalidOperationException("The red-side assignment list is unexpectedly empty.");
            var bestBlack = blackAssignments.MinBy(assignment => assignment.Cost)
                ?? throw new InvalidOperationException("The black-side assignment list is unexpectedly empty.");
            foreach (var (square, piece) in bestRed.Pieces)
                board[square] = piece;
            foreach (var (square, piece) in bestBlack.Pieces)
                board[square] = piece;
            return [];
        }

        var bestAssignment = validAssignments.MinBy(assignment => assignment.Cost)
            ?? throw new InvalidOperationException("The valid assignment list is unexpectedly empty.");
        Array.Copy(bestAssignment.Board, board, board.Length);
        var ambiguousSquares = new HashSet<int>();
        foreach (var alternative in validAssignments)
        {
            if (ReferenceEquals(alternative, bestAssignment))
                continue;

            var changedSquares = new List<int>();
            var ambiguityBudget = 0.0;
            for (var square = 0; square < board.Length; square++)
            {
                var bestPiece = bestAssignment.Board[square];
                var alternativePiece = alternative.Board[square];
                if (bestPiece == alternativePiece)
                    continue;

                changedSquares.Add(square);
                ambiguityBudget += AreConfusablePieceTypes(
                    char.ToUpperInvariant(bestPiece),
                    char.ToUpperInvariant(alternativePiece))
                    ? 0.07
                    : 0.03;
            }

            if (changedSquares.Count == 0 ||
                alternative.Cost - bestAssignment.Cost > ambiguityBudget + 1e-9)
                continue;
            ambiguousSquares.UnionWith(changedSquares);
        }

        return ambiguousSquares;
    }

    private static List<SidePieceAssignment> FindPieceTypeAssignmentsForSide(
        char[] board,
        Dictionary<int, Dictionary<char, double>> pieceScores,
        bool isBottomSide)
    {
        var squares = Enumerable.Range(0, board.Length)
            .Where(square => board[square] != '\0' &&
                             char.IsUpper(board[square]) == isBottomSide &&
                             pieceScores.ContainsKey(square))
            .ToArray();
        if (squares.Length == 0 || squares.Length > PieceLimits.Sum())
            return [];

        var king = isBottomSide ? 'K' : 'k';
        var kingSquares = squares
            .Where(square => XiangqiPieceRules.IsValidSquare(king, square))
            .ToArray();
        var assignments = new List<SidePieceAssignment>(kingSquares.Length);

        foreach (var kingSquare in kingSquares)
        {
            var remainingSquares = squares
                .Where(square => square != kingSquare)
                .ToArray();
            if (remainingSquares.Length > PieceLimits.Skip(1).Sum())
                continue;

            var source = 0;
            var pieceStart = 1;
            var typeStart = pieceStart + remainingSquares.Length;
            var nonKingTypeCount = PieceTypes.Length - 1;
            var sink = typeStart + nonKingTypeCount;
            var graph = Enumerable.Range(0, sink + 1)
                .Select(_ => new List<FlowEdge>())
                .ToArray();
            var assignmentEdges = new FlowEdge?[remainingSquares.Length, nonKingTypeCount];
            for (var index = 0; index < remainingSquares.Length; index++)
            {
                var square = remainingSquares[index];
                AddFlowEdge(graph, source, pieceStart + index, 1, 0);

                for (var type = 1; type < PieceTypes.Length; type++)
                {
                    var code = isBottomSide ? PieceTypes[type] : char.ToLowerInvariant(PieceTypes[type]);
                    var distance = pieceScores[square].TryGetValue(code, out var score) ? score : 1.0;
                    if (!XiangqiPieceRules.IsValidSquare(code, square))
                        continue;
                    assignmentEdges[index, type - 1] = AddFlowEdge(
                        graph, pieceStart + index, typeStart + type - 1, 1, distance);
                }
            }

            for (var type = 1; type < PieceTypes.Length; type++)
                AddFlowEdge(graph, typeStart + type - 1, sink, PieceLimits[type], 0);

            var flow = 0;
            var potentials = new double[graph.Length];
            for (var unit = 0; unit < remainingSquares.Length; unit++)
            {
                var distances = Enumerable.Repeat(double.PositiveInfinity, graph.Length).ToArray();
                var previousNodes = Enumerable.Repeat(-1, graph.Length).ToArray();
                var previousEdges = Enumerable.Repeat(-1, graph.Length).ToArray();
                distances[source] = 0;
                var pendingNodes = new PriorityQueue<int, double>();
                pendingNodes.Enqueue(source, 0);
                while (pendingNodes.TryDequeue(out var from, out var queuedDistance))
                {
                    if (queuedDistance > distances[from])
                        continue;

                    for (var edgeIndex = 0; edgeIndex < graph[from].Count; edgeIndex++)
                    {
                        var edge = graph[from][edgeIndex];
                        if (edge.Capacity == 0)
                            continue;

                        var reducedCost = edge.Cost + potentials[from] - potentials[edge.To];
                        if (reducedCost < -1e-9)
                            throw new InvalidOperationException(
                                "Piece assignment produced a negative reduced edge cost.");
                        reducedCost = Math.Max(0, reducedCost);
                        var distance = queuedDistance + reducedCost;
                        if (distance >= distances[edge.To])
                            continue;

                        distances[edge.To] = distance;
                        previousNodes[edge.To] = from;
                        previousEdges[edge.To] = edgeIndex;
                        pendingNodes.Enqueue(edge.To, distance);
                    }
                }
                if (previousNodes[sink] < 0) break;

                for (var node = 0; node < graph.Length; node++)
                    if (!double.IsPositiveInfinity(distances[node]))
                        potentials[node] += distances[node];

                var pathLength = 0;
                for (var node = sink; node != source;)
                {
                    if (++pathLength >= graph.Length)
                        throw new InvalidOperationException(
                            "Piece assignment produced a cyclic augmenting path.");
                    var from = previousNodes[node];
                    var edge = graph[from][previousEdges[node]];
                    edge.Capacity--;
                    graph[node][edge.ReverseIndex].Capacity++;
                    node = from;
                }
                flow++;
            }

            if (flow != remainingSquares.Length)
                continue;

            var assignment = new Dictionary<int, char>(squares.Length)
            {
                [kingSquare] = king
            };
            var totalCost = pieceScores[kingSquare].TryGetValue(king, out var kingScore)
                ? kingScore
                : 1.0;
            for (var index = 0; index < remainingSquares.Length; index++)
            for (var type = 1; type < PieceTypes.Length; type++)
            {
                var edge = assignmentEdges[index, type - 1];
                if (edge is null || edge.Capacity != 0)
                    continue;
                var square = remainingSquares[index];
                var piece = isBottomSide
                    ? PieceTypes[type]
                    : char.ToLowerInvariant(PieceTypes[type]);
                assignment[square] = piece;
                totalCost += pieceScores[square].TryGetValue(piece, out var score)
                    ? score
                    : 1.0;
            }

            assignments.Add(new SidePieceAssignment(assignment, totalCost));
        }

        return assignments;
    }

    private sealed record SidePieceAssignment(Dictionary<int, char> Pieces, double Cost);

    private sealed record CompletePieceAssignment(char[] Board, double Cost);

    private static void AssignBestVisualPieceTypes(
        char[] board,
        IReadOnlyDictionary<int, Dictionary<char, double>> pieceScores)
    {
        for (var square = 0; square < board.Length; square++)
        {
            if (board[square] == '\0' || !pieceScores.TryGetValue(square, out var scores))
                continue;

            var isBottomSide = char.IsUpper(board[square]);
            var candidates = scores
                .Where(candidate => IsPlausiblePieceTypeAt(
                    char.ToUpperInvariant(candidate.Key), square, isBottomSide))
                .ToArray();
            var bestCandidate = candidates.MinBy(candidate => candidate.Value);
            if (bestCandidate.Key != '\0')
                board[square] = bestCandidate.Key;
        }
    }

    private static bool AreConfusablePieceTypes(char first, char second) =>
        (first, second) is
            ('R', 'P') or ('P', 'R') or
            ('R', 'C') or ('C', 'R') or
            ('R', 'H') or ('H', 'R') or
            ('K', 'H') or ('H', 'K') or
            ('K', 'E') or ('E', 'K') or
            ('A', 'E') or ('E', 'A') or
            ('H', 'P') or ('P', 'H') or
            ('H', 'C') or ('C', 'H') or
            ('C', 'K') or ('K', 'C') or
            ('E', 'R') or ('R', 'E');

    internal static bool WasGlyphAssignmentOverridden(
        char assignedPiece,
        int square,
        IReadOnlyDictionary<char, double> scores)
    {
        var assignedType = char.ToUpperInvariant(assignedPiece);
        var isBottomSide = char.IsUpper(assignedPiece);
        var validCandidates = scores
            .Where(candidate => IsPlausiblePieceTypeAt(
                char.ToUpperInvariant(candidate.Key), square, isBottomSide))
            .ToArray();
        if (validCandidates.Length == 0)
            return true;

        var bestCandidate = validCandidates.MinBy(candidate => candidate.Value);
        return char.ToUpperInvariant(bestCandidate.Key) != assignedType;
    }

    internal static bool CanDismissImpossibleMaskVariant(
        int square,
        char assignedPiece,
        char variantPiece,
        bool sideOrientationIsReliable,
        IReadOnlyDictionary<char, double> scores)
    {
        if (!sideOrientationIsReliable ||
            XiangqiPieceRules.IsValidSquare(variantPiece, square) ||
            !scores.TryGetValue(assignedPiece, out var assignedScore) ||
            assignedScore > StandardGlyphMatchThreshold ||
            WasGlyphAssignmentOverridden(assignedPiece, square, scores))
            return false;

        var bestCompetingScore = scores
            .Where(candidate => candidate.Key != assignedPiece &&
                                XiangqiPieceRules.IsValidSquare(candidate.Key, square))
            .Select(candidate => candidate.Value)
            .DefaultIfEmpty(double.MaxValue)
            .Min();
        return bestCompetingScore - assignedScore >= 0.08;
    }

    private static bool IsPlausiblePieceTypeAt(char type, int square, bool isBottomSide)
    {
        var piece = isBottomSide ? type : char.ToLowerInvariant(type);
        return XiangqiPieceRules.IsValidSquare(piece, square);
    }

    private static FlowEdge AddFlowEdge(
        List<FlowEdge>[] graph, int from, int to, int capacity, double cost)
    {
        var forward = new FlowEdge(to, graph[to].Count, capacity, cost);
        var reverse = new FlowEdge(from, graph[from].Count, 0, -cost);
        graph[from].Add(forward);
        graph[to].Add(reverse);
        return forward;
    }

    private sealed class FlowEdge(int to, int reverseIndex, int capacity, double cost)
    {
        public int To { get; } = to;
        public int ReverseIndex { get; } = reverseIndex;
        public int Capacity { get; set; } = capacity;
        public double Cost { get; } = cost;
    }

    private static (double Start, double End)? FindGridLines(
        double[] projection,
        int lineCount,
        double minEdge = 0.04,
        double maxEdge = 0.94,
        double minPeak = 0.12,
        double minAverage = 0.15)
    {
        var minStep = Math.Max(12, projection.Length / 80);
        var maxStep = projection.Length / (lineCount - 1);
        var sorted = (double[])projection.Clone();
        Array.Sort(sorted);
        var baseline = sorted[sorted.Length / 2];
        var bestScore = 0.0;
        (double Start, double End)? best = null;
        var bestStart = 0;
        var bestStep = 0;
        for (var step = minStep; step <= maxStep; step++)
        for (var start = 0; start + (lineCount - 1) * step < projection.Length; start++)
        {
            var end = start + (lineCount - 1) * step;
            if (start < projection.Length * minEdge || end > projection.Length * maxEdge)
                continue;
            var total = 0.0;
            var strongLines = 0;
            for (var line = 0; line < lineCount; line++)
            {
                var center = start + line * step;
                var peak = 0.0;
                for (var offset = -4; offset <= 4; offset++)
                {
                    var at = center + offset;
                    if (at >= 0 && at < projection.Length)
                        peak = Math.Max(peak, projection[at] - baseline);
                }

                total += peak;
                if (peak >= minPeak) strongLines++;
            }

            var average = total / lineCount;
            if (strongLines < lineCount || average < minAverage) continue;
            var coverage = step * (lineCount - 1.0) / projection.Length;
            var score = average * (0.75 + Math.Min(coverage, 0.8) * 0.25);
            if (score <= bestScore) continue;
            bestScore = score;
            bestStart = start;
            bestStep = step;
        }

        if (bestScore == 0) return null;

        var positions = new double[lineCount];
        for (var line = 0; line < lineCount; line++)
        {
            var expected = bestStart + line * bestStep;
            var searchLeft = Math.Max(0, expected - 5);
            var searchRight = Math.Min(projection.Length - 1, expected + 5);
            var peak = expected;
            for (var at = searchLeft + 1; at <= searchRight; at++)
                if (projection[at] > projection[peak])
                    peak = at;

            var left = Math.Max(0, peak - 1);
            var right = Math.Min(projection.Length - 1, peak + 1);
            var weight = 0.0;
            var weightedPosition = 0.0;
            for (var at = left; at <= right; at++)
            {
                var value = Math.Max(0, projection[at] - baseline);
                weight += value;
                weightedPosition += at * value;
            }
            positions[line] = weight > 0 ? weightedPosition / weight : expected;
        }

        var meanIndex = (lineCount - 1) / 2.0;
        var meanPosition = positions.Average();
        var covariance = 0.0;
        var variance = 0.0;
        for (var line = 0; line < lineCount; line++)
        {
            var deltaIndex = line - meanIndex;
            covariance += deltaIndex * (positions[line] - meanPosition);
            variance += deltaIndex * deltaIndex;
        }
        var pitch = covariance / variance;
        var fittedStart = meanPosition - pitch * meanIndex;
        best = (fittedStart, fittedStart + pitch * (lineCount - 1));
        return best;
    }

    private static Rect? FindColorArea(int[] rows, int[] columns, int imageWidth, int imageHeight)
    {
        var left = Array.FindIndex(columns, count => count > imageHeight * 0.12);
        var right = Array.FindLastIndex(columns, count => count > imageHeight * 0.12);
        var top = Array.FindIndex(rows, count => count > imageWidth * 0.12);
        var bottom = Array.FindLastIndex(rows, count => count > imageWidth * 0.12);
        if (left < 0 || right <= left || top < 0 || bottom <= top)
            return null;
        var area = new Rect(left, top, right - left + 1, bottom - top + 1);
        return area.Width >= Math.Max(24, imageWidth * 0.08) &&
               area.Height >= Math.Max(24, imageHeight * 0.08)
            ? area
            : null;
    }

    private char MatchGlyph(
        List<(int X, int Y)> points,
        IEnumerable<char> candidates,
        bool isRed,
        double matchThreshold,
        int centerX,
        int centerY,
        double pitch,
        double expectedDiscRadius,
        out bool[] normalizedMask,
        out double kingDistance,
        out double bestDistance,
        out Dictionary<char, double> distances)
    {
        normalizedMask = new bool[GlyphTemplateSize * GlyphTemplateSize];
        kingDistance = double.MaxValue;
        bestDistance = double.MaxValue;
        distances = new Dictionary<char, double>();
        if (points.Count < MinimumGlyphForegroundPoints) return '\0';
        var normalizationPoints = new List<(int X, int Y)>(points);
        RemoveCircularRimPointsForNormalization(
            normalizationPoints, centerX, centerY, pitch, expectedDiscRadius);
        if (normalizationPoints.Count < MinimumGlyphForegroundPoints)
            normalizationPoints = new List<(int X, int Y)>(points);
        var source = NormalizeGlyphPoints(normalizationPoints);
        normalizedMask = source;
        var best = '\0';
        foreach (var glyph in candidates)
        {
            var minimumDifference = MinimumTemplateDifference(source, templates[glyph]);
            if (BoardGlyphTemplates.Templates.TryGetValue((glyph, isRed), out var boardSamples))
                minimumDifference = Math.Min(
                    minimumDifference, MinimumTemplateDifference(source, boardSamples));
            if (learnedSampleTemplates.TryGetValue((glyph, isRed), out var learnedSamples))
            {
                var learnedDifference = ConsensusTemplateDifference(source, learnedSamples);
                minimumDifference = Math.Min(
                    minimumDifference,
                    Math.Max(learnedDifference, minimumDifference - MaximumLearnedSampleImprovement));
            }
            var distance = minimumDifference / (double)source.Length;
            distances[glyph] = distance;
            if (glyph is '帅' or '帥' or '将' or '將')
                kingDistance = Math.Min(kingDistance, distance);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = glyph;
            }
        }
        return bestDistance < matchThreshold ? best : '\0';
    }

    internal static int RemoveCircularRimPointsForNormalization(
        List<(int X, int Y)> points,
        int centerX,
        int centerY,
        double pitch,
        double expectedDiscRadius)
    {
        if (pitch <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitch));
        if (expectedDiscRadius <= 0 || expectedDiscRadius >= 0.5)
            throw new ArgumentOutOfRangeException(nameof(expectedDiscRadius));
        if (points.Count < MinimumGlyphForegroundPoints)
            return 0;

        const int sectorCount = 32;
        var targetRadius = expectedDiscRadius * pitch * GlyphRimRadiusRatio;
        var minimumRadius = Math.Max(
            expectedDiscRadius * pitch * MinimumGlyphRimRadiusRatio,
            targetRadius - pitch * 0.18);
        var maximumRadius = Math.Min(
            pitch * 0.43,
            Math.Min(
                expectedDiscRadius * pitch * MaximumGlyphRimRadiusRatio,
                targetRadius + pitch * 0.18));
        if (maximumRadius <= minimumRadius)
            return 0;

        var bandWidth = Math.Clamp(pitch * 0.025, 0.9, 2.0);
        var bestLongestRun = 0;
        var bestCoverage = 0;
        var bestPixelCount = 0;
        var bestRadius = 0.0;
        var radiusStep = Math.Max(0.5, pitch * 0.005);
        for (var radius = minimumRadius; radius <= maximumRadius; radius += radiusStep)
        {
            var sectors = new bool[sectorCount];
            var pixelCount = 0;
            foreach (var point in points)
            {
                var dx = point.X - centerX;
                var dy = point.Y - centerY;
                if (Math.Abs(Math.Sqrt(dx * dx + dy * dy) - radius) > bandWidth)
                    continue;
                var angle = Math.Atan2(dy, dx);
                if (angle < 0)
                    angle += Math.PI * 2;
                sectors[(int)(angle / (Math.PI * 2) * sectorCount) % sectorCount] = true;
                pixelCount++;
            }

            var coverage = sectors.Count(covered => covered);
            var longestRun = LongestCircularSectorRun(sectors);
            if (pixelCount > bestPixelCount ||
                pixelCount == bestPixelCount && coverage > bestCoverage ||
                pixelCount == bestPixelCount && coverage == bestCoverage &&
                longestRun > bestLongestRun ||
                pixelCount == bestPixelCount && coverage == bestCoverage &&
                longestRun == bestLongestRun &&
                Math.Abs(radius - targetRadius) < Math.Abs(bestRadius - targetRadius))
            {
                bestLongestRun = longestRun;
                bestCoverage = coverage;
                bestPixelCount = pixelCount;
                bestRadius = radius;
            }
        }

        var minimumArcCoverage = (int)Math.Ceiling(sectorCount * (45.0 / 360));
        if (bestLongestRun < minimumArcCoverage ||
            bestCoverage < minimumArcCoverage ||
            bestPixelCount < Math.Max(8, (int)Math.Round(pitch * 0.12)))
            return 0;

        var foreground = points.ToHashSet();
        var rimPoints = points.Where(point =>
        {
            var dx = point.X - centerX;
            var dy = point.Y - centerY;
            return Math.Abs(Math.Sqrt(dx * dx + dy * dy) - bestRadius) <= bandWidth &&
                   !HasGlyphCrossingAtRing(foreground, point, centerX, centerY, pitch);
        }).ToHashSet();
        if (points.Count - rimPoints.Count < MinimumGlyphForegroundPoints)
            return 0;
        points.RemoveAll(rimPoints.Contains);
        return rimPoints.Count;
    }

    private static bool HasGlyphCrossingAtRing(
        HashSet<(int X, int Y)> foreground,
        (int X, int Y) point,
        int centerX,
        int centerY,
        double pitch)
    {
        var dx = point.X - centerX;
        var dy = point.Y - centerY;
        var radius = Math.Sqrt(dx * dx + dy * dy);
        if (radius == 0)
            return false;
        var unitX = dx / radius;
        var unitY = dy / radius;
        var offset = Math.Max(1.5, pitch * 0.035);
        return HasNearbyForeground(foreground,
                   centerX + unitX * (radius - offset),
                   centerY + unitY * (radius - offset)) &&
               HasNearbyForeground(foreground,
                   centerX + unitX * (radius + offset),
                   centerY + unitY * (radius + offset)) &&
               HasNearbyForeground(foreground,
                   centerX + unitX * (radius - offset * 1.7),
                   centerY + unitY * (radius - offset * 1.7)) &&
               HasNearbyForeground(foreground,
                   centerX + unitX * (radius + offset * 1.7),
                   centerY + unitY * (radius + offset * 1.7));
    }

    private static int LongestCircularSectorRun(bool[] sectors)
    {
        var longestRun = 0;
        var currentRun = 0;
        for (var index = 0; index < sectors.Length * 2; index++)
        {
            if (sectors[index % sectors.Length])
            {
                currentRun = Math.Min(currentRun + 1, sectors.Length);
                longestRun = Math.Max(longestRun, currentRun);
            }
            else
                currentRun = 0;
        }
        return longestRun;
    }

    internal static bool ShouldUseRimRemovedMatch(
        char rimRemovedGlyph,
        double rimRemovedDistance,
        char originalGlyph,
        double originalDistance)
    {
        if (rimRemovedGlyph == '\0')
            return originalGlyph == '\0' && rimRemovedDistance < originalDistance;
        if (originalGlyph == '\0' || rimRemovedGlyph == originalGlyph)
            return rimRemovedDistance <= originalDistance;
        return rimRemovedDistance + MinimumRimRemovedScoreImprovement < originalDistance;
    }

    internal static bool ShouldUseExpandedGlyphMask(
        int originalForegroundCount,
        int expandedForegroundCount) =>
        originalForegroundCount >= 0 &&
        expandedForegroundCount >= MinimumGlyphForegroundPoints &&
        expandedForegroundCount >= Math.Ceiling(originalForegroundCount * 0.50);

    internal static bool[]? CreateLearnedSampleTemplate(BitmapSource sample, bool isRed)
    {
        var image = EnsureBgra32(sample);
        using var pixelBuffer = new RentedPixelBuffer(image);
        var radius = Math.Min(image.PixelWidth, image.PixelHeight) * 0.34;
        var foreground = CollectForegroundPixels(
            pixelBuffer.Pixels, image.PixelWidth, image.PixelHeight,
            (image.PixelWidth - 1) / 2, (image.PixelHeight - 1) / 2, radius);
        var points = isRed ? foreground.Red : foreground.Black;
        if (points.Count < MinimumGlyphForegroundPoints)
            return null;

        var centerX = (image.PixelWidth - 1) / 2;
        var centerY = (image.PixelHeight - 1) / 2;
        var normalizedPoints = new List<(int X, int Y)>(points);
        RemoveCircularRimPointsForNormalization(
            normalizedPoints, centerX, centerY,
            Math.Min(image.PixelWidth, image.PixelHeight), 0.42);
        if (normalizedPoints.Count < MinimumGlyphForegroundPoints)
            normalizedPoints = points;
        return NormalizeGlyphPoints(normalizedPoints);
    }

    private static BitmapSource EnsureBgra32(BitmapSource image) =>
        image.Format == PixelFormats.Bgra32
            ? image
            : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);

    private static char PieceGlyph(char piece)
    {
        var isRed = char.IsUpper(piece);
        return char.ToUpperInvariant(piece) switch
        {
            'K' => isRed ? '帥' : '將',
            'A' => isRed ? '仕' : '士',
            'E' => isRed ? '相' : '象',
            'H' => '馬',
            'R' => '車',
            'C' => isRed ? '炮' : '砲',
            'P' => isRed ? '兵' : '卒',
            _ => '\0'
        };
    }

    private static int MinimumTemplateDifference(bool[] source, IEnumerable<bool[]> templates)
    {
        var minimum = int.MaxValue;
        foreach (var template in templates)
            minimum = Math.Min(minimum, Difference(source, template));
        return minimum;
    }

    private static int ConsensusTemplateDifference(bool[] source, IEnumerable<bool[]> templates)
    {
        var differences = templates
            .Select(template => Difference(source, template))
            .OrderBy(difference => difference)
            .Take(3)
            .ToArray();
        return (int)Math.Round(differences.Average());
    }

    private static int Difference(bool[] first, bool[] second)
    {
        var difference = 0;
        for (var index = 0; index < first.Length; index++)
            if (first[index] != second[index])
                difference++;
        return difference;
    }

    internal static bool[] NormalizeGlyphPoints(
        IReadOnlyCollection<(int X, int Y)> points,
        double maximumExtent = GlyphNormalizationExtent)
    {
        var source = new bool[GlyphTemplateSize * GlyphTemplateSize];
        var minX = points.Min(p => p.X);
        var maxX = points.Max(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxY = points.Max(p => p.Y);
        var width = maxX - minX + 1;
        var height = maxY - minY + 1;
        if (width < 3 || height < 3) return source;
        var scale = maximumExtent / Math.Max(width, height);
        var normalizedWidth = Math.Max(1, (int)Math.Round(width * scale));
        var normalizedHeight = Math.Max(1, (int)Math.Round(height * scale));
        var offsetX = (GlyphTemplateSize - normalizedWidth) / 2;
        var offsetY = (GlyphTemplateSize - normalizedHeight) / 2;
        var normalizedPoints = new (int X, int Y)[points.Count];
        var index = 0;
        foreach (var (px, py) in points)
        {
            normalizedPoints[index++] = (
                offsetX + Math.Clamp((int)((px - minX) * scale), 0, normalizedWidth - 1),
                offsetY + Math.Clamp((int)((py - minY) * scale), 0, normalizedHeight - 1));
        }
        var normalizedMinX = normalizedPoints.Min(point => point.X);
        var normalizedMaxX = normalizedPoints.Max(point => point.X);
        var normalizedMinY = normalizedPoints.Min(point => point.Y);
        var normalizedMaxY = normalizedPoints.Max(point => point.Y);
        var shiftX = (int)Math.Round(
            (GlyphTemplateSize - 1) / 2.0 -
            (normalizedMinX + normalizedMaxX) / 2.0,
            MidpointRounding.AwayFromZero);
        var shiftY = (int)Math.Round(
            (GlyphTemplateSize - 1) / 2.0 -
            (normalizedMinY + normalizedMaxY) / 2.0,
            MidpointRounding.AwayFromZero);
        foreach (var (x, y) in normalizedPoints)
        {
            var nx = Math.Clamp(x + shiftX, 0, GlyphTemplateSize - 1);
            var ny = Math.Clamp(y + shiftY, 0, GlyphTemplateSize - 1);
            source[ny * GlyphTemplateSize + nx] = true;
        }
        return source;
    }

    private static bool[] CreateTemplate(char glyph, string fontFamily, bool outline)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var text = new FormattedText(
                glyph.ToString(), CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                new Typeface(new FontFamily(fontFamily), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                40, Brushes.Black, 1.0);
            var origin = new Point((64 - text.Width) / 2, (64 - text.Height) / 2);
            if (outline)
                dc.DrawGeometry(null, new System.Windows.Media.Pen(Brushes.Black, 3), text.BuildGeometry(origin));
            else
                dc.DrawText(text, origin);
        }
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var data = new byte[64 * 64 * 4];
        bitmap.CopyPixels(data, 64 * 4, 0);
        var active = new List<(int X, int Y)>();
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            if (data[(y * 64 + x) * 4 + 3] > 80)
                active.Add((x, y));
        return active.Count == 0
            ? new bool[GlyphTemplateSize * GlyphTemplateSize]
            : NormalizeGlyphPoints(active, FontTemplateNormalizationExtent);
    }

    private static char SwapSide(char piece) => piece == '\0' ? piece :
        char.IsUpper(piece) ? char.ToLowerInvariant(piece) : char.ToUpperInvariant(piece);

    private static bool IsPalaceSquare(int square) =>
        square % 9 is >= 3 and <= 5 && square / 9 is <= 2 or >= 7;
}
