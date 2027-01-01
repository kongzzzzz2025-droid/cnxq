using ChinaChessAssistant;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Program
{
    private static readonly Dictionary<(char Piece, bool IsRed), BitmapSource> PieceSampleCache = new();
    private static readonly bool LogVisionTimings =
        Environment.GetEnvironmentVariable("CHINA_CHESS_VISION_TIMINGS") == "1";
    private static string TestTemporaryDirectoryRoot =>
        Path.Combine(AppContext.BaseDirectory, "test-temp");

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--fake-pikafish")
        {
            RunFakePikafish(args);
            return;
        }

        if (args.Length > 0 && args[0] == "--performance-baseline")
        {
            RunPerformanceBaseline();
            return;
        }

        InitializeTestDataDirectories();

        if (args.Length > 0 && args[0] == "--midgame-piece-samples")
        {
            TestMidgamePieceSamples();
            Console.WriteLine("Midgame piece-sample recognition test passed.");
            return;
        }

        if (args.Length > 0 && args[0] == "--board-orientation-tests")
        {
            TestOpeningLineOrientationConflictReclassification();
            TestUnreliableOrientationPreservesTrustedBoard();
            TestUnreliableOrientationRecoversUniqueLegalMove();
            AssertAnisotropicGridGeometry();
            Console.WriteLine("Board orientation and opening recovery tests passed.");
            return;
        }

        if (args.Length > 0 && args[0] == "--foreground-scan-tests")
        {
            TestClientAreaCoordinates();
            TestResumeAfterMinimizeUsesIncrementalFastPolling();
            TestForegroundReturnAcceleratesPolling();
            Console.WriteLine("Foreground capture and resume tests passed.");
            return;
        }

        if (args.Length > 0 && args[0] == "--vision-recognition-tests")
        {
            TestMpOpeningSamples();
            TestVision();
            Console.WriteLine("Board recognition regression tests passed.");
            return;
        }

        if (args.Length > 0 && args[0] == "--new-game-opening-tests")
        {
            TestEngine();
            TestBottomSideColorInference();
            TestMpOpeningSamples();
            TestResumeAfterMinimizeUsesIncrementalFastPolling();
            TestNewGameOpeningDetection();
            TestNewGameReset();
            TestObservationContinuityReset();
            Console.WriteLine("Incremental scan and new-game regression tests passed.");
            return;
        }

        if (args.Length > 0 && args[0] == "--live-update-check")
        {
            var updateService = new UpdateService();
            var update = updateService.CheckForIncrementalUpdateAsync().GetAwaiter().GetResult();
            Console.WriteLine(update is null
                ? $"Live update check passed: v{updateService.CurrentVersion} is current."
                : $"Live update check passed: found v{update.Version}.");
            return;
        }

        if (args.Length == 3 && args[0] == "--export-glyph-masks")
        {
            ExportGlyphMasks(args[1], args[2]);
            return;
        }

        if ((args.Length == 3 || args.Length == 4) &&
            args[0] == "--compare-visual-strategies")
        {
            CompareVisualStrategies(args[1], args[2], args.Length == 4 ? args[3] : null);
            return;
        }

        if (args.Length > 0 && args[0] == "--update-download-tests")
        {
            TestUpdateInstallerUriValidation();
            TestUpdateInstallerDownloadProgress();
            TestUpdateInstallerHashMismatchCleansPartialFile();
            TestUpdateInstallerPauseResumeAndCancel();
            TestUpdateDownloadProgressPresentation();
            TestUpdateCannotCloseDuringDownload();
            Console.WriteLine("Update download smoke tests passed.");
            return;
        }

        RunTests(
            TestPerMonitorDpiMode,
            TestClientAreaCoordinates,
            TestEngine,
            TestBuiltInSearchReportsProgress,
            TestAdaptiveSearchLimits,
            TestQuiescenceCheckHorizon,
            TestPikafishPositionFormat,
            TestPikafishProtocol,
            TestPikafishSessionReuse,
            TestPikafishSessionDisposal,
            TestWinProbabilityEstimates,
            TestAnalysisFailureClassification,
            TestRepetitionAvoidance,
            TestBuiltInSearchTreatsThirdOccurrenceAsDraw,
            TestEngineSettingsStore,
            TestThinkingTimeSettingControls,
            TestAppDataStorage,
            TestSingleInstanceGuard,
            TestUpdateManifestValidation,
            TestIncrementalManifestValidation,
            TestIncrementalCheckRejectsWrongBaseVersion,
            TestIncrementalDownloadOnlyChangedFiles,
            TestIncrementalHashMismatchCleansStaging,
            TestUpdateHelperAppliesIncrementalFilesAndPreservesData,
            TestUpdateHelperRejectsWrongBaseVersion,
            TestUpdateHelperRollsBackPartialFailure,
            TestLatestUpdateCheckIsSilent,
            TestUpdateInstallerUriValidation,
            TestUpdateInstallerDownloadProgress,
            TestUpdateInstallerHashMismatchCleansPartialFile,
            TestUpdateInstallerPauseResumeAndCancel,
            TestUpdateDownloadProgressPresentation,
            TestUpdateCannotCloseDuringDownload,
            TestLicenseLeaseVerifier,
            TestValidStartupLeaseDoesNotWaitForNetwork,
            TestPositionRecordStore,
            TestRecognitionSampleStore,
            TestPresentationSettings,
            TestAnalysisFontSizeControls,
            TestDeviceCodeDialogPresentation,
            TestDeviceCodeButtonPresentation,
            TestRecognitionSummary,
            TestAnalysisStatusPresentation,
            TestManualCorrectionUndoAndCommit,
            TestCompleteCorrectionClarifiesUnknownTurn,
            TestManualCorrectionAlwaysRestartsMonitoring,
            TestManualCorrectionCyclesWithoutDropdown,
            TestShortcutPieceCorrectionActions,
            TestRuleViolationMarkers,
            TestShortcutEmptySquareInteractions,
            TestShortcutInteractionPausesMonitoring,
            TestResumeAfterMinimizeUsesIncrementalFastPolling,
            TestForegroundReturnAcceleratesPolling,
            TestTerminalStateKeepsNextGameMonitoring,
            TestMainWindowResourceCleanup,
            TestBoardScanDiagnosticsAreBounded,
            TestHintOverlayCanBeHiddenForCapture,
            TestProvisionalRecommendationDoesNotShowHintOverlay,
            TestInvalidRecommendationIsReported,
            TestAnalysisProgressStopsOnUnreliableBoard,
            TestNewGameOpeningDetection,
            TestInitialPositionAwaitingConfirmationResetsStability,
            TestNewGameReset,
            TestWindowSelectionStartsMonitoringBeforeStatus,
            TestPausedMonitoringFeedback,
            TestBottomSideColorInference,
            TestOpeningLineOrientationConflictReclassification,
            TestProvisionalBoardOrientation,
            TestUnreliableOrientationPreservesTrustedBoard,
            TestUnreliableOrientationRecoversUniqueLegalMove,
            TestTrustedOrientationFallbackDuringResync,
            TestUniqueChessWindowAutoSelection,
            TestActualMoveDoesNotFollowHint,
            TestAmbiguousRecoveryAllowsManualCorrection,
            TestCaptureAmbiguityAllowsManualCorrection,
            TestUnexpectedPositionKeepsNewGameMonitoring,
            TestPendingPollingAcceleration,
            TestObservationContinuityReset,
            TestInvalidDataPersistenceHandling,
            TestTrustedHistorySinglePlyRecovery,
            TestAmbiguousMoveUsesAutomaticRecovery,
            TestEmptyObservationKeepsTrustedBoardVisible,
            TestLongRunTrustedHistory,
            TestLastCorrectionCaptureReconstruction,
            TestConfusableRookCaptureHistoryRecovery,
            TestRegionSelectionPreservesCalibration,
            TestManualMultiPlySideRecovery,
            TestLastCorrectionRequiresFreshScan,
            TestSavedCorrectionOverridesUntrustedBoard,
            TestLastCorrectionWaitsForComparison,
            TestTrustedPositionLifecycle,
            TestLatestTrustedBaselineWinsOverStaleConfirmation,
            TestCircularRimRemoval,
            TestDiscCenterAndRadiusEstimation,
            TestCircularRimComponentRemoval,
            TestGlyphCoreTrim,
            TestForegroundNoiseRemoval,
            TestGlyphNormalization,
            TestGlyphAliasEquivalence,
            TestRimRemovalBeforeGlyphNormalization,
            TestGlyphMaskCompletenessAssessment,
            TestRimRemovedMatchSelection,
            TestImpossibleMaskVariantConfidenceGate,
            TestGlyphAssignmentConfidence,
            TestJointPieceAssignment,
            TestMpOpeningSamples,
            TestVision);
        Console.WriteLine("Engine and vision smoke tests passed.");
    }

    private static void RunTests(params Action[] tests)
    {
        foreach (var test in tests)
        {
            Console.WriteLine($"Running {test.Method.Name}...");
            Console.Out.Flush();
            var stopwatch = Stopwatch.StartNew();
            test();
            Console.WriteLine($"Passed {test.Method.Name} in {stopwatch.Elapsed.TotalSeconds:F1}s.");
        }
    }

    private static void RunPerformanceBaseline()
    {
        var process = Process.GetCurrentProcess();
        var startupDirectory = Path.Combine(
            TestTemporaryDirectoryRoot, $"performance-baseline-{Guid.NewGuid():N}");
        var startupTimer = Stopwatch.StartNew();
        var startupAllocationStart = GC.GetAllocatedBytesForCurrentThread();
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(startupDirectory, "position.json")));
        startupTimer.Stop();
        var startupAllocatedBytes =
            GC.GetAllocatedBytesForCurrentThread() - startupAllocationStart;
        Console.WriteLine(
            $"MainWindow construction: {startupTimer.Elapsed.TotalMilliseconds:F1} ms, " +
            $"{startupAllocatedBytes / 1024.0 / 1024.0:F2} MiB allocated");
        try
        {
            var closeFrame = new System.Windows.Threading.DispatcherFrame();
            window.Closed += (_, _) => closeFrame.Continue = false;
            window.Close();
            System.Windows.Threading.Dispatcher.PushFrame(closeFrame);
        }
        finally
        {
            if (Directory.Exists(startupDirectory))
                Directory.Delete(startupDirectory, recursive: true);
        }

        var vision = new BoardVision();
        foreach (var fileName in new[] { "basic1.png", "basic2.png" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, "mp", fileName);
            BitmapFrame image;
            using (var stream = File.OpenRead(path))
                image = BitmapFrame.Create(
                    stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            image.Freeze();
            Measure(
                $"BoardVision.Read {fileName}",
                () => vision.Read(
                    image, out _, out _, out _, out _, out _, out _, out _),
                warmupCount: 1,
                iterationCount: 5);
            var baseline = XiangqiEngine.StartingPosition();
            var bottomSideIsBlack = fileName == "basic2.png";
            Measure(
                $"BoardVision.Read incremental {fileName}",
                () => vision.Read(
                    image, out _, out _, out _, out _, out _, out _,
                    trustedBaseline: baseline,
                    bottomSideIsBlackOverride: bottomSideIsBlack),
                warmupCount: 1,
                iterationCount: 5);
        }

        var engine = new XiangqiEngine();
        var position = XiangqiEngine.StartingPosition();
        engine.AnalyzeBestMove(position, 1, timeLimitMilliseconds: 30_000, maximumDepth: 2);
        Measure(
            "XiangqiEngine depth 4",
            () => engine.AnalyzeBestMove(
                position, 1, timeLimitMilliseconds: 30_000, maximumDepth: 4),
            warmupCount: 0,
            iterationCount: 3);
        Console.WriteLine(
            $"Process working set: {process.WorkingSet64 / 1024.0 / 1024.0:F1} MiB");
    }

    private static void Measure(
        string name,
        Action action,
        int warmupCount,
        int iterationCount)
    {
        for (var index = 0; index < warmupCount; index++)
            action();

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        for (var index = 0; index < iterationCount; index++)
            action();
        timer.Stop();
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Console.WriteLine(
            $"{name}: {timer.Elapsed.TotalMilliseconds / iterationCount:F1} ms/op, " +
            $"{allocatedBytes / 1024.0 / 1024.0 / iterationCount:F2} MiB/op " +
            $"({iterationCount} measured iterations)");
    }

    private static void ExportGlyphMasks(
        string imagePath,
        string outputDirectory,
        PieceClassificationStrategy classificationStrategy =
            PieceClassificationStrategy.VisualGlyphWithPieceCountConstraints)
    {
        BitmapFrame bitmap;
        using (var stream = File.OpenRead(imagePath))
            bitmap = BitmapFrame.Create(
                stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        bitmap.Freeze();
        var masks = new Dictionary<int, bool[]>();
        var rimRemovedMasks = new Dictionary<int, bool[]>();
        var originalMasks = new Dictionary<int, bool[]>();
        var coreMasks = new Dictionary<int, bool[]>();
        var glyphQuality = new Dictionary<int, (string Variant, string Detail)>();
        var uncertaintyReasons = new Dictionary<int, string>();
        var board = new BoardVision().Read(
            bitmap,
            out var pieces,
            out var gridBounds,
            out var uncertainPieces,
            out var uncertainSquares,
            out var occupiedSquares,
            out var bottomSideIsBlack,
            out var classificationScores,
            out _,
            glyphMaskObserver: (square, mask) => masks[square] = mask,
            glyphMaskCandidatesObserver: (square, rimRemoved, original, core) =>
            {
                rimRemovedMasks[square] = rimRemoved;
                originalMasks[square] = original;
                coreMasks[square] = core;
            },
            classificationStrategy: classificationStrategy,
            glyphQualityObserver: (square, variant, detail) =>
                glyphQuality[square] = (variant, detail),
            uncertaintyReasonObserver: (square, reason) =>
                uncertaintyReasons[square] = reason);
        var missingMasks = Enumerable.Range(0, occupiedSquares.Length)
            .Where(square => occupiedSquares[square] && !masks.ContainsKey(square))
            .ToArray();
        if (missingMasks.Length > 0)
            throw new InvalidOperationException(
                $"Glyph masks were not produced for occupied squares: {string.Join(",", missingMasks)}.");

        Directory.CreateDirectory(outputDirectory);
        var manifest = new StringBuilder("row,column,piece,side,uncertain,file").AppendLine();
        foreach (var (square, mask) in masks.OrderBy(pair => pair.Key))
        {
            if (mask.Length != BoardVision.GlyphTemplateSize * BoardVision.GlyphTemplateSize)
                throw new InvalidOperationException(
                    $"Square {square} produced an invalid glyph mask.");
            var piece = board[square];
            var side = piece == '\0'
                ? "unknown"
                : char.IsUpper(piece) != bottomSideIsBlack ? "red" : "black";
            var type = char.ToUpperInvariant(piece) switch
            {
                'K' => "king",
                'A' => "advisor",
                'E' => "elephant",
                'H' => "horse",
                'R' => "rook",
                'C' => "cannon",
                'P' => "pawn",
                _ => "unknown"
            };
            var fileName = $"row-{square / 9 + 1:D2}-column-{square % 9 + 1:D2}-{side}-{type}.png";
            var pixels = mask.Select(value => value ? (byte)255 : (byte)0).ToArray();
            var size = BoardVision.GlyphTemplateSize;
            var image = BitmapSource.Create(
                size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
            image.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(Path.Combine(outputDirectory, fileName)))
                encoder.Save(stream);
            manifest.Append(square / 9 + 1).Append(',')
                .Append(square % 9 + 1).Append(',')
                .Append(piece == '\0' ? "?" : piece).Append(',')
                .Append(side).Append(',')
                .Append(uncertainSquares.Contains(square)).Append(',')
                .AppendLine(fileName);
        }

        File.WriteAllText(
            Path.Combine(outputDirectory, "manifest.csv"),
            manifest.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var scoreReport = new StringBuilder("row,column,piece,candidates").AppendLine();
        foreach (var (square, scores) in classificationScores.OrderBy(pair => pair.Key))
        {
            var candidates = string.Join(
                ";",
                scores.OrderBy(pair => pair.Value)
                    .Select(pair => $"{pair.Key}:{pair.Value:F3}"));
            scoreReport.Append(square / 9 + 1).Append(',')
                .Append(square % 9 + 1).Append(',')
                .Append(board[square]).Append(',')
                .AppendLine(candidates);
        }
        File.WriteAllText(
            Path.Combine(outputDirectory, "scores.csv"),
            scoreReport.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var qualityReport = new StringBuilder("row,column,selected_variant,quality").AppendLine();
        foreach (var (square, quality) in glyphQuality.OrderBy(pair => pair.Key))
            qualityReport.Append(square / 9 + 1).Append(',')
                .Append(square % 9 + 1).Append(',')
                .Append(quality.Variant).Append(',')
                .AppendLine(quality.Detail);
        File.WriteAllText(
            Path.Combine(outputDirectory, "mask-quality.csv"),
            qualityReport.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        var reasonReport = new StringBuilder("row,column,piece,reason").AppendLine();
        foreach (var (square, reason) in uncertaintyReasons.OrderBy(pair => pair.Key))
            reasonReport.Append(square / 9 + 1).Append(',')
                .Append(square % 9 + 1).Append(',')
                .Append(board[square] == '\0' ? "?" : board[square]).Append(',')
                .AppendLine(reason);
        File.WriteAllText(
            Path.Combine(outputDirectory, "uncertainty-reasons.csv"),
            reasonReport.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        WriteGlyphMaskSet(Path.Combine(outputDirectory, "rim-removed-candidates"), rimRemovedMasks);
        WriteGlyphMaskSet(Path.Combine(outputDirectory, "original-candidates"), originalMasks);
        WriteGlyphMaskSet(Path.Combine(outputDirectory, "core-candidates"), coreMasks);
        Console.WriteLine(
            $"[{classificationStrategy}] exported {masks.Count} 20x20 glyph masks from {pieces} detected pieces; " +
            $"{uncertainPieces} are uncertain at squares {string.Join(",", uncertainSquares)}. Grid: {gridBounds}.");
    }

    private static void CompareVisualStrategies(
        string imagePath, string outputDirectory, string? groundTruthPath)
    {
        var strategies = new[]
        {
            (
                Name: "per-square-visual",
                Directory: Path.Combine(outputDirectory, "per-square-visual"),
                Strategy: PieceClassificationStrategy.VisualGlyphOnly),
            (
                Name: "visual-with-count-constraints",
                Directory: Path.Combine(outputDirectory, "visual-with-count-constraints"),
                Strategy: PieceClassificationStrategy.VisualGlyphWithPieceCountConstraints)
        };
        foreach (var item in strategies)
            ExportGlyphMasks(imagePath, item.Directory, item.Strategy);

        var manifests = strategies.ToDictionary(
            item => item.Name,
            item => ReadGlyphManifest(Path.Combine(item.Directory, "manifest.csv")));
        var comparisonHeader = new StringBuilder("row,column");
        foreach (var item in strategies)
            comparisonHeader.Append(',')
                .Append(item.Name).Append("Piece,")
                .Append(item.Name).Append("Uncertain");
        comparisonHeader.AppendLine();
        var comparison = comparisonHeader;
        var allSquares = manifests.Values
            .SelectMany(manifest => manifest.Keys)
            .Distinct()
            .OrderBy(square => square.Row)
            .ThenBy(square => square.Column);
        foreach (var square in allSquares)
        {
            comparison.Append(square.Row).Append(',').Append(square.Column);
            foreach (var item in strategies)
            {
                manifests[item.Name].TryGetValue(square, out var result);
                comparison.Append(',').Append(result.Piece ?? "?")
                    .Append(',').Append(result.Uncertain ?? "true");
            }
            comparison.AppendLine();
        }

        Directory.CreateDirectory(outputDirectory);
        File.WriteAllText(
            Path.Combine(outputDirectory, "strategy-comparison.csv"),
            comparison.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(outputDirectory, "strategy-description.txt"),
            "纯视觉：每个棋格独立选择字形距离最小的合法候选，不使用全局棋子数量限制。\r\n" +
            "视觉加数量约束：使用视觉字形分数和合法位置筛选，再应用全局棋子数量限制。\r\n" +
            "两种方式共用相同的棋盘检测、颜色/阵营判断和20x20掩码提取。\r\n",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        if (groundTruthPath is not null)
            WriteGlyphAccuracyReports(outputDirectory, strategies, manifests, ReadGlyphGroundTruth(groundTruthPath));
        Console.WriteLine($"Visual strategy comparison saved to {Path.Combine(outputDirectory, "strategy-comparison.csv")}.");
    }

    private static Dictionary<(int Row, int Column), char> ReadGlyphGroundTruth(string path)
    {
        var result = new Dictionary<(int Row, int Column), char>();
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            var fields = line.Split(',');
            if (fields.Length != 3 ||
                !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var row) ||
                !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var column) ||
                row is < 1 or > 10 || column is < 1 or > 9 ||
                fields[2].Length != 1 || fields[2] == "?")
                throw new InvalidDataException($"Invalid glyph ground-truth row: {line}");
            if (!result.TryAdd((row, column), fields[2][0]))
                throw new InvalidDataException($"Duplicate glyph ground-truth square: {row},{column}.");
        }
        if (result.Count == 0)
            throw new InvalidDataException($"Glyph ground truth is empty: {path}");
        return result;
    }

    private static void WriteGlyphAccuracyReports(
        string outputDirectory,
        (string Name, string Directory, PieceClassificationStrategy Strategy)[] strategies,
        IReadOnlyDictionary<string, Dictionary<(int Row, int Column), (string Piece, string Uncertain)>> manifests,
        IReadOnlyDictionary<(int Row, int Column), char> groundTruth)
    {
        var summary = new StringBuilder(
            "Strategy,Detected,Expected,Correct,Wrong,AccuracyPercent,Uncertain,WrongButConfident")
            .AppendLine();
        var details = new StringBuilder(
            "Strategy,Row,Column,Expected,Predicted,Correct,Uncertain")
            .AppendLine();

        foreach (var item in strategies)
        {
            var manifest = manifests[item.Name];
            var detected = 0;
            var correct = 0;
            var uncertain = 0;
            var wrongButConfident = 0;
            foreach (var (square, expectedPiece) in groundTruth.OrderBy(pair => pair.Key.Row)
                         .ThenBy(pair => pair.Key.Column))
            {
                var found = manifest.TryGetValue(square, out var result);
                var predictedPiece = found ? result.Piece : "?";
                var isCorrect = predictedPiece.Length == 1 && predictedPiece[0] == expectedPiece;
                var isUncertain = !found || !bool.TryParse(result.Uncertain, out var parsedUncertain) ||
                                  parsedUncertain;
                if (found) detected++;
                if (isCorrect) correct++;
                if (isUncertain) uncertain++;
                if (!isCorrect && !isUncertain) wrongButConfident++;
                details.Append(item.Name).Append(',')
                    .Append(square.Row).Append(',')
                    .Append(square.Column).Append(',')
                    .Append(expectedPiece).Append(',')
                    .Append(predictedPiece).Append(',')
                    .Append(isCorrect).Append(',')
                    .AppendLine(isUncertain.ToString());
            }

            var wrong = groundTruth.Count - correct;
            var accuracy = 100.0 * correct / groundTruth.Count;
            summary.Append(item.Name).Append(',')
                .Append(detected).Append(',')
                .Append(groundTruth.Count).Append(',')
                .Append(correct).Append(',')
                .Append(wrong).Append(',')
                .Append(accuracy.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                .Append(uncertain).Append(',')
                .AppendLine(wrongButConfident.ToString(CultureInfo.InvariantCulture));
        }

        File.WriteAllText(
            Path.Combine(outputDirectory, "strategy-accuracy-summary.csv"),
            summary.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.WriteAllText(
            Path.Combine(outputDirectory, "strategy-accuracy-details.csv"),
            details.ToString(),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static Dictionary<(int Row, int Column), (string Piece, string Uncertain)> ReadGlyphManifest(
        string manifestPath)
    {
        var result = new Dictionary<(int Row, int Column), (string Piece, string Uncertain)>();
        foreach (var line in File.ReadLines(manifestPath).Skip(1))
        {
            var fields = line.Split(',');
            if (fields.Length != 6 ||
                !int.TryParse(fields[0], out var row) ||
                !int.TryParse(fields[1], out var column))
                throw new InvalidDataException($"Invalid glyph manifest row: {line}");
            result[(row, column)] = (fields[2], fields[4]);
        }
        return result;
    }

    private static void WriteGlyphMaskSet(
        string outputDirectory,
        IReadOnlyDictionary<int, bool[]> masks)
    {
        Directory.CreateDirectory(outputDirectory);
        foreach (var (square, mask) in masks)
        {
            if (mask.Length != BoardVision.GlyphTemplateSize * BoardVision.GlyphTemplateSize)
                throw new InvalidOperationException(
                    $"Square {square} produced an invalid glyph mask.");
            var pixels = mask.Select(value => value ? (byte)255 : (byte)0).ToArray();
            var size = BoardVision.GlyphTemplateSize;
            var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
            image.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(outputDirectory, $"square-{square:D2}.png"));
            encoder.Save(stream);
        }
    }

    private static void TestCircularRimRemoval()
    {
        const double pitch = 60;
        const int imageSize = 64;
        const int center = imageSize / 2;
        const int rimRadius = 17;
        const int pointCenter = 24;
        const double expectedDiscRadius = 0.42;
        var pixels = new byte[imageSize * imageSize * 4];
        var points = new List<(int X, int Y)>();
        for (var y = 0; y < imageSize; y++)
        for (var x = 0; x < imageSize; x++)
        {
            var distance = Math.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
            var isRim = Math.Abs(distance - rimRadius) <= 1.2;
            var isGlyph =
                Math.Abs(x - center) <= 1 && Math.Abs(y - center) <= 12 ||
                Math.Abs(y - center) <= 1 &&
                (Math.Abs(x - center) <= 12 || x >= center && x <= center + 25);
            var angle = Math.Atan2(y - center, x - center);
            var weakRimArc = angle is > -0.2 and < 1.5;
            var value = isGlyph
                ? (byte)40
                : isRim
                    ? weakRimArc ? (byte)228 : (byte)40
                    : (byte)230;
            var offset = (y * imageSize + x) * 4;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = value;
            pixels[offset + 3] = 255;
            if (isRim || isGlyph)
                points.Add((x - center + pointCenter, y - center + pointCenter));
        }

        var originalRimPoints = points.Count(point =>
            Math.Abs(Math.Sqrt(
                (point.X - pointCenter) * (point.X - pointCenter) +
                (point.Y - pointCenter) * (point.Y - pointCenter)) - rimRadius) <= 1.2);
        var localContrastPoints = new List<(int X, int Y)>(points);
        BoardVision.RemoveCircularRimPixels(
            points, pixels, imageSize, imageSize, center, center,
            pointCenter, pointCenter, pitch, expectedDiscRadius);
        var remainingRimPoints = points.Count(point =>
            Math.Abs(Math.Sqrt(
                (point.X - pointCenter) * (point.X - pointCenter) +
                (point.Y - pointCenter) * (point.Y - pointCenter)) - rimRadius) <= 1.2);
        if (originalRimPoints == 0 || remainingRimPoints * 5 > originalRimPoints ||
            !points.Contains((pointCenter, pointCenter - 6)) ||
            !points.Contains((pointCenter, pointCenter + 6)) ||
            !points.Contains((pointCenter + rimRadius, pointCenter)))
            throw new InvalidOperationException(
                $"Circular rim removal must discard most ring pixels while preserving crossing glyph strokes (remaining: {remainingRimPoints}/{originalRimPoints}).");

        BoardVision.RemoveCircularRimPixels(
            localContrastPoints, pixels, imageSize, imageSize, center, center,
            pointCenter, pointCenter, pitch, expectedDiscRadius, useLocalRimContrast: true);
        var localContrastRemainingRimPoints = localContrastPoints.Count(point =>
            Math.Abs(Math.Sqrt(
                (point.X - pointCenter) * (point.X - pointCenter) +
                (point.Y - pointCenter) * (point.Y - pointCenter)) - rimRadius) <= 1.2);
        if (localContrastRemainingRimPoints * 5 > originalRimPoints ||
            !localContrastPoints.Contains((pointCenter, pointCenter - 6)) ||
            !localContrastPoints.Contains((pointCenter, pointCenter + 6)))
            throw new InvalidOperationException(
                $"Local-contrast rim removal must remove the ring and preserve crossing glyph strokes (remaining: {localContrastRemainingRimPoints}/{originalRimPoints}).");

        try
        {
            BoardVision.RemoveCircularRimPixels(
                points, pixels, imageSize, imageSize, center, center,
                pointCenter, pointCenter, 0, expectedDiscRadius);
            throw new InvalidOperationException("Circular rim removal accepted a zero grid pitch.");
        }
        catch (ArgumentOutOfRangeException)
        {
        }
    }

    private static void TestDiscCenterAndRadiusEstimation()
    {
        const int imageSize = 100;
        const int gridX = 50;
        const int gridY = 50;
        const int discRadius = 24;
        const double pitch = 60;
        foreach (var (discX, discY) in new[] { (53, 50), (50, 47) })
        {
            var pixels = new byte[imageSize * imageSize * 4];
            for (var y = 0; y < imageSize; y++)
            for (var x = 0; x < imageSize; x++)
            {
                var distance = Math.Sqrt(
                    (x - discX) * (x - discX) + (y - discY) * (y - discY));
                var value = distance <= discRadius ? (byte)170 : (byte)220;
                if (Math.Abs(distance - discRadius) <= 1.5)
                    value = 20;
                var offset = (y * imageSize + x) * 4;
                pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = value;
                pixels[offset + 3] = 255;
            }

            var rim = BoardVision.FindDiscRim(
                pixels, imageSize, imageSize, gridX, gridY, pitch);
            if (!rim.Found ||
                Math.Abs(rim.CenterOffsetX - (discX - gridX)) > 1.5 ||
                Math.Abs(rim.CenterOffsetY - (discY - gridY)) > 1.5 ||
                rim.Radius < 0.35 || rim.Radius > 0.46)
                throw new InvalidOperationException(
                    $"Disc detection did not recover its shifted center and radius: {rim}.");
        }
    }

    private static void TestCircularRimComponentRemoval()
    {
        const int center = 24;
        const int rimRadius = 17;
        const double pitch = 60;
        var points = new List<(int X, int Y)>();
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
        {
            var distance = Math.Sqrt(
                (x - center) * (x - center) +
                (y - center) * (y - center));
            var isRim = Math.Abs(distance - rimRadius) <= 1.2;
            var isGlyph = Math.Abs(x - center) <= 1 && Math.Abs(y - center) <= 10 ||
                          Math.Abs(y - center) <= 1 && Math.Abs(x - center) <= 10;
            if (isRim || isGlyph)
                points.Add((x, y));
        }

        var originalRimPoints = points.Count(point =>
            Math.Abs(Math.Sqrt(
                (point.X - center) * (point.X - center) +
                (point.Y - center) * (point.Y - center)) - rimRadius) <= 1.2);
        var removedPoints = BoardVision.RemoveCircularRimComponents(
            points, center, center, pitch);
        var remainingRimPoints = points.Count(point =>
            Math.Abs(Math.Sqrt(
                (point.X - center) * (point.X - center) +
                (point.Y - center) * (point.Y - center)) - rimRadius) <= 1.2);
        if (removedPoints == 0 || remainingRimPoints * 5 > originalRimPoints ||
            !points.Contains((center, center - 6)) ||
            !points.Contains((center, center + 6)))
            throw new InvalidOperationException(
                $"Circular component cleanup must remove an isolated rim while retaining the glyph (remaining: {remainingRimPoints}/{originalRimPoints}).");
    }

    private static void TestRimRemovedMatchSelection()
    {
        if (BoardVision.ShouldUseRimRemovedMatch('R', 0.26, 'H', 0.30) ||
            !BoardVision.ShouldUseRimRemovedMatch('R', 0.24, 'H', 0.30) ||
            !BoardVision.ShouldUseRimRemovedMatch('H', 0.20, 'H', 0.24) ||
            BoardVision.ShouldUseRimRemovedMatch('\0', 0.20, 'H', 0.24) ||
            !BoardVision.ShouldUseExpandedGlyphMask(100, 50) ||
            BoardVision.ShouldUseExpandedGlyphMask(100, 49) ||
            BoardVision.ShouldUseExpandedGlyphMask(0, 7) ||
            !BoardVision.ShouldUseExpandedGlyphMask(0, 8) ||
            BoardVision.ShouldUseExpandedGlyphMask(-1, 12))
            throw new InvalidOperationException(
                "A rim-removed glyph may replace classification only when its match is sufficiently better, and expanded masks must retain enough glyph foreground.");
    }

    private static void TestGlyphAssignmentConfidence()
    {
        var redHorseVsCannon = new Dictionary<char, double>
        {
            ['c'] = 0.253,
            ['h'] = 0.307,
            ['k'] = 1.290,
            ['p'] = 1.330,
            ['a'] = 1.345,
            ['e'] = 1.347,
            ['r'] = 0.290
        };
        var redCannonVsElephant = new Dictionary<char, double>
        {
            ['r'] = 0.260,
            ['e'] = 0.297,
            ['h'] = 0.305,
            ['c'] = 0.315,
            ['a'] = 1.292,
            ['p'] = 1.302,
            ['k'] = 1.340
        };
        var clearRedPawn = new Dictionary<char, double>
        {
            ['P'] = 0.100,
            ['R'] = 0.300,
            ['E'] = 0.400,
            ['C'] = 0.450,
            ['H'] = 0.500,
            ['K'] = 1.255,
            ['A'] = 1.258
        };
        if (BoardVision.WasGlyphAssignmentOverridden('c', 20, redHorseVsCannon) ||
            !BoardVision.WasGlyphAssignmentOverridden('e', 26, redCannonVsElephant) ||
            BoardVision.WasGlyphAssignmentOverridden('P', 49, clearRedPawn))
            throw new InvalidOperationException(
                "A piece changed from the best plausible glyph candidate by global count assignment must be marked uncertain.");
    }

    private static void TestImpossibleMaskVariantConfidenceGate()
    {
        var clearPawn = new Dictionary<char, double>
        {
            ['P'] = 0.18,
            ['H'] = 0.29,
            ['C'] = 0.30,
            ['R'] = 0.31
        };
        if (!BoardVision.CanDismissImpossibleMaskVariant(
                54, 'P', 'A', sideOrientationIsReliable: true, clearPawn) ||
            BoardVision.CanDismissImpossibleMaskVariant(
                54, 'P', 'A', sideOrientationIsReliable: false, clearPawn) ||
            BoardVision.CanDismissImpossibleMaskVariant(
                84, 'K', 'A', sideOrientationIsReliable: true,
                new Dictionary<char, double> { ['K'] = 0.10, ['A'] = 0.18 }))
            throw new InvalidOperationException(
                "A mask-only mismatch was not dismissed exclusively when its alternative was illegal and the assigned piece was clear.");

        var closeCandidates = new Dictionary<char, double>
        {
            ['P'] = 0.18,
            ['C'] = 0.24
        };
        var overriddenCandidate = new Dictionary<char, double>
        {
            ['H'] = 0.12,
            ['P'] = 0.18
        };
        if (BoardVision.CanDismissImpossibleMaskVariant(
                54, 'P', 'A', sideOrientationIsReliable: true, closeCandidates) ||
            BoardVision.CanDismissImpossibleMaskVariant(
                54, 'P', 'A', sideOrientationIsReliable: true, overriddenCandidate))
            throw new InvalidOperationException(
                "A close or globally overridden visual assignment was incorrectly treated as certain.");
    }

    private static void TestJointPieceAssignment()
    {
        var facingGenerals = new char[90];
        facingGenerals[85] = 'R';
        facingGenerals[86] = 'R';
        facingGenerals[4] = 'r';
        var facingScores = new Dictionary<int, Dictionary<char, double>>
        {
            [85] = new() { ['K'] = 0.0, ['R'] = 0.1 },
            [86] = new() { ['K'] = 0.2, ['R'] = 0.0 },
            [4] = new() { ['k'] = 0.0 }
        };
        var facingAmbiguities = BoardVision.AssignPieceTypesWithConfidence(
            facingGenerals, facingScores);
        if (facingGenerals[85] != 'R' ||
            facingGenerals[86] != 'K' ||
            !XiangqiEngine.IsValidPosition(facingGenerals) ||
            facingAmbiguities.Count != 0)
            throw new InvalidOperationException(
                "Cold-start assignment did not use the jointly valid king placement to avoid facing generals.");

        var nearTie = new char[90];
        nearTie[85] = 'R';
        nearTie[86] = 'R';
        nearTie[3] = 'r';
        var nearTieScores = new Dictionary<int, Dictionary<char, double>>
        {
            [85] = new() { ['K'] = 0.20, ['R'] = 0.20 },
            [86] = new() { ['K'] = 0.21, ['R'] = 0.19 },
            [3] = new() { ['k'] = 0.0 }
        };
        var ambiguousSquares = BoardVision.AssignPieceTypesWithConfidence(
            nearTie, nearTieScores);
        if (nearTie[85] != 'K' || nearTie[86] != 'R' ||
            !ambiguousSquares.SetEquals(new[] { 85, 86 }))
            throw new InvalidOperationException(
                "A near-tied legal global piece assignment was not surfaced for confirmation.");

        var saturatedHorseCount = new char[90];
        saturatedHorseCount[85] = 'K';
        saturatedHorseCount[40] = 'H';
        saturatedHorseCount[58] = 'H';
        saturatedHorseCount[54] = 'P';
        saturatedHorseCount[4] = 'k';
        var saturatedHorseScores = new Dictionary<int, Dictionary<char, double>>
        {
            [85] = new() { ['K'] = 0.0 },
            [40] = new() { ['H'] = 0.0 },
            [58] = new() { ['H'] = 0.0 },
            [54] = new() { ['P'] = 0.2, ['H'] = 0.0 },
            [4] = new() { ['k'] = 0.0 }
        };
        var saturatedHorseAmbiguities = BoardVision.AssignPieceTypesWithConfidence(
            saturatedHorseCount, saturatedHorseScores);
        if (saturatedHorseCount[54] != 'P' ||
            !XiangqiEngine.IsValidPosition(saturatedHorseCount) ||
            saturatedHorseAmbiguities.Contains(54))
            throw new InvalidOperationException(
                "Cold-start assignment did not use the saturated horse count to select a pawn.");

        var partialBoard = new char[90];
        partialBoard[4] = 'k';
        partialBoard[26] = 'r';
        partialBoard[42] = 'r';
        partialBoard[60] = 'r';
        partialBoard[54] = 'P';
        var partialScores = new Dictionary<int, Dictionary<char, double>>
        {
            [4] = new() { ['k'] = 0.0 },
            [26] = new() { ['r'] = 0.18, ['h'] = 0.26 },
            [42] = new() { ['r'] = 0.18, ['h'] = 0.20 },
            [60] = new() { ['r'] = 0.12, ['h'] = 0.21 },
            [54] = new() { ['P'] = 0.10 }
        };
        _ = BoardVision.AssignPieceTypesWithConfidence(partialBoard, partialScores);
        if (partialBoard[42] != 'h' ||
            partialBoard.Count(piece => piece == 'r') != 2 ||
            partialBoard[54] != 'P')
            throw new InvalidOperationException(
                "A missing opposing king disabled piece-count constraints for the side still in view.");
    }

    private static void TestGlyphCoreTrim()
    {
        const int center = 24;
        var points = new List<(int X, int Y)>
        {
            (center, center),
            (center, center - 15),
            (center, center + 15),
            (center, center + 17),
            (center + 17, center)
        };
        BoardVision.TrimToGlyphCore(points, center, center, 60);
        if (points.Count != 3 ||
            !points.Contains((center, center - 15)) ||
            !points.Contains((center, center + 15)))
            throw new InvalidOperationException(
                "The glyph core crop must retain central strokes and remove the outer disc rim.");

        try
        {
            BoardVision.TrimToGlyphCore(points, center, center, 0);
            throw new InvalidOperationException("The glyph core crop accepted a zero grid pitch.");
        }
        catch (ArgumentOutOfRangeException)
        {
        }
    }

    private static void TestForegroundNoiseRemoval()
    {
        var points = new List<(int X, int Y)>();
        for (var y = 0; y < 3; y++)
        for (var x = 0; x < 3; x++)
            points.Add((x, y));
        points.Add((20, 20));
        points.Add((21, 20));
        points.Add((40, 40));

        var removed = BoardVision.RemoveIsolatedForegroundPixels(points);
        if (removed != 1 || points.Count != 11 ||
            points.Contains((40, 40)) ||
            !points.Contains((20, 20)) || !points.Contains((21, 20)))
            throw new InvalidOperationException(
                "Foreground cleanup must remove isolated single-pixel noise without discarding short strokes.");

        var sparseGlyph = Enumerable.Range(0, 8)
            .Select(index => (X: index * 3, Y: 0))
            .ToList();
        if (BoardVision.RemoveIsolatedForegroundPixels(sparseGlyph) != 0 ||
            sparseGlyph.Count != 8)
            throw new InvalidOperationException(
                "Foreground cleanup must preserve sparse masks when removing noise would leave too little glyph evidence.");
    }

    private static void TestGlyphNormalization()
    {
        var points = new List<(int X, int Y)>();
        for (var y = 0; y < 10; y++)
        for (var x = 0; x < 20; x++)
            points.Add((x, y));

        var mask = BoardVision.NormalizeGlyphPoints(points);
        var foreground = Enumerable.Range(0, mask.Length)
            .Where(index => mask[index])
            .Select(index => (X: index % BoardVision.GlyphTemplateSize,
                Y: index / BoardVision.GlyphTemplateSize))
            .ToArray();
        var width = foreground.Max(point => point.X) - foreground.Min(point => point.X) + 1;
        var height = foreground.Max(point => point.Y) - foreground.Min(point => point.Y) + 1;
        if (mask.Length != BoardVision.GlyphTemplateSize * BoardVision.GlyphTemplateSize ||
            Math.Abs(width / (double)height - 2.0) > 0.12 ||
            Math.Abs((foreground.Min(point => point.X) + foreground.Max(point => point.X)) / 2.0 -
                     (BoardVision.GlyphTemplateSize - 1) / 2.0) > 0.5 ||
            Math.Abs((foreground.Min(point => point.Y) + foreground.Max(point => point.Y)) / 2.0 -
                     (BoardVision.GlyphTemplateSize - 1) / 2.0) > 0.5)
            throw new InvalidOperationException(
                "Glyph normalization must center a tight crop within pixel rounding and preserve its aspect ratio.");
    }

    private static void TestGlyphAliasEquivalence()
    {
        if (!BoardVision.GlyphsRepresentSamePiece('车', '車', isRed: true) ||
            !BoardVision.GlyphsRepresentSamePiece('馬', '马', isRed: false) ||
            !BoardVision.GlyphsRepresentSamePiece('炮', '砲', isRed: false) ||
            BoardVision.GlyphsRepresentSamePiece('車', '炮', isRed: true) ||
            BoardVision.GlyphsRepresentSamePiece('砲', '炮', isRed: true))
            throw new InvalidOperationException(
                "Glyph variants should be compared by side-specific piece identity.");
    }

    private static void TestRimRemovalBeforeGlyphNormalization()
    {
        const int size = 60;
        const int center = 30;
        const double radius = 12.5;
        const double pitch = 60;
        const double expectedDiscRadius = 0.42;
        foreach (var partialArc in new[] { false, true })
        {
            var points = new List<(int X, int Y)>();
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var dx = x - center;
                var dy = y - center;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                var angle = Math.Atan2(dy, dx);
                var isRim = Math.Abs(distance - radius) <= 0.75 &&
                    (!partialArc || angle is >= -0.2 and <= 3.5);
                var isGlyph =
                    Math.Abs(dx) <= 0.75 && y is >= 22 and <= 38 ||
                    Math.Abs(dy) <= 0.75 && x is >= 22 and <= 38;
                if (isRim || isGlyph)
                    points.Add((x, y));
            }

            var originalRimPixels = CountNormalizedRimPixels(points, center, center, radius);
            var removed = BoardVision.RemoveCircularRimPointsForNormalization(
                points, center, center, pitch, expectedDiscRadius);
            var remainingRimPixels = CountNormalizedRimPixels(points, center, center, radius);
            var normalized = BoardVision.NormalizeGlyphPoints(points);
            var maskSize = BoardVision.GlyphTemplateSize;
            var reachesRightEdge = Enumerable.Range(maskSize - 4, 4)
                .Any(x => Enumerable.Range(maskSize / 2 - 2, 4).Any(y => normalized[y * maskSize + x]));
            var reachesBottomEdge = Enumerable.Range(maskSize - 4, 4)
                .Any(y => Enumerable.Range(maskSize / 2 - 2, 4).Any(x => normalized[y * maskSize + x]));
            if (removed == 0 || originalRimPixels == 0 ||
                remainingRimPixels * 4 > originalRimPixels ||
                !reachesRightEdge || !reachesBottomEdge)
                throw new InvalidOperationException(
                    $"Rim arcs must be removed before normalization so the glyph core is not compressed (partial: {partialArc}, remaining: {remainingRimPixels}/{originalRimPixels}, removed: {removed}, reaches edges: {reachesRightEdge}/{reachesBottomEdge}).");
        }

        var straightStroke = Enumerable.Range(3, 54)
            .Select(x => (X: x, Y: center))
            .ToList();
        if (BoardVision.RemoveCircularRimPointsForNormalization(
                straightStroke, center, center, pitch, expectedDiscRadius) != 0 ||
            straightStroke.Count != 54)
            throw new InvalidOperationException(
                "A straight glyph stroke must not be mistaken for a circular rim.");

        var crossingGlyph = new List<(int X, int Y)>();
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var dx = x - center;
            var dy = y - center;
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (Math.Abs(distance - radius) <= 0.75 ||
                Math.Abs(dx) <= 0.75 && Math.Abs(dy) <= 17 ||
                Math.Abs(dy) <= 0.75 && Math.Abs(dx) <= 17)
                crossingGlyph.Add((x, y));
        }
        var crossingOriginalRim = CountNormalizedRimPixels(
            crossingGlyph, center, center, radius);
        BoardVision.RemoveCircularRimPointsForNormalization(
            crossingGlyph, center, center, pitch, expectedDiscRadius);
        var crossingRemainingRim = CountNormalizedRimPixels(
            crossingGlyph, center, center, radius);
        if (crossingRemainingRim * 4 > crossingOriginalRim ||
            !crossingGlyph.Contains((center - 17, center)) ||
            !crossingGlyph.Contains((center + 17, center)) ||
            !crossingGlyph.Contains((center, center - 17)) ||
            !crossingGlyph.Contains((center, center + 17)))
            throw new InvalidOperationException(
                "Pre-normalization rim removal must preserve glyph strokes that genuinely cross the ring.");
    }

    private static int CountNormalizedRimPixels(
        List<(int X, int Y)> points, double centerX, double centerY, double radius)
    {
        return points.Count(point =>
        {
            var dx = point.X - centerX;
            var dy = point.Y - centerY;
            return Math.Abs(Math.Sqrt(dx * dx + dy * dy) - radius) <= 1.25;
        });
    }

    private static void TestGlyphMaskCompletenessAssessment()
    {
        const double pitch = 60;
        const double discRadius = 0.42;
        const double expandedCropRadius = 24;
        const int center = 24;
        var cleanGlyph = new List<(int X, int Y)>();
        for (var offset = -8; offset <= 8; offset++)
        {
            cleanGlyph.Add((center + offset, center));
            cleanGlyph.Add((center, center + offset));
        }
        var cleanQuality = BoardVision.AssessGlyphMaskQuality(
            cleanGlyph, expandedCropRadius, discRadius, pitch);
        if (cleanQuality.MayBeClipped || cleanQuality.HasCircularRimResidual)
            throw new InvalidOperationException(
                "A centered glyph must pass completeness checks without a crop-edge or circular-rim warning.");

        var edgeGlyph = new List<(int X, int Y)>
        {
            (18 + 16, 18), (18 + 15, 18 + 5),
            (18, 18 - 16), (18 - 15, 18 - 5)
        };
        var edgeQuality = BoardVision.AssessGlyphMaskQuality(
            edgeGlyph, 18, discRadius, pitch);
        if (!edgeQuality.MayBeClipped)
            throw new InvalidOperationException(
                "Glyph strokes touching the crop edge in multiple sectors must be reported as potentially clipped.");

        var circularRim = Enumerable.Range(0, 128)
            .Select(angle =>
            {
                var radians = angle * Math.PI * 2 / 128;
                return (
                    X: center + (int)Math.Round(Math.Cos(radians) * discRadius * pitch * 0.60),
                    Y: center + (int)Math.Round(Math.Sin(radians) * discRadius * pitch * 0.60));
            })
            .ToList();
        var rimQuality = BoardVision.AssessGlyphMaskQuality(
            circularRim, expandedCropRadius, discRadius, pitch);
        if (!rimQuality.HasCircularRimResidual)
            throw new InvalidOperationException(
                "A circular component remaining in the mask must be reported as rim contamination.");

        var expandedStroke = new List<(int X, int Y)>
        {
            (center + 19, center), (center, center - 19),
            (center - 19, center), (center, center + 19)
        };
        var expansion = BoardVision.MeasureGlyphExpansionEvidence(
            expandedStroke, 18, expandedCropRadius, discRadius, pitch);
        if (!BoardVision.ShouldExpandGlyphForCompleteness(
                expansion.PixelCount, expansion.SectorCount, pitch) ||
            BoardVision.ShouldExpandGlyphForCompleteness(3, 2, pitch))
            throw new InvalidOperationException(
                "Crop expansion must be driven by multi-sector, non-rim outer-stroke evidence.");

        var smallerDiscCrop = BoardVision.GetExpandedGlyphCropRadius(100, 0.36);
        var largerDiscCrop = BoardVision.GetExpandedGlyphCropRadius(100, 0.45);
        if (largerDiscCrop <= smallerDiscCrop || largerDiscCrop > 46)
            throw new InvalidOperationException(
                "The expanded crop must adapt to the measured disc size while staying inside a safe boundary.");
    }

    private static void TestLicenseLeaseVerifier()
    {
        const string deviceId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var now = DateTimeOffset.UtcNow;
        var payload = new LicenseLeasePayload(
            1,
            "license-test",
            deviceId,
            1,
            now.ToUnixTimeMilliseconds(),
            now.AddDays(3).ToUnixTimeMilliseconds());
        var serializedPayload = JsonSerializer.SerializeToUtf8Bytes(
            payload,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var signature = signer.SignData(
            serializedPayload,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var compactLease = $"{ToBase64Url(serializedPayload)}.{ToBase64Url(signature)}";

        var verified = LicenseLeaseVerifier.Verify(
            compactLease,
            deviceId,
            publicKey,
            now,
            allowExpired: false);
        if (verified.LicenseId != "license-test")
            throw new InvalidOperationException("A valid signed device lease was rejected.");

        var wrongDeviceRejected = false;
        try
        {
            LicenseLeaseVerifier.Verify(
                compactLease,
                new string('f', 64),
                publicKey,
                now,
                allowExpired: false);
        }
        catch (LicenseProofException)
        {
            wrongDeviceRejected = true;
        }
        if (!wrongDeviceRejected)
            throw new InvalidOperationException("A lease signed for another device was accepted.");

        var emptyLeaseRejected = false;
        try
        {
            LicenseLeaseVerifier.Verify(
                string.Empty,
                deviceId,
                publicKey,
                now,
                allowExpired: false);
        }
        catch (LicenseProofException)
        {
            emptyLeaseRejected = true;
        }
        if (!emptyLeaseRejected)
            throw new InvalidOperationException("An empty server lease was accepted.");

        var expiredPayload = payload with
        {
            IssuedAt = now.AddDays(-4).ToUnixTimeMilliseconds(),
            ExpiresAt = now.AddDays(-1).ToUnixTimeMilliseconds()
        };
        var expiredBytes = JsonSerializer.SerializeToUtf8Bytes(
            expiredPayload,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var expiredSignature = signer.SignData(
            expiredBytes,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var expiredLease = $"{ToBase64Url(expiredBytes)}.{ToBase64Url(expiredSignature)}";
        var expiredLeaseRejected = false;
        try
        {
            LicenseLeaseVerifier.Verify(
                expiredLease,
                deviceId,
                publicKey,
                now,
                allowExpired: false);
        }
        catch (LicenseProofException)
        {
            expiredLeaseRejected = true;
        }
        if (!expiredLeaseRejected)
            throw new InvalidOperationException("An expired online device lease was accepted.");

        _ = LicenseLeaseVerifier.Verify(
            expiredLease,
            deviceId,
            publicKey,
            now,
            allowExpired: true);
    }

    private static void TestValidStartupLeaseDoesNotWaitForNetwork()
    {
        const string deviceId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string deviceToken = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFG";
        var statePath = Path.Combine(
            TestTemporaryDirectoryRoot,
            $"license-startup-{Guid.NewGuid():N}.json");
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var now = DateTimeOffset.UtcNow;
        var payload = new LicenseLeasePayload(
            1,
            "license-startup-test",
            deviceId,
            1,
            now.ToUnixTimeMilliseconds(),
            now.AddDays(3).ToUnixTimeMilliseconds());
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(
            payload,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var signature = signer.SignData(
            payloadBytes,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var lease = $"{ToBase64Url(payloadBytes)}.{ToBase64Url(signature)}";
        var requestHandler = new CountingRequestHandler();
        var stateStore = new LicenseStateStore(statePath);
        stateStore.Save(deviceToken, lease);

        try
        {
            using var service = new LicenseService(
                requestHandler,
                deviceId,
                stateStore,
                publicKey);
            var result = service.CheckAtStartupAsync().GetAwaiter().GetResult();

            if (!result.IsLicensed || requestHandler.RequestCount != 0)
                throw new InvalidOperationException(
                    "A valid local startup lease must open without waiting for a network request.");
        }
        finally
        {
            if (File.Exists(statePath))
                File.Delete(statePath);
        }
    }

    private static string ToBase64Url(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static void InitializeTestDataDirectories()
    {
        Directory.CreateDirectory(TestTemporaryDirectoryRoot);
        var result = AppDataStorage.CleanupExpiredFiles(
            TestTemporaryDirectoryRoot,
            DateTime.UtcNow,
            TimeSpan.FromDays(2));
        if (result.Failures.Count > 0)
            throw new IOException(
                $"Unable to clean expired test data under {TestTemporaryDirectoryRoot}: {string.Join("; ", result.Failures)}");
    }

    private static void TestPerMonitorDpiMode()
    {
        RuntimeHelpers.RunClassConstructor(typeof(App).TypeHandle);
        if (!AreDpiAwarenessContextsEqual(
                GetThreadDpiAwarenessContext(), new IntPtr(-4)))
            throw new InvalidOperationException("The application did not enable per-monitor v2 DPI awareness.");
    }

    private static void TestClientAreaCoordinates()
    {
        var clientBounds = new Rect(117, 143, 1280, 900);
        var selectedArea = new Rect(317, 293, 640, 450);
        var relative = ScreenTools.ToRelativeArea(selectedArea, clientBounds);
        var restored = ScreenTools.ToScreenArea(relative, clientBounds);
        if (Math.Abs(restored.Left - selectedArea.Left) > 0.001 ||
            Math.Abs(restored.Top - selectedArea.Top) > 0.001 ||
            Math.Abs(restored.Width - selectedArea.Width) > 0.001 ||
            Math.Abs(restored.Height - selectedArea.Height) > 0.001)
            throw new InvalidOperationException("Client-relative selection did not map back to physical screen coordinates.");

        var captureRegion = ScreenTools.GetClientCaptureRectangle(1280, 900, relative);
        if (captureRegion != new System.Drawing.Rectangle(200, 150, 640, 450) ||
            ScreenTools.GetClientCaptureRectangle(1280, 900, null) !=
            new System.Drawing.Rectangle(0, 0, 1280, 900) ||
            ScreenTools.GetClientCaptureRectangle(
                1280, 900, new Rect(0.9, 0.9, 0.5, 0.5)) !=
            new System.Drawing.Rectangle(1152, 810, 128, 90))
            throw new InvalidOperationException(
                "Visible game capture did not restrict pixels to the calibrated client region.");

        var samples = ScreenTools.GetObscurationSamplePoints(selectedArea);
        if (samples.Length != 49 ||
            samples.Any(point => !selectedArea.Contains(point)) ||
            !samples.Contains(new Point(
                selectedArea.Left + selectedArea.Width / 2,
                selectedArea.Top + selectedArea.Height / 2)))
            throw new InvalidOperationException(
                "Obscuration detection did not sample across the selected board region.");
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDpiAwarenessContext();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);

    private static void TestEngine()
    {
        var board = XiangqiEngine.StartingPosition();
        if (!XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("The standard starting position was rejected as invalid.");
        if (XiangqiEngine.GetPositionValidationError(board) is not null)
            throw new InvalidOperationException("A valid starting position produced a validation error.");
        var facingKings = (char[])board.Clone();
        facingKings[31] = '\0';
        facingKings[58] = '\0';
        if (XiangqiEngine.GetPositionValidationError(facingKings, out var facingKingSquares) !=
                "红帅与黑将同列且中间无棋子（将帅照面）。" ||
            !facingKingSquares.SetEquals(new[] { 4, 85 }))
            throw new InvalidOperationException("The validator did not identify facing kings precisely.");
        var missingKingAndInvalidAdvisor = MinimalPosition();
        missingKingAndInvalidAdvisor[86] = '\0';
        missingKingAndInvalidAdvisor[0] = 'A';
        if (XiangqiEngine.GetPositionValidationError(
                missingKingAndInvalidAdvisor, out var prematurePieceErrors) != "缺少红帅。" ||
            prematurePieceErrors.Count != 0)
            throw new InvalidOperationException(
                "Piece legality was evaluated before confirming that both kings exist.");
        var misplacedKingAndInvalidAdvisor = MinimalPosition();
        misplacedKingAndInvalidAdvisor[86] = '\0';
        misplacedKingAndInvalidAdvisor[0] = 'K';
        misplacedKingAndInvalidAdvisor[1] = 'A';
        if (XiangqiEngine.GetPositionValidationError(
                misplacedKingAndInvalidAdvisor, out var misplacedKingSquares) is not
                "红帅位于九宫外（第 a9 格）。" ||
            !misplacedKingSquares.SetEquals(new[] { 0 }))
            throw new InvalidOperationException(
                "Piece legality was evaluated before confirming that each king is in its palace.");
        var advisorOutsideItsReachablePoints = MinimalPosition();
        advisorOutsideItsReachablePoints[75] = 'A';
        if (XiangqiEngine.GetPositionValidationError(
                advisorOutsideItsReachablePoints, out var invalidAdvisorSquares) is null ||
            !invalidAdvisorSquares.Contains(75))
            throw new InvalidOperationException("An advisor outside its five reachable palace points was accepted.");
        var elephantOutsideItsReachablePoints = MinimalPosition();
        elephantOutsideItsReachablePoints[66] = 'E';
        if (XiangqiEngine.GetPositionValidationError(
                elephantOutsideItsReachablePoints, out var invalidElephantSquares) is null ||
            !invalidElephantSquares.Contains(66))
            throw new InvalidOperationException("An elephant outside its seven reachable points was accepted.");
        var reachableAdvisorAndElephantPoints = MinimalPosition();
        reachableAdvisorAndElephantPoints[76] = 'A';
        reachableAdvisorAndElephantPoints[67] = 'E';
        reachableAdvisorAndElephantPoints[13] = 'a';
        reachableAdvisorAndElephantPoints[22] = 'e';
        if (!XiangqiEngine.IsValidPosition(reachableAdvisorAndElephantPoints))
            throw new InvalidOperationException("Reachable advisor or elephant points were rejected.");
        foreach (var (piece, expectedSquares) in new[] { ('A', 5), ('a', 5), ('E', 7), ('e', 7) })
            if (Enumerable.Range(0, 90)
                    .Count(square => XiangqiPieceRules.IsValidSquare(piece, square)) != expectedSquares)
                throw new InvalidOperationException(
                    $"The {piece} placement rule did not expose exactly {expectedSquares} reachable points.");
        var missingRedKing = new char[90];
        missingRedKing[3] = 'k';
        missingRedKing[20] = 'H';
        missingRedKing[21] = 'H';
        missingRedKing[40] = 'H';
        var ambiguousHorseScores = new Dictionary<int, Dictionary<char, double>>
        {
            [20] = new() { ['H'] = 0.0, ['C'] = 0.9 },
            [21] = new() { ['H'] = 0.0, ['C'] = 0.9 },
            [40] = new() { ['H'] = 0.0, ['C'] = 0.1 }
        };
        BoardVision.AssignPieceTypes(missingRedKing, ambiguousHorseScores);
        if (missingRedKing[40] != 'H')
            throw new InvalidOperationException(
                "Piece-count constraints changed a horse identity before both legal kings were found.");

        var visualHorseAtKingSquare = MinimalPosition();
        visualHorseAtKingSquare[86] = 'H';
        visualHorseAtKingSquare[40] = 'H';
        var kingCandidateScores = new Dictionary<int, Dictionary<char, double>>
        {
            [3] = new() { ['k'] = 0.0 },
            [40] = new() { ['H'] = 0.0 },
            [86] = new() { ['H'] = 0.0, ['K'] = 0.3 }
        };
        BoardVision.AssignPieceTypes(visualHorseAtKingSquare, kingCandidateScores);
        if (visualHorseAtKingSquare[86] != 'K')
            throw new InvalidOperationException(
                "A palace king candidate was not reserved before assigning other piece identities.");

        var misplacedElephantCandidate = MinimalPosition();
        misplacedElephantCandidate[72] = 'E';
        BoardVision.AssignPieceTypes(
            misplacedElephantCandidate,
            new Dictionary<int, Dictionary<char, double>>
            {
                [3] = new() { ['k'] = 0.0 },
                [72] = new() { ['E'] = 0.0, ['H'] = 0.1 },
                [86] = new() { ['K'] = 0.0 }
            });
        if (misplacedElephantCandidate[72] != 'H')
            throw new InvalidOperationException(
                "A piece type that cannot legally occupy its square was assigned by the global matcher.");
        if (!MainWindow.CanAutoConfirmInitialBoard(
                board, Array.Empty<int>(), isExactStandardOpening: true) ||
            MainWindow.CanAutoConfirmInitialBoard(
                board, new[] { 4 }, isExactStandardOpening: true) ||
            MainWindow.CanAutoConfirmInitialBoard(
                board, Array.Empty<int>(), isExactStandardOpening: false) ||
            MainWindow.CanAutoConfirmInitialBoard(
                new char[90], Array.Empty<int>(), isExactStandardOpening: true))
            throw new InvalidOperationException(
                "A cold-start board was auto-confirmed without an exact, unambiguous standard opening.");
        var midgameAtColdStart = ApplyMove(board, new ChessMove(82, 65));
        if (MainWindow.CanAutoConfirmInitialBoard(
                midgameAtColdStart, Array.Empty<int>(), isExactStandardOpening: false))
            throw new InvalidOperationException(
                "A legal-looking midgame was auto-confirmed without a trusted continuity baseline.");
        var exactOpeningOccupancy = board.Select(piece => piece != '\0').ToArray();
        if (!MainWindow.MatchesExactStartingOccupancy(exactOpeningOccupancy))
            throw new InvalidOperationException("The exact opening detector rejected the full starting layout.");
        var singleMissingOpeningPiece = (bool[])exactOpeningOccupancy.Clone();
        singleMissingOpeningPiece[0] = false;
        if (!OpeningPositionDetector.TryFindSingleMissingOpeningPiece(
                singleMissingOpeningPiece, out var expectedMissingSquare) ||
            expectedMissingSquare != 0)
            throw new InvalidOperationException(
                "The single missing opening piece was not identified at its expected square.");
        var partialOpeningBoard = (char[])board.Clone();
        partialOpeningBoard[expectedMissingSquare] = '\0';
        if (!OpeningPositionDetector.TryFindSingleMissingOpeningPiece(
                singleMissingOpeningPiece, out var confirmedMissingSquare) ||
            confirmedMissingSquare != expectedMissingSquare ||
            !MainWindow.TryInferSingleMissingOpeningPiece(
                partialOpeningBoard,
                singleMissingOpeningPiece,
                new[] { expectedMissingSquare },
                out var inferredMissingSquare) ||
            inferredMissingSquare != expectedMissingSquare)
            throw new InvalidOperationException(
                "A single, non-king opening piece was not safely inferred from the stable opening layout.");
        var missingOpeningKing = (bool[])exactOpeningOccupancy.Clone();
        missingOpeningKing[4] = false;
        var multipleMissingOpeningPieces = (bool[])singleMissingOpeningPiece.Clone();
        multipleMissingOpeningPieces[1] = false;
        if (OpeningPositionDetector.TryFindSingleMissingOpeningPiece(
                missingOpeningKing, out _) ||
            OpeningPositionDetector.TryFindSingleMissingOpeningPiece(
                multipleMissingOpeningPieces, out _) ||
            MainWindow.TryInferSingleMissingOpeningPiece(
                new char[90], singleMissingOpeningPiece,
                new[] { expectedMissingSquare, 1 }, out _))
            throw new InvalidOperationException(
                "Opening inference accepted a missing king, multiple missing pieces, or ambiguous recognition.");
        var repairedOpeningBoard = (char[])board.Clone();
        var repairedOpeningOccupancy = (bool[])singleMissingOpeningPiece.Clone();
        repairedOpeningOccupancy[expectedMissingSquare] = true;
        repairedOpeningBoard[expectedMissingSquare] = board[expectedMissingSquare];
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                board, repairedOpeningBoard, repairedOpeningOccupancy,
                out var unchangedTrackedOpening, out var inferredOpeningSide, out _,
                expectedFirstSide: 1, trustPreviousPosition: true) ||
            inferredOpeningSide != 0 ||
            !unchangedTrackedOpening.SequenceEqual(board))
            throw new InvalidOperationException(
                "The inferred opening piece did not remain stable across a visually missed frame.");
        var moveWhileOpeningPieceIsMissed = XiangqiEngine.LegalMoves(board, 1)
            .First(move => move.From != expectedMissingSquare);
        var movedOpeningBoard = ApplyMove(board, moveWhileOpeningPieceIsMissed);
        movedOpeningBoard[expectedMissingSquare] = '\0';
        var movedOpeningOccupancy = movedOpeningBoard.Select(piece => piece != '\0').ToArray();
        movedOpeningOccupancy[expectedMissingSquare] = true;
        movedOpeningBoard[expectedMissingSquare] = board[expectedMissingSquare];
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                board, movedOpeningBoard, movedOpeningOccupancy,
                out var movedTrackedOpening, out var trackedOpeningSide, out var movedTracked,
                expectedFirstSide: 1, trustPreviousPosition: true) ||
            trackedOpeningSide != 1 || movedTracked != moveWhileOpeningPieceIsMissed ||
            !movedTrackedOpening.SequenceEqual(ApplyMove(board, moveWhileOpeningPieceIsMissed)))
            throw new InvalidOperationException(
                "A later legal move was not tracked while the inferred opening piece remained unobserved.");
        exactOpeningOccupancy[0] = false;
        if (MainWindow.MatchesExactStartingOccupancy(exactOpeningOccupancy))
            throw new InvalidOperationException("The exact opening detector accepted an incomplete starting layout.");
        var partialOpeningOccupancy = board.Select(piece => piece != '\0').ToArray();
        var missedOpeningSquares = new[] { 0, 1, 2, 6, 7, 8 };
        foreach (var square in missedOpeningSquares)
            partialOpeningOccupancy[square] = false;
        if (!MainWindow.MatchesStartingOccupancy(partialOpeningOccupancy))
            throw new InvalidOperationException("The opening matcher failed to recover several missed piece occupancies.");
        partialOpeningOccupancy[3] = false;
        if (MainWindow.MatchesStartingOccupancy(partialOpeningOccupancy))
            throw new InvalidOperationException("The opening matcher accepted more than six missing pieces.");
        partialOpeningOccupancy[3] = true;
        partialOpeningOccupancy[40] = true;
        if (MainWindow.MatchesStartingOccupancy(partialOpeningOccupancy))
            throw new InvalidOperationException("The opening matcher accepted an occupied non-opening square.");
        var noisyOpeningOccupancy = board.Select(piece => piece != '\0').ToArray();
        noisyOpeningOccupancy[40] = true;
        noisyOpeningOccupancy[49] = true;
        if (!OpeningPositionDetector.MatchesOpeningOccupancy(noisyOpeningOccupancy))
            throw new InvalidOperationException(
                "The opening detector did not tolerate a small number of spurious occupancy detections.");
        noisyOpeningOccupancy[50] = true;
        if (OpeningPositionDetector.MatchesOpeningOccupancy(noisyOpeningOccupancy))
            throw new InvalidOperationException(
                "The opening detector tolerated too many spurious occupancy detections.");
        var afterOpeningMove = ApplyMove(board, XiangqiEngine.LegalMoves(board, 1)[0]);
        var afterOpeningMoveOccupancy =
            afterOpeningMove.Select(piece => piece != '\0').ToArray();
        if (OpeningPositionDetector.MatchesOpeningOccupancy(afterOpeningMoveOccupancy) ||
            !OpeningPositionDetector.IsPotentialOpeningLineOccupancy(afterOpeningMoveOccupancy))
            throw new InvalidOperationException(
                "A legal first move was not recognized as a possible opening-line occupancy.");
        var manyUncertainSquares = new HashSet<int> { 0, 1, 2, 3, 4, 5 };
        var manyUncertainObservation = (char[])board.Clone();
        manyUncertainObservation[0] = 'h';
        manyUncertainObservation[1] = 'r';
        if (!MainWindow.MatchesReliableSquares(board, manyUncertainObservation, manyUncertainSquares))
            throw new InvalidOperationException("The trusted baseline failed to fill multiple uncertain piece identities.");
        var moves = XiangqiEngine.LegalMoves(board, 1);
        if (moves.Count != 44)
            throw new InvalidOperationException($"Expected 44 legal opening moves, found {moves.Count}.");

        var recommendation = new XiangqiEngine().FindBestMove(board, 1);
        if (recommendation is null || !moves.Contains(recommendation.Value))
            throw new InvalidOperationException("The engine did not return a legal opening move.");
        var restrictedRecommendation = new XiangqiEngine().AnalyzeBestMove(
            (char[])board.Clone(), 1, timeLimitMilliseconds: 200,
            excludedRootMoves: moves.Skip(1).ToHashSet());
        if (restrictedRecommendation.BestMove != moves[0])
            throw new InvalidOperationException(
                "The built-in engine did not honor root moves excluded for repetition avoidance.");

        var tacticalPosition = MinimalPosition();
        tacticalPosition[40] = 'R';
        tacticalPosition[31] = 'h';
        tacticalPosition[49] = 'p';
        var singleCapturePosition = MinimalPosition();
        singleCapturePosition[40] = 'R';
        singleCapturePosition[31] = 'h';
        var singleCaptureCandidates = XiangqiEngine.LegalMoves(singleCapturePosition, 1)
            .Count(move => move.From == 40 && singleCapturePosition[move.To] != '\0');
        if (singleCaptureCandidates != 1)
            throw new InvalidOperationException("The single-capture regression must have exactly one occupied legal target.");
        var liftedCapturePosition = (char[])singleCapturePosition.Clone();
        liftedCapturePosition[40] = '\0';
        var liftedCaptureOccupancy = liftedCapturePosition
            .Select(piece => piece != '\0')
            .ToArray();
        var staleCaptureScores = new Dictionary<int, Dictionary<char, double>>
        {
            [31] = new() { ['h'] = 0.05, ['R'] = 0.30 }
        };
        if (XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                singleCapturePosition, liftedCapturePosition,
                liftedCaptureOccupancy, staleCaptureScores))
            throw new InvalidOperationException(
                "A unique legal capture was accepted while the target still visually showed the captured piece.");

        var tacticalMove = new XiangqiEngine().FindBestMove(
            tacticalPosition, 1, timeLimitMilliseconds: 800);
        if (tacticalMove != new ChessMove(40, 31))
            throw new InvalidOperationException("The engine failed to prefer a safe rook capture over a pawn capture.");

        var captureBaseline = (char[])tacticalPosition.Clone();
        var captureOccupancy = captureBaseline.Select(piece => piece != '\0').ToArray();
        captureOccupancy[40] = false;
        var inFlightCapture = (char[])captureBaseline.Clone();
        inFlightCapture[40] = '\0';
        var inFlightScores = new Dictionary<int, Dictionary<char, double>>
        {
            [31] = new() { ['h'] = 0.05, ['R'] = 0.30 },
            [49] = new() { ['p'] = 0.05, ['R'] = 0.70 }
        };
        if (XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                captureBaseline, inFlightCapture, captureOccupancy, inFlightScores))
            throw new InvalidOperationException("A capture animation was accepted while the target still showed the captured piece.");

        var landedCapture = (char[])inFlightCapture.Clone();
        landedCapture[31] = 'R';
        var landedScores = new Dictionary<int, Dictionary<char, double>>
        {
            [31] = new() { ['R'] = 0.05, ['h'] = 0.20 },
            [49] = new() { ['p'] = 0.05, ['R'] = 0.70 }
        };
        if (!XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                captureBaseline, landedCapture, captureOccupancy, landedScores))
            throw new InvalidOperationException("A visually confirmed capture was held back from automatic recovery.");

        var terminalPosition = MinimalPosition();
        terminalPosition[12] = 'R';
        terminalPosition[13] = 'R';
        if (!XiangqiEngine.IsValidPosition(terminalPosition) ||
            XiangqiEngine.LegalMoves(terminalPosition, -1).Count != 0 ||
            XiangqiEngine.GetWinner(terminalPosition, -1) != 1 ||
            XiangqiEngine.GetWinner(terminalPosition, 1) is not null)
            throw new InvalidOperationException("A stable no-legal-move position was not reported as a loss for the side to move.");

        var move = recommendation.Value;
        var afterMove = (char[])board.Clone();
        afterMove[move.To] = afterMove[move.From];
        afterMove[move.From] = '\0';
        if (!XiangqiEngine.TryFindLegalMove(board, afterMove, out var movingSide, out var detectedMove) ||
            movingSide != 1 || detectedMove != move)
            throw new InvalidOperationException("The engine failed to recognize a legal board transition.");

        var observedOccupancy = afterMove.Select(piece => piece != '\0').ToArray();
        if (!XiangqiEngine.TryFindLegalMoveFromOccupancy(
                board, observedOccupancy, 1, out var occupancyPosition, out var occupancyMove) ||
            occupancyMove != move || !occupancyPosition.SequenceEqual(afterMove))
            throw new InvalidOperationException("The engine failed to infer a unique legal move from square occupancy.");
        if (!XiangqiEngine.TryTrackPositionFromOccupancy(
                board, board.Select(piece => piece != '\0').ToArray(),
                out var unchangedPosition, out var unchangedSide, out _) ||
            unchangedSide != 0 || !unchangedPosition.SequenceEqual(board))
            throw new InvalidOperationException("The tracker failed to retain piece identities when occupancy did not change.");
        if (!XiangqiEngine.TryTrackPositionFromOccupancy(
                board, observedOccupancy, out var trackedPosition, out var trackedSide, out var trackedMove) ||
            trackedSide != 1 || trackedMove != move || !trackedPosition.SequenceEqual(afterMove))
            throw new InvalidOperationException("The tracker failed to recover a legal move from occupancy.");
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                board, afterMove, observedOccupancy, out var observedPosition, out var observedSide, out _) ||
            observedSide != 1 || !observedPosition.SequenceEqual(afterMove))
            throw new InvalidOperationException("The tracker rejected a visible legal move.");
        if (!XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                board, afterMove, observedOccupancy, new HashSet<int> { 0, 1, 2, 3, 4, 5 },
                out var partialPosition, out var partialSide, out _, 1) ||
            partialSide != 1 || !partialPosition.SequenceEqual(afterMove))
            throw new InvalidOperationException(
                "Partial legal-move inference stopped working when more than four stationary squares were uncertain.");
        var misclassifiedMove = (char[])afterMove.Clone();
        misclassifiedMove[move.To] = char.ToLowerInvariant(misclassifiedMove[move.To]);
        if (XiangqiEngine.TryTrackPositionFromObservation(
                board, misclassifiedMove, observedOccupancy, out _, out _, out _))
            throw new InvalidOperationException("The tracker trusted a misclassified piece without a confirmed baseline.");
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                board, misclassifiedMove, observedOccupancy, out var confirmedTracking,
                out var confirmedSide, out _, null, 1, true) ||
            confirmedSide != 1 || !confirmedTracking.SequenceEqual(afterMove))
            throw new InvalidOperationException("A confirmed baseline did not correct a misclassified moved piece.");
        var onePlyStationaryMisread = (char[])afterMove.Clone();
        onePlyStationaryMisread[0] = 'h';
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                board, onePlyStationaryMisread, observedOccupancy,
                out var recoveredOnePlyMisread, out var onePlyMisreadSide, out _,
                null, 1, true) ||
            onePlyMisreadSide != 1 || !recoveredOnePlyMisread.SequenceEqual(afterMove))
            throw new InvalidOperationException(
                "A misread stationary piece blocked one-ply tracking from a confirmed baseline.");

        var twoPlyStart = XiangqiEngine.StartingPosition();
        var blackCannonMove = new ChessMove(19, 22);
        if (!XiangqiEngine.LegalMoves(twoPlyStart, -1).Contains(blackCannonMove))
            throw new InvalidOperationException("The black cannon regression move is not legal.");
        var afterBlackCannon = (char[])twoPlyStart.Clone();
        afterBlackCannon[blackCannonMove.To] = afterBlackCannon[blackCannonMove.From];
        afterBlackCannon[blackCannonMove.From] = '\0';
        var redCannonMove = new ChessMove(70, 67);
        if (!XiangqiEngine.LegalMoves(afterBlackCannon, 1).Contains(redCannonMove))
            throw new InvalidOperationException("The red cannon regression move is not legal.");
        var afterTwoPlies = (char[])afterBlackCannon.Clone();
        afterTwoPlies[redCannonMove.To] = afterTwoPlies[redCannonMove.From];
        afterTwoPlies[redCannonMove.From] = '\0';
        var screenshotUncertainSquares = new HashSet<int>
        {
            85, 0, 1, 2, 7, 27, 29, 31, 33, 35, 81, 82, 83, 84, 86, 87, 88, 89
        };
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                twoPlyStart, afterTwoPlies, afterTwoPlies.Select(piece => piece != '\0').ToArray(),
                out var twoPlyTracked, out var twoPlySide, out var twoPlyLastMove,
                screenshotUncertainSquares, 1) ||
            twoPlySide != -1 || twoPlyLastMove != blackCannonMove ||
            !twoPlyTracked.SequenceEqual(afterTwoPlies))
            throw new InvalidOperationException("The tracker failed to recover a unique two-ply cannon sequence.");
        var consecutiveMoves = new (int Side, ChessMove Move)[]
        {
            (1, new ChessMove(82, 65)), (-1, new ChessMove(1, 20)),
            (1, new ChessMove(54, 45)), (-1, new ChessMove(27, 36)),
            (1, new ChessMove(81, 72)), (-1, new ChessMove(0, 9))
        };
        var exactTwoPlyPosition = ApplyMove(
            ApplyMove(twoPlyStart, consecutiveMoves[0].Move), consecutiveMoves[1].Move);
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                twoPlyStart, exactTwoPlyPosition,
                exactTwoPlyPosition.Select(piece => piece != '\0').ToArray(),
                out var exactTwoPlyTracked, out var exactTwoPlySide, out _,
                null, 1, true) ||
            exactTwoPlySide != -1 || !exactTwoPlyTracked.SequenceEqual(exactTwoPlyPosition))
            throw new InvalidOperationException(
                "A complete, stable visual match was not prioritized in multi-ply position recovery.");

        var afterSeveralPlies = (char[])twoPlyStart.Clone();
        foreach (var (side, ply) in consecutiveMoves)
        {
            if (!XiangqiEngine.LegalMoves(afterSeveralPlies, side).Contains(ply))
                throw new InvalidOperationException($"The continuous-tracking regression contains an illegal move: {ply}.");
            afterSeveralPlies[ply.To] = afterSeveralPlies[ply.From];
            afterSeveralPlies[ply.From] = '\0';
        }

        var unreliableFinalObservation = (char[])afterSeveralPlies.Clone();
        unreliableFinalObservation[9] = 'p';
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                twoPlyStart, unreliableFinalObservation,
                afterSeveralPlies.Select(piece => piece != '\0').ToArray(),
                out var recoveredSeveralPlies, out var severalPliesSide, out _,
                new HashSet<int> { 9 }, 1, true) ||
            severalPliesSide != -1 || !recoveredSeveralPlies.SequenceEqual(afterSeveralPlies))
            throw new InvalidOperationException("The confirmed position was not preserved across several moves and an uncertain piece.");

        var longRecoveryMoves = new (int Side, ChessMove Move)[]
        {
            (1, new ChessMove(82, 65)), (-1, new ChessMove(1, 18)),
            (1, new ChessMove(56, 47)), (-1, new ChessMove(27, 36)),
            (1, new ChessMove(81, 72)), (-1, new ChessMove(0, 9)),
            (1, new ChessMove(70, 67)), (-1, new ChessMove(19, 22)),
            (1, new ChessMove(58, 49)), (-1, new ChessMove(29, 38))
        };
        var longRecoveryPosition = (char[])twoPlyStart.Clone();
        foreach (var (side, ply) in longRecoveryMoves)
        {
            if (!XiangqiEngine.LegalMoves(longRecoveryPosition, side).Contains(ply))
                throw new InvalidOperationException($"The long-recovery regression contains an illegal move: {ply}.");
            longRecoveryPosition[ply.To] = longRecoveryPosition[ply.From];
            longRecoveryPosition[ply.From] = '\0';
        }
        var recoveredLong = XiangqiEngine.TryTrackPositionFromObservation(
            twoPlyStart, longRecoveryPosition,
            longRecoveryPosition.Select(piece => piece != '\0').ToArray(),
            out var recoveredLongPosition, out var longRecoverySide, out _,
            null, 1, true);
        if (!recoveredLong ||
            longRecoverySide != -1 || !recoveredLongPosition.SequenceEqual(longRecoveryPosition))
            throw new InvalidOperationException(
                $"The trusted tracker failed to recover a legal ten-ply path that requires an equal-mismatch intermediate move (found={recoveredLong}, side={longRecoverySide}, equal={recoveredLongPosition.SequenceEqual(longRecoveryPosition)}, occupancyDiff={Enumerable.Range(0, 90).Count(square => (twoPlyStart[square] != default) != (longRecoveryPosition[square] != default))}).");
        var misreadStationaryPiece = (char[])afterSeveralPlies.Clone();
        misreadStationaryPiece[58] = 'C';
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                twoPlyStart, misreadStationaryPiece,
                afterSeveralPlies.Select(piece => piece != '\0').ToArray(),
                out var recoveredWithStationaryMisread, out var stationaryMisreadSide, out _,
                null, 1, true) ||
            stationaryMisreadSide != -1 ||
            !recoveredWithStationaryMisread.SequenceEqual(afterSeveralPlies))
            throw new InvalidOperationException(
                "A confidently misread but unmoved piece blocked recovery from a confirmed baseline.");

        var continuouslyTracked = (char[])twoPlyStart.Clone();
        foreach (var (side, ply) in consecutiveMoves)
        {
            var next = (char[])continuouslyTracked.Clone();
            next[ply.To] = next[ply.From];
            next[ply.From] = '\0';
            var observed = (char[])next.Clone();
            observed[ply.To] = char.IsUpper(observed[ply.To]) ? 'P' : 'p';
            if (!XiangqiEngine.TryTrackPositionFromObservation(
                    continuouslyTracked, observed, next.Select(piece => piece != '\0').ToArray(),
                    out var trackedNext, out var trackedMovingSide, out _,
                    new HashSet<int> { ply.To }, side, true) ||
                trackedMovingSide != side || !trackedNext.SequenceEqual(next))
                throw new InvalidOperationException($"A known piece identity drifted after move {ply}.");
            continuouslyTracked = trackedNext;
        }
        if (XiangqiEngine.TryFindLegalMove(twoPlyStart, twoPlyTracked, out _, out _))
            throw new InvalidOperationException("The two-ply regression position was mistaken for a single move.");
        var unreadableTwoPlyBoard = (char[])afterTwoPlies.Clone();
        unreadableTwoPlyBoard[redCannonMove.To] = '\0';
        var twoPlyUncertainSquares = new HashSet<int>(screenshotUncertainSquares)
        {
            redCannonMove.To
        };
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                twoPlyStart, unreadableTwoPlyBoard,
                afterTwoPlies.Select(piece => piece != '\0').ToArray(),
                out var inferredTwoPlyPosition, out var inferredTwoPlySide, out _,
                twoPlyUncertainSquares, 1, true) ||
            inferredTwoPlySide != -1 || !inferredTwoPlyPosition.SequenceEqual(afterTwoPlies))
            throw new InvalidOperationException("The confirmed baseline did not infer an unreadable piece after multiple moves.");

        var noisyUnchangedObservation = (char[])board.Clone();
        noisyUnchangedObservation[0] = 'h';
        var strongStationaryMisreads = new Dictionary<int, Dictionary<char, double>>
        {
            [0] = new() { ['h'] = 0.05, ['r'] = 0.30 },
            [8] = new() { ['h'] = 0.05, ['r'] = 0.30 }
        };
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                board, noisyUnchangedObservation, board.Select(piece => piece != '\0').ToArray(),
                out var unchangedObservedPosition, out var unchangedObservedSide, out _) ||
            unchangedObservedSide != 0 || !unchangedObservedPosition.SequenceEqual(board))
            throw new InvalidOperationException("A recognition-only type change altered an unchanged board.");
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                board, noisyUnchangedObservation, board.Select(piece => piece != '\0').ToArray(),
                out var unchangedTrustedPosition, out var unchangedTrustedSide, out _,
                null, 1, true, strongStationaryMisreads) ||
            unchangedTrustedSide != 0 || !unchangedTrustedPosition.SequenceEqual(board))
            throw new InvalidOperationException(
                "A confidently misread but unchanged piece altered its confirmed identity.");
        var multipleStationaryMisreads = (char[])noisyUnchangedObservation.Clone();
        multipleStationaryMisreads[8] = 'h';
        if (XiangqiEngine.TryTrackPositionFromObservation(
                board, multipleStationaryMisreads, board.Select(piece => piece != '\0').ToArray(),
                out _, out _, out _, null, 1, true, strongStationaryMisreads))
            throw new InvalidOperationException(
                "Multiple strong stationary-piece conflicts were accepted instead of being held for review.");
        var liftedPieceObservation = (char[])board.Clone();
        liftedPieceObservation[move.From] = '\0';
        var liftedPieceOccupancy = board.Select(piece => piece != '\0').ToArray();
        liftedPieceOccupancy[move.From] = false;
        if (!XiangqiEngine.TryPreservePositionDuringPieceLift(
                board, liftedPieceObservation, liftedPieceOccupancy, new HashSet<int> { move.From },
                out var preservedLiftPosition) || !preservedLiftPosition.SequenceEqual(board))
            throw new InvalidOperationException("A temporarily lifted piece changed the confirmed board.");
        var horseCaptureBoard = MinimalPosition();
        horseCaptureBoard[40] = 'h';
        horseCaptureBoard[57] = 'P';
        var horseCaptureMove = new ChessMove(40, 57);
        if (!XiangqiEngine.LegalMoves(horseCaptureBoard, -1).Contains(horseCaptureMove))
            throw new InvalidOperationException("The black horse capture regression move is not legal.");
        var obscuredHorseCapture = (char[])horseCaptureBoard.Clone();
        obscuredHorseCapture[horseCaptureMove.From] = '\0';
        var horseCaptureOccupancy = horseCaptureBoard.Select(piece => piece != '\0').ToArray();
        horseCaptureOccupancy[horseCaptureMove.From] = false;
        var obscuredCaptureSquares = new HashSet<int> { horseCaptureMove.To };
        if (XiangqiEngine.TryPreservePositionDuringPieceLift(
                horseCaptureBoard, obscuredHorseCapture, horseCaptureOccupancy,
                obscuredCaptureSquares, out _))
            throw new InvalidOperationException("An obscured legal capture was mistaken for a lifted piece.");
        var staleCaptureSquares = MainWindow.FindStaleCaptureSquares(
            horseCaptureBoard, obscuredHorseCapture, horseCaptureOccupancy);
        if (!staleCaptureSquares.SetEquals(new[] { horseCaptureMove.To }))
            throw new InvalidOperationException("The capture destination was not marked as a stale identity candidate.");
        var actualHorseCapture = ApplyMove(horseCaptureBoard, horseCaptureMove);
        var capturePreview = MainWindow.BuildClosestObservationPreview(
            horseCaptureBoard, actualHorseCapture, horseCaptureOccupancy,
            new HashSet<int>());
        if (capturePreview[horseCaptureMove.From] != '\0' ||
            capturePreview[horseCaptureMove.To] != 'h')
            throw new InvalidOperationException(
                "The recovery preview did not preserve unchanged pieces while showing a confidently recognized capture.");
        var sameOccupancyMisread = (char[])horseCaptureBoard.Clone();
        sameOccupancyMisread[57] = 'R';
        var sameOccupancy = horseCaptureBoard.Select(piece => piece != '\0').ToArray();
        var differencePreview = MainWindow.BuildClosestObservationPreview(
            horseCaptureBoard, sameOccupancyMisread, sameOccupancy, new HashSet<int>());
        if (differencePreview[57] != 'R' || differencePreview[40] != 'h')
            throw new InvalidOperationException(
                "The recovery preview failed to isolate a recognized identity difference from unchanged squares.");
        var misclassifiedCapturedPiece = (char[])obscuredHorseCapture.Clone();
        misclassifiedCapturedPiece[horseCaptureMove.To] = 'R';
        var misclassifiedCaptureSquares = MainWindow.FindStaleCaptureSquares(
            horseCaptureBoard, misclassifiedCapturedPiece, horseCaptureOccupancy);
        if (!misclassifiedCaptureSquares.SetEquals(new[] { horseCaptureMove.To }) ||
            !XiangqiEngine.TryTrackPositionFromObservation(
                horseCaptureBoard, misclassifiedCapturedPiece, horseCaptureOccupancy,
                out var recoveredMisclassifiedCapture, out var misclassifiedCaptureSide,
                out var recoveredMisclassifiedMove, misclassifiedCaptureSquares, -1, true) ||
            misclassifiedCaptureSide != -1 || recoveredMisclassifiedMove != horseCaptureMove ||
            !recoveredMisclassifiedCapture.SequenceEqual(
                ApplyMove(horseCaptureBoard, horseCaptureMove)))
            throw new InvalidOperationException(
                "A confidently misread captured-piece identity blocked recovery despite its color proving it was the stale captured piece.");
        if (!XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                horseCaptureBoard, obscuredHorseCapture, horseCaptureOccupancy, staleCaptureSquares,
                out var inferredObscuredCapture, out var inferredCaptureSide,
                out var inferredCaptureMove, -1) ||
            inferredCaptureSide != -1 || inferredCaptureMove != horseCaptureMove ||
            inferredObscuredCapture[horseCaptureMove.To] != 'h' ||
            inferredObscuredCapture[horseCaptureMove.From] != '\0')
            throw new InvalidOperationException(
                "A visually stale captured piece was not inferred from the trusted legal move.");
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                horseCaptureBoard, obscuredHorseCapture, horseCaptureOccupancy,
                out var recoveredHorseCapture, out var horseCaptureSide, out var recoveredHorseCaptureMove,
                obscuredCaptureSquares, -1, true) ||
            horseCaptureSide != -1 || recoveredHorseCaptureMove != horseCaptureMove ||
            recoveredHorseCapture[horseCaptureMove.To] != 'h' ||
            recoveredHorseCapture[horseCaptureMove.From] != '\0')
            throw new InvalidOperationException("The trusted tracker did not recover a black horse capture under destination occlusion.");

        var horseCaptureConflicts = MainWindow.FindPositionConflictSquares(
            horseCaptureBoard, horseCaptureOccupancy);
        if (!horseCaptureConflicts.SetEquals(new[] { horseCaptureMove.From, horseCaptureMove.To }))
            throw new InvalidOperationException(
                "A capture fallback did not mark only the moved piece and its possible capture destination.");
        var unchangedConflicts = MainWindow.FindPositionConflictSquares(
            horseCaptureBoard, horseCaptureBoard.Select(piece => piece != '\0').ToArray());
        if (unchangedConflicts.Count != 0)
            throw new InvalidOperationException(
                "Unchanged uncertain pieces were incorrectly marked as manual correction conflicts.");
        if (XiangqiEngine.TryPreservePositionDuringPieceLift(
                board, afterMove, observedOccupancy, new HashSet<int>(),
                out _))
            throw new InvalidOperationException("A completed move was mistaken for a temporarily lifted piece.");
        var markerOnlyObservation = (char[])afterMove.Clone();
        markerOnlyObservation[move.To] = '\0';
        if (XiangqiEngine.TryTrackPositionFromObservation(
                board, markerOnlyObservation, observedOccupancy, out _, out _, out _))
            throw new InvalidOperationException("The tracker treated an unreadable move marker as a chess piece.");
        var sourceStillVisible = (char[])afterMove.Clone();
        sourceStillVisible[move.From] = board[move.From];
        if (XiangqiEngine.TryTrackPositionFromObservation(
                board, sourceStillVisible, observedOccupancy, out _, out _, out _))
            throw new InvalidOperationException("The tracker accepted a move while its source square still showed a piece.");
        var blackMove = XiangqiEngine.LegalMoves(afterMove, -1)[0];
        var afterBlackMove = (char[])afterMove.Clone();
        afterBlackMove[blackMove.To] = afterBlackMove[blackMove.From];
        afterBlackMove[blackMove.From] = '\0';
        if (!XiangqiEngine.TryTrackPositionFromOccupancy(
                afterMove, afterBlackMove.Select(piece => piece != '\0').ToArray(),
                out var trackedBlackPosition, out var trackedBlackSide, out var trackedBlackMove) ||
            trackedBlackSide != -1 || trackedBlackMove != blackMove ||
            !trackedBlackPosition.SequenceEqual(afterBlackMove))
            throw new InvalidOperationException("The tracker failed to infer a legal move by the other side.");
        observedOccupancy[40] = true;
        if (XiangqiEngine.TryFindLegalMoveFromOccupancy(
                board, observedOccupancy, 1, out _, out _))
            throw new InvalidOperationException("The engine accepted an occupancy pattern that matches no legal move.");
        if (XiangqiEngine.TryTrackPositionFromOccupancy(
                board, observedOccupancy, out _, out _, out _))
            throw new InvalidOperationException("The tracker accepted an occupancy pattern that matches no legal move.");
        observedOccupancy[40] = false;

        var captureBoard = MinimalPosition();
        captureBoard[40] = 'R';
        captureBoard[31] = 'p';
        captureBoard[49] = 'p';
        var ambiguousCaptureOccupancy = captureBoard.Select(piece => piece != '\0').ToArray();
        ambiguousCaptureOccupancy[40] = false;
        if (XiangqiEngine.TryFindLegalMoveFromOccupancy(
                captureBoard, ambiguousCaptureOccupancy, 1, out _, out _))
            throw new InvalidOperationException("The engine guessed between captures with identical occupancy changes.");
        var observedCapture = (char[])captureBoard.Clone();
        observedCapture[40] = '\0';
        observedCapture[31] = 'R';
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                captureBoard, observedCapture, ambiguousCaptureOccupancy,
                out var trackedCapture, out var captureSide, out var captureMove,
                null, 1, true) ||
            captureSide != 1 || captureMove.To != 31 ||
            !trackedCapture.SequenceEqual(observedCapture))
            throw new InvalidOperationException(
                "A trusted capture was not disambiguated by the reliably recognized destination piece.");
        if (XiangqiEngine.TryTrackPositionFromObservation(
                captureBoard, observedCapture, ambiguousCaptureOccupancy,
                out _, out _, out _, new HashSet<int> { 31, 49 }, 1, true))
            throw new InvalidOperationException(
                "An ambiguous capture was guessed when both destination identities were uncertain.");
        var staleCaptureObservation = (char[])captureBoard.Clone();
        staleCaptureObservation[40] = '\0';
        var staleDestinations = MainWindow.FindStaleCaptureSquares(
            captureBoard, staleCaptureObservation, ambiguousCaptureOccupancy);
        if (!staleDestinations.SetEquals(new[] { 31, 49 }))
            throw new InvalidOperationException("The capture detector did not identify both plausible stale destinations.");
        var recoveredAmbiguousCapture =
            XiangqiEngine.TryTrackPositionFromObservationWithDiagnostics(
                captureBoard, staleCaptureObservation, ambiguousCaptureOccupancy,
                out _, out _, out _, out var trackingFailure,
                staleDestinations, 1, true);
        if (recoveredAmbiguousCapture ||
            trackingFailure != PositionTrackingFailureReason.AmbiguousLegalPath)
            throw new InvalidOperationException(
                "The tracker did not distinguish an ambiguous capture from a unique legal recovery.");
        var captureVisualScores = new Dictionary<int, Dictionary<char, double>>
        {
            [31] = new() { ['R'] = 0.08, ['p'] = 0.34 },
            [49] = new() { ['R'] = 0.32, ['p'] = 0.08 }
        };
        var captureWithStationaryCandidateMisread = (char[])staleCaptureObservation.Clone();
        captureWithStationaryCandidateMisread[49] = 'R';
        var misreadCandidateUncertainSquares = MainWindow.FindStaleCaptureSquares(
            captureBoard, captureWithStationaryCandidateMisread, ambiguousCaptureOccupancy);
        if (!misreadCandidateUncertainSquares.SetEquals(new[] { 31 }))
            throw new InvalidOperationException(
                "The stationary capture-candidate misread did not preserve the actual stale target as the only uncertain square.");
        var bothCaptureCandidatesMisread = new Dictionary<int, Dictionary<char, double>>
        {
            [31] = new() { ['R'] = 0.08, ['p'] = 0.34 },
            [49] = new() { ['R'] = 0.08, ['p'] = 0.34 }
        };
        if (XiangqiEngine.HasStrongVisualPositionConflict(
                captureBoard, captureWithStationaryCandidateMisread,
                null, bothCaptureCandidatesMisread) ||
            XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                captureBoard, captureWithStationaryCandidateMisread,
                ambiguousCaptureOccupancy, bothCaptureCandidatesMisread) ||
            XiangqiEngine.TryTrackPositionFromObservation(
                captureBoard, captureWithStationaryCandidateMisread,
                ambiguousCaptureOccupancy, out _, out _, out _, null, 1, true,
                bothCaptureCandidatesMisread))
            throw new InvalidOperationException(
                "Misread stationary capture candidates overrode the trusted board or were guessed as a confirmed capture.");

        var stationaryKingMisread = (char[])captureWithStationaryCandidateMisread.Clone();
        stationaryKingMisread[3] = 'r';
        stationaryKingMisread[86] = 'H';
        var strongKingMisreads = new Dictionary<int, Dictionary<char, double>>
        {
            [3] = new() { ['r'] = 0.05, ['k'] = 0.30 },
            [86] = new() { ['H'] = 0.05, ['K'] = 0.30 }
        };
        if (!XiangqiEngine.HasStrongVisualPositionConflict(
                captureBoard, stationaryKingMisread, null, strongKingMisreads))
            throw new InvalidOperationException(
                "Capture-target tolerance incorrectly ignored strong conflicts on unrelated stationary pieces.");

        var captureWithMisreadStationaryKings =
            (char[])captureWithStationaryCandidateMisread.Clone();
        captureWithMisreadStationaryKings[3] = 'r';
        captureWithMisreadStationaryKings[86] = 'H';
        var captureScoresWithKingMisreads = new Dictionary<int, Dictionary<char, double>>(
            captureVisualScores)
        {
            [3] = strongKingMisreads[3],
            [86] = strongKingMisreads[86]
        };
        if (!XiangqiEngine.TryTrackPositionFromObservation(
                captureBoard, captureWithMisreadStationaryKings, ambiguousCaptureOccupancy,
                out var recoveredDespiteKingMisreads, out var kingMisreadCaptureSide,
                out var kingMisreadCaptureMove, misreadCandidateUncertainSquares, 1, true,
                captureScoresWithKingMisreads) ||
            kingMisreadCaptureSide != 1 || kingMisreadCaptureMove.To != 31 ||
            !recoveredDespiteKingMisreads.SequenceEqual(
                ApplyMove(captureBoard, new ChessMove(40, 31))))
            throw new InvalidOperationException(
                "Stationary red and black king misreads changed a visually verified capture result.");

        if (!XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                captureBoard, captureWithStationaryCandidateMisread,
                ambiguousCaptureOccupancy, captureVisualScores) ||
            !XiangqiEngine.TryTrackPositionFromObservation(
                captureBoard, captureWithStationaryCandidateMisread, ambiguousCaptureOccupancy,
                out var visuallyRecoveredCapture, out var visuallyRecoveredSide,
                out var visuallyRecoveredMove, misreadCandidateUncertainSquares, 1, true,
                captureVisualScores) ||
            visuallyRecoveredSide != 1 || visuallyRecoveredMove.To != 31 ||
            !visuallyRecoveredCapture.SequenceEqual(ApplyMove(captureBoard, new ChessMove(40, 31))))
            throw new InvalidOperationException(
                "A misread stationary capture candidate overrode stronger visual evidence for the actual capture.");
        var marginalCaptureVisualScores = new Dictionary<int, Dictionary<char, double>>
        {
            [31] = new() { ['R'] = 0.10, ['p'] = 0.18 },
            [49] = new() { ['R'] = 0.08, ['p'] = 0.16 }
        };
        if (XiangqiEngine.TryTrackTrustedSinglePlyFromObservation(
                captureBoard, staleCaptureObservation, ambiguousCaptureOccupancy,
                staleDestinations, 1, marginalCaptureVisualScores,
                out _, out _, out _, out _) ||
            XiangqiEngine.IsCaptureObservationVisuallyConfirmed(
                captureBoard, staleCaptureObservation, ambiguousCaptureOccupancy,
                marginalCaptureVisualScores))
            throw new InvalidOperationException(
                "Marginal visual evidence incorrectly chose one of two plausible capture destinations.");

        var partialMove = (char[])afterMove.Clone();
        partialMove[move.To] = '\0';
        if (!XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                board, partialMove, observedOccupancy, new HashSet<int> { move.To },
                out var inferredPosition, out var inferredSide, out _) ||
            inferredSide != 1 || !inferredPosition.SequenceEqual(afterMove))
            throw new InvalidOperationException("The engine failed to infer one uncertain square from a legal move.");
        partialMove[0] = '\0';
        if (XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                board, partialMove, observedOccupancy, new HashSet<int> { move.To }, out _, out _, out _))
            throw new InvalidOperationException("The engine accepted a partial position with a conflicting reliable square.");

        var corruptedTransition = (char[])afterMove.Clone();
        corruptedTransition[0] = '\0';
        if (XiangqiEngine.TryFindLegalMove(board, corruptedTransition, out _, out _))
            throw new InvalidOperationException("An illegal multi-square change was accepted as one move.");

        board[move.To] = board[move.From];
        board[move.From] = '\0';
        if (XiangqiEngine.LegalMoves(board, -1).Count == 0)
            throw new InvalidOperationException("The opponent has no legal reply after an opening move.");

        TestSpecialMoveRules();
    }

    private static void TestBuiltInSearchReportsProgress()
    {
        var position = XiangqiEngine.StartingPosition();
        XiangqiAnalysisResult? progressResult = null;
        var result = new XiangqiEngine().AnalyzeBestMove(
            position,
            side: 1,
            timeLimitMilliseconds: 10_000,
            maximumDepth: 1,
            progress: candidate => progressResult = candidate);
        var legalMoves = XiangqiEngine.LegalMoves(position, 1);
        if (progressResult is not XiangqiAnalysisResult candidate ||
            candidate.BestMove is not ChessMove move ||
            !legalMoves.Contains(move) ||
            candidate != result)
            throw new InvalidOperationException(
                "The built-in engine did not report its first completed legal search result.");
    }

    private static void TestQuiescenceCheckHorizon()
    {
        var checkedPosition = MinimalPosition();
        checkedPosition[77] = 'r';
        var staticScore = XiangqiEngine.EvaluatePosition(checkedPosition, 1);
        var horizonScore = XiangqiEngine.EvaluateCheckEvasionsAtQuiescenceLimit(
            checkedPosition, 1);
        if (!XiangqiEngine.LegalMoves(checkedPosition, 1).Contains(new ChessMove(86, 77)) ||
            horizonScore <= staticScore)
            throw new InvalidOperationException(
                "The quiescence horizon did not evaluate a legal capture that escapes check.");
    }

    private static void TestPikafishPositionFormat()
    {
        var opening = XiangqiEngine.StartingPosition();
        const string expectedFen =
            "rnbakabnr/9/1c5c1/p1p1p1p1p/9/9/P1P1P1P1P/1C5C1/9/RNBAKABNR";
        if (PikafishPositionFormat.ToFen(opening, 1) != $"{expectedFen} w - - 0 1" ||
            PikafishPositionFormat.ToFen(opening, -1) != $"{expectedFen} b - - 0 1")
            throw new InvalidOperationException("The board was not converted to Pikafish FEN with the correct piece codes and side.");

        if (PikafishPositionFormat.ParseBestMove("b2e2") != new ChessMove(64, 67) ||
            PikafishPositionFormat.ParseBestMove("a0a9") != new ChessMove(81, 0) ||
            PikafishPositionFormat.ToUciMove(new ChessMove(64, 67)) != "b2e2" ||
            MainWindow.Coordinate(82) != "b1" ||
            MainWindow.Coordinate(55) != "b4" ||
            MainWindow.Coordinate(1) != "b10" ||
            PikafishPositionFormat.ParseBestMove("(none)") is not null ||
            PikafishPositionFormat.ParseBestMove("0000") is not null)
            throw new InvalidOperationException(
                "Pikafish protocol coordinates or one-based recommendation coordinates were incorrect.");

        try
        {
            _ = PikafishPositionFormat.ParseBestMove("z9a0");
            throw new InvalidOperationException("An invalid Pikafish move coordinate was accepted.");
        }
        catch (FormatException)
        {
        }
    }

    private static void TestShortcutEmptySquareInteractions()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-empty-swap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var store = new PositionRecordStore(Path.Combine(directory, "position.json"));
        var window = new MainWindow(store);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var board = new char[90];
            board[4] = 'k';
            board[40] = 'R';
            board[85] = 'K';
            if (!XiangqiEngine.IsValidPosition(board))
                throw new InvalidOperationException("The empty-square swap baseline must be valid.");
            var expected = (char[])board.Clone();
            expected[39] = expected[40];
            expected[40] = '\0';

            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 0);
            var canvas = window.FindName("BoardCanvas") as System.Windows.Controls.Canvas
                ?? throw new InvalidOperationException("The board preview canvas was not found.");
            canvas.Measure(new System.Windows.Size(420, 360));
            canvas.Arrange(new Rect(0, 0, 420, 360));
            typeof(MainWindow).GetMethod("RenderBoard", flags)!.Invoke(
                window, new object?[] { board, new HashSet<int>(), new HashSet<int>() });
            var geometry = ((double OriginX, double OriginY, double PitchX, double PitchY))
                typeof(MainWindow).GetMethod("GetBoardGeometry", flags)!.Invoke(window, null)!;
            var processMouseDown = typeof(MainWindow).GetMethod("ProcessBoardMouseDown", flags)!;
            Point CenterOf(int square) => new(
                geometry.OriginX + square % 9 * geometry.PitchX,
                geometry.OriginY + square / 9 * geometry.PitchY);

            processMouseDown.Invoke(window, new object[]
            {
                System.Windows.Input.MouseButton.Left,
                CenterOf(39),
                System.Windows.Input.ModifierKeys.Control
            });
            if ((int?)typeof(MainWindow).GetField("pendingSwapSquare", flags)!.GetValue(window) != 39)
                throw new InvalidOperationException("An empty intersection could not be selected for Ctrl+swap.");

            processMouseDown.Invoke(window, new object[]
            {
                System.Windows.Input.MouseButton.Left,
                CenterOf(40),
                System.Windows.Input.ModifierKeys.Control
            });
            var corrected = (char[])typeof(MainWindow).GetField("correctionBoard", flags)!
                .GetValue(window)!;
            var error = XiangqiEngine.GetPositionValidationError(corrected, out var invalidSquares);
            if (!corrected.SequenceEqual(expected) ||
                error is null ||
                !invalidSquares.SetEquals(new[] { 4, 85 }) ||
                store.Load() is not null)
                throw new InvalidOperationException(
                    "Swapping a piece with an empty intersection did not apply or validate the resulting board.");

            var ruleMarkers = canvas.Children.OfType<System.Windows.Shapes.Ellipse>()
                .Where(marker => marker.Stroke is SolidColorBrush brush &&
                                 brush.Color == Color.FromRgb(255, 75, 75))
                .Select(marker =>
                {
                    var centerX = System.Windows.Controls.Canvas.GetLeft(marker) + marker.Width / 2;
                    var centerY = System.Windows.Controls.Canvas.GetTop(marker) + marker.Height / 2;
                    var col = (int)Math.Round((centerX - geometry.OriginX) / geometry.PitchX);
                    var row = (int)Math.Round((centerY - geometry.OriginY) / geometry.PitchY);
                    return row * 9 + col;
                })
                .ToHashSet();
            if (!ruleMarkers.SetEquals(new[] { 4, 85 }))
                throw new InvalidOperationException(
                    "The invalid position produced by a shortcut did not circle both offending kings.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestWinProbabilityEstimates()
    {
        if (MainWindow.EstimateWinProbability("cp 0") != 50 ||
            MainWindow.EstimateWinProbability("cp 400") != 73 ||
            MainWindow.EstimateWinProbability("cp -400") != 27 ||
            MainWindow.EstimateWinProbability("mate 4") != 99 ||
            MainWindow.EstimateWinProbability("mate -2") != 1 ||
            MainWindow.EstimateWinProbability("score unknown") is not null ||
            MainWindow.EstimateWinProbability(null) is not null ||
            MainWindow.ConvertScoreToOurSide("cp 400", -1) != "cp -400" ||
            MainWindow.ConvertScoreToOurSide("mate -3", -1) != "mate 3")
            throw new InvalidOperationException("Engine scores were not converted to bounded win-probability estimates.");
    }

    private static void TestAnalysisFailureClassification()
    {
        var position = MinimalPosition();
        position[21] = 'c';
        position[30] = 'C';
        if (!XiangqiEngine.IsValidPosition(position) ||
            XiangqiEngine.GetPositionTurnValidationError(position, 1) is not string turnError ||
            !turnError.Contains("攻击对方将帅", StringComparison.Ordinal) ||
            XiangqiEngine.GetPositionTurnValidationError(position, -1) is not null ||
            MainWindow.GetAnalysisFailureCategory(
                new PikafishEngineException("Unsupported position: King can be captured."),
                position, 1) != "position")
            throw new InvalidOperationException(
                "A side-to-move mismatch that leaves the opposing king capturable was not classified as a position error.");

        var validPosition = XiangqiEngine.StartingPosition();
        var pikafishFailure = new PikafishEngineException("Pikafish handshake timed out.");
        var pikafishMessage = MainWindow.FormatAnalysisFailure(pikafishFailure, validPosition, 1);
        if (MainWindow.GetAnalysisFailureCategory(pikafishFailure, validPosition, 1) != "pikafish" ||
            !pikafishMessage.Contains("Pikafish 引擎故障", StringComparison.Ordinal) ||
            !pikafishMessage.Contains("未自动切换内置引擎", StringComparison.Ordinal) ||
            !pikafishMessage.Contains("pikafish.nnue", StringComparison.Ordinal))
            throw new InvalidOperationException(
                "A Pikafish failure did not produce a clear no-fallback diagnosis and recovery guidance.");
    }

    private static void TestRepetitionAvoidance()
    {
        var position = XiangqiEngine.StartingPosition();
        var repeatedMove = XiangqiEngine.LegalMoves(position, 1)[0];
        var repeatedPosition = ApplyMove(position, repeatedMove);
        var previousPositions = new[]
        {
            new MainWindow.TrustedPositionNode((char[])repeatedPosition.Clone(), -1, 1, null),
            new MainWindow.TrustedPositionNode((char[])repeatedPosition.Clone(), -1, 2, null)
        };
        var excluded = MainWindow.GetMovesCausingThirdOccurrence(
            position, 1, previousPositions);
        if (!excluded.Contains(repeatedMove) ||
            excluded.Count != 1 ||
            !XiangqiEngine.LegalMoves(position, 1).Contains(repeatedMove))
            throw new InvalidOperationException(
                "A move creating the third identical board-and-turn occurrence was not isolated.");

        var differentTurn = MainWindow.GetMovesCausingThirdOccurrence(
            position, 1,
            new[]
            {
                new MainWindow.TrustedPositionNode((char[])repeatedPosition.Clone(), 1, 1, null),
                new MainWindow.TrustedPositionNode((char[])repeatedPosition.Clone(), 1, 2, null)
            });
        if (differentTurn.Contains(repeatedMove))
            throw new InvalidOperationException(
                "A repeated board with the other side to move was treated as the same position.");
    }

    private static void TestBuiltInSearchTreatsThirdOccurrenceAsDraw()
    {
        var position = XiangqiEngine.StartingPosition();
        var history = new List<XiangqiPositionHistoryEntry>
        {
            new((char[])position.Clone(), 1)
        };
        foreach (var move in XiangqiEngine.LegalMoves(position, 1))
        {
            var repeatedBoard = ApplyMove(position, move);
            history.Add(new XiangqiPositionHistoryEntry((char[])repeatedBoard.Clone(), -1));
            history.Add(new XiangqiPositionHistoryEntry((char[])repeatedBoard.Clone(), -1));
        }

        var result = new XiangqiEngine().AnalyzeBestMove(
            (char[])position.Clone(),
            1,
            timeLimitMilliseconds: 1000,
            positionHistory: history);
        if (result.BestMove is null || result.Score != 0)
            throw new InvalidOperationException(
                "The built-in search did not score third-occurrence lines as draws.");
    }

    private static void TestAdaptiveSearchLimits()
    {
        var opening = XiangqiEngine.GetAdaptiveSearchLimits(XiangqiEngine.StartingPosition(), 1);
        var criticalPosition = MinimalPosition();
        criticalPosition[39] = 'R';
        var critical = XiangqiEngine.GetAdaptiveSearchLimits(criticalPosition, -1);
        if (opening.TimeLimitMilliseconds is < 4_000 or > 10_000 ||
            critical.TimeLimitMilliseconds <= opening.TimeLimitMilliseconds ||
            critical.TimeLimitMilliseconds > 10_000 ||
            opening.MaximumDepth is < 24 or > 40 ||
            critical.MaximumDepth <= opening.MaximumDepth ||
            critical.MaximumDepth > 40)
            throw new InvalidOperationException(
                "Adaptive search limits did not give a critical position more time/depth within configured caps.");

        var quick = XiangqiEngine.GetAdaptiveSearchLimits(criticalPosition, -1, 2);
        var deep = XiangqiEngine.GetAdaptiveSearchLimits(criticalPosition, -1, 6);
        if (quick.TimeLimitMilliseconds != 2_000 ||
            deep.TimeLimitMilliseconds > 6_000 ||
            deep.TimeLimitMilliseconds <= quick.TimeLimitMilliseconds)
            throw new InvalidOperationException(
                "The selected thinking time did not cap adaptive searches to the configured range.");

        var initialOpeningSide = MainWindow.GetInitialSideToMove(
            hasUncertainSquares: false, awaitingNewGameTurn: false,
            isStandardOpening: true, bottomSideIsBlack: true);
        if (initialOpeningSide != -1 ||
            MainWindow.GetInitialSideToMove(
                hasUncertainSquares: false, awaitingNewGameTurn: false,
                isStandardOpening: true, bottomSideIsBlack: false) != 1 ||
            MainWindow.GetInitialSideToMove(
                hasUncertainSquares: true, awaitingNewGameTurn: false,
                isStandardOpening: true, bottomSideIsBlack: true) != 0 ||
            MainWindow.GetInitialSideToMove(
                hasUncertainSquares: false, awaitingNewGameTurn: true,
                isStandardOpening: true, bottomSideIsBlack: true) != 0 ||
            MainWindow.GetInitialSideToMove(
                hasUncertainSquares: false, awaitingNewGameTurn: false,
                isStandardOpening: false, bottomSideIsBlack: false) != 0)
            throw new InvalidOperationException(
                "Initial standard-opening turn detection did not account for bottom-side orientation or uncertainty.");

        if (!XiangqiEngine.LegalMoves(XiangqiEngine.StartingPosition(), initialOpeningSide)
                .Contains(new ChessMove(19, 22)))
            throw new InvalidOperationException(
                "The first red cannon move was rejected when black occupies the bottom side.");
    }

    private static void TestPikafishProtocol()
    {
        var executablePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The test executable path was unavailable.");
        var analysis = PikafishEngineClient.FindBestMoveAsync(
                executablePath,
                XiangqiEngine.StartingPosition(),
                1,
                1000,
                CancellationToken.None,
                "--fake-pikafish")
            .GetAwaiter()
            .GetResult();
        if (analysis.BestMove != new ChessMove(64, 67) ||
            analysis.Depth != 12 ||
            analysis.Score != "mate 3")
            throw new InvalidOperationException("The Pikafish UCI protocol did not return the expected move and search information.");

        var opening = XiangqiEngine.StartingPosition();
        var historyNodes = new List<MainWindow.TrustedPositionNode>
        {
            new((char[])opening.Clone(), 1, 1, null)
        };
        var historySide = 1;
        var historyBoard = (char[])opening.Clone();
        for (var index = 0; index < 2; index++)
        {
            var move = XiangqiEngine.LegalMoves(historyBoard, historySide)[0];
            historyBoard = ApplyMove(historyBoard, move);
            historySide = -historySide;
            historyNodes.Add(new MainWindow.TrustedPositionNode(
                (char[])historyBoard.Clone(), historySide, index + 2, move));
        }
        var history = MainWindow.CreatePikafishPositionHistory(
            historyBoard, historySide, historyNodes)
            ?? throw new InvalidOperationException("A continuous trusted game history was not reconstructed.");
        var expectedPositionCommand = PikafishPositionFormat.ToPositionCommand(
            historyBoard, historySide, history);
        using (var historySession = new PikafishEngineSession())
        {
            var historyAnalysis = historySession.FindBestMoveAsync(
                    executablePath,
                    historyBoard,
                    historySide,
                    1000,
                    CancellationToken.None,
                    history,
                    maximumDepth: 37,
                    arguments: new[]
                    {
                        "--fake-pikafish", "--expect-position", expectedPositionCommand,
                        "--expect-go", "go depth 37 movetime 1000"
                    })
                .GetAwaiter()
                .GetResult();
            if (historyAnalysis.BestMove != new ChessMove(64, 67))
                throw new InvalidOperationException(
                    "The engine did not accept the reconstructed game history in its position command.");
        }

        var restrictedMove = XiangqiEngine.LegalMoves(XiangqiEngine.StartingPosition(), 1)[1];
        using var session = new PikafishEngineSession();
        var restrictedAnalysis = session.FindBestMoveAsync(
                executablePath,
                XiangqiEngine.StartingPosition(),
                1,
                1000,
                CancellationToken.None,
                new[] { restrictedMove },
                arguments: new[] { "--fake-pikafish" })
            .GetAwaiter()
            .GetResult();
        if (restrictedAnalysis.BestMove != restrictedMove)
            throw new InvalidOperationException(
                "Pikafish root-move restrictions were not passed through its UCI search command.");
    }

    private static void TestPikafishSessionReuse()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-pikafish-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var startupCountPath = Path.Combine(directory, "starts.txt");
        var executablePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The test executable path was unavailable.");
        using var session = new PikafishEngineSession();
        var progressCount = 0;
        using var cancellation = new CancellationTokenSource();
        try
        {
            var invalidExecutablePath = Path.Combine(directory, "not-an-executable.txt");
            File.WriteAllText(invalidExecutablePath, "not an executable");
            var startupFailureReported = false;
            try
            {
                session.FindBestMoveAsync(
                        invalidExecutablePath,
                        XiangqiEngine.StartingPosition(),
                        1,
                        1000,
                        CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (PikafishEngineException)
            {
                startupFailureReported = true;
            }
            if (!startupFailureReported)
                throw new InvalidOperationException("An invalid engine executable did not report startup failure.");

            var wasCancelled = false;
            try
            {
                session.FindBestMoveAsync(
                        executablePath,
                        XiangqiEngine.StartingPosition(),
                        1,
                        1000,
                        cancellation.Token,
                        candidate =>
                        {
                            if (candidate.BestMove == new ChessMove(64, 67))
                            {
                                progressCount++;
                                cancellation.Cancel();
                            }
                        },
                        "--fake-pikafish",
                        startupCountPath,
                        "--delay-first")
                    .GetAwaiter()
                    .GetResult();
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
            }

            if (!wasCancelled)
                throw new InvalidOperationException("A cancelled Pikafish search did not stop.");

            for (var index = 0; index < 2; index++)
            {
                var analysis = session.FindBestMoveAsync(
                        executablePath,
                        XiangqiEngine.StartingPosition(),
                        1,
                        1000,
                        CancellationToken.None,
                        candidate =>
                        {
                            if (candidate.BestMove == new ChessMove(64, 67))
                                progressCount++;
                        },
                        "--fake-pikafish",
                        startupCountPath,
                        "--delay-first")
                    .GetAwaiter()
                    .GetResult();
                if (analysis.BestMove != new ChessMove(64, 67))
                    throw new InvalidOperationException("A reused Pikafish session returned an unexpected move.");
            }

            var startCount = File.ReadAllLines(startupCountPath).Length;
            if (startCount != 1 || progressCount != 3)
                throw new InvalidOperationException(
                    $"The UCI process was not reused or streamed both candidates (starts={startCount}, candidates={progressCount}).");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestPikafishSessionDisposal()
    {
        var directory = Path.Combine(
            TestTemporaryDirectoryRoot, $"china-chess-pikafish-dispose-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var startupCountPath = Path.Combine(directory, "starts.txt");
        var executablePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The test executable path was unavailable.");
        var session = new PikafishEngineSession();
        using var searchStarted = new ManualResetEventSlim();
        try
        {
            var search = session.FindBestMoveAsync(
                executablePath,
                XiangqiEngine.StartingPosition(),
                1,
                5000,
                CancellationToken.None,
                _ => searchStarted.Set(),
                "--fake-pikafish",
                startupCountPath,
                "--delay-first");
            if (!searchStarted.Wait(TimeSpan.FromSeconds(10)))
                throw new InvalidOperationException("The fake Pikafish search did not start in time.");

            var disposal = session.DisposeAsync().AsTask();
            if (!disposal.Wait(TimeSpan.FromSeconds(10)))
                throw new InvalidOperationException("Disposing the session did not stop its active search.");
            disposal.GetAwaiter().GetResult();

            var wasCancelled = false;
            try
            {
                search.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                wasCancelled = true;
            }
            if (!wasCancelled)
                throw new InvalidOperationException(
                    "Disposing the Pikafish session did not cancel its active search.");

            var disposedSearchRejected = false;
            try
            {
                session.FindBestMoveAsync(
                        executablePath,
                        XiangqiEngine.StartingPosition(),
                        1,
                        1000,
                        CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (ObjectDisposedException)
            {
                disposedSearchRejected = true;
            }
            if (!disposedSearchRejected)
                throw new InvalidOperationException(
                    "A disposed Pikafish session accepted a new search.");
        }
        finally
        {
            session.Dispose();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void RunFakePikafish(string[] args)
    {
        if (args.Length > 1)
            File.AppendAllText(args[1], "started" + Environment.NewLine);
        var delayFirstSearch = args.Contains("--delay-first", StringComparer.Ordinal);
        var waitingForStop = false;
        var activeMove = "b2e2";
        var expectedPosition =
            "position fen rnbakabnr/9/1c5c1/p1p1p1p1p/9/9/P1P1P1P1P/1C5C1/9/RNBAKABNR w - - 0 1";
        var expectedPositionIndex = Array.IndexOf(args, "--expect-position");
        if (expectedPositionIndex >= 0 && expectedPositionIndex + 1 < args.Length)
            expectedPosition = args[expectedPositionIndex + 1];
        var expectedGo = (string?)null;
        var expectedGoIndex = Array.IndexOf(args, "--expect-go");
        if (expectedGoIndex >= 0 && expectedGoIndex + 1 < args.Length)
            expectedGo = args[expectedGoIndex + 1];
        var receivedPosition = false;
        while (Console.ReadLine() is { } command)
        {
            if (command == "uci")
            {
                Console.WriteLine("id name Fake Pikafish");
                Console.WriteLine("uciok");
            }
            else if (command == "isready")
                Console.WriteLine("readyok");
            else if (command.StartsWith("position ", StringComparison.Ordinal))
                receivedPosition = command == expectedPosition;
            else if (command == "stop" && waitingForStop)
            {
                Console.WriteLine(receivedPosition ? $"bestmove {activeMove}" : "bestmove a0a0");
                waitingForStop = false;
            }
            else if (command.StartsWith("go ", StringComparison.Ordinal))
            {
                if (expectedGo is not null && command != expectedGo)
                    receivedPosition = false;
                var commandParts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var searchMovesIndex = Array.IndexOf(commandParts, "searchmoves");
                if (searchMovesIndex >= 0 && searchMovesIndex + 1 < commandParts.Length)
                    activeMove = commandParts[searchMovesIndex + 1];
                Console.WriteLine(receivedPosition
                    ? $"info depth 12 score mate 3 nodes 100 pv {activeMove}"
                    : "info depth 1 score cp 0 nodes 1 pv a0a0");
                if (delayFirstSearch)
                {
                    delayFirstSearch = false;
                    waitingForStop = true;
                }
                else
                    Console.WriteLine(receivedPosition ? $"bestmove {activeMove}" : "bestmove a0a0");
                Console.Out.Flush();
            }
            else if (command == "quit")
                return;
            Console.Out.Flush();
        }
    }

    private static void TestUpdateManifestValidation()
    {
        if (UpdateService.IncrementalManifestUrl !=
            "https://github.com/kongzzzzz2025-droid/cnxq/releases/latest/download/updates-latest-delta.json")
            throw new InvalidOperationException(
                "The incremental manifest URL does not match the stable GitHub Releases endpoint.");
        const string validJson =
            "{\"version\":\"1.2.3\",\"installerUrl\":\"https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v1.2.3/ChinaChessAssistant-1.2.3-Setup.exe\"," +
            "\"sha256\":\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\"," +
            "\"releaseNotes\":\"Bug fixes and improvements.\"}";
        var manifest = UpdateService.ParseManifest(System.Text.Encoding.UTF8.GetBytes(validJson));
        if (manifest.Version != "1.2.3" ||
            UpdateService.ParseVersion(manifest.Version) <= UpdateService.ParseVersion("1.2.2"))
            throw new InvalidOperationException("A valid release manifest or version comparison failed.");
        if (!UpdateService.IsNewerVersion("1.2.3", new Version(1, 2, 2)) ||
            UpdateService.IsNewerVersion("1.2.3", new Version(1, 2, 3)) ||
            UpdateService.IsNewerVersion("1.2.2", new Version(1, 2, 3)))
            throw new InvalidOperationException("Update availability did not use a strict version comparison.");

        AssertInvalid(validJson.Replace("https://github.com", "http://github.com", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace("kongzzzzz2025-droid/cnxq", "someoneelse/other", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(".exe", ".zip", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace("1.2.3", "1.2.3.4", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "bad", StringComparison.Ordinal));

        static void AssertInvalid(string json)
        {
            try
            {
                _ = UpdateService.ParseManifest(System.Text.Encoding.UTF8.GetBytes(json));
            }
            catch (Exception exception) when (exception is InvalidDataException or FormatException)
            {
                return;
            }
            throw new InvalidOperationException("An invalid or untrusted release manifest was accepted.");
        }
    }

    private static void TestIncrementalManifestValidation()
    {
        const string sha256 =
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var validJson =
            "{\"baseVersion\":\"1.2.2\",\"version\":\"1.2.3\",\"releaseNotes\":\"Incremental release.\",\"deletedFiles\":[],\"files\":[" +
            "{\"path\":\"Pikafish/pikafish.nnue\",\"sha256\":\"" + sha256 +
            "\",\"size\":12,\"url\":\"https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v1.2.3/update-" +
            sha256 + ".blob\"}]}";
        var manifest = UpdateService.ParseIncrementalManifest(Encoding.UTF8.GetBytes(validJson));
        if (manifest.BaseVersion != "1.2.2" || manifest.Version != "1.2.3" ||
            manifest.Files.Count != 1 || manifest.DeletedFiles.Count != 0)
            throw new InvalidOperationException("A valid incremental update manifest was not parsed.");

        AssertInvalid(validJson.Replace(
            "\"baseVersion\":\"1.2.2\"", "\"baseVersion\":\"1.2.3\"", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(
            "\"deletedFiles\":[]", "\"deletedFiles\":[\"Pikafish/pikafish.nnue\"]",
            StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(
            "\"deletedFiles\":[]", "\"deletedFiles\":[\"../outside\"]",
            StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(
            "Pikafish/pikafish.nnue", "../outside.nnue", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(
            "Pikafish/pikafish.nnue", "Data/settings.json", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace("github.com", "evil.example", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(
            "update-" + sha256,
            "update-" + new string('f', 64),
            StringComparison.Ordinal));
        AssertInvalid(validJson.Replace(".blob\"", ".blob?download=1\"", StringComparison.Ordinal));
        AssertInvalid(validJson.Replace("1.2.3", "1.2.3.4", StringComparison.Ordinal));
        AssertInvalid(
            "{\"baseVersion\":\"1.2.2\",\"version\":\"1.2.3\",\"releaseNotes\":\"x\",\"deletedFiles\":[],\"files\":[null]}");

        static void AssertInvalid(string json)
        {
            try
            {
                _ = UpdateService.ParseIncrementalManifest(Encoding.UTF8.GetBytes(json));
            }
            catch (Exception exception) when (
                exception is InvalidDataException or FormatException or ArgumentException)
            {
                return;
            }
            throw new InvalidOperationException("An invalid incremental update manifest was accepted.");
        }
    }

    private static void TestIncrementalCheckRejectsWrongBaseVersion()
    {
        var currentVersion = new UpdateService().CurrentVersion;
        var wrongBaseVersion = new Version(
            currentVersion.Major,
            currentVersion.Minor,
            Math.Max(0, currentVersion.Build - 1)).ToString(3);
        var targetVersion = new Version(
            currentVersion.Major,
            currentVersion.Minor,
            currentVersion.Build + 1).ToString(3);
        var manifestJson = JsonSerializer.Serialize(new
        {
            baseVersion = wrongBaseVersion,
            version = targetVersion,
            releaseNotes = "Incremental release.",
            files = Array.Empty<object>(),
            deletedFiles = Array.Empty<string>()
        });
        using var client = new HttpClient(new FixedResponseHandler(
            Encoding.UTF8.GetBytes(manifestJson)));
        try
        {
            new UpdateService(manifestClient: client)
                .CheckForIncrementalUpdateAsync()
                .GetAwaiter().GetResult();
            throw new InvalidOperationException(
                "An update based on a different installed version was accepted.");
        }
        catch (InvalidDataException exception) when (
            exception.Message.Contains("请先安装对应的完整安装包", StringComparison.Ordinal))
        {
        }
    }

    private static void TestIncrementalDownloadOnlyChangedFiles()
    {
        var unchangedPayload = Encoding.UTF8.GetBytes("unchanged");
        var changedPayload = Encoding.UTF8.GetBytes("new contents");
        var changedHash = Convert.ToHexString(SHA256.HashData(changedPayload));
        var installRoot = Path.Combine(
            TestTemporaryDirectoryRoot, $"china-chess-incremental-{Guid.NewGuid():N}");
        var stageRoot = Path.Combine(installRoot, "Data", "Updates", "staging", Guid.NewGuid().ToString("N"));
        var unchangedPath = Path.Combine(installRoot, "ChinaChessAssistant.dll");
        Directory.CreateDirectory(installRoot);
        File.WriteAllBytes(unchangedPath, unchangedPayload);
        var handler = new FixedResponseHandler(changedPayload);
        using var client = new HttpClient(handler);
        var service = new UpdateService(installerClient: client);
        var manifest = new IncrementalReleaseManifest(
            "1.2.2",
            "1.2.3",
            "Incremental release.",
            new[]
            {
                new IncrementalFileManifest(
                    "Pikafish/pikafish.nnue", changedHash, changedPayload.Length,
                    CreateGitHubUpdateAssetUrl(changedHash)),
                new IncrementalFileManifest(
                    "Assets/shared.nnue", changedHash, changedPayload.Length,
                    CreateGitHubUpdateAssetUrl(changedHash))
            },
            Array.Empty<string>());
        var progress = new RecordingProgress<InstallerDownloadProgress>();
        try
        {
            var unsafeStageRoot = Path.Combine(installRoot, "outside-staging");
            try
            {
                service.DownloadChangedFilesAsync(manifest, installRoot, unsafeStageRoot)
                    .GetAwaiter().GetResult();
                throw new InvalidOperationException(
                    "Incremental files were allowed to stage outside Data\\Updates.");
            }
            catch (InvalidDataException)
            {
                if (Directory.Exists(unsafeStageRoot))
                    throw new InvalidOperationException(
                        "A rejected staging path was created.");
            }

            var downloadedBytes = service.DownloadChangedFilesAsync(
                    manifest, installRoot, stageRoot, progress: progress)
                .GetAwaiter().GetResult();
            var stagedChangedFile = Path.Combine(
                stageRoot, "files", "Pikafish", "pikafish.nnue");
            var stagedDuplicateBlob = Path.Combine(stageRoot, "files", "Assets", "shared.nnue");
            if (downloadedBytes != changedPayload.Length ||
                manifest.Files.Count != 2 ||
                handler.RequestCount != 1 ||
                !File.Exists(stagedChangedFile) ||
                !File.Exists(stagedDuplicateBlob) ||
                File.Exists(Path.Combine(stageRoot, "files", "ChinaChessAssistant.dll")) ||
                File.Exists(Path.Combine(stageRoot, "files", "pikafish.nnue")) ||
                !File.ReadAllBytes(stagedChangedFile).SequenceEqual(changedPayload) ||
                !File.ReadAllBytes(stagedDuplicateBlob).SequenceEqual(changedPayload) ||
                !File.ReadAllBytes(unchangedPath).SequenceEqual(unchangedPayload) ||
                progress.Values.Count == 0 || !progress.Values[^1].IsVerifying)
                throw new InvalidOperationException(
                    "Incremental update downloaded or staged unchanged files.");
        }
        finally
        {
            if (Directory.Exists(installRoot))
                Directory.Delete(installRoot, recursive: true);
        }
    }

    private static void TestIncrementalHashMismatchCleansStaging()
    {
        var payload = Encoding.UTF8.GetBytes("unexpected contents");
        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("expected")));
        var installRoot = Path.Combine(
            TestTemporaryDirectoryRoot, $"china-chess-incremental-hash-{Guid.NewGuid():N}");
        var stageRoot = Path.Combine(installRoot, "Data", "Updates", "staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(installRoot);
        using var client = new HttpClient(new FixedResponseHandler(payload));
        var manifest = new IncrementalReleaseManifest(
            "1.2.2",
            "1.2.3",
            "Incremental release.",
            new[]
            {
                new IncrementalFileManifest(
                    "ChinaChessAssistant.dll", expectedHash, payload.Length,
                    CreateGitHubUpdateAssetUrl(expectedHash))
            },
            Array.Empty<string>());
        try
        {
            try
            {
                new UpdateService(installerClient: client)
                    .DownloadChangedFilesAsync(manifest, installRoot, stageRoot)
                    .GetAwaiter().GetResult();
                throw new InvalidOperationException("An incremental file with a bad SHA-256 was accepted.");
            }
            catch (InvalidDataException)
            {
                if (Directory.Exists(stageRoot))
                    throw new InvalidOperationException(
                        "A failed incremental update left untrusted staged files behind.");
            }
        }
        finally
        {
            if (Directory.Exists(installRoot))
                Directory.Delete(installRoot, recursive: true);
        }
    }

    private static void TestUpdateHelperAppliesIncrementalFilesAndPreservesData()
    {
        var installRoot = Path.Combine(
            TestTemporaryDirectoryRoot, $"china-chess-helper-apply-{Guid.NewGuid():N}");
        var updatesRoot = Path.Combine(installRoot, "Data", "Updates");
        var installedManifestPath = Path.Combine(updatesRoot, "installed-manifest.json");
        var stageRoot = Path.Combine(updatesRoot, "staging", Guid.NewGuid().ToString("N"));
        var originalApp = Encoding.UTF8.GetBytes("original application file");
        var updatedApp = Encoding.UTF8.GetBytes("updated application file");
        var newRuntimeFile = Encoding.UTF8.GetBytes("new runtime file");
        var removedRuntimePath = Path.Combine(installRoot, "runtime", "removed-runtime.dll");
        var userDataPath = Path.Combine(installRoot, "Data", "engine-settings.json");
        Directory.CreateDirectory(installRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(removedRuntimePath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(userDataPath)!);
        File.WriteAllBytes(Path.Combine(installRoot, "ChinaChessAssistant.dll"), originalApp);
        File.WriteAllBytes(removedRuntimePath, Encoding.UTF8.GetBytes("retired runtime file"));
        File.WriteAllText(userDataPath, "{\"engine\":\"user-choice\"}");

        var previousManifest = new ChinaChessUpdater.InstalledReleaseManifest("1.0.0");
        var nextFiles = new[]
        {
            CreateUpdateManifestFile("ChinaChessAssistant.dll", updatedApp),
            CreateUpdateManifestFile("runtime/new-runtime.dll", newRuntimeFile)
        };
        var nextManifest = new ChinaChessUpdater.ReleaseManifest(
            "1.0.0",
            "1.0.1",
            "Updated release.",
            nextFiles,
            new[] { "runtime/removed-runtime.dll" });
        Directory.CreateDirectory(updatesRoot);
        File.WriteAllText(installedManifestPath, JsonSerializer.Serialize(previousManifest));
        WriteStagedRelease(stageRoot, nextManifest,
            ("ChinaChessAssistant.dll", updatedApp),
            ("runtime/new-runtime.dll", newRuntimeFile));

        try
        {
            _ = ChinaChessUpdater.Program.ApplyUpdate(
                installRoot, stageRoot, installedManifestPath);
            var installed = JsonSerializer.Deserialize<ChinaChessUpdater.InstalledReleaseManifest>(
                File.ReadAllText(installedManifestPath));
            var actionRecord = JsonSerializer.Deserialize<ChinaChessUpdater.UpdateActionRecord>(
                File.ReadAllText(Path.Combine(updatesRoot, "last-update-actions.json")),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (installed?.Version != "1.0.1" ||
                !File.ReadAllBytes(Path.Combine(installRoot, "ChinaChessAssistant.dll"))
                    .SequenceEqual(updatedApp) ||
                !File.ReadAllBytes(Path.Combine(installRoot, "runtime", "new-runtime.dll"))
                    .SequenceEqual(newRuntimeFile) ||
                File.Exists(removedRuntimePath) ||
                actionRecord?.FromVersion != "1.0.0" ||
                actionRecord.ToVersion != "1.0.1" ||
                !actionRecord.AddedFiles.SequenceEqual(new[] { "runtime/new-runtime.dll" }) ||
                !actionRecord.UpdatedFiles.SequenceEqual(new[] { "ChinaChessAssistant.dll" }) ||
                !actionRecord.DeletedFiles.SequenceEqual(new[] { "runtime/removed-runtime.dll" }) ||
                File.ReadAllText(userDataPath) != "{\"engine\":\"user-choice\"}")
                throw new InvalidOperationException(
                    "The update helper did not apply and record file operations while preserving Data.");
        }
        finally
        {
            if (Directory.Exists(installRoot))
                Directory.Delete(installRoot, recursive: true);
        }
    }

    private static void TestUpdateHelperRejectsWrongBaseVersion()
    {
        var installRoot = Path.Combine(
            TestTemporaryDirectoryRoot, $"china-chess-helper-base-{Guid.NewGuid():N}");
        var updatesRoot = Path.Combine(installRoot, "Data", "Updates");
        var installedManifestPath = Path.Combine(updatesRoot, "installed-manifest.json");
        var stageRoot = Path.Combine(updatesRoot, "staging", Guid.NewGuid().ToString("N"));
        var originalApp = Encoding.UTF8.GetBytes("original application file");
        Directory.CreateDirectory(installRoot);
        Directory.CreateDirectory(updatesRoot);
        File.WriteAllBytes(Path.Combine(installRoot, "ChinaChessAssistant.dll"), originalApp);
        File.WriteAllText(
            installedManifestPath,
            JsonSerializer.Serialize(new ChinaChessUpdater.InstalledReleaseManifest("1.0.0")));
        var manifest = new ChinaChessUpdater.ReleaseManifest(
            "0.9.9",
            "1.0.1",
            "Wrong base.",
            Array.Empty<ChinaChessUpdater.ManifestFile>(),
            Array.Empty<string>());
        WriteStagedRelease(stageRoot, manifest);

        try
        {
            try
            {
                _ = ChinaChessUpdater.Program.ApplyUpdate(
                    installRoot, stageRoot, installedManifestPath);
                throw new InvalidOperationException("An update with the wrong base version was accepted.");
            }
            catch (InvalidDataException)
            {
                if (!File.ReadAllBytes(Path.Combine(installRoot, "ChinaChessAssistant.dll"))
                        .SequenceEqual(originalApp))
                    throw new InvalidOperationException(
                        "A rejected update changed installed files.");
            }
        }
        finally
        {
            if (Directory.Exists(installRoot))
                Directory.Delete(installRoot, recursive: true);
        }
    }

    private static void TestUpdateHelperRollsBackPartialFailure()
    {
        var installRoot = Path.Combine(
            TestTemporaryDirectoryRoot, $"china-chess-helper-rollback-{Guid.NewGuid():N}");
        var updatesRoot = Path.Combine(installRoot, "Data", "Updates");
        var installedManifestPath = Path.Combine(updatesRoot, "installed-manifest.json");
        var stageRoot = Path.Combine(updatesRoot, "staging", Guid.NewGuid().ToString("N"));
        var originalApp = Encoding.UTF8.GetBytes("original application file");
        var updatedApp = Encoding.UTF8.GetBytes("updated application file");
        var blockedFilePayload = Encoding.UTF8.GetBytes("blocked staged file");
        var userDataPath = Path.Combine(installRoot, "Data", "engine-settings.json");
        Directory.CreateDirectory(Path.Combine(installRoot, "blocked", "runtime.dll"));
        Directory.CreateDirectory(Path.GetDirectoryName(userDataPath)!);
        File.WriteAllBytes(Path.Combine(installRoot, "ChinaChessAssistant.dll"), originalApp);
        File.WriteAllText(userDataPath, "{\"engine\":\"user-choice\"}");

        var previousManifest = new ChinaChessUpdater.InstalledReleaseManifest("1.0.0");
        var nextFiles = new[]
        {
            CreateUpdateManifestFile("ChinaChessAssistant.dll", updatedApp),
            CreateUpdateManifestFile("blocked/runtime.dll", blockedFilePayload)
        };
        var nextManifest = new ChinaChessUpdater.ReleaseManifest(
            "1.0.0", "1.0.1", "Updated release.", nextFiles, Array.Empty<string>());
        Directory.CreateDirectory(updatesRoot);
        File.WriteAllText(installedManifestPath, JsonSerializer.Serialize(previousManifest));
        WriteStagedRelease(stageRoot, nextManifest,
            ("ChinaChessAssistant.dll", updatedApp),
            ("blocked/runtime.dll", blockedFilePayload));

        try
        {
            try
            {
                _ = ChinaChessUpdater.Program.ApplyUpdate(
                    installRoot, stageRoot, installedManifestPath);
                throw new InvalidOperationException(
                    "The update helper unexpectedly replaced a directory with a file.");
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException)
            {
                var installed = JsonSerializer.Deserialize<ChinaChessUpdater.InstalledReleaseManifest>(
                    File.ReadAllText(installedManifestPath));
                if (installed?.Version != "1.0.0" ||
                    !File.ReadAllBytes(Path.Combine(installRoot, "ChinaChessAssistant.dll"))
                        .SequenceEqual(originalApp) ||
                    File.ReadAllText(userDataPath) != "{\"engine\":\"user-choice\"}")
                    throw new InvalidOperationException(
                        "The update helper failed to restore prior files after a partial update.");
            }
        }
        finally
        {
            if (Directory.Exists(installRoot))
                Directory.Delete(installRoot, recursive: true);
        }
    }

    private static ChinaChessUpdater.ManifestFile CreateUpdateManifestFile(
        string path, byte[] payload)
    {
        var sha256 = Convert.ToHexString(SHA256.HashData(payload));
        return new ChinaChessUpdater.ManifestFile(
            path,
            sha256,
            payload.Length,
            CreateGitHubUpdateAssetUrl(sha256));
    }

    private static string CreateGitHubUpdateAssetUrl(string sha256, string version = "1.2.3") =>
        $"https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v{version}/update-{sha256.ToLowerInvariant()}.blob";

    private static void WriteStagedRelease(
        string stageRoot,
        ChinaChessUpdater.ReleaseManifest manifest,
        params (string Path, byte[] Contents)[] stagedFiles)
    {
        Directory.CreateDirectory(stageRoot);
        foreach (var (relativePath, contents) in stagedFiles)
        {
            var path = Path.Combine(
                stageRoot,
                "files",
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, contents);
        }
        File.WriteAllText(
            Path.Combine(stageRoot, "release-manifest.json"),
            JsonSerializer.Serialize(manifest));
    }

    private static void TestLatestUpdateCheckIsSilent()
    {
        var updateService = new UpdateService();
        var version = updateService.CurrentVersion.ToString(3);
        var manifestJson = JsonSerializer.Serialize(new
        {
            baseVersion = "1.0.0",
            version,
            releaseNotes = "Current release.",
            deletedFiles = Array.Empty<string>(),
            files = new[]
            {
                new
                {
                    path = "ChinaChessAssistant.dll",
                    sha256 = new string('0', 64),
                    size = 1,
                    url = CreateGitHubUpdateAssetUrl(new string('0', 64), version)
                }
            }
        });
        using var client = new HttpClient(new FixedResponseHandler(
            System.Text.Encoding.UTF8.GetBytes(manifestJson)));
        updateService = new UpdateService(manifestClient: client);
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(
                TestTemporaryDirectoryRoot, $"china-chess-latest-check-{Guid.NewGuid():N}.json")),
            updateService);

        try
        {
            var checkMethod = typeof(MainWindow).GetMethod(
                "CheckForUpdatesAsync", System.Reflection.BindingFlags.Instance |
                                        System.Reflection.BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("The update check method was not found.");
            var checkTask = checkMethod.Invoke(window, new object[] { true }) as Task
                ?? throw new InvalidOperationException("The update check did not return a task.");
            checkTask.GetAwaiter().GetResult();

            var status = window.FindName("UpdateStatusText") as System.Windows.Controls.TextBlock
                ?? throw new InvalidOperationException("The update footer status was not found.");
            if (status.Text != $"v{version} · 已是最新")
                throw new InvalidOperationException("The latest-version status was not displayed.");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TestSingleInstanceGuard()
    {
        var name = $@"Local\ChinaChessAssistant.Tests-{Guid.NewGuid():N}";
        using var first = new SingleInstanceGuard(name);
        using var second = new SingleInstanceGuard(name);
        if (!first.IsFirstInstance || second.IsFirstInstance)
            throw new InvalidOperationException("The single-instance guard did not reject a second process.");
    }

    private static void TestUpdateInstallerUriValidation()
    {
        var manifest = new ReleaseManifest(
            "1.2.3",
            "https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v1.2.3/ChinaChessAssistant-1.2.3-Setup.exe",
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            "Bug fixes and improvements.");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-update-uri-{Guid.NewGuid():N}");
        try
        {
            try
            {
                _ = new UpdateService().DownloadInstallerAsync(
                    manifest, directory, cancellation.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                return;
            }

            throw new InvalidOperationException(
                "The installer download did not stop after cancellation.");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUpdateInstallerDownloadProgress()
    {
        var payload = Enumerable.Range(0, 250_000)
                .Select(index => (byte)(index % 251))
                .ToArray();
        var manifest = new ReleaseManifest(
                "1.2.3",
                "https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v1.2.3/ChinaChessAssistant-1.2.3-Setup.exe",
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)),
                "Test installer.");
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-update-progress-{Guid.NewGuid():N}");
        using var client = new HttpClient(new FixedResponseHandler(payload));
        var progress = new RecordingProgress<InstallerDownloadProgress>();
        try
        {
                var installerPath = new UpdateService(installerClient: client)
                    .DownloadInstallerAsync(manifest, directory, progress: progress)
                    .GetAwaiter()
                    .GetResult();
                var bytes = File.ReadAllBytes(installerPath);
                if (!bytes.SequenceEqual(payload) ||
                    progress.Values.Count < 2 ||
                    progress.Values[0].BytesReceived != 0 ||
                    progress.Values[^1].BytesReceived != payload.Length ||
                    progress.Values[^1].TotalBytes != payload.Length ||
                    !progress.Values[^1].IsVerifying)
                    throw new InvalidOperationException(
                        "The installer download did not report progress through SHA-256 verification.");
        }
        finally
        {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUpdateInstallerPauseResumeAndCancel()
    {
        var payload = Enumerable.Range(0, 250_000)
            .Select(index => (byte)(index % 251))
            .ToArray();
        var manifest = new ReleaseManifest(
            "1.2.3",
            "https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v1.2.3/ChinaChessAssistant-1.2.3-Setup.exe",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)),
            "Test installer.");
        using var client = new HttpClient(new FixedResponseHandler(payload));
        var service = new UpdateService(installerClient: client);
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-update-control-{Guid.NewGuid():N}");
        try
        {
            using (var control = new InstallerDownloadControl())
            {
                var progress = new RecordingProgress<InstallerDownloadProgress>();
                control.Pause();
                var download = service.DownloadInstallerAsync(
                    manifest, directory, progress: progress, control: control);
                if (download.IsCompleted)
                    throw new InvalidOperationException("The installer download did not pause before reading data.");

                control.Resume();
                var installerPath = download.GetAwaiter().GetResult();
                if (!File.ReadAllBytes(installerPath).SequenceEqual(payload) ||
                    control.IsPaused ||
                    !control.IsVerifying ||
                    control.TryCancel())
                    throw new InvalidOperationException(
                        "The installer download did not resume and enter a non-cancelable verification phase.");

                File.Delete(installerPath);
            }

            using (var control = new InstallerDownloadControl())
            {
                control.Pause();
                var download = service.DownloadInstallerAsync(
                    manifest, directory, control: control);
                if (!control.TryCancel())
                    throw new InvalidOperationException("The active installer download could not be canceled.");

                try
                {
                    download.GetAwaiter().GetResult();
                    throw new InvalidOperationException("The canceled installer download completed successfully.");
                }
                catch (OperationCanceledException)
                {
                    if (Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any())
                        throw new InvalidOperationException(
                            "Canceling an installer download left an incomplete installer file behind.");
                }
            }
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUpdateInstallerHashMismatchCleansPartialFile()
    {
        var payload = Enumerable.Range(0, 256)
            .Select(index => (byte)index)
            .ToArray();
        var manifest = new ReleaseManifest(
            "1.2.3",
            "https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v1.2.3/ChinaChessAssistant-1.2.3-Setup.exe",
            new string('0', 64),
            "Test installer.");
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-update-hash-{Guid.NewGuid():N}");
        using var client = new HttpClient(new FixedResponseHandler(payload));
        try
        {
            try
            {
                new UpdateService(installerClient: client)
                    .DownloadInstallerAsync(manifest, directory)
                    .GetAwaiter()
                    .GetResult();
                throw new InvalidOperationException("The installer with an incorrect SHA-256 was accepted.");
            }
            catch (InvalidDataException)
            {
                if (Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any())
                    throw new InvalidOperationException(
                        "A failed installer hash verification left an untrusted file behind.");
            }
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUpdateDownloadProgressPresentation()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-update-ui-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var control = new InstallerDownloadControl();
        InstallerDownloadControl? cancellationControl = null;
        try
        {
                var progressBar = window.FindName("UpdateDownloadProgressBar")
                    as System.Windows.Controls.ProgressBar
                    ?? throw new InvalidOperationException("The update progress bar was not found.");
                var updateStatus = window.FindName("UpdateStatusText")
                    as System.Windows.Controls.TextBlock
                    ?? throw new InvalidOperationException("The update status text was not found.");
                var pauseButton = window.FindName("PauseUpdateDownloadButton")
                    as System.Windows.Controls.Button
                    ?? throw new InvalidOperationException("The update pause button was not found.");
                var cancelButton = window.FindName("CancelUpdateDownloadButton")
                    as System.Windows.Controls.Button
                    ?? throw new InvalidOperationException("The update cancel button was not found.");
                var showProgress = typeof(MainWindow).GetMethod("ShowUpdateDownloadProgress", flags)!;
                typeof(MainWindow).GetField("updateDownloadInProgress", flags)!.SetValue(window, true);
                typeof(MainWindow).GetField("activeUpdateDownloadControl", flags)!
                    .SetValue(window, control);
                var downloadProgress = new InstallerDownloadProgress(5_242_880, 10_485_760, 7_168);
                showProgress.Invoke(window, new object[] { downloadProgress });
                if (progressBar.Visibility != Visibility.Visible ||
                    Math.Abs(progressBar.Value - 50) > 0.1 ||
                    !updateStatus.Text.Contains("50%", StringComparison.Ordinal) ||
                    !updateStatus.Text.Contains("7.0 KB/s", StringComparison.Ordinal) ||
                    pauseButton.Visibility != Visibility.Visible ||
                    cancelButton.Visibility != Visibility.Visible ||
                    !window.MonitorButton.IsEnabled)
                    throw new InvalidOperationException(
                        "The update progress controls did not display a known-size download consistently.");

                typeof(MainWindow).GetMethod("PauseUpdateDownload_Click", flags)!
                    .Invoke(window, new object[] { window, new RoutedEventArgs() });
                if (!control.IsPaused ||
                    !pauseButton.Content.ToString()!.Contains("继续", StringComparison.Ordinal) ||
                    !updateStatus.Text.Contains("暂停", StringComparison.Ordinal))
                    throw new InvalidOperationException("The update download pause control did not enter its paused state.");

                typeof(MainWindow).GetMethod("PauseUpdateDownload_Click", flags)!
                    .Invoke(window, new object[] { window, new RoutedEventArgs() });
                if (control.IsPaused || !pauseButton.Content.ToString()!.Contains("暂停", StringComparison.Ordinal))
                    throw new InvalidOperationException("The update download resume control did not resume the download.");

                showProgress.Invoke(window, new object[] { new InstallerDownloadProgress(2_097_152, null) });
                if (!progressBar.IsIndeterminate ||
                    !updateStatus.ToolTip!.ToString()!.Contains("2.0 MB", StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "An update with unknown content length did not show indeterminate progress.");

                control.BeginVerification();
                showProgress.Invoke(window, new object[]
                {
                    new InstallerDownloadProgress(10_485_760, 10_485_760, IsVerifying: true)
                });
                if (pauseButton.IsEnabled || cancelButton.IsEnabled ||
                    !updateStatus.Text.Contains("校验", StringComparison.Ordinal) ||
                    control.TryCancel())
                    throw new InvalidOperationException(
                        "The completed download remained pausable or cancelable during verification.");

                typeof(MainWindow).GetMethod("ResetUpdateDownloadProgress", flags)!.Invoke(window, null);
                if (progressBar.Visibility != Visibility.Collapsed || progressBar.Value != 0 ||
                    progressBar.IsIndeterminate ||
                    pauseButton.Visibility != Visibility.Collapsed ||
                    cancelButton.Visibility != Visibility.Collapsed)
                    throw new InvalidOperationException("The update progress indicator did not reset after completion.");

                cancellationControl = new InstallerDownloadControl();
                typeof(MainWindow).GetField("activeUpdateDownloadControl", flags)!
                    .SetValue(window, cancellationControl);
                typeof(MainWindow).GetField("updateDownloadInProgress", flags)!.SetValue(window, true);
                showProgress.Invoke(window, new object[] { downloadProgress });
                typeof(MainWindow).GetMethod("CancelUpdateDownload_Click", flags)!
                    .Invoke(window, new object[] { window, new RoutedEventArgs() });
                if (!cancellationControl.IsCancellationRequested ||
                    cancelButton.IsEnabled ||
                    !updateStatus.Text.Contains("取消", StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "The update cancel button did not cancel and report the active download.");
        }
        finally
        {
                typeof(MainWindow).GetMethod("ResetUpdateDownloadProgress", flags)!.Invoke(window, null);
                typeof(MainWindow).GetField("activeUpdateDownloadControl", flags)!
                    .SetValue(window, null);
                control.Dispose();
                cancellationControl?.Dispose();
                var closeFrame = new System.Windows.Threading.DispatcherFrame();
                window.Closed += (_, _) => closeFrame.Continue = false;
                window.Close();
                System.Windows.Threading.Dispatcher.PushFrame(closeFrame);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUpdateCannotCloseDuringDownload()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-update-close-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var updateCancellation = (CancellationTokenSource)typeof(MainWindow)
            .GetField("updateCheckCancellation", flags)!.GetValue(window)!;
        try
        {
            typeof(MainWindow).GetField("updateDownloadInProgress", flags)!.SetValue(window, true);
            var closingEvent = typeof(MainWindow).GetMethod("MainWindow_Closing", flags)!;
            var closingArgs = new System.ComponentModel.CancelEventArgs();
            closingEvent.Invoke(window, new object?[] { window, closingArgs });
            if (!closingArgs.Cancel || updateCancellation.IsCancellationRequested)
                throw new InvalidOperationException(
                    "Closing the main window was not blocked while downloading or verifying an update.");
        }
        finally
        {
            typeof(MainWindow).GetField("updateDownloadInProgress", flags)!.SetValue(window, false);
            var closeFrame = new System.Windows.Threading.DispatcherFrame();
            window.Closed += (_, _) => closeFrame.Continue = false;
            window.Close();
            System.Windows.Threading.Dispatcher.PushFrame(closeFrame);
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestEngineSettingsStore()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-engine-settings-{Guid.NewGuid():N}");
        var settingsPath = Path.Combine(directory, "engine-settings.json");
        var defaultDirectory = Path.Combine(directory, "Pikafish");
        var defaultEnginePath = Path.Combine(defaultDirectory, "pikafish.exe");
        var store = new EngineSettingsStore(settingsPath, defaultDirectory);
        try
        {
            var processDirectory = Environment.ProcessPath is { } processPath
                ? Path.GetDirectoryName(Path.GetFullPath(processPath)) ?? AppContext.BaseDirectory
                : AppContext.BaseDirectory;
            if (EngineSettingsStore.DefaultPikafishExecutablePath !=
                Path.Combine(processDirectory, "pikafish.exe"))
                throw new InvalidOperationException("The default Pikafish path is not beside the running application.");

            if (store.Load().PikafishExecutablePath != defaultEnginePath ||
                store.Load().ThinkingTimeSeconds != EngineSettingsStore.DefaultThinkingTimeSeconds ||
                store.Load().AnalysisFontSize != EngineSettingsStore.DefaultAnalysisFontSize)
                throw new InvalidOperationException("Missing engine settings did not select the default Pikafish path.");

            Directory.CreateDirectory(directory);
            Directory.CreateDirectory(defaultDirectory);
            File.WriteAllText(defaultEnginePath, "bundled");
            File.WriteAllText(settingsPath, """{"PikafishExecutablePath":null}""");
            if (store.Load().PikafishExecutablePath != defaultEnginePath ||
                store.Load().AnalysisFontSize != EngineSettingsStore.DefaultAnalysisFontSize)
                throw new InvalidOperationException("Legacy settings did not migrate to the default Pikafish path.");

            File.WriteAllText(settingsPath, """{"PikafishExecutablePath":"pikafish.exe"}""");
            if (store.Load().PikafishExecutablePath != Path.GetFullPath(defaultEnginePath))
                throw new InvalidOperationException(
                    "A relative engine path was not resolved against the application directory.");

            var enginePath = Path.Combine(directory, "pikafish.exe");
            File.WriteAllText(enginePath, "custom");
            store.Save(
                enginePath,
                thinkingTimeSeconds: 7,
                cleanupBeforeStartup: true,
                analysisFontSize: 20);
            if (store.Load().PikafishExecutablePath != Path.GetFullPath(enginePath))
                throw new InvalidOperationException("The selected Pikafish path was not persisted.");
            if (store.Load() is not
                { ThinkingTimeSeconds: 7, CleanupBeforeStartup: true, AnalysisFontSize: 20 })
                throw new InvalidOperationException(
                    "The selected thinking time, startup cleanup preference, and display size were not persisted.");
            if (Directory.EnumerateFiles(directory, ".engine-settings.json.*.tmp").Any())
                throw new InvalidOperationException(
                    "Saving engine settings left a temporary file behind.");

            using (new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try
                {
                    store.Save(null, thinkingTimeSeconds: 6, cleanupBeforeStartup: false);
                    throw new InvalidOperationException(
                        "Engine settings were replaced while the destination was exclusively locked.");
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                }
            }
            if (store.Load().PikafishExecutablePath != Path.GetFullPath(enginePath) ||
                store.Load().ThinkingTimeSeconds != 7 ||
                !store.Load().CleanupBeforeStartup ||
            store.Load().AnalysisFontSize != 20 ||
                Directory.EnumerateFiles(directory, ".engine-settings.json.*.tmp").Any())
                throw new InvalidOperationException(
                    "A failed engine settings save damaged the previous settings or left a temporary file.");

            File.Delete(enginePath);
            var recoveredSettings = store.Load(out var warning);
            if (recoveredSettings.PikafishExecutablePath != defaultEnginePath ||
                string.IsNullOrWhiteSpace(warning))
                throw new InvalidOperationException(
                    "A missing saved engine did not report and recover to the application-directory engine.");

            store.Save(
                null,
                thinkingTimeSeconds: 7,
                cleanupBeforeStartup: true,
                analysisFontSize: 11);
            if (store.Load() is not
                {
                    PikafishExecutablePath: null,
                    UseBuiltInEngine: true,
                    ThinkingTimeSeconds: 7,
                    CleanupBeforeStartup: true,
                    AnalysisFontSize: 11
                })
                throw new InvalidOperationException("Explicit built-in engine selection was not persisted.");
            var invalidThinkingTimeRejected = false;
            try
            {
                store.Save(null, thinkingTimeSeconds: 11, cleanupBeforeStartup: false);
            }
            catch (ArgumentOutOfRangeException)
            {
                invalidThinkingTimeRejected = true;
            }
            if (!invalidThinkingTimeRejected ||
                store.Load().ThinkingTimeSeconds != 7 ||
                store.Load().AnalysisFontSize != 11)
                throw new InvalidOperationException(
                    "Out-of-range thinking time was saved or damaged the previous setting.");
            var invalidAnalysisFontSizeRejected = false;
            try
            {
                store.Save(
                    null,
                    thinkingTimeSeconds: 7,
                    cleanupBeforeStartup: true,
                    analysisFontSize: 14);
            }
            catch (ArgumentOutOfRangeException)
            {
                invalidAnalysisFontSizeRejected = true;
            }
            if (!invalidAnalysisFontSizeRejected || store.Load().AnalysisFontSize != 11)
                throw new InvalidOperationException(
                    "An unsupported analysis font size was saved or damaged the previous setting.");
            if (!store.Load().CleanupBeforeStartup)
                throw new InvalidOperationException(
                    "Saving an invalid thinking time changed the startup cleanup preference.");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestThinkingTimeSettingControls()
    {
        if (MainWindow.GetThinkingTimeDisplayText(4) != "快速思考 · 4秒")
            throw new InvalidOperationException("A setting below five seconds must be labeled quick thinking.");
        if (MainWindow.GetThinkingTimeDisplayText(5) != "标准思考 · 5秒")
            throw new InvalidOperationException("A five-second setting must be labeled standard thinking.");
        if (MainWindow.GetThinkingTimeDisplayText(6) != "深度思考 · 6秒")
            throw new InvalidOperationException("A setting above five seconds must be labeled deep thinking.");

        var positionPath = Path.Combine(
            TestTemporaryDirectoryRoot,
            $"thinking-time-position-{Guid.NewGuid():N}.json");
        var window = new MainWindow(new PositionRecordStore(positionPath));
        var flags = System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic;
        var settingsStore = (EngineSettingsStore)typeof(MainWindow)
            .GetField("engineSettingsStore", flags)!
            .GetValue(window)!;
        var settingsPath = (string)typeof(EngineSettingsStore)
            .GetField("path", flags)!
            .GetValue(settingsStore)!;
        try
        {
            var slider = window.FindName("ThinkingTimeSlider")
                as System.Windows.Controls.Slider
                ?? throw new InvalidOperationException("The thinking-time slider was not found.");
            var cleanupCheckBox = window.FindName("StartupCleanupCheckBox")
                as System.Windows.Controls.CheckBox
                ?? throw new InvalidOperationException("The startup cleanup option was not found.");
            cleanupCheckBox.IsChecked = true;
            slider.Value = 4;
            slider.Value = 5;
            slider.Value = 6;

            if (settingsStore.Load().ThinkingTimeSeconds != 6 ||
                !settingsStore.Load().CleanupBeforeStartup ||
                (int)typeof(MainWindow).GetField("thinkingTimeSeconds", flags)!
                    .GetValue(window)! != 6)
                throw new InvalidOperationException(
                    "Changing the thinking-time slider did not persist and apply the selected search cap.");
        }
        finally
        {
            window.Close();
            if (File.Exists(positionPath))
                File.Delete(positionPath);
            var settingsDirectory = Path.GetDirectoryName(settingsPath);
            if (settingsDirectory is not null && Directory.Exists(settingsDirectory))
                Directory.Delete(settingsDirectory, recursive: true);
        }
    }

    private static void TestAppDataStorage()
    {
        var applicationDataDirectory = Path.Combine(AppContext.BaseDirectory, "Data");
        if (AppDataStorage.DataDirectory != applicationDataDirectory ||
            AppDataStorage.EngineSettingsPath != Path.Combine(applicationDataDirectory, "engine-settings.json") ||
            AppDataStorage.LastUpdateActionsPath != Path.Combine(
                applicationDataDirectory, "Updates", "last-update-actions.json") ||
            AppDataStorage.PositionRecordPath != Path.Combine(
                applicationDataDirectory, "last-confirmed-position.json") ||
            AppDataStorage.BoardScanLogPath != Path.Combine(
                applicationDataDirectory, "Diagnostics", "board-scan.log"))
            throw new InvalidOperationException("Runtime data paths are not rooted under the application installation.");

        var now = DateTime.UtcNow;
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-storage-{Guid.NewGuid():N}");
        var legacyDirectory = Path.Combine(directory, "legacy");
        var dataDirectory = Path.Combine(directory, "Data");
        var oldTimestamp = now.AddDays(-3);
        var legacyEngineSettings = Path.Combine(legacyDirectory, "engine-settings.json");
        var legacyPosition = Path.Combine(legacyDirectory, "last-confirmed-position.json");
        var legacyLog = Path.Combine(legacyDirectory, "Diagnostics", "board-scan.log");
        var legacySample = Path.Combine(legacyDirectory, "RecognitionSamples", "sample.png");
        var existingUpdateActions = Path.Combine(
            dataDirectory, "Updates", "last-update-actions.json");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(legacyLog)!);
            Directory.CreateDirectory(Path.GetDirectoryName(legacySample)!);
            Directory.CreateDirectory(Path.GetDirectoryName(existingUpdateActions)!);
            File.WriteAllText(legacyEngineSettings, """{"PikafishExecutablePath":"custom.exe"}""");
            File.WriteAllText(legacyPosition, "expired position");
            File.WriteAllText(legacyLog, "recent diagnostic");
            File.WriteAllText(legacySample, "expired sample");
            File.WriteAllText(existingUpdateActions, "last update details");
            File.SetLastWriteTimeUtc(legacyEngineSettings, oldTimestamp);
            File.SetLastWriteTimeUtc(legacyPosition, oldTimestamp);
            File.SetLastWriteTimeUtc(legacySample, oldTimestamp);
            File.SetLastWriteTimeUtc(existingUpdateActions, oldTimestamp);

            var result = AppDataStorage.Initialize(dataDirectory, legacyDirectory, now);
            var copiedEngineSettings = Path.Combine(dataDirectory, "engine-settings.json");
            var copiedLog = Path.Combine(dataDirectory, "Diagnostics", "board-scan.log");
            if (!File.Exists(copiedEngineSettings) ||
                File.ReadAllText(copiedEngineSettings) != File.ReadAllText(legacyEngineSettings))
                throw new InvalidOperationException("Legacy engine settings were not copied and verified.");
            if (!File.Exists(copiedLog) || File.ReadAllText(copiedLog) != "recent diagnostic")
                throw new InvalidOperationException("Recent legacy diagnostics were not migrated.");
            if (File.Exists(Path.Combine(dataDirectory, "last-confirmed-position.json")) ||
                File.Exists(Path.Combine(dataDirectory, "RecognitionSamples", "sample.png")) ||
                !File.Exists(existingUpdateActions) ||
                result.Cleanup.DeletedFiles != 2)
                throw new InvalidOperationException(
                    "Expired data was not cleaned correctly or the saved update record was removed.");
            if (!File.Exists(legacyEngineSettings) || !File.Exists(legacyPosition) ||
                !File.Exists(legacyLog) || !File.Exists(legacySample))
                throw new InvalidOperationException("Migration modified or deleted the legacy C: backup.");

            var optOutDirectory = Path.Combine(directory, "cleanup-opt-out");
            var expiredOptOutFile = Path.Combine(optOutDirectory, "Data", "old.tmp");
            Directory.CreateDirectory(Path.GetDirectoryName(expiredOptOutFile)!);
            File.WriteAllText(expiredOptOutFile, "preserve when startup cleanup is disabled");
            File.SetLastWriteTimeUtc(expiredOptOutFile, oldTimestamp);
            var skippedCleanup = AppDataStorage.Initialize(
                Path.Combine(optOutDirectory, "Data"),
                Path.Combine(optOutDirectory, "legacy"),
                now,
                cleanupExpiredData: false);
            if (!File.Exists(expiredOptOutFile) || skippedCleanup.Cleanup.DeletedFiles != 0)
                throw new InvalidOperationException(
                    "Startup initialization cleaned expired files while cleanup was disabled.");
            var enabledCleanup = AppDataStorage.Initialize(
                Path.Combine(optOutDirectory, "Data"),
                Path.Combine(optOutDirectory, "legacy"),
                now,
                cleanupExpiredData: true);
            if (File.Exists(expiredOptOutFile) || enabledCleanup.Cleanup.DeletedFiles != 1)
                throw new InvalidOperationException(
                    "Startup initialization did not clean expired files when cleanup was enabled.");

            File.WriteAllText(legacyEngineSettings, "changed after migration");
            _ = AppDataStorage.Initialize(dataDirectory, legacyDirectory, now);
            if (File.ReadAllText(copiedEngineSettings) != """{"PikafishExecutablePath":"custom.exe"}""")
                throw new InvalidOperationException("Legacy data was imported again after the one-time migration.");

            var cleanupDirectory = Path.Combine(directory, "cleanup");
            var protectedSettings = Path.Combine(cleanupDirectory, "engine-settings.json");
            var expiredLog = Path.Combine(cleanupDirectory, "Diagnostics", "old.log");
            var recentFile = Path.Combine(cleanupDirectory, "Temp", "recent.tmp");
            var updateActions = Path.Combine(
                cleanupDirectory, "Updates", "last-update-actions.json");
            Directory.CreateDirectory(Path.GetDirectoryName(expiredLog)!);
            Directory.CreateDirectory(Path.GetDirectoryName(recentFile)!);
            Directory.CreateDirectory(Path.GetDirectoryName(updateActions)!);
            File.WriteAllText(protectedSettings, "keep");
            File.WriteAllText(expiredLog, "delete");
            File.WriteAllText(recentFile, "keep");
            File.WriteAllText(updateActions, "keep");
            File.SetLastWriteTimeUtc(protectedSettings, oldTimestamp);
            File.SetLastWriteTimeUtc(updateActions, oldTimestamp);
            File.SetLastWriteTimeUtc(expiredLog, oldTimestamp);
            var cleanup = AppDataStorage.CleanupExpiredFiles(
                cleanupDirectory,
                now,
                TimeSpan.FromDays(2),
                new[]
                {
                    "engine-settings.json",
                    Path.Combine("Updates", "last-update-actions.json")
                });
            if (!File.Exists(protectedSettings) || File.Exists(expiredLog) ||
                !File.Exists(recentFile) || !File.Exists(updateActions) ||
                cleanup.DeletedFiles != 1)
                throw new InvalidOperationException(
                    "Expired cleanup did not preserve settings and update records while deleting expired data.");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestPositionRecordStore()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "position.json");
        try
        {
            var original = XiangqiEngine.StartingPosition();
            var store = new PositionRecordStore(path);
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new
            {
                Board = new string(original.Select(piece => piece == '\0' ? '.' : piece).ToArray()),
                SideToMove = -1,
                BottomSideIsBlack = true,
                SavedAtUtc = DateTime.UtcNow
            }));
            var loaded = store.Load()
                ?? throw new InvalidOperationException("The saved position record was not loaded.");
            if (!PositionRecordStore.DecodeBoard(loaded.Board).SequenceEqual(original) ||
                loaded.SideToMove != -1 || !loaded.BottomSideIsBlack || loaded.History is not null)
                throw new InvalidOperationException("A legacy saved position record was not loaded compatibly.");

            var next = (char[])original.Clone();
            next[65] = next[82];
            next[82] = '\0';
            var history = new[]
            {
                new SavedPositionNode(
                    new string(original.Select(piece => piece == '\0' ? '.' : piece).ToArray()),
                    1, 1, null),
                new SavedPositionNode(
                    new string(next.Select(piece => piece == '\0' ? '.' : piece).ToArray()),
                    -1, 2, new ChessMove(82, 65))
            };
            store.Save(next, -1, true, history);
            if (Directory.EnumerateFiles(directory, "*.tmp").Any())
                throw new InvalidOperationException("An atomic position save left a temporary file behind.");
            loaded = store.Load()
                ?? throw new InvalidOperationException("The saved position history was not loaded.");
            if (loaded.History is not { Count: 2 } ||
                loaded.History[0].Version != 1 ||
                loaded.History[1].LastMove != new ChessMove(82, 65) ||
                !PositionRecordStore.DecodeBoard(loaded.History[1].Board).SequenceEqual(next))
                throw new InvalidOperationException("The trusted position history did not persist correctly.");

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try
                {
                    store.Save(original, 1, false);
                    throw new InvalidOperationException(
                        "A position record was replaced while its destination was exclusively locked.");
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            loaded = store.Load()
                ?? throw new InvalidOperationException("The original position record was lost after a failed save.");
            if (!PositionRecordStore.DecodeBoard(loaded.Board).SequenceEqual(next))
                throw new InvalidOperationException(
                    "A failed atomic save damaged the last valid position record.");

            var corruptedHistory = loaded.History!.ToArray();
            corruptedHistory[1] = corruptedHistory[1] with
            {
                LastMove = new ChessMove(82, 66)
            };
            File.WriteAllText(
                path,
                System.Text.Json.JsonSerializer.Serialize(
                    loaded with { History = corruptedHistory }));
            try
            {
                _ = store.Load();
                throw new InvalidOperationException(
                    "A persisted history move inconsistent with its adjacent boards was trusted.");
            }
            catch (InvalidDataException)
            {
            }
        }

        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestRecognitionSampleStore()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-samples-{Guid.NewGuid():N}");
        try
        {
            const int width = 180;
            const int height = 200;
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                context.DrawRectangle(Brushes.DarkRed, null, new Rect(88, 88, 4, 8));
            }
            var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();

            var path = new RecognitionSampleStore(directory).SaveSquare(
                image, new Rect(18, 20, 144, 162), 40, 'h', 'a', true).Path;
            BitmapFrame sample;
            using (var stream = File.OpenRead(path))
                sample = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (!Path.GetFileName(path).Contains("sq40-H-to-A-", StringComparison.Ordinal) ||
                sample.PixelWidth is < 16 or > 20 || sample.PixelHeight is < 16 or > 20)
                throw new InvalidOperationException("The recognition sample did not preserve its square, labels, or expected crop.");
            sample.Freeze();
            var pixels = new byte[sample.PixelWidth * sample.PixelHeight * 4];
            sample.CopyPixels(pixels, sample.PixelWidth * 4, 0);
            var center = (sample.PixelHeight / 2 * sample.PixelWidth + sample.PixelWidth / 2) * 4;
            if (pixels[center + 2] <= pixels[center + 1])
                throw new InvalidOperationException("The saved recognition crop did not retain the corrected piece image.");

            for (var index = 0; index < 12; index++)
                _ = new RecognitionSampleStore(directory).SaveSquare(
                    image, new Rect(18, 20, 144, 162), 40, 'h', 'a', true);
            if (Directory.EnumerateFiles(directory, "*.png")
                    .Count(path => Path.GetFileName(path).Contains("-to-A-", StringComparison.Ordinal)) != 12)
                throw new InvalidOperationException(
                    "Old recognition samples were not pruned to the configured per-piece limit.");
            File.WriteAllText(
                Path.Combine(directory, "20250101-sq80-R-to-K-invalid.png"), "not a PNG");
            var loadedSamples = new RecognitionSampleStore(directory).LoadSamples(
                out var skipped, out var cleanupWarning);
            if (!loadedSamples.TryGetValue('A', out var correctedSamples) ||
                correctedSamples.Length != 12 || skipped != 1 || cleanupWarning is not null)
                throw new InvalidOperationException(
                    "Corrected samples were not loaded with a per-piece limit and invalid-file handling.");
            if (Directory.EnumerateFiles(directory, "*.png").Count() != 12)
                throw new InvalidOperationException(
                    "Loading recognition samples did not remove obsolete or corrupted sample files.");
            var lockedOldSample = Path.Combine(
                directory, "20200101T000000000Z-sq40-H-to-A-00000000000000000000000000000000.png");
            File.WriteAllText(lockedOldSample, "locked obsolete sample");
            using (new FileStream(lockedOldSample, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var samplesDuringCleanupFailure = new RecognitionSampleStore(directory)
                    .LoadSamples(out _, out var failedCleanupWarning);
                if (!samplesDuringCleanupFailure.TryGetValue('A', out var usableSamples) ||
                    usableSamples.Length != 12 || string.IsNullOrWhiteSpace(failedCleanupWarning))
                    throw new InvalidOperationException(
                        "A failed obsolete-sample cleanup prevented valid templates from loading or was not reported.");
            }
            File.Delete(lockedOldSample);
            var sampleTemplate = typeof(BoardVision).GetMethod("CreateLearnedSampleTemplate",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(null, new object[] { correctedSamples[0], true });
            if (sampleTemplate is null)
                throw new InvalidOperationException(
                    $"The saved corrected sample produced no usable glyph template ({correctedSamples[0].PixelWidth}x{correctedSamples[0].PixelHeight}).");
            var vision = new BoardVision(loadedSamples);
            var learnedTemplates = (System.Collections.IDictionary)typeof(BoardVision)
                .GetField("learnedSampleTemplates",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(vision)!;
            if (learnedTemplates.Count != 1)
                throw new InvalidOperationException(
                    $"Loaded manual corrections were not added to the active vision templates (count={learnedTemplates.Count}).");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestDeviceCodeDialogPresentation()
    {
        var deviceId = new string('a', 64);
        var dialog = new DeviceCodeDialog(deviceId);
        var deviceCodeText = dialog.FindName("DeviceCodeText") as System.Windows.Controls.TextBox
            ?? throw new InvalidOperationException("The device-code text box was not found.");
        var contactText = dialog.FindName("ContactText") as System.Windows.Controls.TextBlock
            ?? throw new InvalidOperationException("The device-code contact text was not found.");

        if (deviceCodeText.Text != deviceId ||
            deviceCodeText.TextWrapping != System.Windows.TextWrapping.Wrap ||
            contactText.Text != "联系 QQ：393623434" ||
            dialog.FindName("DeviceCodeSubtitle") is not null)
            throw new InvalidOperationException(
                "The device-code dialog must show the complete code, wrap long codes, and display the support QQ.");
    }

    private static void TestDeviceCodeButtonPresentation()
    {
        var positionPath = Path.Combine(
            TestTemporaryDirectoryRoot,
            $"device-code-position-{Guid.NewGuid():N}.json");
        using var licenseService = new LicenseService(deviceId: new string('b', 64));
        var window = new MainWindow(new PositionRecordStore(positionPath), licenseService);
        var deviceCodeButton = window.FindName("DeviceCodeButton") as System.Windows.Controls.Button
            ?? throw new InvalidOperationException("The device-code button was not found.");
        var footerActions = window.FindName("FooterActionsPanel") as System.Windows.Controls.StackPanel
            ?? throw new InvalidOperationException("The footer action controls were not found.");
        var websiteText = footerActions.Children.OfType<System.Windows.Controls.TextBlock>()
            .SingleOrDefault(textBlock => textBlock.Inlines
                .OfType<System.Windows.Documents.Hyperlink>()
                .Any(link => link.NavigateUri?.Host == "dalei.uk"));

        if (deviceCodeButton.Visibility != Visibility.Visible ||
            websiteText is null ||
            footerActions.Children.IndexOf(deviceCodeButton) >= footerActions.Children.IndexOf(websiteText))
            throw new InvalidOperationException(
                "The device-code button must be visible for an activated window and precede the website link.");
    }

    private static void TestPresentationSettings()
    {
        var window = new MainWindow();
        var calibrationStatus = window.FindName("CalibrationStatusText") as System.Windows.Controls.TextBlock
            ?? throw new InvalidOperationException("The passive calibration status was not found.");
        var updateStatus = window.FindName("UpdateStatusText") as System.Windows.Controls.TextBlock
            ?? throw new InvalidOperationException("The update footer status was not found.");
        var updateControls = window.FindName("FooterActionsPanel") as System.Windows.Controls.StackPanel
            ?? throw new InvalidOperationException("The update footer controls were not found.");
        var settingsPanel = window.FindName("GameSettingsPanel") as System.Windows.Controls.StackPanel;
        var engineControls = settingsPanel?.Children
            .OfType<System.Windows.Controls.Primitives.UniformGrid>()
            .FirstOrDefault(grid =>
                grid.Children.Contains(window.FindName("SelectPikafishEngineButton") as System.Windows.UIElement));
        var selectPikafishButton =
            window.FindName("SelectPikafishEngineButton") as System.Windows.Controls.Button;
        var useBuiltInButton =
            window.FindName("UseBuiltInEngineButton") as System.Windows.Controls.Button;
        var resetBoardButton = window.FindName("ResetBoardButton") as System.Windows.Controls.Button;
        var settingsMaintenanceActions =
            window.FindName("SettingsMaintenanceActions") as System.Windows.Controls.Primitives.UniformGrid;
        var useLastCorrectionButton =
            window.FindName("UseLastCorrectionButton") as System.Windows.Controls.Button;
        var analysisStatusDivider =
            window.FindName("AnalysisStatusDivider") as System.Windows.Controls.Border;
        var selectRegionButton = window.FindName("SelectRegionButton") as System.Windows.Controls.Button;
        var newGameButton = window.FindName("NewGameButton") as System.Windows.Controls.Button;
        var topToolbar = window.FindName("TopToolbar") as System.Windows.Controls.Grid;
        var windowSelectionToolbar =
            window.FindName("WindowSelectionToolbar") as System.Windows.Controls.WrapPanel;
        var toolbarRightActions =
            window.FindName("ToolbarRightActions") as System.Windows.Controls.StackPanel;
        var windowPicker = window.FindName("WindowPicker") as System.Windows.Controls.ComboBox;
        var thinkingTimeSlider =
            window.FindName("ThinkingTimeSlider") as System.Windows.Controls.Slider;
        var thinkingTimeValue =
            window.FindName("ThinkingTimeValue") as System.Windows.Controls.TextBlock;
        var cleanupCacheButton =
            window.FindName("CleanupExpiredDataButton") as System.Windows.Controls.Button;
        var startupCleanupCheckBox =
            window.FindName("StartupCleanupCheckBox") as System.Windows.Controls.CheckBox;
        var myTurnButton = window.FindName("MyTurnButton") as System.Windows.Controls.Button;
        var completeCorrectionButton =
            window.FindName("CompleteCorrectionButton") as System.Windows.Controls.Button;
        var undoCorrectionButton =
            window.FindName("UndoCorrectionButton") as System.Windows.Controls.Button;
        var recognitionSummary =
            window.FindName("RecognitionSummaryText") as System.Windows.Controls.TextBlock;
        var updateCheckButton = window.FindName("CheckUpdatesButton") as System.Windows.Controls.Button;
        var footer = window.FindName("UpdateFooter") as System.Windows.Controls.Grid;
        var footerActions = window.FindName("FooterActionsPanel") as System.Windows.Controls.StackPanel;
        var clearHintButton = window.FindName("ClearHintButton") as System.Windows.Controls.Button;
        if (engineControls is null ||
            selectPikafishButton is null ||
            useBuiltInButton is null ||
            settingsPanel is null ||
            resetBoardButton is null ||
            settingsMaintenanceActions is null ||
            useLastCorrectionButton is null ||
            analysisStatusDivider is null ||
            selectRegionButton is null ||
            newGameButton is null ||
            topToolbar is null ||
            windowSelectionToolbar is null ||
            toolbarRightActions is null ||
            windowPicker is null ||
            thinkingTimeSlider is null ||
            thinkingTimeValue is null ||
            cleanupCacheButton is null ||
            startupCleanupCheckBox is null ||
            myTurnButton is null ||
            completeCorrectionButton is null ||
            undoCorrectionButton is null ||
            recognitionSummary is null ||
            updateCheckButton is null ||
            footer is null ||
            footerActions is null ||
            clearHintButton is null)
            throw new InvalidOperationException("The optional Pikafish engine controls were not found.");
        if (window.FindName("PikafishEngineStatusText") is not null ||
            window.FindName("EngineWarningText") is not null ||
            window.FindName("PikafishEnginePathText") is not null ||
            engineControls.Children.Count != 2 ||
            !Equals(selectPikafishButton.Content, "选择 Pikafish…") ||
            !Equals(useBuiltInButton.Content, "内置引擎") ||
            !ReferenceEquals(selectPikafishButton.Parent, engineControls) ||
            !ReferenceEquals(useBuiltInButton.Parent, engineControls) ||
            resetBoardButton.Style != window.FindResource("ResetButton") ||
            !Equals(resetBoardButton.Content, "↺ 重置棋盘") ||
            thinkingTimeValue.FontWeight != System.Windows.FontWeights.Bold ||
            cleanupCacheButton.Height >= 30 ||
            cleanupCacheButton.FontSize >= 10 ||
            !ReferenceEquals(cleanupCacheButton.Parent, startupCleanupCheckBox.Parent) ||
            engineControls.Parent != settingsPanel ||
            settingsPanel.Children.IndexOf(engineControls) != settingsPanel.Children.Count - 1 ||
            myTurnButton.Style == window.FindResource("PrimaryButton") ||
            myTurnButton.Background.ToString() != "#FF193849" ||
            myTurnButton.BorderBrush.ToString() != "#FF3B7180" ||
            myTurnButton.Foreground.ToString() != "#FFD4E8EC" ||
            newGameButton.Style != window.FindResource("PrimaryButton") ||
            selectRegionButton.Style == window.FindResource("PrimaryButton"))
            throw new InvalidOperationException(
                "Engine status was duplicated in settings or the top-row action emphasis was incorrect.");
        var enginePathField = typeof(MainWindow).GetField(
            "pikafishExecutablePath",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The selected engine configuration was not found.");
        var updateEngineButtonStyles = typeof(MainWindow).GetMethod(
            "UpdateEngineSelectionButtonStyles",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The engine-selection button styler was not found.");
        var originalEnginePath = enginePathField.GetValue(window);
        var selectedStyle = window.FindResource("PrimaryButton");
        var normalStyle = window.FindResource(typeof(System.Windows.Controls.Button));
        try
        {
            foreach (var enginePath in new string?[] { null, "C:\\engines\\pikafish.exe" })
            {
                enginePathField.SetValue(window, enginePath);
                updateEngineButtonStyles.Invoke(window, null);
                var pikafishSelected = enginePath is not null;
                if (selectPikafishButton.Style != (pikafishSelected ? selectedStyle : normalStyle) ||
                    useBuiltInButton.Style != (pikafishSelected ? normalStyle : selectedStyle))
                    throw new InvalidOperationException(
                        "The selected chess engine was not clearly indicated by the button styles.");
            }
        }
        finally
        {
            enginePathField.SetValue(window, originalEnginePath);
            updateEngineButtonStyles.Invoke(window, null);
        }
        if (settingsPanel.Children.OfType<System.Windows.Controls.ScrollViewer>().Any() ||
            resetBoardButton.Visibility != Visibility.Visible ||
            clearHintButton.Visibility != Visibility.Visible)
            throw new InvalidOperationException("The settings panel should show all controls without scrollbars.");
        if (window.FindName("PieceCorrectionPicker") is not null ||
            thinkingTimeSlider.Minimum != 2 ||
            thinkingTimeSlider.Maximum != 10 ||
            !thinkingTimeSlider.IsSnapToTickEnabled)
            throw new InvalidOperationException(
                "The old manual-correction dropdown must be hidden and the thinking-time slider must span 2–10 seconds.");
        if (!ReferenceEquals(resetBoardButton.Parent, settingsMaintenanceActions) ||
            !ReferenceEquals(clearHintButton.Parent, settingsMaintenanceActions) ||
            !ReferenceEquals(settingsMaintenanceActions.Parent, settingsPanel) ||
            settingsMaintenanceActions.Columns != 2 ||
            topToolbar.Children.Contains(resetBoardButton))
            throw new InvalidOperationException(
                "Reset-opening and clear-arrow controls must share one row inside game settings.");
        if (window.Width != 660 || window.MinWidth != 660 ||
            windowPicker.Parent != windowSelectionToolbar ||
            windowPicker.Width != 126 ||
            myTurnButton.Height != 30 || completeCorrectionButton.Height != 30 ||
            myTurnButton.Parent is not System.Windows.Controls.Grid actionGrid ||
            !ReferenceEquals(actionGrid, completeCorrectionButton.Parent) ||
            !ReferenceEquals(actionGrid, useLastCorrectionButton.Parent) ||
            !ReferenceEquals(actionGrid, undoCorrectionButton.Parent) ||
            ReferenceEquals(actionGrid, calibrationStatus.Parent) ||
            actionGrid.RowDefinitions.Count != 2 ||
            System.Windows.Controls.Grid.GetColumn(myTurnButton) != 0 ||
            System.Windows.Controls.Grid.GetRow(myTurnButton) != 0 ||
            System.Windows.Controls.Grid.GetColumn(completeCorrectionButton) != 0 ||
            System.Windows.Controls.Grid.GetRow(completeCorrectionButton) != 1 ||
            System.Windows.Controls.Grid.GetColumn(useLastCorrectionButton) != 1 ||
            System.Windows.Controls.Grid.GetRow(useLastCorrectionButton) != 0 ||
            System.Windows.Controls.Grid.GetColumn(undoCorrectionButton) != 1 ||
            System.Windows.Controls.Grid.GetRow(undoCorrectionButton) != 1 ||
            undoCorrectionButton.IsEnabled ||
            windowSelectionToolbar.Parent != topToolbar ||
            System.Windows.Controls.Grid.GetColumn(windowSelectionToolbar) != 0 ||
            toolbarRightActions.Parent != topToolbar ||
            System.Windows.Controls.Grid.GetColumn(toolbarRightActions) != 1 ||
            toolbarRightActions.HorizontalAlignment != HorizontalAlignment.Right ||
            window.FindName("AssistantTopmostCheckBox") is not System.Windows.Controls.CheckBox topmostCheckBox ||
            topmostCheckBox.Parent != toolbarRightActions ||
            analysisStatusDivider.Height != 1 ||
            analysisStatusDivider.HorizontalAlignment != HorizontalAlignment.Stretch ||
            analysisStatusDivider.Background is not System.Windows.Media.LinearGradientBrush ||
            !recognitionSummary.Text.Contains("无有效识别", StringComparison.Ordinal))
            throw new InvalidOperationException("The compact window layout or action-button sizing was not applied.");
        topToolbar.Measure(new System.Windows.Size(620, 72));
        topToolbar.Arrange(new Rect(0, 0, 620, 72));
        var standardWidthChildTops = windowSelectionToolbar.Children
            .Cast<System.Windows.UIElement>()
            .Select(child => child.TransformToAncestor(windowSelectionToolbar).Transform(new Point(0, 0)).Y)
            .ToArray();
        if (standardWidthChildTops.Max() > 20)
            throw new InvalidOperationException(
                $"The top toolbar should fit on one row at the minimum window width (tops: {string.Join(", ", standardWidthChildTops)}).");
        topToolbar.Measure(new System.Windows.Size(500, 72));
        topToolbar.Arrange(new Rect(0, 0, 500, 72));
        var narrowChildTops = windowSelectionToolbar.Children
            .Cast<System.Windows.UIElement>()
            .Select(child => child.TransformToAncestor(windowSelectionToolbar).Transform(new Point(0, 0)).Y)
            .ToArray();
        if (narrowChildTops.Max() <= 20)
            throw new InvalidOperationException("The top toolbar should wrap gracefully below its one-row width.");
        if (footer.RowDefinitions.Count != 0 ||
            System.Windows.Controls.Grid.GetRow(footer) != 3 ||
            footer.ColumnDefinitions.Count != 2 ||
            System.Windows.Controls.Grid.GetColumn(footerActions) != 1 ||
            !ReferenceEquals(updateCheckButton.Parent, footerActions) ||
            updateCheckButton.VerticalAlignment != VerticalAlignment.Center ||
            !footerActions.Children.OfType<System.Windows.Controls.TextBlock>()
                .SelectMany(textBlock => textBlock.Inlines.OfType<System.Windows.Documents.Hyperlink>())
                .Any(link => link.NavigateUri?.Host == "dalei.uk"))
            throw new InvalidOperationException("The update footer controls are not compact and aligned.");
        if (updateStatus.FontSize != 9 ||
            updateStatus.FontFamily.Source != "Microsoft YaHei UI" ||
            updateStatus.Foreground.ToString() != "#FFC4D5E4" ||
            System.Windows.Media.TextOptions.GetTextFormattingMode(updateStatus) !=
            System.Windows.Media.TextFormattingMode.Display ||
            updateControls.Children.OfType<System.Windows.Controls.Button>()
                .Where(button => button.Style == window.FindResource("UpdateControlButton"))
                .Any(button => button.FontSize != 9 ||
                    button.FontFamily.Source != "Microsoft YaHei UI"))
            throw new InvalidOperationException("The update footer text is not using the clearer typography.");
        if (settingsPanel.Children.OfType<System.Windows.Controls.Border>()
            .SelectMany(border => border.Child is System.Windows.Controls.TextBlock textBlock
                ? new[] { textBlock }
                : Array.Empty<System.Windows.Controls.TextBlock>())
            .Any(textBlock => textBlock.Text == "棋盘底边自动作为己方 · 棋子颜色自动识别"))
            throw new InvalidOperationException("The obsolete bordered game-orientation hint should be removed.");
        if (window.FindName("ConfirmBoardButton") is not null ||
            calibrationStatus.IsHitTestVisible ||
            calibrationStatus.Parent is not System.Windows.Controls.StackPanel ||
            calibrationStatus.Text != "未校正")
            throw new InvalidOperationException(
                "The calibration state must be a passive status outside the action buttons.");
        var deviceCodeButton = window.FindName("DeviceCodeButton") as System.Windows.Controls.Button
            ?? throw new InvalidOperationException("The device-code button was not found.");
        var websiteText = footerActions.Children.OfType<System.Windows.Controls.TextBlock>()
            .SingleOrDefault(textBlock => textBlock.Inlines
                .OfType<System.Windows.Documents.Hyperlink>()
                .Any(link => link.NavigateUri?.Host == "dalei.uk"));
        var helpLink = websiteText?.Inlines
            .OfType<System.Windows.Documents.Hyperlink>()
            .SingleOrDefault();
        if (deviceCodeButton.Visibility != Visibility.Collapsed ||
            websiteText is null ||
            helpLink?.NavigateUri?.AbsoluteUri !=
                "https://dalei.uk/posts/china-chess-assistant-guide/" ||
            helpLink.Inlines.OfType<System.Windows.Documents.Run>()
                .All(run => run.Text != "帮助") ||
            footerActions.Children.IndexOf(deviceCodeButton) >= footerActions.Children.IndexOf(websiteText))
            throw new InvalidOperationException(
                "The device-code button must precede the help link and stay hidden without a license service.");

        var monitor = window.FindName("MonitorButton") as System.Windows.Controls.Button
            ?? throw new InvalidOperationException("The monitor control was not found.");
        var selectRegion = window.FindName("SelectRegionButton") as System.Windows.Controls.Button
            ?? throw new InvalidOperationException("The board-selection control was not found.");
        if (monitor.FontSize >= 13 || selectRegion.FontSize >= 13 ||
            monitor.Padding.Left >= 14 || selectRegion.Padding.Left >= 14)
            throw new InvalidOperationException("Top-row buttons did not use the compact presentation style.");
        var monitorChrome = monitor.Template.FindName("Chrome", monitor) as System.Windows.Controls.Border;
        if (monitor.FontFamily.Source != "Microsoft YaHei UI" ||
            System.Windows.Media.TextOptions.GetTextFormattingMode(monitor) !=
            System.Windows.Media.TextFormattingMode.Display ||
            monitorChrome is null || monitorChrome.Effect is not null)
            throw new InvalidOperationException(
                "Button text must use clear UI typography without being rasterized by the drop shadow.");

        var canvas = window.FindName("BoardCanvas") as System.Windows.Controls.Canvas
            ?? throw new InvalidOperationException("The board preview canvas was not found.");
        canvas.Measure(new System.Windows.Size(420, 360));
        canvas.Arrange(new Rect(0, 0, 420, 360));
        var position = XiangqiEngine.StartingPosition();
        var renderBoard = typeof(MainWindow).GetMethod(
            "RenderBoard", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The board renderer was not found.");
        renderBoard.Invoke(window, new object?[]
        {
            position, new HashSet<int> { 82 }, new HashSet<int> { 83 }
        });
        var renderedChildren = canvas.Children.Cast<System.Windows.UIElement>().ToArray();
        renderBoard.Invoke(window, new object?[]
        {
            position, new HashSet<int> { 82 }, new HashSet<int> { 83 }
        });
        if (!canvas.Children.Cast<System.Windows.UIElement>().SequenceEqual(renderedChildren))
            throw new InvalidOperationException("An unchanged board was unnecessarily rebuilt on the canvas.");

        var conflictFrames = canvas.Children.OfType<System.Windows.Shapes.Rectangle>().Count();
        var pieceAndUncertaintyCircles = canvas.Children.OfType<System.Windows.Shapes.Ellipse>().Count();
        if (conflictFrames != 1 ||
            pieceAndUncertaintyCircles != position.Count(piece => piece != '\0') + 1)
            throw new InvalidOperationException(
                "Recognition uncertainty circles and position-conflict frames were not rendered distinctly.");
        var riverLabels = canvas.Children.OfType<System.Windows.Controls.TextBlock>()
            .Where(text => text.Text is "楚河" or "漢界")
            .ToArray();
        if (riverLabels.Length != 2 ||
            Math.Abs(
                System.Windows.Controls.Canvas.GetLeft(riverLabels[0]) + riverLabels[0].Width / 2 +
                System.Windows.Controls.Canvas.GetLeft(riverLabels[1]) + riverLabels[1].Width / 2 -
                canvas.ActualWidth) > 1 ||
            Math.Abs(
                System.Windows.Controls.Canvas.GetTop(riverLabels[0]) + riverLabels[0].DesiredSize.Height / 2 -
                System.Windows.Controls.Canvas.GetTop(riverLabels[1]) - riverLabels[1].DesiredSize.Height / 2) > 1)
            throw new InvalidOperationException(
                "The river labels were not laid out as separate, horizontally symmetric captions.");

        var confirmed = XiangqiEngine.StartingPosition();
        var correctionMove = new ChessMove(82, 65);
        var observed = (char[])confirmed.Clone();
        observed[correctionMove.To] = observed[correctionMove.From];
        observed[correctionMove.From] = '\0';
        var windowType = typeof(MainWindow);
        windowType.GetField("manuallyConfirmedBoard",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(window, confirmed);
        windowType.GetField("lastBoard",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(window, confirmed);
        windowType.GetMethod("ShowPendingPosition",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, new object[] { false });
        if (!((char[])windowType.GetField("renderedBoard",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(window)!).SequenceEqual(confirmed))
            throw new InvalidOperationException(
                "A transient recognition candidate replaced the last stable board during confirmation.");

        var positionStable = windowType.GetMethod("IsPositionStable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            ?? throw new InvalidOperationException("The board stability tracker was not found.");
        var firstCandidate = (char[])confirmed.Clone();
        firstCandidate[65] = firstCandidate[82];
        firstCandidate[82] = '\0';
        var otherCandidate = (char[])confirmed.Clone();
        otherCandidate[72] = otherCandidate[81];
        otherCandidate[81] = '\0';
        foreach (var candidate in new[]
                 {
                     firstCandidate, otherCandidate, firstCandidate, firstCandidate
                 })
        {
            if ((bool)positionStable.Invoke(window, new object[] { candidate, 3 })! ||
                !((char[])windowType.GetField("renderedBoard",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(window)!).SequenceEqual(confirmed))
                throw new InvalidOperationException(
                    "A changing board candidate was displayed before three consecutive matching frames.");
            windowType.GetMethod("ShowPendingPosition",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(window, new object[] { false });
        }

        if (!(bool)positionStable.Invoke(window, new object[] { firstCandidate, 3 })!)
            throw new InvalidOperationException(
                "A position was not accepted after three consecutive stable observations.");

        observed[0] = 'c';
        windowType.GetField("latestObservedOccupancy",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(window, observed.Select(piece => piece != '\0').ToArray());
        windowType.GetField("latestObservedUncertainSquares",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(window, Enumerable.Range(0, 20).ToArray());
        windowType.GetMethod("ShowTrustedPositionAwaitingReliableObservation",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, new object[] { observed });
        var recoveryPreview = (char[])windowType.GetField("renderedBoard",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(window)!;
        if (canvas.IsHitTestVisible ||
            windowType.GetField("correctionBoard",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(window) is not char[] correctionPreview ||
            !correctionPreview.SequenceEqual(firstCandidate) ||
            !recoveryPreview.SequenceEqual(firstCandidate) ||
            !(bool)windowType.GetField("automaticRecoveryPending",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(window)! ||
            !(bool)windowType.GetField("expeditePolling",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(window)! ||
            !((char[])windowType.GetField("manuallyConfirmedBoard",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(window)!).SequenceEqual(confirmed))
            throw new InvalidOperationException(
                "An ambiguous observation did not preview the likely move while retaining the trusted board for automatic rescanning.");

        var pendingConflicts = (HashSet<int>)windowType.GetField("correctionConflictSquares",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(window)!;
        if (pendingConflicts.Count != 0)
            throw new InvalidOperationException(
                "Ambiguous automatic recovery exposed unresolved squares as manual correction targets.");

        var captureBaseline = new char[90];
        captureBaseline[4] = 'k';
        captureBaseline[85] = 'K';
        captureBaseline[40] = 'R';
        captureBaseline[31] = 'p';
        captureBaseline[0] = 'r';
        if (!XiangqiEngine.IsValidPosition(captureBaseline))
            throw new InvalidOperationException("The capture-conflict test position is invalid.");
        var captureOccupancy = captureBaseline.Select(piece => piece != '\0').ToArray();
        captureOccupancy[40] = false;
        var captureConflicts = MainWindow.FindPositionConflictSquares(
            captureBaseline, captureOccupancy);
        if (!captureConflicts.SetEquals(new[] { 40, 31 }))
            throw new InvalidOperationException(
                "A capture destination was not marked while unrelated occupied squares were ignored.");

        pendingConflicts.UnionWith(new[] { correctionMove.From, correctionMove.To });
        windowType.GetMethod("ApplyManualCorrection",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, new object[] { confirmed, correctionMove.From, '\0' });
        var correctionBoard = (char[])windowType.GetField("correctionBoard",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(window)!;
        if (correctionBoard[correctionMove.From] != '\0' ||
            pendingConflicts.Contains(correctionMove.From) ||
            !pendingConflicts.Contains(correctionMove.To) ||
            !((char[])windowType.GetField("manuallyConfirmedBoard",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(window)!).SequenceEqual(confirmed))
            throw new InvalidOperationException("A partial correction was lost or committed before all conflict squares were fixed.");
    }

    private static void TestRecognitionSummary()
    {
        var window = new MainWindow();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var summary = window.FindName("RecognitionSummaryText")
                as System.Windows.Controls.TextBlock
                ?? throw new InvalidOperationException("The recognition summary was not found.");
            var observationTime = DateTime.UtcNow;
            typeof(MainWindow).GetField("latestObservationAt", flags)!
                .SetValue(window, observationTime);
            ((HashSet<int>)typeof(MainWindow).GetField("inferredSquares", flags)!
                .GetValue(window)!).UnionWith(new[] { 10, 11 });
            ((HashSet<int>)typeof(MainWindow).GetField("correctionConflictSquares", flags)!
                .GetValue(window)!).UnionWith(new[] { 11, 12 });
            typeof(MainWindow).GetMethod("SetStatus", flags)!.Invoke(
                window, new object[] { "识别摘要测试", true });

            var expectedTime = observationTime.ToLocalTime().ToString("HH:mm:ss");
            if (!summary.Text.Contains(expectedTime, StringComparison.Ordinal) ||
                !summary.Text.Contains("待确认 3 格", StringComparison.Ordinal) ||
                !summary.Text.Contains("推断 2 格", StringComparison.Ordinal) ||
                summary.Text.Contains('%'))
                throw new InvalidOperationException(
                    $"The recognition summary did not show factual time and marker counts: {summary.Text}");

            typeof(MainWindow).GetMethod("ClearLatestObservation", flags)!.Invoke(window, null);
            typeof(MainWindow).GetMethod("SetStatus", flags)!.Invoke(
                window, new object[] { "识别摘要清除测试", true });
            if (!summary.Text.Contains("无有效识别", StringComparison.Ordinal) ||
                !summary.Text.Contains("待确认 3 格", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Clearing the last observation did not reset the recognition timestamp summary.");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TestAnalysisStatusPresentation()
    {
        var window = new MainWindow();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var status = window.FindName("StatusText")
                as System.Windows.Controls.TextBlock
                ?? throw new InvalidOperationException("The analysis status was not found.");
            var move = window.FindName("MoveText")
                as System.Windows.Controls.TextBlock
                ?? throw new InvalidOperationException("The recommended move was not found.");
            var summary = window.FindName("RecognitionSummaryText")
                as System.Windows.Controls.TextBlock
                ?? throw new InvalidOperationException("The recognition summary was not found.");
            var calibration = window.FindName("CalibrationStatusText")
                as System.Windows.Controls.TextBlock
                ?? throw new InvalidOperationException("The calibration status was not found.");
            var longMessage = new string('校', 300);
            typeof(MainWindow).GetMethod("SetStatus", flags)!.Invoke(
                window, new object[] { longMessage, false });

            var statusPanel = window.FindName("AnalysisStatusPanel")
                as System.Windows.Controls.Grid;
            var recommendationPanel = window.FindName("RecommendationPanel")
                as System.Windows.Controls.StackPanel;
            var sectionGrid = statusPanel?.Parent as System.Windows.Controls.Grid;
            if (status.TextTrimming != System.Windows.TextTrimming.CharacterEllipsis ||
                status.TextWrapping != System.Windows.TextWrapping.Wrap ||
                !Equals(status.ToolTip, longMessage) ||
                move.Visibility != System.Windows.Visibility.Visible ||
                statusPanel is null ||
                recommendationPanel is null ||
                sectionGrid is null ||
                System.Windows.Controls.Grid.GetRow(statusPanel) ==
                    System.Windows.Controls.Grid.GetRow(recommendationPanel) ||
                sectionGrid.RowDefinitions.Count != 2 ||
                sectionGrid.RowDefinitions[0].Height.IsAuto ||
                !sectionGrid.RowDefinitions[1].Height.IsAuto ||
                statusPanel.RowDefinitions.Count != 4 ||
                !statusPanel.RowDefinitions[0].Height.IsAuto ||
                !statusPanel.RowDefinitions[1].Height.IsStar ||
                !statusPanel.RowDefinitions[2].Height.IsAuto ||
                !statusPanel.RowDefinitions[3].Height.IsAuto ||
                System.Windows.Controls.Grid.GetRow(status) != 1 ||
                System.Windows.Controls.Grid.GetRow(summary) != 2 ||
                System.Windows.Controls.Grid.GetRow(calibration.Parent as System.Windows.UIElement) != 3 ||
                statusPanel.Children.OfType<System.Windows.Controls.ScrollViewer>().Any() ||
                move.MaxHeight < 90)
                throw new InvalidOperationException(
                    "Analysis text must ellipsize without scrollbars while recognition and calibration details stay bottom-aligned.");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TestAnalysisFontSizeControls()
    {
        var window = new MainWindow();
        var flags = System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic;
        var status = window.FindName("StatusText") as System.Windows.Controls.TextBlock
            ?? throw new InvalidOperationException("The analysis status was not found.");
        var move = window.FindName("MoveText") as System.Windows.Controls.TextBlock
            ?? throw new InvalidOperationException("The recommended move was not found.");
        var buttons = new[]
        {
            (Size: 11, Button: window.FindName("SmallAnalysisFontButton")
                as System.Windows.Controls.Primitives.ToggleButton),
            (Size: 15, Button: window.FindName("MediumAnalysisFontButton")
                as System.Windows.Controls.Primitives.ToggleButton),
            (Size: 20, Button: window.FindName("LargeAnalysisFontButton")
                as System.Windows.Controls.Primitives.ToggleButton)
        };
        var header = window.FindName("AnalysisStatusHeader") as System.Windows.Controls.Grid;
        var selectorGroup = buttons[0].Button?.Parent as System.Windows.Controls.StackPanel;
        var settingsStore = (EngineSettingsStore)typeof(MainWindow)
            .GetField("engineSettingsStore", flags)!
            .GetValue(window)!;
        var settingsPath = (string)typeof(EngineSettingsStore)
            .GetField("path", flags)!
            .GetValue(settingsStore)!;
        try
        {
            var applyFontSize = typeof(MainWindow).GetMethod(
                "AnalysisFontSizeSelector_Click", flags)
                ?? throw new InvalidOperationException("The analysis font-size selector handler was not found.");
            if (buttons.Any(option => option.Button is null) ||
                header is null ||
                selectorGroup is null ||
                selectorGroup.Parent != header ||
                System.Windows.Controls.Grid.GetRow(header) != 0 ||
                System.Windows.Controls.Grid.GetColumn(selectorGroup) != 1 ||
                !header.Children.OfType<System.Windows.Controls.TextBlock>()
                    .Any(textBlock => textBlock.Text == "分析状态") ||
                buttons.Select(option => option.Button!).Any(button =>
                    button.Width != 27 ||
                    button.Height != 27 ||
                    button.Width != button.Height ||
                    button.Style != window.FindResource("AnalysisFontSizeSelector")) ||
                buttons.Select(option => option.Button!.Content?.ToString()).SequenceEqual(new[] { "小", "中", "大" }) is false ||
                buttons.Select(option => option.Button!.Tag?.ToString()).SequenceEqual(new[] { "11", "15", "20" }) is false ||
                buttons[0].Button!.IsChecked == true ||
                buttons[1].Button!.IsChecked != true ||
                buttons[2].Button!.IsChecked == true ||
                status.FontSize != 15 ||
                move.FontSize != 16 ||
                window.FindName("AnalysisFontSizeSlider") is not null ||
                window.FindName("AnalysisFontSizeValue") is not null)
                throw new InvalidOperationException(
                    "The circular 11/15/20 font selectors did not initialize to the persisted default.");

            foreach (var option in buttons)
            {
                applyFontSize.Invoke(
                    window,
                    new object[] { option.Button!, new System.Windows.RoutedEventArgs() });
                if (status.FontSize != option.Size ||
                    status.LineHeight != option.Size + 6 ||
                    move.FontSize != option.Size + 1 ||
                    option.Button!.IsChecked != true ||
                    buttons.Where(other => other.Size != option.Size)
                        .Any(other => other.Button!.IsChecked == true) ||
                    settingsStore.Load().AnalysisFontSize != option.Size)
                    throw new InvalidOperationException(
                        $"Selecting {option.Size}-point analysis text did not update and persist the choice.");
            }
        }
        finally
        {
            window.Close();
            var settingsDirectory = Path.GetDirectoryName(settingsPath);
            if (settingsDirectory is not null && Directory.Exists(settingsDirectory))
                Directory.Delete(settingsDirectory, recursive: true);
        }
    }

    private static void TestManualCorrectionUndoAndCommit()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-correction-undo-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var store = new PositionRecordStore(Path.Combine(directory, "position.json"));
        var window = new MainWindow(store);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var move = XiangqiEngine.LegalMoves(opening, 1)[0];
            var moved = ApplyMove(opening, move);
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(
                window, (char[])opening.Clone());
            typeof(MainWindow).GetField("correctionBoard", flags)!.SetValue(
                window, (char[])moved.Clone());
            typeof(MainWindow).GetField("manuallyConfirmedBoard", flags)!.SetValue(
                window, (char[])opening.Clone());
            typeof(MainWindow).GetField("manuallyConfirmedSideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 0);
            var conflicts = (HashSet<int>)typeof(MainWindow).GetField(
                "correctionConflictSquares", flags)!.GetValue(window)!;
            conflicts.UnionWith(new[] { move.From, move.To });

            var applyCorrection = typeof(MainWindow).GetMethod("ApplyManualCorrection", flags)!;
            var undoCorrection = typeof(MainWindow).GetMethod("UndoCorrection_Click", flags)!;
            var undoButton = window.FindName("UndoCorrectionButton")
                as System.Windows.Controls.Button
                ?? throw new InvalidOperationException("The correction undo button was not found.");
            var manualEdits = (bool[])typeof(MainWindow).GetField("manualEdits", flags)!
                .GetValue(window)!;

            applyCorrection.Invoke(window, new object[] { moved, move.From, '\0' });
            applyCorrection.Invoke(window, new object[] { moved, move.To, moved[move.To] });
            if (!((char[])typeof(MainWindow).GetField("correctionBoard", flags)!
                    .GetValue(window)!).SequenceEqual(moved) ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(window)!).SequenceEqual(opening) ||
                store.Load() is not null ||
                !undoButton.IsEnabled)
                throw new InvalidOperationException(
                    "A valid correction was committed before explicit confirmation or lost its undo history.");

            undoCorrection.Invoke(window, new object[] { undoButton, new System.Windows.RoutedEventArgs() });
            if (!conflicts.SetEquals(new[] { move.To }) ||
                manualEdits[move.From] != true ||
                manualEdits[move.To] ||
                (int)typeof(MainWindow).GetField("manualCorrectionCount", flags)!.GetValue(window)! != 1)
                throw new InvalidOperationException(
                    "Undo did not restore the previous square, pending marker, and edit count.");

            undoCorrection.Invoke(window, new object[] { undoButton, new System.Windows.RoutedEventArgs() });
            if (!conflicts.SetEquals(new[] { move.From, move.To }) ||
                manualEdits.Any(value => value) ||
                undoButton.IsEnabled ||
                store.Load() is not null)
                throw new InvalidOperationException(
                    "Multi-step undo did not restore the original pending correction without committing it.");

            applyCorrection.Invoke(window, new object[] { moved, move.From, '\0' });
            applyCorrection.Invoke(window, new object[] { moved, move.To, moved[move.To] });
            typeof(MainWindow).GetMethod("CompleteCorrection_Click", flags)!.Invoke(
                window, new object[] { window, new System.Windows.RoutedEventArgs() });
            var saved = store.Load();
            if (saved is null ||
                !PositionRecordStore.DecodeBoard(saved.Board).SequenceEqual(moved) ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(window)!).SequenceEqual(moved) ||
                undoButton.IsEnabled)
                throw new InvalidOperationException(
                    "Explicit correction confirmation did not persist the board and close the undo transaction.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestCompleteCorrectionClarifiesUnknownTurn()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-unknown-turn-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var store = new PositionRecordStore(Path.Combine(directory, "position.json"));
        var window = new MainWindow(store);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var board = XiangqiEngine.StartingPosition();
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 0);
            typeof(MainWindow).GetField("newGameAwaitingPosition", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("allowResync", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(
                window, ApplyMove(board, XiangqiEngine.LegalMoves(board, 1)[0]));
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, board.Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("verifiedOpeningCandidateSignature", flags)!
                .SetValue(window, "stale-candidate");
            typeof(MainWindow).GetField("verifiedOpeningCandidateBoard", flags)!
                .SetValue(window, (char[])board.Clone());
            ((HashSet<int>)typeof(MainWindow).GetField("inferredSquares", flags)!
                .GetValue(window)!).Add(0);

            typeof(MainWindow).GetMethod("CompleteCorrection_Click", flags)!.Invoke(
                window, new object[] { window, new System.Windows.RoutedEventArgs() });

            var status = window.FindName("StatusText") as System.Windows.Controls.TextBlock;
            var shouldAllowOrientationInference =
                typeof(MainWindow).GetMethod("ShouldAllowOrientationInference", flags)!;
            if (!XiangqiEngine.IsValidPosition(board) ||
                status is null ||
                !status.Text.Contains("不是识别错误", StringComparison.Ordinal) ||
                !status.Text.Contains("无法判断下一方", StringComparison.Ordinal) ||
                !status.Text.Contains("到我走", StringComparison.Ordinal) ||
                window.MoveText.Text != "棋盘已确认 · 轮到方待选择" ||
                (int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(window)! != 0 ||
                (bool)typeof(MainWindow).GetField("newGameAwaitingPosition", flags)!.GetValue(window)! ||
                (bool)shouldAllowOrientationInference.Invoke(window, null)! ||
                store.Load() is null ||
                typeof(MainWindow).GetField("latestObservedBoard", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("verifiedOpeningCandidateSignature", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("verifiedOpeningCandidateBoard", flags)!.GetValue(window) is not null ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "Manual confirmation retained stale observations/candidates instead of forcing a fresh scan.");

            var move = XiangqiEngine.LegalMoves(board, 1)[0];
            var afterMove = ApplyMove(board, move);
            typeof(MainWindow).GetMethod("ApplyPositionChange", flags)!.Invoke(
                window, new object?[] { board, afterMove, null });
            if (!((char[])typeof(MainWindow).GetField("lastBoard", flags)!.GetValue(window)!)
                    .SequenceEqual(afterMove) ||
                (int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(window)! != -1 ||
                ((HashSet<int>)typeof(MainWindow).GetField("correctionConflictSquares", flags)!
                    .GetValue(window)!).Count != 0 ||
                window.MoveText.Text != "等待对方行棋")
                throw new InvalidOperationException(
                    "The next unique legal move after an unknown-turn correction was not synchronized automatically.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestManualCorrectionAlwaysRestartsMonitoring()
    {
        var window = new MainWindow();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        try
        {
            typeof(MainWindow).GetField("selectedWindow", flags)!.SetValue(window, new IntPtr(1));
            typeof(MainWindow).GetField("manualPaused", flags)!.SetValue(window, false);
            timer.Stop();
            typeof(MainWindow).GetMethod("FinishManualCorrection", flags)!.Invoke(window, null);
            if (!timer.IsEnabled)
                throw new InvalidOperationException(
                    "Completing manual correction failed to restart monitoring when it was not manually paused.");

            timer.Stop();
            typeof(MainWindow).GetField("manualPaused", flags)!.SetValue(window, true);
            typeof(MainWindow).GetMethod("FinishManualCorrection", flags)!.Invoke(window, null);
            if (timer.IsEnabled)
                throw new InvalidOperationException(
                    "Completing manual correction restarted monitoring despite an explicit manual pause.");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TestManualCorrectionCyclesWithoutDropdown()
    {
        var directory = Path.Combine(
            TestTemporaryDirectoryRoot,
            $"china-chess-manual-cycle-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic;
        try
        {
            if (window.FindName("PieceCorrectionPicker") is not null)
                throw new InvalidOperationException("The manual-correction dropdown should not be displayed.");

            var board = XiangqiEngine.StartingPosition();
            var expectedPiece = (char)typeof(MainWindow)
                .GetMethod(
                    "NextManualPiece",
                    System.Reflection.BindingFlags.Static |
                    System.Reflection.BindingFlags.NonPublic)!
                .Invoke(null, new object[] { board[0] })!;
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 0);

            var canvas = window.FindName("BoardCanvas") as System.Windows.Controls.Canvas
                ?? throw new InvalidOperationException("The board preview canvas was not found.");
            canvas.Measure(new System.Windows.Size(420, 360));
            canvas.Arrange(new Rect(0, 0, 420, 360));
            typeof(MainWindow).GetMethod("RenderBoard", flags)!.Invoke(
                window,
                new object?[] { board, new HashSet<int>(), new HashSet<int>() });
            var geometry = ((double OriginX, double OriginY, double PitchX, double PitchY))
                typeof(MainWindow).GetMethod("GetBoardGeometry", flags)!.Invoke(window, null)!;
            var point = new Point(geometry.OriginX, geometry.OriginY);
            typeof(MainWindow).GetMethod("ProcessBoardMouseDown", flags)!.Invoke(
                window,
                new object[]
                {
                    System.Windows.Input.MouseButton.Left,
                    point,
                    System.Windows.Input.ModifierKeys.None
                });

            var corrected = (char[])typeof(MainWindow).GetField("correctionBoard", flags)!
                .GetValue(window)!;
            if (corrected[0] != expectedPiece)
                throw new InvalidOperationException(
                    "A plain left click did not preserve manual correction through piece cycling.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestShortcutPieceCorrectionActions()
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var swapDirectory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-shortcut-swap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(swapDirectory);
        var swapStore = new PositionRecordStore(Path.Combine(swapDirectory, "position.json"));
        var swapWindow = new MainWindow(swapStore);
        try
        {
            var picker = swapWindow.FindName("PieceReplacementPicker")
                as System.Windows.Controls.ListBox
                ?? throw new InvalidOperationException("The on-board piece replacement list was not found.");
            var pieceCodes = picker.Items.Cast<System.Windows.Controls.ListBoxItem>()
                .Select(item => item.Tag as string)
                .ToArray();
            if (pieceCodes.Length != 14 ||
                !pieceCodes.SequenceEqual(new[]
                {
                    "K", "A", "E", "H", "R", "C", "P",
                    "k", "a", "e", "h", "r", "c", "p"
                }))
                throw new InvalidOperationException(
                    "The replacement menu must expose every red and black piece exactly once.");
            if (swapWindow.FindName("PieceCorrectionPicker") is not null)
                throw new InvalidOperationException("The manual-correction dropdown should not be displayed.");
            foreach (var item in picker.Items.Cast<System.Windows.Controls.ListBoxItem>())
            {
                var expectedColor = char.IsUpper(((string)item.Tag)[0])
                    ? Color.FromRgb(242, 138, 131)
                    : Color.FromRgb(194, 208, 220);
                if (item.Foreground is not SolidColorBrush itemBrush ||
                    itemBrush.Color != expectedColor)
                    throw new InvalidOperationException(
                        "The Ctrl+right-click replacement menu did not preserve each piece's red/black color.");
            }

            var opening = XiangqiEngine.StartingPosition();
            var candidate = (char[])opening.Clone();
            (candidate[81], candidate[82]) = (candidate[82], candidate[81]);
            if (!XiangqiEngine.IsValidPosition(candidate))
                throw new InvalidOperationException("The test piece swap should produce a valid Xiangqi position.");
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(swapWindow, opening);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(swapWindow, 0);
            var canvas = swapWindow.FindName("BoardCanvas") as System.Windows.Controls.Canvas
                ?? throw new InvalidOperationException("The board preview canvas was not found.");
            canvas.Measure(new System.Windows.Size(420, 360));
            canvas.Arrange(new Rect(0, 0, 420, 360));
            typeof(MainWindow).GetMethod("RenderBoard", flags)!.Invoke(
                swapWindow, new object?[] { opening, new HashSet<int>(), new HashSet<int>() });
            var geometry = ((double OriginX, double OriginY, double PitchX, double PitchY))
                typeof(MainWindow).GetMethod("GetBoardGeometry", flags)!.Invoke(swapWindow, null)!;
            var processBoardMouseDown = typeof(MainWindow).GetMethod("ProcessBoardMouseDown", flags)!;
            Point CenterOf(int square) => new(
                geometry.OriginX + square % 9 * geometry.PitchX,
                geometry.OriginY + square / 9 * geometry.PitchY);
            processBoardMouseDown.Invoke(swapWindow, new object[]
            {
                System.Windows.Input.MouseButton.Left,
                CenterOf(81),
                System.Windows.Input.ModifierKeys.Control
            });
            var selectionMarkerVisible = canvas.Children.OfType<System.Windows.Shapes.Ellipse>()
                .Any(marker => marker.Stroke is SolidColorBrush brush &&
                               brush.Color == Color.FromRgb(69, 220, 235));
            if ((int?)typeof(MainWindow).GetField("pendingSwapSquare", flags)!.GetValue(swapWindow) != 81 ||
                !selectionMarkerVisible)
                throw new InvalidOperationException(
                    "The first Ctrl+click did not retain and visibly mark the selected piece.");
            processBoardMouseDown.Invoke(swapWindow, new object[]
            {
                System.Windows.Input.MouseButton.Left,
                CenterOf(82),
                System.Windows.Input.ModifierKeys.Control
            });
            var pendingSwapBoard = (char[])typeof(MainWindow)
                .GetField("correctionBoard", flags)!.GetValue(swapWindow)!;
            var swapEdits = (bool[])typeof(MainWindow).GetField("manualEdits", flags)!
                .GetValue(swapWindow)!;
            if (swapStore.Load() is not null ||
                !pendingSwapBoard.SequenceEqual(candidate) ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!.GetValue(swapWindow)!)
                    .SequenceEqual(opening) ||
                !swapEdits[81] ||
                !swapEdits[82] ||
                typeof(MainWindow).GetField("pendingSwapSquare", flags)!.GetValue(swapWindow) is not null ||
                !swapWindow.StatusText.Text.Contains("手动校正", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "A valid two-piece swap did not preserve both identity changes for manual confirmation.");

            var mapPieceCode = typeof(MainWindow).GetMethod("MapDisplayedPieceToBoard",
                System.Reflection.BindingFlags.Static | flags)!;
            if ((char)mapPieceCode.Invoke(null, new object[] { 'K' })! != 'k' ||
                (char)mapPieceCode.Invoke(null, new object[] { 'p' })! != 'P')
                throw new InvalidOperationException(
                    "Displayed red/black piece choices were not mapped to the board orientation.");
        }

        finally
        {
            swapWindow.Close();
            if (Directory.Exists(swapDirectory))
                Directory.Delete(swapDirectory, recursive: true);
        }

        var replacementDirectory =
            Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-shortcut-replacement-{Guid.NewGuid():N}");
        Directory.CreateDirectory(replacementDirectory);
        var replacementStore =
            new PositionRecordStore(Path.Combine(replacementDirectory, "position.json"));
        var replacementWindow = new MainWindow(replacementStore);
        try
        {
            var sparsePosition = new char[90];
            sparsePosition[4] = 'k';
            sparsePosition[40] = 'R';
            sparsePosition[85] = 'K';
            if (!XiangqiEngine.IsValidPosition(sparsePosition))
                throw new InvalidOperationException("The test replacement position should be valid.");
            var expected = (char[])sparsePosition.Clone();
            expected[40] = 'h';
            if (!XiangqiEngine.IsValidPosition(expected))
                throw new InvalidOperationException("The test replacement should preserve a valid position.");
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(replacementWindow, sparsePosition);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(replacementWindow, 0);
            typeof(MainWindow).GetField("bottomIsBlack", flags)!.SetValue(replacementWindow, true);
            var replacementCanvas = replacementWindow.FindName("BoardCanvas")
                as System.Windows.Controls.Canvas
                ?? throw new InvalidOperationException("The board preview canvas was not found.");
            replacementCanvas.Measure(new System.Windows.Size(420, 360));
            replacementCanvas.Arrange(new Rect(0, 0, 420, 360));
            typeof(MainWindow).GetMethod("RenderBoard", flags)!.Invoke(
                replacementWindow, new object?[] { sparsePosition, new HashSet<int>(), new HashSet<int>() });
            var replacementGeometry = ((double OriginX, double OriginY, double PitchX, double PitchY))
                typeof(MainWindow).GetMethod("GetBoardGeometry", flags)!.Invoke(replacementWindow, null)!;
            var replacementPoint = new Point(
                replacementGeometry.OriginX + 4 * replacementGeometry.PitchX,
                replacementGeometry.OriginY + 4 * replacementGeometry.PitchY);
            var replacementPopup = replacementWindow.FindName("PieceReplacementPopup")
                as System.Windows.Controls.Primitives.Popup
                ?? throw new InvalidOperationException("The on-board replacement popup was not found.");
            if (!replacementPopup.StaysOpen)
                throw new InvalidOperationException("The replacement popup must remain open after its activating click.");
            typeof(MainWindow).GetMethod("ProcessBoardMouseDown", flags)!.Invoke(
                replacementWindow,
                new object[]
                {
                    System.Windows.Input.MouseButton.Right,
                    replacementPoint,
                    System.Windows.Input.ModifierKeys.Control
                });
            if ((int?)typeof(MainWindow).GetField("pieceReplacementSquare", flags)!
                    .GetValue(replacementWindow) != 40)
                throw new InvalidOperationException(
                    "Ctrl+right-click did not capture the replacement target square.");
            var replacementPicker = replacementWindow.FindName("PieceReplacementPicker")
                as System.Windows.Controls.ListBox
                ?? throw new InvalidOperationException("The replacement list was not found.");
            replacementPicker.SelectedItem = replacementPicker.Items
                .Cast<System.Windows.Controls.ListBoxItem>()
                .Single(item => Equals(item.Tag, "H"));
            var pendingReplacement = (char[])typeof(MainWindow)
                .GetField("correctionBoard", flags)!.GetValue(replacementWindow)!;
            var replacementEdits = (bool[])typeof(MainWindow).GetField("manualEdits", flags)!
                .GetValue(replacementWindow)!;
            if (replacementStore.Load() is not null ||
                !pendingReplacement.SequenceEqual(expected) ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(replacementWindow)!).SequenceEqual(sparsePosition) ||
                !replacementEdits[40] ||
                !replacementWindow.StatusText.Text.Contains("手动校正", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "The replacement menu did not preserve the selected identity change for manual confirmation.");

            var inputSurface = replacementWindow.FindName("BoardInputSurface")
                as System.Windows.Controls.Border
                ?? throw new InvalidOperationException("The board input surface was not found.");
            if (!inputSurface.IsHitTestVisible)
                throw new InvalidOperationException(
                    "The board input surface must remain available when the canvas is disabled.");
            replacementCanvas.IsHitTestVisible = false;
            var blockedInputHandled = (bool)typeof(MainWindow).GetMethod("ProcessBoardMouseDown", flags)!
                .Invoke(replacementWindow, new object[]
                {
                    System.Windows.Input.MouseButton.Right,
                    replacementPoint,
                    System.Windows.Input.ModifierKeys.Control
                })!;
            if (!blockedInputHandled ||
                (int?)typeof(MainWindow).GetField("pieceReplacementSquare", flags)!
                    .GetValue(replacementWindow) is not null ||
                !replacementWindow.StatusText.Text.Contains("手动校正尚未完成", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Clicks during manual correction must be blocked with accurate feedback.");
        }
        finally
        {
            replacementWindow.Close();
            if (Directory.Exists(replacementDirectory))
                Directory.Delete(replacementDirectory, recursive: true);
        }

        var blockedDirectory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-shortcut-blocked-{Guid.NewGuid():N}");
        Directory.CreateDirectory(blockedDirectory);
        var blockedStore = new PositionRecordStore(Path.Combine(blockedDirectory, "position.json"));
        var blockedWindow = new MainWindow(blockedStore);
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(blockedWindow, opening);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(blockedWindow, 0);
            ((HashSet<int>)typeof(MainWindow).GetField("inferredSquares", flags)!.GetValue(blockedWindow)!)
                .Add(0);

            var swapApplied = (bool)typeof(MainWindow).GetMethod("ApplyShortcutSwap", flags)!.Invoke(
                blockedWindow, new object[] { 81, 82 })!;
            var pendingSwap = (char[])typeof(MainWindow).GetField("correctionBoard", flags)!
                .GetValue(blockedWindow)!;
            var expectedPendingSwap = (char[])opening.Clone();
            (expectedPendingSwap[81], expectedPendingSwap[82]) =
                (expectedPendingSwap[82], expectedPendingSwap[81]);
            if (!swapApplied ||
                blockedStore.Load() is not null ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!.GetValue(blockedWindow)!)
                    .SequenceEqual(opening) ||
                !pendingSwap.SequenceEqual(expectedPendingSwap) ||
                !blockedWindow.StatusText.Text.Contains("已应用", StringComparison.Ordinal) ||
                !blockedWindow.StatusText.Text.Contains("待核对", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "A shortcut correction was not applied separately from its blocked auto-confirmation.");
        }
        finally
        {
            blockedWindow.Close();
            if (Directory.Exists(blockedDirectory))
                Directory.Delete(blockedDirectory, recursive: true);
        }

        var pendingReplacementDirectory =
            Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-shortcut-pending-replacement-{Guid.NewGuid():N}");
        Directory.CreateDirectory(pendingReplacementDirectory);
        var pendingReplacementStore =
            new PositionRecordStore(Path.Combine(pendingReplacementDirectory, "position.json"));
        var pendingReplacementWindow = new MainWindow(pendingReplacementStore);
        try
        {
            var position = new char[90];
            position[4] = 'k';
            position[40] = 'R';
            position[85] = 'K';
            var expected = (char[])position.Clone();
            expected[39] = 'K';
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(pendingReplacementWindow, position);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(pendingReplacementWindow, 0);
            ((HashSet<int>)typeof(MainWindow).GetField("inferredSquares", flags)!
                .GetValue(pendingReplacementWindow)!).Add(39);

            var replacementCanvas = pendingReplacementWindow.FindName("BoardCanvas")
                as System.Windows.Controls.Canvas
                ?? throw new InvalidOperationException("The board preview canvas was not found.");
            replacementCanvas.Measure(new System.Windows.Size(420, 360));
            replacementCanvas.Arrange(new Rect(0, 0, 420, 360));
            typeof(MainWindow).GetMethod("RenderBoard", flags)!.Invoke(
                pendingReplacementWindow,
                new object?[] { position, new HashSet<int> { 39 }, new HashSet<int>() });
            var geometry = ((double OriginX, double OriginY, double PitchX, double PitchY))
                typeof(MainWindow).GetMethod("GetBoardGeometry", flags)!.Invoke(
                    pendingReplacementWindow, null)!;
            var targetPoint = new Point(
                geometry.OriginX + 3 * geometry.PitchX,
                geometry.OriginY + 4 * geometry.PitchY);
            typeof(MainWindow).GetMethod("ProcessBoardMouseDown", flags)!.Invoke(
                pendingReplacementWindow,
                new object[]
                {
                    System.Windows.Input.MouseButton.Right,
                    targetPoint,
                    System.Windows.Input.ModifierKeys.Control
                });
            if ((int?)typeof(MainWindow).GetField("pieceReplacementSquare", flags)!
                    .GetValue(pendingReplacementWindow) != 39)
                throw new InvalidOperationException(
                    "Ctrl+right-click on an empty intersection did not open piece selection.");
            var replacementPicker = pendingReplacementWindow.FindName("PieceReplacementPicker")
                as System.Windows.Controls.ListBox
                ?? throw new InvalidOperationException("The replacement list was not found.");
            replacementPicker.SelectedItem = replacementPicker.Items
                .Cast<System.Windows.Controls.ListBoxItem>()
                .Single(item => Equals(item.Tag, "K"));
            var pendingCorrection = (char[])typeof(MainWindow).GetField("correctionBoard", flags)!
                .GetValue(pendingReplacementWindow)!;
            if (pendingReplacementStore.Load() is not null ||
                !pendingCorrection.SequenceEqual(expected) ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(pendingReplacementWindow)!).SequenceEqual(position) ||
                !pendingReplacementWindow.StatusText.Text.Contains("规则检查未通过", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "An illegal replacement on an empty intersection was not applied and validated.");

            var invalidMarkers = replacementCanvas.Children.OfType<System.Windows.Shapes.Ellipse>()
                .Where(marker => marker.Stroke is SolidColorBrush brush &&
                                 brush.Color == Color.FromRgb(255, 75, 75))
                .Select(marker =>
                {
                    var centerX = System.Windows.Controls.Canvas.GetLeft(marker) + marker.Width / 2;
                    var centerY = System.Windows.Controls.Canvas.GetTop(marker) + marker.Height / 2;
                    var col = (int)Math.Round((centerX - geometry.OriginX) / geometry.PitchX);
                    var row = (int)Math.Round((centerY - geometry.OriginY) / geometry.PitchY);
                    return row * 9 + col;
                })
                .ToHashSet();
            if (!invalidMarkers.SetEquals(new[] { 39, 85 }))
                throw new InvalidOperationException(
                    "An illegal replacement did not circle all affected kings.");
        }
        finally
        {
            pendingReplacementWindow.Close();
            if (Directory.Exists(pendingReplacementDirectory))
                Directory.Delete(pendingReplacementDirectory, recursive: true);
        }
    }

    private static void TestRuleViolationMarkers()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-illegal-markers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var board = new char[90];
            board[4] = 'k';
            board[85] = 'K';
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            var canvas = window.FindName("BoardCanvas") as System.Windows.Controls.Canvas
                ?? throw new InvalidOperationException("The board preview canvas was not found.");
            canvas.Measure(new System.Windows.Size(420, 360));
            canvas.Arrange(new Rect(0, 0, 420, 360));
            typeof(MainWindow).GetMethod("RenderBoard", flags)!.Invoke(
                window, new object?[] { board, new HashSet<int>(), new HashSet<int>() });

            var geometry = ((double OriginX, double OriginY, double PitchX, double PitchY))
                typeof(MainWindow).GetMethod("GetBoardGeometry", flags)!.Invoke(window, null)!;
            var markedSquares = canvas.Children.OfType<System.Windows.Shapes.Ellipse>()
                .Where(marker => marker.Stroke is SolidColorBrush brush &&
                                 brush.Color == Color.FromRgb(255, 75, 75))
                .Select(marker =>
                {
                    var centerX = System.Windows.Controls.Canvas.GetLeft(marker) + marker.Width / 2;
                    var centerY = System.Windows.Controls.Canvas.GetTop(marker) + marker.Height / 2;
                    var col = (int)Math.Round((centerX - geometry.OriginX) / geometry.PitchX);
                    var row = (int)Math.Round((centerY - geometry.OriginY) / geometry.PitchY);
                    return row * 9 + col;
                })
                .ToHashSet();
            if (!markedSquares.SetEquals(new[] { 4, 85 }))
                throw new InvalidOperationException(
                    "Rule-invalid facing kings were not circled at their board intersections.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestShortcutInteractionPausesMonitoring()
    {
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(
                TestTemporaryDirectoryRoot, $"china-chess-shortcut-pause-{Guid.NewGuid():N}", "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        try
        {
            typeof(MainWindow).GetField("selectedWindow", flags)!.SetValue(window, new IntPtr(1));
            timer.Start();
            typeof(MainWindow).GetMethod("BeginShortcutInteractionPause", flags)!.Invoke(window, null);
            if (timer.IsEnabled ||
                !(bool)typeof(MainWindow).GetField("manualCorrectionActive", flags)!.GetValue(window)! ||
                !(bool)typeof(MainWindow).GetField("shortcutInteractionOwnsManualCorrection", flags)!
                    .GetValue(window)!)
                throw new InvalidOperationException(
                    "Starting a shortcut gesture did not pause scanning for the pending selection.");

            typeof(MainWindow).GetMethod("CancelShortcutInteractionPause", flags)!.Invoke(window, null);
            if (!timer.IsEnabled ||
                (bool)typeof(MainWindow).GetField("manualCorrectionActive", flags)!.GetValue(window)! ||
                (bool)typeof(MainWindow).GetField("shortcutInteractionOwnsManualCorrection", flags)!
                    .GetValue(window)!)
                throw new InvalidOperationException(
                    "Cancelling a shortcut gesture did not restore the previous monitoring state.");
        }
        finally
        {
            timer.Stop();
            window.Close();
        }
    }

    private static void TestResumeAfterMinimizeUsesIncrementalFastPolling()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-resume-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        try
        {
            timer.Stop();
            var board = XiangqiEngine.StartingPosition();
            var area = new Rect(10, 20, 300, 320);
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            typeof(MainWindow).GetField("boardArea", flags)!.SetValue(window, area);
            typeof(MainWindow).GetField("relativeArea", flags)!.SetValue(
                window, new Rect(0.1, 0.1, 0.6, 0.7));
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetField("currentHint", flags)!.SetValue(
                window, XiangqiEngine.LegalMoves(board, 1)[0]);
            typeof(MainWindow).GetField("suppressHint", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("minimizedPaused", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("manualPaused", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("expeditePolling", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("allowResync", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("lastAutoScan", flags)!.SetValue(window, DateTime.UtcNow);
            typeof(MainWindow).GetMethod("PauseForMinimizedGameWindow", flags)!.Invoke(window, null);

            if (timer.IsEnabled ||
                typeof(MainWindow).GetField("currentHint", flags)!.GetValue(window) is not null ||
                !(bool)typeof(MainWindow).GetField("suppressHint", flags)!.GetValue(window)! ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "Minimizing the game did not pause polling and invalidate the old move hint.");

            typeof(MainWindow).GetMethod("ResumeFromMinimizedGameWindow", flags)!.Invoke(window, null);
            if (!timer.IsEnabled ||
                timer.Interval != TimeSpan.FromMilliseconds(100) ||
                (DateTime)typeof(MainWindow).GetField("lastAutoScan", flags)!.GetValue(window)! != DateTime.MinValue ||
                !Equals(typeof(MainWindow).GetField("boardArea", flags)!.GetValue(window), area) ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)! ||
                (bool)typeof(MainWindow).GetMethod("ShouldAllowOrientationInference", flags)!.Invoke(window, null)!)
                throw new InvalidOperationException(
                    "Restoring a known board did not request fast incremental polling while preserving its calibrated orientation.");

            timer.Stop();
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, null);
            typeof(MainWindow).GetField("manuallyConfirmedBoard", flags)!.SetValue(window, null);
            typeof(MainWindow).GetField("correctionBoard", flags)!.SetValue(window, null);
            typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(window, DateTime.UtcNow);
            typeof(MainWindow).GetField("minimizedPaused", flags)!.SetValue(window, false);
            typeof(MainWindow).GetMethod("PauseForMinimizedGameWindow", flags)!.Invoke(window, null);
            typeof(MainWindow).GetMethod("ResumeFromMinimizedGameWindow", flags)!.Invoke(window, null);

            if (!timer.IsEnabled ||
                typeof(MainWindow).GetField("boardArea", flags)!.GetValue(window) is not null ||
                (Rect)typeof(MainWindow).GetField("relativeArea", flags)!.GetValue(window)! != Rect.Empty ||
                (DateTime)typeof(MainWindow).GetField("latestObservationAt", flags)!.GetValue(window)! != DateTime.MinValue ||
                window.MoveText.Text != "正在重新识别棋盘…")
                throw new InvalidOperationException(
                    "Restoring without a recognized board did not discard stale capture state and restart localization.");
        }
        finally
        {
            timer.Stop();
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestForegroundReturnAcceleratesPolling()
    {
        var window = new MainWindow();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        var handleForegroundChanged = typeof(MainWindow).GetMethod(
            "HandleTargetForegroundChanged", flags)!;
        var area = new Rect(10, 20, 300, 320);
        try
        {
            timer.Stop();
            timer.Interval = TimeSpan.FromMilliseconds(250);
            typeof(MainWindow).GetField("boardArea", flags)!.SetValue(window, area);
            typeof(MainWindow).GetField("expeditePolling", flags)!.SetValue(window, false);
            handleForegroundChanged.Invoke(window, new object[] { true });
            if (timer.Interval != TimeSpan.FromMilliseconds(100) ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)! ||
                !Equals(typeof(MainWindow).GetField("boardArea", flags)!.GetValue(window), area))
                throw new InvalidOperationException(
                    "Returning to the game foreground did not accelerate recognition while retaining calibration.");

            typeof(MainWindow).GetField("expeditePolling", flags)!.SetValue(window, false);
            timer.Interval = TimeSpan.FromMilliseconds(250);
            handleForegroundChanged.Invoke(window, new object[] { true });
            if (timer.Interval != TimeSpan.FromMilliseconds(250) ||
                (bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "An unchanged foreground state repeatedly restarted accelerated polling.");

            handleForegroundChanged.Invoke(window, new object[] { false });
            handleForegroundChanged.Invoke(window, new object[] { true });
            if (timer.Interval != TimeSpan.FromMilliseconds(100) ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "A later foreground return did not trigger accelerated polling again.");
        }
        finally
        {
            timer.Stop();
            window.Close();
        }
    }

    private static void TestTerminalStateKeepsNextGameMonitoring()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-terminal-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        try
        {
            var terminalPosition = MinimalPosition();
            terminalPosition[12] = 'R';
            terminalPosition[13] = 'R';
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, -1);

            if (!XiangqiEngine.IsValidPosition(terminalPosition) ||
                !(bool)typeof(MainWindow).GetMethod("ShowTerminalResultIfNeeded", flags)!
                    .Invoke(window, new object[] { terminalPosition })! ||
                !timer.IsEnabled ||
                timer.Interval != TimeSpan.FromMilliseconds(500))
                throw new InvalidOperationException(
                    "A terminal result stopped next-game monitoring or used the wrong terminal polling interval.");

            var terminalBoard = (char[])typeof(MainWindow).GetField("terminalBoard", flags)!
                .GetValue(window)!;
            if (!terminalBoard.SequenceEqual(terminalPosition) ||
                !(bool)typeof(MainWindow).GetMethod("ShowTerminalResultIfNeeded", flags)!
                    .Invoke(window, new object[] { terminalPosition })! ||
                !timer.IsEnabled)
                throw new InvalidOperationException(
                    "Repeated terminal observations did not preserve the terminal state and lightweight polling.");

            var opening = XiangqiEngine.StartingPosition();
            var openingOccupancy = opening.Select(piece => piece != '\0').ToArray();
            var detector = typeof(MainWindow).GetMethod("IsNewGameOpening", flags)!;
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, terminalPosition);
            if (!(bool)detector.Invoke(window, new object[] { opening, openingOccupancy })!)
                throw new InvalidOperationException(
                    "A standard opening was not recognized while the previous game was terminal.");
        }
        finally
        {
            timer.Stop();
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestMainWindowResourceCleanup()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-window-cleanup-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var pollingTimer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        var windowStateTimer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("windowStateTimer", flags)!.GetValue(window)!;
        var updateCheckTimer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("updateCheckTimer", flags)!.GetValue(window)!;
        var updateCancellation = (CancellationTokenSource)typeof(MainWindow)
            .GetField("updateCheckCancellation", flags)!.GetValue(window)!;
        var recommendationCancellation = new CancellationTokenSource();
        var probabilityCancellation = new CancellationTokenSource();
        var engineSession = (PikafishEngineSession)typeof(MainWindow)
            .GetField("pikafishSession", flags)!.GetValue(window)!;
        var sessionDisposed = typeof(PikafishEngineSession).GetField("disposed", flags)!;
        var closed = false;
        try
        {
            pollingTimer.Start();
            windowStateTimer.Start();
            updateCheckTimer.Start();
            typeof(MainWindow).GetField("recommendationCancellation", flags)!
                .SetValue(window, recommendationCancellation);
            typeof(MainWindow).GetField("winProbabilityCancellation", flags)!
                .SetValue(window, probabilityCancellation);

            var closeFrame = new System.Windows.Threading.DispatcherFrame();
            window.Closed += (_, _) => closeFrame.Continue = false;
            window.Close();
            System.Windows.Threading.Dispatcher.PushFrame(closeFrame);
            closed = true;

            if (pollingTimer.IsEnabled || windowStateTimer.IsEnabled || updateCheckTimer.IsEnabled ||
                !updateCancellation.IsCancellationRequested ||
                !recommendationCancellation.IsCancellationRequested ||
                !probabilityCancellation.IsCancellationRequested ||
                (int)sessionDisposed.GetValue(engineSession)! == 0)
                throw new InvalidOperationException(
                    "Closing the main window did not stop timers, cancel work, and dispose the engine session.");
        }
        finally
        {
            if (!closed)
                window.Close();
            recommendationCancellation.Dispose();
            probabilityCancellation.Dispose();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestHintOverlayCanBeHiddenForCapture()
    {
        var overlay = new HintOverlay();
        try
        {
            var board = XiangqiEngine.StartingPosition();
            var move = XiangqiEngine.LegalMoves(board, 1)[0];
            var grid = new Rect(100, 100, 800, 900);
            overlay.ShowMove(grid, move, false, 1);
            if (!overlay.IsShowingMove || !overlay.HasContinuousMoveAnimation ||
                !overlay.HideForCapture() || overlay.IsShowingMove)
                throw new InvalidOperationException(
                    "The continuously animated recommendation overlay was not shown or hidden for capture.");
            if (overlay.HideForCapture())
                throw new InvalidOperationException(
                    "Hiding an already hidden recommendation overlay reported a second visibility change.");

            overlay.ShowMove(grid, move, false, 1);
            if (!overlay.IsShowingMove)
                throw new InvalidOperationException(
                    "The recommendation overlay was not restored after capture.");
        }
        finally
        {
            overlay.Close();
        }
    }

    private static void TestBoardScanDiagnosticsAreBounded()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-diagnostics-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "board-scan.log");
        try
        {
            var diagnostics = new BoardScanDiagnostics(path, maximumBytes: 256);
            diagnostics.WriteThrottled("heartbeat", TimeSpan.FromMinutes(1), "poll", "first");
            diagnostics.WriteThrottled("heartbeat", TimeSpan.FromMinutes(1), "poll", "duplicate");
            if (File.ReadAllLines(path).Length != 1 ||
                !File.ReadAllText(path).Contains("|poll|first", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Board scan diagnostics did not throttle repeated heartbeat entries.");

            for (var index = 0; index < 12; index++)
                diagnostics.Write("scan", new string('x', 80));
            if (new FileInfo(path).Length > 256)
                throw new InvalidOperationException(
                    "Board scan diagnostics exceeded the configured local log size limit.");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestProvisionalRecommendationDoesNotShowHintOverlay()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-provisional-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var board = XiangqiEngine.StartingPosition();
            var move = XiangqiEngine.LegalMoves(board, 1)[0];
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetField("thinking", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("suppressHint", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("correctionBoard", flags)!.SetValue(window, null);
            typeof(MainWindow).GetField("pendingBoard", flags)!.SetValue(window, null);
            typeof(MainWindow).GetField("screenGridArea", flags)!
                .SetValue(window, new Rect(100, 100, 800, 900));
            typeof(MainWindow).GetField("automaticRecoveryPending", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("manualCorrectionActive", flags)!.SetValue(window, false);
            var revision = (int)typeof(MainWindow).GetField("analysisRevision", flags)!.GetValue(window)!;
            var recommendationType = typeof(MainWindow).GetNestedType(
                "RecommendationResult", System.Reflection.BindingFlags.NonPublic)!;
            var recommendation = Activator.CreateInstance(
                recommendationType, new object?[] { move, "cp 22" })!;
            typeof(MainWindow).GetMethod("ShowProvisionalRecommendation", flags)!.Invoke(
                window, new[] { board, recommendation, (object)revision });

            var overlay = typeof(MainWindow).GetField("hintOverlay", flags)!.GetValue(window)!;
            if (typeof(MainWindow).GetField("currentHint", flags)!.GetValue(window) is not null ||
                (bool)overlay.GetType().GetProperty("IsShowingMove")!.GetValue(overlay)! ||
                !window.MoveText.Text.Contains("分析中", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"A provisional search candidate should update text without drawing a board hint: " +
                    $"hint={typeof(MainWindow).GetField("currentHint", flags)!.GetValue(window)}, " +
                    $"overlay={overlay.GetType().GetProperty("IsShowingMove")!.GetValue(overlay)}, " +
                    $"text={window.MoveText.Text}");

            var grid = (Rect)typeof(MainWindow).GetField("screenGridArea", flags)!.GetValue(window)!;
            overlay.GetType().GetMethod("ShowMove")!.Invoke(
                overlay, new object[] { grid, move, false, 1d });
            if (!(bool)overlay.GetType().GetProperty("IsShowingMove")!.GetValue(overlay)!)
                throw new InvalidOperationException(
                    "The final recommendation did not show its green board hint.");
            var canvas = (System.Windows.Controls.Canvas)overlay.GetType()
                .GetField("canvas", flags)!.GetValue(overlay)!;
            var hintBrushes = canvas.Children
                .OfType<System.Windows.Shapes.Shape>()
                .SelectMany(shape => new[] { shape.Fill, shape.Stroke })
                .OfType<System.Windows.Media.SolidColorBrush>()
                .ToArray();
            if (!hintBrushes.Any(brush => brush.Color == System.Windows.Media.Colors.LimeGreen) ||
                hintBrushes.Any(brush =>
                    brush.Color == System.Windows.Media.Color.FromRgb(255, 190, 70)))
                throw new InvalidOperationException(
                    "The final recommendation animation was not green-only.");
        }

        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestInvalidRecommendationIsReported()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-invalid-recommendation-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetField("suppressHint", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("manualPaused", flags)!.SetValue(window, false);
            typeof(MainWindow).GetField("minimizedPaused", flags)!.SetValue(window, false);
            var recommend = typeof(MainWindow).GetMethod("RecommendAsync", flags)
                ?? throw new InvalidOperationException("The asynchronous recommendation entry point was not found.");
            var task = (Task)recommend.Invoke(window, new object[] { new char[5] })!;
            task.GetAwaiter().GetResult();

            if (window.StatusText.Text is not string status ||
                !status.StartsWith("棋盘/行棋方校验失败：", StringComparison.Ordinal) ||
                (bool)typeof(MainWindow).GetField("thinking", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    $"An invalid recommendation position was not reported safely: {window.StatusText.Text}");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestAnalysisProgressStopsOnUnreliableBoard()
    {
        var window = new MainWindow();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            window.StatusText.Text = "当前显示合法候选；临时状态";
            typeof(MainWindow).GetField("thinking", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetMethod("PauseAnalysisForUnreliableObservation", flags)!
                .Invoke(window, null);

            if (window.StatusText.Text.Contains("第 20 层", StringComparison.Ordinal) ||
                (int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(window)! != 0 ||
                !(bool)typeof(MainWindow).GetField("suppressHint", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "Unreliable board recognition did not stop stale engine progress.");

            window.StatusText.Text = "正在评估当前局面胜率…";
            typeof(MainWindow).GetMethod("InvalidateAnalysis", flags)!.Invoke(window, null);
            if (window.StatusText.Text.Contains("正在评估", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Changing the board did not clear the stale win-probability analysis status.");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TestBottomSideColorInference()
    {
        if (MainWindow.GetOpeningSideToMove(bottomSideIsBlack: false) != 1 ||
            MainWindow.GetOpeningSideToMove(bottomSideIsBlack: true) != -1)
            throw new InvalidOperationException(
                "The opening turn must remain red's first move after board-side normalization.");
        if (BoardVision.InferBottomSideIsBlackFromColorEvidence(
                topRedPieces: 16, topBlackPieces: 0,
                bottomRedPieces: 0, bottomBlackPieces: 16) != true)
            throw new InvalidOperationException("Black pieces at the bottom were not inferred.");
        if (BoardVision.InferBottomSideIsBlackFromColorEvidence(
                topRedPieces: 0, topBlackPieces: 16,
                bottomRedPieces: 16, bottomBlackPieces: 0) != false)
            throw new InvalidOperationException("Red pieces at the bottom were not inferred.");
        if (BoardVision.InferBottomSideIsBlackFromColorEvidence(
                topRedPieces: 0, topBlackPieces: 0,
                bottomRedPieces: 0, bottomBlackPieces: 0) is not null)
            throw new InvalidOperationException("Missing color evidence should remain inconclusive.");
        if (BoardVision.InferBottomSideIsBlackFromColorEvidence(
                topRedPieces: 1, topBlackPieces: 0,
                bottomRedPieces: 0, bottomBlackPieces: 16) is not null ||
            BoardVision.InferBottomSideIsBlackFromColorEvidence(
                topRedPieces: 8, topBlackPieces: 8,
                bottomRedPieces: 8, bottomBlackPieces: 8) is not null)
            throw new InvalidOperationException(
                "Sparse or contradictory color evidence should not flip the inferred board orientation.");
        if (BoardVision.InferBottomSideIsBlackFromColorEvidence(
                topRedPieces: 15, topBlackPieces: 1,
                bottomRedPieces: 0, bottomBlackPieces: 15) != true)
            throw new InvalidOperationException(
                "Strong opening color evidence was not preserved in the presence of a noisy piece.");
        if (!BoardVision.ShouldAllowOrientationReinference(
                hasTrustedOrientation: false, allowOrientationInference: true,
                exactOpeningLayout: false) ||
            BoardVision.ShouldAllowOrientationReinference(
                hasTrustedOrientation: true, allowOrientationInference: false,
                exactOpeningLayout: true) ||
            BoardVision.ShouldAllowOrientationReinference(
                hasTrustedOrientation: true, allowOrientationInference: true,
                exactOpeningLayout: false) ||
            !BoardVision.ShouldAllowOrientationReinference(
                hasTrustedOrientation: true, allowOrientationInference: true,
                exactOpeningLayout: true) ||
            !BoardVision.ShouldAllowOrientationReinference(
                hasTrustedOrientation: true, allowOrientationInference: true,
                exactOpeningLayout: false, partialOpeningLayout: true) ||
            BoardVision.ShouldAllowOrientationReinference(
                hasTrustedOrientation: true, allowOrientationInference: false,
                exactOpeningLayout: false, partialOpeningLayout: true))
            throw new InvalidOperationException(
                "A trusted orientation was not restricted to an explicitly authorized exact-opening recheck.");

        var lockedOrientation = BoardVision.ResolveBottomSideOrientation(
            colorEvidence: true, kingEvidence: false,
            trustedOrientation: false, allowReinference: false);
        if (lockedOrientation.BottomSideIsBlack || !lockedOrientation.IsReliable)
            throw new InvalidOperationException(
                "Reliable king placement agreeing with the trusted orientation did not resolve noisy color evidence.");

        var conflictingKingsAgainstTrustedOrientation = BoardVision.ResolveBottomSideOrientation(
            colorEvidence: false, kingEvidence: true,
            trustedOrientation: false, allowReinference: false);
        if (conflictingKingsAgainstTrustedOrientation.BottomSideIsBlack ||
            conflictingKingsAgainstTrustedOrientation.IsReliable)
            throw new InvalidOperationException(
                "King placement conflicting with a trusted game orientation was accepted without an authorized recheck.");

        var trustedOrientationWithoutConflict = BoardVision.ResolveBottomSideOrientation(
            colorEvidence: false, kingEvidence: null,
            trustedOrientation: false, allowReinference: false);
        if (trustedOrientationWithoutConflict.BottomSideIsBlack ||
            !trustedOrientationWithoutConflict.IsReliable)
            throw new InvalidOperationException(
                "A non-conflicting trusted orientation was discarded when one evidence source was unavailable.");

        var noisyColorAgainstTrustedOrientation = BoardVision.ResolveBottomSideOrientation(
            colorEvidence: true, kingEvidence: null,
            trustedOrientation: false, allowReinference: false);
        if (noisyColorAgainstTrustedOrientation.BottomSideIsBlack ||
            !noisyColorAgainstTrustedOrientation.IsReliable)
            throw new InvalidOperationException(
                "A noisy color distribution overrode a trusted orientation when king evidence was unavailable.");

        var confirmedNewOrientation = BoardVision.ResolveBottomSideOrientation(
            colorEvidence: true, kingEvidence: true,
            trustedOrientation: false, allowReinference: true);
        if (!confirmedNewOrientation.BottomSideIsBlack || !confirmedNewOrientation.IsReliable)
            throw new InvalidOperationException(
                "A new opening with corroborated color and king evidence did not update orientation.");

        var ambiguousNewOrientation = BoardVision.ResolveBottomSideOrientation(
            colorEvidence: true, kingEvidence: false,
            trustedOrientation: false, allowReinference: true);
        if (ambiguousNewOrientation.BottomSideIsBlack || !ambiguousNewOrientation.IsReliable)
            throw new InvalidOperationException(
                "Reliable king placement did not resolve conflicting color evidence during an authorized opening recheck.");
        var conflictingSingleNewEvidence = BoardVision.ResolveBottomSideOrientation(
            colorEvidence: true, kingEvidence: null,
            trustedOrientation: false, allowReinference: true);
        if (conflictingSingleNewEvidence.BottomSideIsBlack ||
            conflictingSingleNewEvidence.IsReliable)
            throw new InvalidOperationException(
                "A single signal overrode the trusted side during an opening-orientation recheck.");
        if (!BoardVision.ResolveBottomSideOrientation(
                colorEvidence: true, kingEvidence: null,
                trustedOrientation: null, allowReinference: true).IsReliable ||
            !BoardVision.ResolveBottomSideOrientation(
                colorEvidence: null, kingEvidence: false,
                trustedOrientation: null, allowReinference: true).IsReliable)
            throw new InvalidOperationException(
                "A strong standalone direction signal was discarded despite having no contradictory evidence.");
    }

    private static void TestOpeningLineOrientationConflictReclassification()
    {
        var startingPosition = XiangqiEngine.StartingPosition();
        var openingLine = (char[])startingPosition.Clone();
        openingLine[22] = openingLine[19];
        openingLine[19] = '\0';
        var occupiedSquares = openingLine.Select(piece => piece != '\0').ToArray();
        if (!OpeningPositionDetector.IsPotentialOpeningLineOccupancy(occupiedSquares) ||
            !OpeningPositionDetector.IsLegalContinuation(
                startingPosition, openingLine, expectedFirstSide: -1) ||
            !MainWindow.ShouldReclassifyPotentialOpeningLine(
                isPotentialOpeningLine: true,
                followsTrustedEarlyGameLine: false) ||
            MainWindow.ShouldReclassifyPotentialOpeningLine(
                isPotentialOpeningLine: true,
                followsTrustedEarlyGameLine: true) ||
            MainWindow.ShouldReclassifyPotentialOpeningLine(
                isPotentialOpeningLine: false,
                followsTrustedEarlyGameLine: false) ||
            MainWindow.CanReuseOpeningCandidateIdentity(
                sideOrientationIsReliable: false,
                candidateSignatureMatchesVerified: true) ||
            !MainWindow.CanReuseOpeningCandidateIdentity(
                sideOrientationIsReliable: true,
                candidateSignatureMatchesVerified: true) ||
            MainWindow.CanReuseOpeningCandidateIdentity(
                sideOrientationIsReliable: true,
                candidateSignatureMatchesVerified: false))
            throw new InvalidOperationException(
                "An orientation-conflicted opening line skipped fresh recognition or reused an orientation-unreliable cached result.");
    }

    private static void TestProvisionalBoardOrientation()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-provisional-orientation-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var adoptOrientation = typeof(MainWindow).GetMethod("AdoptObservedOrientationForUntrustedBoard", flags)
            ?? throw new InvalidOperationException("The provisional orientation handler was not found.");
        var bottomIsBlack = typeof(MainWindow).GetField("bottomIsBlack", flags)
            ?? throw new InvalidOperationException("The board orientation state was not found.");
        var lastBoard = typeof(MainWindow).GetField("lastBoard", flags)
            ?? throw new InvalidOperationException("The last stable board state was not found.");
        var manualCorrectionActive = typeof(MainWindow).GetField("manualCorrectionActive", flags)
            ?? throw new InvalidOperationException("The manual correction state was not found.");
        try
        {
            adoptOrientation.Invoke(window, new object[] { true });
            if (!(bool)bottomIsBlack.GetValue(window)!)
                throw new InvalidOperationException(
                    "A reliable detected orientation was not applied to an untrusted provisional board.");

            bottomIsBlack.SetValue(window, false);
            lastBoard.SetValue(window, XiangqiEngine.StartingPosition());
            adoptOrientation.Invoke(window, new object[] { true });
            if ((bool)bottomIsBlack.GetValue(window)!)
                throw new InvalidOperationException(
                    "A provisional observation changed the orientation of an existing stable board.");

            lastBoard.SetValue(window, null);
            manualCorrectionActive.SetValue(window, true);
            adoptOrientation.Invoke(window, new object[] { true });
            if ((bool)bottomIsBlack.GetValue(window)!)
                throw new InvalidOperationException(
                    "A provisional observation changed orientation during active manual correction.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUnreliableOrientationPreservesTrustedBoard()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-uncertain-color-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var trustedBoard = XiangqiEngine.StartingPosition();
            var hint = XiangqiEngine.LegalMoves(trustedBoard, 1)[0];
            var showUncertainBoard = typeof(MainWindow).GetMethod(
                "ShowOrientationUncertainBoard", flags)
                ?? throw new InvalidOperationException("The uncertain-orientation handler was not found.");
            var status = window.FindName("StatusText") as System.Windows.Controls.TextBlock
                ?? throw new InvalidOperationException("The analysis status text was not found.");
            var occupied = trustedBoard.Select(piece => piece != '\0').ToArray();

            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, trustedBoard);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetField("currentHint", flags)!.SetValue(window, hint);
            typeof(MainWindow).GetField("suppressHint", flags)!.SetValue(window, false);
            var analysisStatus = "已识别轮到己方，正在分析局面并刷新推荐…";
            status.Text = analysisStatus;
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(
                window, (char[])trustedBoard.Clone());
            typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(window, DateTime.UtcNow);

            showUncertainBoard.Invoke(window, new object?[] { trustedBoard, occupied });
            var recognitionSummary = window.FindName("RecognitionSummaryText") as System.Windows.Controls.TextBlock;
            if (!window.PieceCountText.Text.Contains("占位与校正一致", StringComparison.Ordinal) ||
                status.Text != analysisStatus ||
                recognitionSummary is null ||
                !recognitionSummary.Text.Contains("可信校正占位匹配", StringComparison.Ordinal) ||
                recognitionSummary.Text.Contains("无有效识别", StringComparison.Ordinal) ||
                typeof(MainWindow).GetField("currentHint", flags)!.GetValue(window) is not ChessMove retainedHint ||
                retainedHint != hint ||
                typeof(MainWindow).GetField("latestObservedBoard", flags)!.GetValue(window) is not null ||
                (DateTime)typeof(MainWindow).GetField("latestObservationAt", flags)!.GetValue(window)! == DateTime.MinValue)
                throw new InvalidOperationException(
                    "Uncertain color evidence with unchanged occupancy discarded the trusted position or stale-observation guard.");

            var changedOccupancy = (bool[])occupied.Clone();
            var removedSquare = Array.FindIndex(trustedBoard, piece => piece != '\0');
            changedOccupancy[removedSquare] = false;
            typeof(MainWindow).GetField("currentHint", flags)!.SetValue(window, hint);
            typeof(MainWindow).GetField("suppressHint", flags)!.SetValue(window, false);
            showUncertainBoard.Invoke(window, new object?[] { trustedBoard, changedOccupancy });
            if (!status.Text.Contains("颜色方向证据冲突", StringComparison.Ordinal) ||
                window.MoveText.Text != "等待红黑方确认" ||
                typeof(MainWindow).GetField("currentHint", flags)!.GetValue(window) is not null)
                throw new InvalidOperationException(
                    "Uncertain color evidence with actual board changes was not kept on the safe recovery path.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUnreliableOrientationRecoversUniqueLegalMove()
    {
        var trustedPosition = XiangqiEngine.StartingPosition();
        var expectedMove = XiangqiEngine.LegalMoves(trustedPosition, 1)[0];
        var observedPosition = ApplyMove(trustedPosition, expectedMove);
        var occupiedSquares = observedPosition.Select(piece => piece != '\0').ToArray();
        var uncertainSquares = new HashSet<int>();

        if (!MainWindow.TryRecoverSingleMoveWithTrustedOrientation(
                trustedPosition,
                trustedBottomSideIsBlack: false,
                detectedBottomSideIsBlack: false,
                observedPosition,
                occupiedSquares,
                uncertainSquares,
                expectedFirstSide: 1,
                pieceScores: null,
                out var recoveredPosition,
                out var movingSide,
                out var recoveredMove) ||
            movingSide != 1 ||
            recoveredMove != expectedMove ||
            !recoveredPosition.SequenceEqual(observedPosition))
            throw new InvalidOperationException(
                "A unique legal move was not recovered when color evidence was unreliable but board orientation was trusted.");

        if (MainWindow.TryRecoverSingleMoveWithTrustedOrientation(
                trustedPosition,
                trustedBottomSideIsBlack: false,
                detectedBottomSideIsBlack: true,
                observedPosition,
                occupiedSquares,
                uncertainSquares,
                expectedFirstSide: 1,
                pieceScores: null,
                out _,
                out _,
                out _))
            throw new InvalidOperationException(
                "A move was recovered despite a conflicting board orientation.");

        var impossibleOccupancy = trustedPosition.Select(piece => piece != '\0').ToArray();
        impossibleOccupancy[Array.FindIndex(trustedPosition, piece => piece != '\0')] = false;
        if (MainWindow.TryRecoverSingleMoveWithTrustedOrientation(
                trustedPosition,
                trustedBottomSideIsBlack: false,
                detectedBottomSideIsBlack: false,
                trustedPosition,
                impossibleOccupancy,
                uncertainSquares,
                expectedFirstSide: 1,
                pieceScores: null,
                out _,
                out _,
                out _))
            throw new InvalidOperationException(
                "An occupancy pattern without a matching legal move was accepted.");
    }

    private static void TestTrustedOrientationFallbackDuringResync()
    {
        var window = new MainWindow(new PositionRecordStore(
            Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-resync-orientation-{Guid.NewGuid():N}", "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var trustedBoard = XiangqiEngine.StartingPosition();
        var afterMove = ApplyMove(trustedBoard, XiangqiEngine.LegalMoves(trustedBoard, 1)[0]);
        var unchangedOccupancy = afterMove.Select(piece => piece != '\0').ToArray();
        try
        {
            var useFallback = typeof(MainWindow).GetMethod(
                "TryUseTrustedOrientationAfterAmbiguousResync", flags)
                ?? throw new InvalidOperationException("The trusted-orientation resync handler was not found.");
            var resyncFlag = typeof(MainWindow).GetField("allowResync", flags)
                ?? throw new InvalidOperationException("The resynchronization state was not found.");
            resyncFlag.SetValue(window, true);
            if (!(bool)useFallback.Invoke(window, new object?[]
                {
                    false, afterMove, false, false, unchangedOccupancy
                })! || (bool)resyncFlag.GetValue(window)!)
                throw new InvalidOperationException(
                    "An ambiguous rescan did not consume resync and continue with the trusted orientation.");

            resyncFlag.SetValue(window, true);
            if ((bool)useFallback.Invoke(window, new object?[]
                {
                    false, afterMove, false, false,
                    XiangqiEngine.StartingPosition().Select(piece => piece != '\0').ToArray()
                })! || !(bool)resyncFlag.GetValue(window)!)
                throw new InvalidOperationException(
                    "A distinct standard opening bypassed orientation inference during resynchronization.");

            var openingBoard = XiangqiEngine.StartingPosition();
            resyncFlag.SetValue(window, true);
            if ((bool)useFallback.Invoke(window, new object?[]
                {
                    false, openingBoard, false, false,
                    openingBoard.Select(piece => piece != '\0').ToArray()
                })! || !(bool)resyncFlag.GetValue(window)!)
                throw new InvalidOperationException(
                    "An exact opening with unreliable direction evidence incorrectly reused the prior orientation.");

            resyncFlag.SetValue(window, true);
            if ((bool)useFallback.Invoke(window, new object?[]
                {
                    false, afterMove, false, true, unchangedOccupancy
                })! ||
                (bool)useFallback.Invoke(window, new object?[]
                {
                    false, null, false, false, unchangedOccupancy
                })! ||
                !(bool)resyncFlag.GetValue(window)!)
                throw new InvalidOperationException(
                    "The trusted-orientation fallback accepted a missing or conflicting trusted baseline.");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TestNewGameOpeningDetection()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-new-game-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var occupancy = opening.Select(piece => piece != '\0').ToArray();
            var detector = typeof(MainWindow).GetMethod("IsNewGameOpening", flags)!;
            var stabilityChecker = typeof(MainWindow).GetMethod("IsPositionStable", flags)!;
            if ((bool)stabilityChecker.Invoke(
                    window, new object[] { opening, 2 })! ||
                !(bool)stabilityChecker.Invoke(
                    window, new object[] { opening, 2 })!)
                throw new InvalidOperationException(
                    "A verified opening candidate did not use the shortened two-frame stability check.");
            typeof(MainWindow).GetField("pendingBoard", flags)!.SetValue(window, null);
            typeof(MainWindow).GetField("pendingCount", flags)!.SetValue(window, 0);
            var lastOpeningLine = (char[])opening.Clone();
            for (var expectedPly = 1; expectedPly <= OpeningPositionDetector.MaximumOpeningRecoveryPlies;
                 expectedPly++)
            {
                var movedOpeningLine = (char[])opening.Clone();
                var movedOpeningSide = 1;
                for (var ply = 0; ply < expectedPly; ply++)
                {
                    var moves = XiangqiEngine.LegalMoves(movedOpeningLine, movedOpeningSide);
                    movedOpeningLine = ApplyMove(movedOpeningLine, moves[0]);
                    movedOpeningSide = -movedOpeningSide;
                }
                lastOpeningLine = movedOpeningLine;

                if (!OpeningPositionDetector.TryResolveOpeningPosition(
                        movedOpeningLine,
                        movedOpeningLine.Select(piece => piece != '\0').ToArray(),
                        new HashSet<int>(),
                        new Dictionary<int, Dictionary<char, double>>(),
                        out var resolvedOpeningLine,
                        out var resolvedOpeningSide) ||
                    !resolvedOpeningLine.SequenceEqual(movedOpeningLine) ||
                    resolvedOpeningSide != movedOpeningSide)
                    throw new InvalidOperationException(
                        $"A new game at ply {expectedPly} was not restored to its legal opening position.");
                if (!OpeningPositionDetector.IsPotentialOpeningLineOccupancy(
                        movedOpeningLine.Select(piece => piece != '\0').ToArray()))
                    throw new InvalidOperationException(
                        $"A legal opening position at ply {expectedPly} was not flagged for bounded restart validation.");
            }

            var topSideOpeningMove = XiangqiEngine.LegalMoves(opening, -1)[0];
            var topSideOpeningLine = ApplyMove(opening, topSideOpeningMove);
            if (!OpeningPositionDetector.TryResolveOpeningPosition(
                    topSideOpeningLine,
                    topSideOpeningLine.Select(piece => piece != '\0').ToArray(),
                    new HashSet<int>(),
                    new Dictionary<int, Dictionary<char, double>>(),
                    out var resolvedTopSideOpening,
                    out var topSideOpeningToMove,
                    initialSideToMove: -1) ||
                !resolvedTopSideOpening.SequenceEqual(topSideOpeningLine) ||
                topSideOpeningToMove != 1)
                throw new InvalidOperationException(
                    "A legal opening move by the top side was not restored from the correct first side.");

            var noisyTopSideOpening = (char[])topSideOpeningLine.Clone();
            var noisyOpeningSquares = noisyTopSideOpening
                .Select((piece, square) => (piece, square))
                .Where(entry => entry.piece != '\0')
                .Take(24)
                .Select(entry => entry.square)
                .ToHashSet();
            foreach (var square in noisyOpeningSquares)
            {
                var piece = noisyTopSideOpening[square];
                noisyTopSideOpening[square] = piece switch
                {
                    'R' => 'H',
                    'r' => 'h',
                    _ when char.IsUpper(piece) => 'R',
                    _ => 'r'
                };
            }
            if (!OpeningPositionDetector.TryResolveOpeningPosition(
                    noisyTopSideOpening,
                    topSideOpeningLine.Select(piece => piece != '\0').ToArray(),
                    noisyOpeningSquares,
                    new Dictionary<int, Dictionary<char, double>>(),
                    out var resolvedNoisyOpening,
                    out var noisyOpeningSideToMove,
                    initialSideToMove: -1) ||
                !resolvedNoisyOpening.SequenceEqual(topSideOpeningLine) ||
                noisyOpeningSideToMove != 1)
                throw new InvalidOperationException(
                    "A near-opening position with 24 uncertain identities was not recovered from legal opening history.");

            var cannonOpeningLine = (char[])opening.Clone();
            var redCannonSquare = Array.FindIndex(cannonOpeningLine, piece => piece == 'C');
            var redCannonMove = XiangqiEngine.LegalMoves(cannonOpeningLine, 1)
                .First(move => move.From == redCannonSquare && cannonOpeningLine[move.To] == '\0');
            cannonOpeningLine = ApplyMove(cannonOpeningLine, redCannonMove);
            var blackCannonSquare = Array.FindIndex(cannonOpeningLine, piece => piece == 'c');
            var blackCannonMove = XiangqiEngine.LegalMoves(cannonOpeningLine, -1)
                .First(move => move.From == blackCannonSquare && cannonOpeningLine[move.To] == '\0');
            cannonOpeningLine = ApplyMove(cannonOpeningLine, blackCannonMove);
            cannonOpeningLine = ApplyMove(
                cannonOpeningLine, XiangqiEngine.LegalMoves(cannonOpeningLine, 1)[0]);
            var cannonOpeningOccupancy =
                cannonOpeningLine.Select(piece => piece != '\0').ToArray();
            if (!OpeningPositionDetector.IsPotentialOpeningLineOccupancy(cannonOpeningOccupancy) ||
                !OpeningPositionDetector.TryResolveOpeningPosition(
                    cannonOpeningLine,
                    cannonOpeningOccupancy,
                    new HashSet<int>(),
                    new Dictionary<int, Dictionary<char, double>>(),
                    out var resolvedCannonOpeningLine,
                    out var cannonOpeningSide) ||
                !resolvedCannonOpeningLine.SequenceEqual(cannonOpeningLine) ||
                cannonOpeningSide != -1)
                throw new InvalidOperationException(
                    "A three-ply opening with both cannons moved was not fully restored from its legal line.");

            var onePlyOpening = ApplyMove(opening, XiangqiEngine.LegalMoves(opening, 1)[0]);
            var twoPlyOpening = ApplyMove(
                onePlyOpening, XiangqiEngine.LegalMoves(onePlyOpening, -1)[0]);
            if (!OpeningPositionDetector.IsLegalContinuation(onePlyOpening, twoPlyOpening, -1))
                throw new InvalidOperationException(
                    "A normal early-game continuation was incorrectly treated as a fresh opening.");

            XiangqiEngine.TryFindLegalMove(opening, onePlyOpening, out _, out var onePlyMove);
            var uncertainOnePlyOpening = (char[])onePlyOpening.Clone();
            uncertainOnePlyOpening[onePlyMove.To] = '\0';
            var onePlyOccupancy = onePlyOpening.Select(piece => piece != '\0').ToArray();
            if (!OpeningPositionDetector.TryResolveOpeningPosition(
                    uncertainOnePlyOpening,
                    onePlyOccupancy,
                    new HashSet<int> { onePlyMove.To },
                    new Dictionary<int, Dictionary<char, double>>(),
                    out var ruleResolvedOpening,
                    out _) ||
                !ruleResolvedOpening.SequenceEqual(onePlyOpening))
                throw new InvalidOperationException(
                    "A uniquely determined moved piece remained unresolved despite the legal opening path.");

            var visuallyConflictingOpening = (char[])onePlyOpening.Clone();
            var reliableSquare = Enumerable.Range(0, 90)
                .First(square => square != onePlyMove.From &&
                                 square != onePlyMove.To &&
                                 visuallyConflictingOpening[square] != '\0');
            visuallyConflictingOpening[reliableSquare] =
                char.IsUpper(visuallyConflictingOpening[reliableSquare]) ? 'p' : 'P';
            if (OpeningPositionDetector.TryResolveOpeningPosition(
                    visuallyConflictingOpening,
                    onePlyOccupancy,
                    new HashSet<int>(),
                    new Dictionary<int, Dictionary<char, double>>(),
                    out _,
                    out _))
                throw new InvalidOperationException(
                    "A reliable visual identity conflict was overwritten by the opening prior.");

            var impossibleOpeningLine = (char[])lastOpeningLine.Clone();
            impossibleOpeningLine[40] = impossibleOpeningLine[49] = 'K';
            if (OpeningPositionDetector.TryResolveOpeningPosition(
                    impossibleOpeningLine,
                    impossibleOpeningLine.Select(piece => piece != '\0').ToArray(),
                    new HashSet<int>(),
                    new Dictionary<int, Dictionary<char, double>>(),
                    out _,
                    out _))
                throw new InvalidOperationException(
                    "An illegal opening line was accepted as a restarted game.");
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, opening);
            if ((bool)detector.Invoke(window, new object[] { opening, occupancy })!)
                throw new InvalidOperationException("The unchanged opening was incorrectly treated as a new game.");

            var afterMove = ApplyMove(opening, XiangqiEngine.LegalMoves(opening, 1)[0]);
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                window, new object[] { opening, 1, false });
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                window, new object[] { afterMove, -1, false });
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, opening);
            typeof(MainWindow).GetField("correctionBoard", flags)!.SetValue(window, afterMove);
            ((HashSet<int>)typeof(MainWindow).GetField("correctionConflictSquares", flags)!
                .GetValue(window)!).Add(0);

            if (!(bool)detector.Invoke(window, new object[] { opening, occupancy })!)
                throw new InvalidOperationException(
                    "A restarted standard opening was missed when stale history or correction state remained.");

            var partialOpeningOccupancy = (bool[])occupancy.Clone();
            var missedSquares = new[] { 0, 1, 2, 3, 5, 6 };
            foreach (var square in missedSquares)
                partialOpeningOccupancy[square] = false;
            if (!MainWindow.MatchesStartingOccupancy(partialOpeningOccupancy) ||
                (bool)detector.Invoke(window, new object[] { opening, partialOpeningOccupancy })! ||
                !(bool)typeof(MainWindow).GetMethod("IsPossibleNewGameOpening", flags)!
                    .Invoke(window, new object[] { opening, partialOpeningOccupancy })!)
                throw new InvalidOperationException(
                    "A partial opening was incorrectly committed as a new game or failed to trigger candidate verification.");
            partialOpeningOccupancy[40] = true;
            if ((bool)detector.Invoke(window, new object[] { opening, partialOpeningOccupancy })!)
                throw new InvalidOperationException(
                    "A legal first move was mistaken for a restart because its source and destination resembled opening noise.");

            var noisyFullOpening = (bool[])occupancy.Clone();
            noisyFullOpening[40] = true;
            noisyFullOpening[49] = true;
            if ((bool)detector.Invoke(window, new object[] { opening, noisyFullOpening })! ||
                !(bool)typeof(MainWindow).GetMethod("IsPossibleNewGameOpening", flags)!
                    .Invoke(window, new object[] { opening, noisyFullOpening })!)
                throw new InvalidOperationException(
                    "A noisy opening was committed without an exact position or failed candidate verification.");
            noisyFullOpening[50] = true;
            if ((bool)detector.Invoke(window, new object[] { opening, noisyFullOpening })!)
                throw new InvalidOperationException(
                    "A restarted opening with too many spurious detections was accepted as an exact new game.");

            var trustedNodes = (System.Collections.IList)typeof(MainWindow)
                .GetField("trustedPositionNodes", flags)!.GetValue(window)!;
            trustedNodes.Clear();
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                window, new object[] { afterMove, -1, false });
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, null);
            if (!(bool)detector.Invoke(window, new object[] { opening, occupancy })!)
                throw new InvalidOperationException(
                    "A saved single-node midgame position did not allow a new standard opening to be recognized.");

            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, afterMove);
            typeof(MainWindow).GetField("terminalBoard", flags)!.SetValue(window, afterMove);
            typeof(MainWindow).GetField("terminalSideToMove", flags)!.SetValue(window, -1);
            ((bool[])typeof(MainWindow).GetField("manualEdits", flags)!.GetValue(window)!)[0] = true;
            if (!(bool)detector.Invoke(window, new object[] { opening, occupancy })!)
                throw new InvalidOperationException(
                    "A terminal old game did not trigger opening detection for the next game.");
            var possibleOpeningDetector = typeof(MainWindow).GetMethod(
                "IsPossibleNewGameOpening", flags)!;
            if (!(bool)possibleOpeningDetector.Invoke(
                    window,
                    new object[]
                    {
                        opening,
                        cannonOpeningLine.Select(piece => piece != '\0').ToArray()
                    })!)
                throw new InvalidOperationException(
                    "A legal early opening with moved cannons was not recognized as a possible new game.");

            typeof(MainWindow).GetField("bottomIsBlack", flags)!.SetValue(window, true);
            var methodFlags = System.Reflection.BindingFlags.Static |
                              System.Reflection.BindingFlags.NonPublic;
            var pieceBelongsToSide = typeof(MainWindow).GetMethod(
                "PieceBelongsToSide", methodFlags)!;
            if (!(bool)pieceBelongsToSide.Invoke(window, new object[] { 'K', 1 })! ||
                (bool)pieceBelongsToSide.Invoke(window, new object[] { 'k', 1 })!)
                throw new InvalidOperationException(
                    "Normalized bottom-side piece colors were not kept distinct from the top side.");

            typeof(MainWindow).GetMethod("ShowPendingPosition", flags)!.Invoke(
                window, new object[] { true });
            if (window.MoveText.Text != "新局候选 · 等待稳定" ||
                window.PieceCountText.Text != "正在确认三着内的新局局面…" ||
                window.CalibrationStatusText.Text != "新局候选")
                throw new InvalidOperationException(
                    "A pending opening-line recovery did not display consistent new-game state.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestInitialPositionAwaitingConfirmationResetsStability()
    {
        var directory = Path.Combine(
            TestTemporaryDirectoryRoot, $"china-chess-initial-confirmation-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var stalePendingBoard = XiangqiEngine.StartingPosition();
            typeof(MainWindow).GetField("pendingBoard", flags)!.SetValue(window, stalePendingBoard);
            typeof(MainWindow).GetField("pendingCount", flags)!.SetValue(window, 2);

            var candidate = (char[])stalePendingBoard.Clone();
            candidate[1] = '\0';
            candidate[10] = 'h';
            typeof(MainWindow).GetMethod("ShowInitialPositionAwaitingConfirmation", flags)!
                .Invoke(window, new object[] { candidate });

            if (typeof(MainWindow).GetField("pendingBoard", flags)!.GetValue(window) is not null ||
                (int)typeof(MainWindow).GetField("pendingCount", flags)!.GetValue(window)! != 0 ||
                !((char[])typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window)!)
                    .SequenceEqual(candidate) ||
                window.MoveText.Text != "请核对局面" ||
                window.CalibrationStatusText.Text != "识别待核对")
                throw new InvalidOperationException(
                    "Awaiting initial position confirmation retained stale stability or rendered incorrect state.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestNewGameReset()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-new-game-reset-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "position.json");
        var store = new PositionRecordStore(recordPath);
        store.Save(XiangqiEngine.StartingPosition(), 1, false);
        var window = new MainWindow(store);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            typeof(MainWindow).GetField("selectedWindow", flags)!.SetValue(window, new IntPtr(1));
            typeof(MainWindow).GetField("manualPaused", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("bottomIsBlack", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, -1);
            typeof(MainWindow).GetField("boardArea", flags)!.SetValue(window, new Rect(10, 20, 300, 400));
            typeof(MainWindow).GetField("screenGridArea", flags)!.SetValue(window, new Rect(20, 30, 200, 300));
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("pendingBoard", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("correctionBoard", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition().Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                window, new[] { 0, 1 });
            typeof(MainWindow).GetField("latestObservedPieceScores", flags)!.SetValue(
                window, new Dictionary<int, Dictionary<char, double>> { [0] = new() { ['r'] = 0 } });
            typeof(MainWindow).GetField("newGameOpeningCandidateFrames", flags)!.SetValue(window, 2);
            typeof(MainWindow).GetField("rejectedOpeningCandidateSignature", flags)!
                .SetValue(window, "old-game-candidate");
            typeof(MainWindow).GetField("verifiedOpeningCandidateSignature", flags)!
                .SetValue(window, "old-game-candidate");
            typeof(MainWindow).GetField("verifiedOpeningCandidateBoard", flags)!
                .SetValue(window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("terminalBoard", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("inferredNewGameOpeningSquare", flags)!.SetValue(window, 54);
            ((HashSet<int>)typeof(MainWindow).GetField("inferredSquares", flags)!
                .GetValue(window)!).Add(54);
            ((bool[])typeof(MainWindow).GetField("manualEdits", flags)!.GetValue(window)!)[12] = true;

            typeof(MainWindow).GetMethod("StartNewGame", flags)!.Invoke(window, null);

            if (typeof(MainWindow).GetField("lastBoard", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("latestObservedBoard", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("trustedPositionNodes", flags)!.GetValue(window) is not System.Collections.ICollection history ||
                history.Count != 0 ||
                ((bool[])typeof(MainWindow).GetField("manualEdits", flags)!.GetValue(window)!).Any(value => value) ||
                typeof(MainWindow).GetField("bottomIsBlack", flags)!.GetValue(window) is not false ||
                (int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(window)! != 0 ||
                typeof(MainWindow).GetField("boardArea", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("screenGridArea", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("pendingBoard", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.GetValue(window) is not null ||
                ((int[])typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!
                    .GetValue(window)!).Length != 0 ||
                ((Dictionary<int, Dictionary<char, double>>)typeof(MainWindow)
                    .GetField("latestObservedPieceScores", flags)!.GetValue(window)!).Count != 0 ||
                (int)typeof(MainWindow).GetField("newGameOpeningCandidateFrames", flags)!.GetValue(window)! != 0 ||
                typeof(MainWindow).GetField("rejectedOpeningCandidateSignature", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("verifiedOpeningCandidateSignature", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("verifiedOpeningCandidateBoard", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("terminalBoard", flags)!.GetValue(window) is not null ||
                typeof(MainWindow).GetField("inferredNewGameOpeningSquare", flags)!.GetValue(window) is not null ||
                ((HashSet<int>)typeof(MainWindow).GetField("inferredSquares", flags)!
                    .GetValue(window)!).Count != 0 ||
                !(bool)typeof(MainWindow).GetField("newGameAwaitingPosition", flags)!.GetValue(window)! ||
                store.Load() is not null)
                throw new InvalidOperationException(
                    "Starting a new game retained recognized, trusted, manual, or persisted state.");

            if (window.FindName("NewGameButton") is not System.Windows.Controls.Button ||
                window.FindName("ResetBoardButton") is not System.Windows.Controls.Button ||
                window.MoveText.Text != "等待新棋盘" ||
                (bool)typeof(MainWindow).GetField("manualPaused", flags)!.GetValue(window)! ||
                !((System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
                    .GetField("timer", flags)!.GetValue(window)!).IsEnabled ||
                !window.MonitorButton.Content.ToString()!.Contains("暂停监控", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Starting a new game did not expose the separate action or resume live monitoring.");

            var openingDetector = typeof(MainWindow).GetMethod("IsNewGameOpening", flags)!;
            var opening = XiangqiEngine.StartingPosition();
            var openingOccupancy = opening.Select(piece => piece != '\0').ToArray();
            if (!(bool)openingDetector.Invoke(window, new object[] { opening, openingOccupancy })!)
                throw new InvalidOperationException(
                    "A standard opening was not recognized after explicitly starting a new game.");

            var dialog = new NewGameConfirmDialog();
            try
            {
                if (dialog.WindowStyle != System.Windows.WindowStyle.None ||
                    dialog.ResizeMode != System.Windows.ResizeMode.NoResize ||
                    dialog.ShowInTaskbar ||
                    dialog.WindowStartupLocation != System.Windows.WindowStartupLocation.CenterOwner ||
                    dialog.FindName("CancelButton") is not System.Windows.Controls.Button
                    {
                        IsCancel: true,
                        Content: "取消"
                    } ||
                    dialog.FindName("ConfirmButton") is not System.Windows.Controls.Button
                    {
                        Content: "开始新一局",
                        IsDefault: false
                    } ||
                    dialog.FindName("DialogMessage") is not System.Windows.Controls.TextBlock
                    {
                        TextWrapping: System.Windows.TextWrapping.Wrap
                    })
                    throw new InvalidOperationException(
                        "The new-game confirmation dialog lost its safe cancel action or compact modal presentation.");
            }

            finally
            {
                dialog.Close();
            }
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestPausedMonitoringFeedback()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-paused-feedback-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        try
        {
            typeof(MainWindow).GetField("selectedWindow", flags)!.SetValue(window, new IntPtr(1));
            typeof(MainWindow).GetField("manualPaused", flags)!.SetValue(window, true);
            timer.Stop();
            window.BoardCanvas.IsHitTestVisible = false;

            var handled = (bool)typeof(MainWindow).GetMethod("ProcessBoardMouseDown", flags)!
                .Invoke(window, new object[]
                {
                    System.Windows.Input.MouseButton.Left,
                    new Point(100, 100),
                    System.Windows.Input.ModifierKeys.None
                })!;
            if (!handled ||
                !window.StatusText.Text.Contains("监控已手动暂停", StringComparison.Ordinal) ||
                !window.StatusText.Text.Contains("恢复监控", StringComparison.Ordinal) ||
                window.LiveStateText.Text != "手动暂停" ||
                !window.MonitorButton.Content.ToString()!.Contains("恢复监控", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "A blocked board click did not explain that monitoring was paused.");

            typeof(MainWindow).GetMethod("SetStatus", flags)!.Invoke(
                window, new object[] { "已连接游戏窗口，正在自动扫描棋盘…", true });
            if (!window.StatusText.Text.Contains("监控已暂停", StringComparison.Ordinal) ||
                !window.StatusText.Text.Contains("恢复监控", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "A later status update hid the paused-monitoring state.");

            typeof(MainWindow).GetMethod("StartMonitoringAfterRegionSelection", flags)!
                .Invoke(window, null);
            if ((bool)typeof(MainWindow).GetField("manualPaused", flags)!.GetValue(window)! ||
                !timer.IsEnabled ||
                window.LiveStateText.Text != "实时识别" ||
                !window.MonitorButton.Content.ToString()!.Contains("暂停监控", StringComparison.Ordinal) ||
                !window.StatusText.Text.Contains("正在识别局面", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Selecting a board region did not resume monitoring and synchronize its controls.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestWindowSelectionStartsMonitoringBeforeStatus()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-window-selection-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var picker = window.FindName("WindowPicker") as System.Windows.Controls.ComboBox
            ?? throw new InvalidOperationException("The game-window picker was not found.");
        var target = new GameWindowEntry(new IntPtr(1), "天天象棋");
        try
        {
            typeof(MainWindow).GetField(
                "manualPaused",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(window, true);
            picker.ItemsSource = new[] { target };
            picker.SelectedItem = target;

            var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow).GetField(
                "timer",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(window)!;
            if (!timer.IsEnabled ||
                window.LiveStateText.Text != "实时识别" ||
                !window.MonitorButton.Content.ToString()!.Contains("暂停监控", StringComparison.Ordinal) ||
                !window.StatusText.Text.Contains("正在自动扫描棋盘", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Selecting a game window left the UI claiming monitoring was stopped after starting the timer.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUniqueChessWindowAutoSelection()
    {
        var target = new GameWindowEntry(new IntPtr(1), "天天象棋");
        var other = new GameWindowEntry(new IntPtr(2), "浏览器");
        if (MainWindow.FindUniqueChineseChessWindow(new[] { other, target }) != target ||
            MainWindow.FindUniqueChineseChessWindow(new[]
            {
                target, new GameWindowEntry(new IntPtr(3), "中国象棋")
            }) is not null ||
            MainWindow.FindUniqueChineseChessWindow(new[] { other }) is not null)
            throw new InvalidOperationException(
                "Chess window auto-selection was not restricted to one uniquely titled candidate.");
    }

    private static void TestActualMoveDoesNotFollowHint()
    {
        var window = new MainWindow();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var moves = XiangqiEngine.LegalMoves(opening, 1);
            var suggestedMove = moves[0];
            var actualMove = moves[1];
            var actualPosition = ApplyMove(opening, actualMove);
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, opening);
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetField("currentHint", flags)!.SetValue(window, suggestedMove);
            typeof(MainWindow).GetMethod("ApplyPositionChange", flags)!.Invoke(
                window, new object?[] { opening, actualPosition, null });

            if (!((char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(window)!).SequenceEqual(actualPosition) ||
                typeof(MainWindow).GetField("currentHint", flags)!.GetValue(window) is not null ||
                (int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(window)! != -1 ||
                window.MoveText.Text != "等待对方行棋")
                throw new InvalidOperationException(
                    "The recognized board transition followed the suggested move instead of the observed move.");
        }
        finally
        {
            window.Close();
        }
    }

    private static void TestAmbiguousRecoveryAllowsManualCorrection()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-manual-recovery-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var startingPosition = XiangqiEngine.StartingPosition();
            var baseline = ApplyMove(
                startingPosition, XiangqiEngine.LegalMoves(startingPosition, 1)[0]);
            var observed = ApplyMove(baseline, XiangqiEngine.LegalMoves(baseline, -1)[0]);
            var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
                .GetField("timer", flags)!.GetValue(window)!;
            timer.Start();
            typeof(MainWindow).GetField("manuallyConfirmedBoard", flags)!.SetValue(window, baseline);
            typeof(MainWindow).GetField("manuallyConfirmedSideToMove", flags)!.SetValue(window, -1);
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(window, observed);
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, observed.Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                window, Array.Empty<int>());
            var showRecovery = typeof(MainWindow).GetMethod(
                "ShowTrustedPositionAwaitingReliableObservation", flags)!;
            for (var attempt = 0; attempt < 25; attempt++)
                showRecovery.Invoke(window, new object[] { observed });

            if (!(bool)window.BoardCanvas.IsHitTestVisible ||
                (bool)typeof(MainWindow).GetField("manualCorrectionActive", flags)!.GetValue(window)! ||
                typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window) is not char[] ||
                !(bool)typeof(MainWindow).GetField("suppressHint", flags)!.GetValue(window)! ||
                !timer.IsEnabled ||
                !(bool)typeof(MainWindow).GetMethod("IsNewGameOpening", flags)!.Invoke(
                    window,
                    new object[]
                    {
                        startingPosition,
                        startingPosition.Select(piece => piece != '\0').ToArray()
                    })!)
                throw new InvalidOperationException(
                    "Unresolved legal-move ambiguity stopped monitoring instead of continuing to detect a new game.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestCaptureAmbiguityAllowsManualCorrection()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-capture-recovery-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var startingPosition = XiangqiEngine.StartingPosition();
            var baseline = ApplyMove(
                startingPosition, XiangqiEngine.LegalMoves(startingPosition, 1)[0]);
            var observed = ApplyMove(baseline, XiangqiEngine.LegalMoves(baseline, -1)[0]);
            var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
                .GetField("timer", flags)!.GetValue(window)!;
            timer.Start();
            typeof(MainWindow).GetField("manuallyConfirmedBoard", flags)!.SetValue(window, baseline);
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(window, observed);
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, observed.Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                window, Array.Empty<int>());
            var waitForCapture = typeof(MainWindow).GetMethod("WaitForCaptureVisualConfirmation", flags)!;
            for (var attempt = 0; attempt < 25; attempt++)
                waitForCapture.Invoke(window, null);

            if (!window.BoardCanvas.IsHitTestVisible ||
                (bool)typeof(MainWindow).GetField("manualCorrectionActive", flags)!.GetValue(window)! ||
                typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window) is not char[] ||
                window.MoveText.Text != "吃子待手动核对" ||
                !timer.IsEnabled ||
                !(bool)typeof(MainWindow).GetMethod("IsNewGameOpening", flags)!.Invoke(
                    window,
                    new object[]
                    {
                        startingPosition,
                        startingPosition.Select(piece => piece != '\0').ToArray()
                    })!)
                throw new InvalidOperationException(
                    "Unresolved capture recognition stopped monitoring instead of detecting the next game.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestUnexpectedPositionKeepsNewGameMonitoring()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-unexpected-board-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var timer = (System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("timer", flags)!.GetValue(window)!;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var previous = ApplyMove(opening, XiangqiEngine.LegalMoves(opening, 1)[0]);
            var afterBlackMove = ApplyMove(previous, XiangqiEngine.LegalMoves(previous, -1)[0]);
            var unexpected = ApplyMove(
                afterBlackMove, XiangqiEngine.LegalMoves(afterBlackMove, 1)[0]);
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, previous);
            timer.Start();

            typeof(MainWindow).GetMethod("ApplyPositionChange", flags)!.Invoke(
                window, new object?[] { previous, unexpected, null });

            if (!timer.IsEnabled ||
                (bool)typeof(MainWindow).GetField("manualCorrectionActive", flags)!.GetValue(window)! ||
                typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window) is null ||
                !(bool)typeof(MainWindow).GetMethod("IsNewGameOpening", flags)!.Invoke(
                    window,
                    new object[]
                    {
                        opening,
                        opening.Select(piece => piece != '\0').ToArray()
                    })!)
                throw new InvalidOperationException(
                    "An unexpected but valid board stopped polling and blocked subsequent opening detection.");
        }
        finally
        {
            timer.Stop();
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestPendingPollingAcceleration()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-polling-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var timer = typeof(MainWindow).GetField("timer", flags)!.GetValue(window)!;
            var interval = timer.GetType().GetProperty("Interval")!;
            typeof(MainWindow).GetMethod("ShowPendingPosition", flags)!.Invoke(
                window, new object[] { false });
            if ((TimeSpan)interval.GetValue(timer)! != TimeSpan.FromMilliseconds(100))
                throw new InvalidOperationException("A changing board did not trigger accelerated polling.");
            window.MoveText.Text = "等待对方行棋";
            typeof(MainWindow).GetMethod("ShowPendingPosition", flags)!.Invoke(
                window, new object[] { false });
            if (window.MoveText.Text != "局面变化 · 等待稳定")
                throw new InvalidOperationException(
                    "The opponent-waiting label remained visible while a changed board was being confirmed.");

            var isStable = typeof(MainWindow).GetMethod("IsPositionStable", flags)!;
            var board = XiangqiEngine.StartingPosition();
            if ((bool)isStable.Invoke(window, new object[] { board, 3 })! ||
                (bool)isStable.Invoke(window, new object[] { board, 3 })! ||
                !(bool)isStable.Invoke(window, new object[] { board, 3 })! ||
                (TimeSpan)interval.GetValue(timer)! != TimeSpan.FromMilliseconds(250))
                throw new InvalidOperationException(
                    "Polling did not return to its normal interval after three stable frames.");

            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, -1);
            typeof(MainWindow).GetField("pendingBoard", flags)!.SetValue(window, null);
            typeof(MainWindow).GetField("pendingCount", flags)!.SetValue(window, 0);
            if ((bool)isStable.Invoke(window, new object[] { board, 3 })! ||
                (bool)isStable.Invoke(window, new object[] { board, 3 })! ||
                !(bool)isStable.Invoke(window, new object[] { board, 3 })! ||
                (TimeSpan)interval.GetValue(timer)! != TimeSpan.FromMilliseconds(100))
                throw new InvalidOperationException(
                    "Stable opponent-turn polling did not use the accelerated interval.");

            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            typeof(MainWindow).GetField("bottomIsBlack", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("expeditePolling", flags)!.SetValue(window, true);
            var shouldAllowOrientationInference =
                typeof(MainWindow).GetMethod("ShouldAllowOrientationInference", flags)!;
            if ((bool)shouldAllowOrientationInference.Invoke(window, null)!)
                throw new InvalidOperationException(
                    "A trusted resync discarded orientation already established by a trusted position.");
            typeof(MainWindow).GetField("allowResync", flags)!.SetValue(window, true);
            if ((bool)shouldAllowOrientationInference.Invoke(window, null)!)
                throw new InvalidOperationException(
                    "An explicit resynchronization allowed frame-level color noise to override a trusted board orientation.");
            typeof(MainWindow).GetField("newGameAwaitingPosition", flags)!.SetValue(window, true);
            if ((bool)shouldAllowOrientationInference.Invoke(window, null)!)
                throw new InvalidOperationException(
                    "A stale new-game waiting flag allowed orientation inference over a trusted board.");
            var nonOpeningBoard = ApplyMove(board, XiangqiEngine.LegalMoves(board, 1)[0]);
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, nonOpeningBoard);
            if (!(bool)shouldAllowOrientationInference.Invoke(window, null)!)
                throw new InvalidOperationException(
                    "A trusted non-opening board could not authorize orientation rechecking for a subsequent exact new opening.");
            typeof(MainWindow).GetField("allowResync", flags)!.SetValue(window, false);
            var getOrientationOverride = typeof(MainWindow).GetMethod("GetBottomSideOverride", flags)!;
            if (getOrientationOverride.Invoke(window, new object?[] { null }) is not true)
                throw new InvalidOperationException(
                    "A resync discarded the known bottom-side orientation.");
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, null);
            if (getOrientationOverride.Invoke(window, new object?[] { null }) is not null)
                throw new InvalidOperationException(
                    "A fresh board scan incorrectly reused an orientation without a trusted board.");
            if (!(bool)shouldAllowOrientationInference.Invoke(window, null)!)
                throw new InvalidOperationException(
                    "A board without a trusted baseline could not infer its orientation.");
            typeof(MainWindow).GetField("newGameAwaitingPosition", flags)!.SetValue(window, false);

            var recommendation = XiangqiEngine.LegalMoves(board, 1)[0];
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, board);
            typeof(MainWindow).GetField("currentHint", flags)!.SetValue(window, recommendation);
            typeof(MainWindow).GetField("pendingBoard", flags)!.SetValue(
                window, ApplyMove(board, recommendation));
            typeof(MainWindow).GetField("pendingCount", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetMethod("ShowPendingPosition", flags)!.Invoke(
                window, new object[] { false });
            if (typeof(MainWindow).GetField("currentHint", flags)!.GetValue(window) is not null ||
                window.MoveText.Text != "局面变化 · 等待稳定")
                throw new InvalidOperationException(
                    "An outdated move recommendation remained visible while the board was changing.");
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 1);
            typeof(MainWindow).GetField("suppressHint", flags)!.SetValue(window, false);
            typeof(MainWindow).GetMethod("Recommend", flags)!.Invoke(window, new object[] { board });
            if ((bool)typeof(MainWindow).GetField("thinking", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "The assistant started recommending from an unconfirmed pending board.");

            var terminalBoard = MinimalPosition();
            terminalBoard[12] = 'R';
            terminalBoard[13] = 'R';
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, -1);
            if (!(bool)typeof(MainWindow).GetMethod("ShowTerminalResultIfNeeded", flags)!
                    .Invoke(window, new object[] { terminalBoard })! ||
                window.MoveText.Text != "己方获胜" ||
                !((System.Windows.Threading.DispatcherTimer)timer).IsEnabled ||
                ((System.Windows.Threading.DispatcherTimer)timer).Interval != TimeSpan.FromMilliseconds(500) ||
                window.FindName("MonitorButton") is not System.Windows.Controls.Button
                {
                    IsEnabled: false,
                    Content: "✓  对局结束"
                })
                throw new InvalidOperationException("The assistant UI did not announce a verified terminal win.");
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                window, new object[] { terminalBoard, -1, false });
            if (typeof(MainWindow).GetField("winProbabilityCancellation", flags)!
                    .GetValue(window) is not null)
                throw new InvalidOperationException(
                    "The completed game continued to schedule position evaluation after terminal recognition.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestObservationContinuityReset()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-continuity-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            typeof(MainWindow).GetField("pendingBoard", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("pendingCount", flags)!.SetValue(window, 2);
            typeof(MainWindow).GetField("newGameOpeningCandidateFrames", flags)!.SetValue(window, 2);
            typeof(MainWindow).GetField("automaticRecoveryUnresolvedFrames", flags)!.SetValue(window, 4);
            typeof(MainWindow).GetField("captureVisualConfirmationFrames", flags)!.SetValue(window, 3);
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(
                window, XiangqiEngine.StartingPosition());
            typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(window, DateTime.UtcNow);
            typeof(MainWindow).GetField("expeditePolling", flags)!.SetValue(window, false);

            typeof(MainWindow).GetMethod("ResetObservationContinuity", flags)!.Invoke(window, null);

            if (typeof(MainWindow).GetField("pendingBoard", flags)!.GetValue(window) is not null ||
                (int)typeof(MainWindow).GetField("pendingCount", flags)!.GetValue(window)! != 0 ||
                (int)typeof(MainWindow).GetField("newGameOpeningCandidateFrames", flags)!.GetValue(window)! != 0 ||
                (int)typeof(MainWindow).GetField("automaticRecoveryUnresolvedFrames", flags)!.GetValue(window)! != 0 ||
                (int)typeof(MainWindow).GetField("captureVisualConfirmationFrames", flags)!.GetValue(window)! != 0 ||
                typeof(MainWindow).GetField("latestObservedBoard", flags)!.GetValue(window) is not null ||
                (DateTime)typeof(MainWindow).GetField("latestObservationAt", flags)!.GetValue(window)! != DateTime.MinValue ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "Observation failures did not reset stability state and request fast incremental polling.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestInvalidDataPersistenceHandling()
    {
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var invalidData = new InvalidDataException("corrupt persisted data");
        var positionRecordException = typeof(MainWindow).GetMethod("IsPositionRecordException", flags)!;
        var engineSettingsException = typeof(MainWindow).GetMethod("IsEngineSettingsException", flags)!;
        if (!(bool)positionRecordException.Invoke(null, new object[] { invalidData })! ||
            !(bool)engineSettingsException.Invoke(null, new object[] { invalidData })!)
            throw new InvalidOperationException(
                "Invalid persisted data was not classified for graceful startup fallback.");
    }

    private static void TestTrustedHistorySinglePlyRecovery()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-history-recovery-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var desiredMove = new ChessMove(82, 65);
            var observedPosition = ApplyMove(opening, desiredMove);
            var otherMoves = XiangqiEngine.LegalMoves(opening, 1)
                .Where(move => move != desiredMove)
                .Take(5);
            var recordNode = typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!;
            recordNode.Invoke(window, new object[] { opening, 1, false });
            foreach (var otherMove in otherMoves)
                recordNode.Invoke(window, new object[] { ApplyMove(opening, otherMove), -1, false });

            var parameters = new object?[]
            {
                observedPosition,
                observedPosition.Select(piece => piece != '\0').ToArray(),
                new HashSet<int>(),
                null,
                0,
                false
            };
            var recovered = (bool)typeof(MainWindow).GetMethod("TryTrackFromTrustedHistory", flags)!
                .Invoke(window, parameters)!;
            if (!recovered ||
                !((char[])parameters[3]!).SequenceEqual(observedPosition) ||
                (int)parameters[4]! != -1)
                throw new InvalidOperationException(
                    "A legal one-ply recovery older than four saved positions was missed by trusted-history matching.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestAmbiguousMoveUsesAutomaticRecovery()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-auto-recovery-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var baseline = XiangqiEngine.StartingPosition();
            var afterBlackMove = ApplyMove(baseline, new ChessMove(19, 22));
            var afterTwoMoves = ApplyMove(afterBlackMove, new ChessMove(70, 67));
            if (!XiangqiEngine.IsValidPosition(afterTwoMoves) ||
                XiangqiEngine.TryFindLegalMove(baseline, afterTwoMoves, out _, out _))
                throw new InvalidOperationException("The ambiguous-recovery regression must contain a valid multi-ply position.");

            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                window, new object[] { baseline, 1, false });
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, baseline);
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(window, afterTwoMoves);
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, afterTwoMoves.Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                window, Array.Empty<int>());
            typeof(MainWindow).GetField("latestObservedPieceScores", flags)!.SetValue(
                window, new Dictionary<int, Dictionary<char, double>>());

            typeof(MainWindow).GetMethod("ApplyPositionChange", flags)!.Invoke(
                window, new object?[] { baseline, afterTwoMoves, null });
            if (!(bool)typeof(MainWindow).GetField("automaticRecoveryPending", flags)!.GetValue(window)! ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)! ||
                window.BoardCanvas.IsHitTestVisible ||
                typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window) is not char[] ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!.GetValue(window)!)
                    .SequenceEqual(baseline))
                throw new InvalidOperationException(
                    "An ambiguous but legal multi-ply change requested manual edits instead of rescanning from the trusted baseline.");

            typeof(MainWindow).GetField("automaticRecoveryPending", flags)!.SetValue(window, false);
            typeof(MainWindow).GetMethod("ShowCalibrationComparisonFallback", flags)!.Invoke(
                window, new object[] { afterTwoMoves });
            if (!(bool)typeof(MainWindow).GetField("automaticRecoveryPending", flags)!.GetValue(window)! ||
                window.BoardCanvas.IsHitTestVisible ||
                typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window) is not char[])
                throw new InvalidOperationException(
                    "Calibration comparison fallback requested manual correction instead of continuing automatic inference.");

            typeof(MainWindow).GetMethod("ShowTrustedCalibrationWaitingForBoard", flags)!.Invoke(window, null);
            if (!(bool)typeof(MainWindow).GetField("automaticRecoveryPending", flags)!.GetValue(window)! ||
                window.BoardCanvas.IsHitTestVisible ||
                typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(window) is not char[])
                throw new InvalidOperationException(
                    "A missing live frame did not preserve the trusted board and keep automatic rescanning active.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestEmptyObservationKeepsTrustedBoardVisible()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-empty-observation-{Guid.NewGuid():N}");
        var window = new MainWindow(
            new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var trustedBoard = XiangqiEngine.StartingPosition();
            typeof(MainWindow).GetField("manuallyConfirmedBoard", flags)!.SetValue(window, trustedBoard);
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, trustedBoard);
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, new bool[90]);
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                window, Array.Empty<int>());

            typeof(MainWindow).GetMethod(
                "ShowTrustedPositionAwaitingReliableObservation", flags)!.Invoke(
                window, new object[] { new char[90] });

            var correctionBoard = (char[])typeof(MainWindow)
                .GetField("correctionBoard", flags)!.GetValue(window)!;
            var pieceCountText = (System.Windows.Controls.TextBlock)window.FindName("PieceCountText");
            if (!correctionBoard.SequenceEqual(trustedBoard) ||
                window.BoardCanvas.IsHitTestVisible ||
                !pieceCountText.Text.Contains("32 枚棋子 · 等待自动识别", StringComparison.Ordinal) ||
                !(bool)typeof(MainWindow).GetField("automaticRecoveryPending", flags)!.GetValue(window)! ||
                (int)typeof(MainWindow).GetField("automaticRecoveryUnresolvedFrames", flags)!.GetValue(window)! != 0)
                throw new InvalidOperationException(
                    "An empty observation replaced a valid trusted board instead of waiting for a usable frame.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestLongRunTrustedHistory()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-long-history-{Guid.NewGuid():N}");
        var store = new PositionRecordStore(Path.Combine(directory, "position.json"));
        var window = new MainWindow(store);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var recordNode = typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!;
            var opening = XiangqiEngine.StartingPosition();
            var moved = (char[])opening.Clone();
            moved[65] = moved[82];
            moved[82] = '\0';
            var totalNodes = PositionRecordStore.MaximumHistoryNodes + 64;
            for (var index = 0; index < totalNodes; index++)
                recordNode.Invoke(window, new object[]
                {
                    index % 2 == 0 ? opening : moved,
                    index % 2 == 0 ? 1 : -1,
                    false
                });

            var nodes = (System.Collections.IList)typeof(MainWindow)
                .GetField("trustedPositionNodes", flags)!.GetValue(window)!;
            var record = store.Load()
                ?? throw new InvalidOperationException("The long-running position history was not saved.");
            var history = record.History
                ?? throw new InvalidOperationException("The long-running position history is missing.");
            if (nodes.Count != PositionRecordStore.MaximumHistoryNodes ||
                (long)nodes[nodes.Count - 1]!.GetType().GetProperty("Version")!
                    .GetValue(nodes[nodes.Count - 1])! != totalNodes ||
                history.Count != PositionRecordStore.MaximumHistoryNodes ||
                history[^1].Version != totalNodes ||
                !PositionRecordStore.DecodeBoard(record.Board).SequenceEqual(moved))
                throw new InvalidOperationException(
                    "More than 512 confirmed moves stopped updating the latest board or corrupted the bounded recovery window.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestLastCorrectionCaptureReconstruction()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-correction-{Guid.NewGuid():N}");
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var useLastCorrection = typeof(MainWindow).GetMethod("UseLastCorrection_Click", flags)!;
        var recordNodeName = "RecordTrustedPositionNode";
        try
        {
            var captureStore = new PositionRecordStore(Path.Combine(directory, "capture.json"));
            var captureWindow = new MainWindow(captureStore);
            try
            {
                var baseline = MinimalPosition();
                baseline[40] = 'h';
                baseline[57] = 'P';
                var observation = (char[])baseline.Clone();
                observation[40] = '\0';
                observation[57] = 'R';
                var occupancy = baseline.Select(piece => piece != '\0').ToArray();
                occupancy[40] = false;
                typeof(MainWindow).GetMethod(recordNodeName, flags)!.Invoke(
                    captureWindow, new object[] { baseline, -1, false });
                typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(captureWindow, observation);
                typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                    captureWindow, occupancy);
                typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                    captureWindow, Array.Empty<int>());
                typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(
                    captureWindow, DateTime.UtcNow);
                useLastCorrection.Invoke(
                    captureWindow, new object[] { captureWindow, new System.Windows.RoutedEventArgs() });

                var recovered = (char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(captureWindow)!;
                if (recovered[40] != '\0' || recovered[57] != 'h' ||
                    !recovered.Where((_, square) => square is not (40 or 57))
                        .SequenceEqual(baseline.Where((_, square) => square is not (40 or 57))) ||
                    (int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(captureWindow)! != 1 ||
                    typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(captureWindow) is not null)
                    throw new InvalidOperationException(
                        "Using the last correction did not infer a captured destination while preserving stationary pieces.");
            }
            finally
            {
                captureWindow.Close();
            }

            var ambiguousStore = new PositionRecordStore(Path.Combine(directory, "ambiguous.json"));
            var ambiguousWindow = new MainWindow(ambiguousStore);
            try
            {
                var baseline = MinimalPosition();
                baseline[40] = 'R';
                baseline[31] = 'p';
                baseline[49] = 'p';
                var observation = (char[])baseline.Clone();
                observation[40] = '\0';
                var occupancy = baseline.Select(piece => piece != '\0').ToArray();
                occupancy[40] = false;
                typeof(MainWindow).GetMethod(recordNodeName, flags)!.Invoke(
                    ambiguousWindow, new object[] { baseline, 1, false });
                typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(ambiguousWindow, observation);
                typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                    ambiguousWindow, occupancy);
                typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                    ambiguousWindow, Array.Empty<int>());
                typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(
                    ambiguousWindow, DateTime.UtcNow);
                useLastCorrection.Invoke(
                    ambiguousWindow, new object[] { ambiguousWindow, new System.Windows.RoutedEventArgs() });
                typeof(MainWindow).GetMethod(
                    "ShowTrustedPositionAwaitingReliableObservation", flags)!.Invoke(
                    ambiguousWindow, new object[] { observation });

                if (!(bool)typeof(MainWindow).GetField("automaticRecoveryPending", flags)!
                        .GetValue(ambiguousWindow)! ||
                    typeof(MainWindow).GetField("correctionBoard", flags)!.GetValue(ambiguousWindow) is not char[] ||
                    ambiguousWindow.BoardCanvas.IsHitTestVisible)
                    throw new InvalidOperationException(
                        "An ambiguous capture forced manual square edits instead of waiting for automatic rescanning.");
            }
            finally
            {
                ambiguousWindow.Close();
            }
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestConfusableRookCaptureHistoryRecovery()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-rook-capture-{Guid.NewGuid():N}");
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var baseline = MinimalPosition();
            baseline[40] = 'R';
            baseline[31] = 'r';
            baseline[42] = 'e';
            var rookCapture = new ChessMove(40, 31);
            var elephantCapture = new ChessMove(40, 42);
            if (!XiangqiEngine.IsValidPosition(baseline) ||
                !XiangqiEngine.LegalMoves(baseline, 1).Contains(rookCapture) ||
                !XiangqiEngine.LegalMoves(baseline, 1).Contains(elephantCapture))
                throw new InvalidOperationException(
                    "The red rook regression did not provide two legal capture targets.");

            var actualPosition = ApplyMove(baseline, rookCapture);
            var incorrectlyRecordedPosition = ApplyMove(baseline, elephantCapture);
            var actualOccupancy = actualPosition.Select(piece => piece != '\0').ToArray();
            if (!actualOccupancy.SequenceEqual(
                    incorrectlyRecordedPosition.Select(piece => piece != '\0')))
                throw new InvalidOperationException(
                    "The red rook regression captures did not produce identical occupancy.");

            var visualScores = new Dictionary<int, Dictionary<char, double>>
            {
                [31] = new() { ['R'] = 0.04, ['r'] = 0.42 },
                [42] = new() { ['e'] = 0.05, ['R'] = 0.58 }
            };
            if (XiangqiEngine.TryTrackPositionFromObservation(
                    incorrectlyRecordedPosition, actualPosition, actualOccupancy,
                    out _, out _, out _, null, -1, true, visualScores))
                throw new InvalidOperationException(
                    "A strongly conflicting full-frame observation was accepted as an unchanged trusted board.");

            var window = new MainWindow(
                new PositionRecordStore(Path.Combine(directory, "position.json")));
            try
            {
                var recordNode = typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!;
                recordNode.Invoke(window, new object[] { baseline, 1, false });
                recordNode.Invoke(window, new object[] { incorrectlyRecordedPosition, -1, false });

                typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(window, actualPosition);
                typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(window, actualOccupancy);
                typeof(MainWindow).GetField("latestObservedPieceScores", flags)!.SetValue(window, visualScores);
                typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                    window, Array.Empty<int>());
                typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(window, DateTime.UtcNow);
                typeof(MainWindow).GetMethod("UseLastCorrection_Click", flags)!.Invoke(
                    window, new object[] { window, new System.Windows.RoutedEventArgs() });

                var recovered = (char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(window)!;
                if (!recovered.SequenceEqual(actualPosition) ||
                    (int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(window)! != -1)
                    throw new InvalidOperationException(
                        "Using the last correction did not recover the rook capture from trusted history and current visual evidence.");
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestManualMultiPlySideRecovery()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-manual-side-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var current = (char[])opening.Clone();
            var moves = new[] { new ChessMove(82, 65), new ChessMove(1, 18) };
            foreach (var (move, side) in moves.Zip(new[] { 1, -1 }))
            {
                if (!XiangqiEngine.LegalMoves(current, side).Contains(move))
                    throw new InvalidOperationException($"The manual-sync regression contains an illegal move: {move}.");
                current[move.To] = current[move.From];
                current[move.From] = '\0';
            }

            var recordNode = typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!;
            recordNode.Invoke(window, new object[] { opening, 1, false });
            typeof(MainWindow).GetField("sideToMove", flags)!.SetValue(window, 0);
            recordNode.Invoke(window, new object[] { current, 0, false });

            var nodes = (System.Collections.IList)typeof(MainWindow)
                .GetField("trustedPositionNodes", flags)!.GetValue(window)!;
            var latestNode = nodes[nodes.Count - 1]!;
            if ((int)typeof(MainWindow).GetField("sideToMove", flags)!.GetValue(window)! != 1 ||
                (int)typeof(MainWindow).GetField("manuallyConfirmedSideToMove", flags)!
                    .GetValue(window)! != 1 ||
                (int)latestNode.GetType().GetProperty("SideToMove")!.GetValue(latestNode)! != 1)
                throw new InvalidOperationException(
                    "A manually corrected multi-ply position lost the uniquely inferable side to move.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestRegionSelectionPreservesCalibration()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-region-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var baseline = XiangqiEngine.StartingPosition();
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                window, new object[] { baseline, 1, false });
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(window, baseline);
            typeof(MainWindow).GetField("expeditePolling", flags)!.SetValue(window, true);
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(
                window, new char[90]);

            var client = new Rect(100, 200, 1200, 900);
            var selection = new Rect(220, 290, 720, 810);
            typeof(MainWindow).GetMethod("SetBoardArea", flags)!.Invoke(
                window, new object[] { selection, client });

            var nodes = (System.Collections.IList)typeof(MainWindow)
                .GetField("trustedPositionNodes", flags)!.GetValue(window)!;
            var savedBoard = (char[])typeof(MainWindow)
                .GetField("manuallyConfirmedBoard", flags)!.GetValue(window)!;
            var lastBoard = (char[])typeof(MainWindow)
                .GetField("lastBoard", flags)!.GetValue(window)!;
            var relativeArea = (Rect)typeof(MainWindow)
                .GetField("relativeArea", flags)!.GetValue(window)!;
            if (nodes.Count != 1 || !savedBoard.SequenceEqual(baseline) ||
                !lastBoard.SequenceEqual(baseline) ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!.GetValue(window)! ||
                typeof(MainWindow).GetField("latestObservedBoard", flags)!.GetValue(window) is not null ||
                !NearlyEqual(relativeArea, ScreenTools.ToRelativeArea(selection, client)))
                throw new InvalidOperationException(
                    "Selecting a board region did not retain the trusted correction and request a full comparison scan.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        var savedDirectory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-saved-region-{Guid.NewGuid():N}");
        var savedStore = new PositionRecordStore(Path.Combine(savedDirectory, "position.json"));
        var seedWindow = new MainWindow(savedStore);
        try
        {
            var savedBoard = ApplyMove(XiangqiEngine.StartingPosition(), new ChessMove(82, 65));
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                seedWindow, new object[] { savedBoard, -1, false });
        }
        finally
        {
            seedWindow.Close();
        }

        var reopenedWindow = new MainWindow(savedStore);
        try
        {
            typeof(MainWindow).GetMethod("SetBoardArea", flags)!.Invoke(
                reopenedWindow, new object[] { new Rect(220, 290, 720, 810), new Rect(100, 200, 1200, 900) });
            var restoredBoard = (char[])typeof(MainWindow)
                .GetField("manuallyConfirmedBoard", flags)!.GetValue(reopenedWindow)!;
            var restoredNodes = (System.Collections.IList)typeof(MainWindow)
                .GetField("trustedPositionNodes", flags)!.GetValue(reopenedWindow)!;
            if (!restoredBoard.SequenceEqual(ApplyMove(
                    XiangqiEngine.StartingPosition(), new ChessMove(82, 65))) ||
                restoredNodes.Count != 1 ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!
                    .GetValue(reopenedWindow)!)
                throw new InvalidOperationException(
                    "Selecting a region after restart did not restore the saved non-opening position as a baseline for comparing the current board.");
        }
        finally
        {
            reopenedWindow.Close();
            if (Directory.Exists(savedDirectory))
                Directory.Delete(savedDirectory, recursive: true);
        }
    }

    private static void TestLastCorrectionRequiresFreshScan()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-fresh-scan-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var afterMove = (char[])opening.Clone();
            afterMove[65] = afterMove[82];
            afterMove[82] = '\0';
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                window, new object[] { opening, 1, false });
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(window, afterMove);
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, afterMove.Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                window, Array.Empty<int>());
            typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(
                window, DateTime.UtcNow);

            typeof(MainWindow).GetMethod("UseLastCorrection_Click", flags)!.Invoke(
                window, new object[] { window, new System.Windows.RoutedEventArgs() });

            var timer = typeof(MainWindow).GetField("timer", flags)!.GetValue(window)!;
            var interval = (TimeSpan)timer.GetType().GetProperty("Interval")!.GetValue(timer)!;
            if (!(bool)typeof(MainWindow).GetField("automaticRecoveryPending", flags)!
                    .GetValue(window)! ||
                !(bool)typeof(MainWindow).GetField("expeditePolling", flags)!
                    .GetValue(window)! ||
                interval != TimeSpan.FromMilliseconds(100))
                throw new InvalidOperationException(
                    "Using a recent but pre-click observation skipped the required fresh incremental scan.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestSavedCorrectionOverridesUntrustedBoard()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-saved-compare-{Guid.NewGuid():N}");
        var store = new PositionRecordStore(Path.Combine(directory, "position.json"));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var seedWindow = new MainWindow(store);
        var opening = XiangqiEngine.StartingPosition();
        var confirmedMove = new ChessMove(82, 65);
        var currentBoard = ApplyMove(opening, confirmedMove);
        try
        {
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                seedWindow, new object[] { opening, 1, false });
        }
        finally
        {
            seedWindow.Close();
        }

        var window = new MainWindow(store);
        try
        {
            var otherMove = XiangqiEngine.LegalMoves(opening, 1)
                .First(move => move != confirmedMove);
            typeof(MainWindow).GetField("lastBoard", flags)!.SetValue(
                window, ApplyMove(opening, otherMove));
            typeof(MainWindow).GetField("latestObservedBoard", flags)!.SetValue(
                window, currentBoard);
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!.SetValue(
                window, currentBoard.Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!.SetValue(
                window, Array.Empty<int>());
            typeof(MainWindow).GetField("latestObservationAt", flags)!.SetValue(
                window, DateTime.UtcNow);

            typeof(MainWindow).GetMethod("UseLastCorrection_Click", flags)!.Invoke(
                window, new object[] { window, new System.Windows.RoutedEventArgs() });

            var inferredBoard = (char[])typeof(MainWindow).GetField("lastBoard", flags)!
                .GetValue(window)!;
            var nodes = (System.Collections.IList)typeof(MainWindow)
                .GetField("trustedPositionNodes", flags)!.GetValue(window)!;
            if (!inferredBoard.SequenceEqual(currentBoard) || nodes.Count != 2 ||
                !PositionRecordStore.DecodeBoard(store.Load()!.Board).SequenceEqual(currentBoard))
                throw new InvalidOperationException(
                    "Using the saved correction preferred an untrusted displayed board instead of comparing it with the current observation.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestLastCorrectionWaitsForComparison()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-wait-compare-{Guid.NewGuid():N}");
        var store = new PositionRecordStore(Path.Combine(directory, "position.json"));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var seedWindow = new MainWindow(store);
        var baseline = XiangqiEngine.StartingPosition();
        try
        {
            typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!.Invoke(
                seedWindow, new object[] { baseline, 1, false });
        }
        finally
        {
            seedWindow.Close();
        }

        var savedBefore = store.Load()!;
        var window = new MainWindow(store);
        try
        {
            typeof(MainWindow).GetMethod("UseLastCorrection_Click", flags)!.Invoke(
                window, new object[] { window, new System.Windows.RoutedEventArgs() });
            var savedAfter = store.Load()!;
            var lastBoard = (char[])typeof(MainWindow).GetField("lastBoard", flags)!
                .GetValue(window)!;
            if (!lastBoard.SequenceEqual(baseline) ||
                savedAfter.SavedAtUtc != savedBefore.SavedAtUtc ||
                !window.StatusText.Text.Contains("正在把当前棋盘与上次校正逐格比较", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "Using the last correction without a fresh frame presented/saved the old board as current instead of waiting for comparison.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestTrustedPositionLifecycle()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-nodes-{Guid.NewGuid():N}");
        var store = new PositionRecordStore(Path.Combine(directory, "position.json"));
        var window = new MainWindow(store);
        var windowType = typeof(MainWindow);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var nodeList = (System.Collections.IList)(windowType.GetField("trustedPositionNodes", flags)!
            .GetValue(window) ?? throw new InvalidOperationException("The trusted-node list was not initialized."));

        try
        {
            var recordNode = windowType.GetMethod("RecordTrustedPositionNode", flags)
                ?? throw new InvalidOperationException("The trusted-node recorder was not found.");
            var opening = XiangqiEngine.StartingPosition();
            recordNode.Invoke(window, new object[] { opening, 1, false });
            var next = (char[])opening.Clone();
            next[65] = next[82];
            next[82] = '\0';
            recordNode.Invoke(window, new object[] { next, -1, false });
            recordNode.Invoke(window, new object[] { next, -1, false });
            var firstNode = nodeList[0]!;
            var secondNode = nodeList[1]!;
            var nodeType = firstNode.GetType();
            if (nodeList.Count != 2 ||
                !((char[])windowType.GetField("manuallyConfirmedBoard", flags)!.GetValue(window)!)
                    .SequenceEqual(next) ||
                (long)nodeType.GetProperty("Version")!.GetValue(firstNode)! != 1 ||
                (long)nodeType.GetProperty("Version")!.GetValue(secondNode)! != 2 ||
                nodeType.GetProperty("LastMove")!.GetValue(firstNode) is not null ||
                !Equals(nodeType.GetProperty("LastMove")!.GetValue(secondNode), new ChessMove(82, 65)))
                throw new InvalidOperationException("Verified positions were not stored once as the latest trusted nodes.");

            var historyRecovery = windowType.GetMethod("TryTrackFromTrustedHistory", flags)
                ?? throw new InvalidOperationException("Trusted-history recovery was not found.");
            var misreadOpening = (char[])opening.Clone();
            misreadOpening[0] = 'c';
            object?[] recoveryArguments =
            {
                misreadOpening,
                opening.Select(piece => piece != '\0').ToArray(),
                new HashSet<int>(),
                null,
                0,
                true
            };
            if (!(bool)historyRecovery.Invoke(window, recoveryArguments)! ||
                !((char[])recoveryArguments[3]!).SequenceEqual(opening) ||
                (int)recoveryArguments[4]! != 1)
                throw new InvalidOperationException(
                    "Trusted-history recovery did not ignore an unrelated stationary-piece identity error.");

            var observedCurrent = (char[])next.Clone();
            observedCurrent[18] = observedCurrent[1];
            observedCurrent[1] = '\0';
            var misreadCurrent = (char[])observedCurrent.Clone();
            misreadCurrent[0] = 'c';
            var recoveryWindow = new MainWindow(store);
            try
            {
                windowType.GetField("latestObservedBoard", flags)!.SetValue(
                    recoveryWindow, misreadCurrent);
                windowType.GetField("latestObservedOccupancy", flags)!.SetValue(
                    recoveryWindow, observedCurrent.Select(piece => piece != '\0').ToArray());
                windowType.GetField("latestObservedUncertainSquares", flags)!.SetValue(
                    recoveryWindow, Array.Empty<int>());
                windowType.GetField("latestObservationAt", flags)!.SetValue(
                    recoveryWindow, DateTime.UtcNow);
                windowType.GetMethod("UseLastCorrection_Click", flags)!.Invoke(
                    recoveryWindow, new object[] { recoveryWindow, new System.Windows.RoutedEventArgs() });

                var recoveredBoard = (char[])windowType.GetField("lastBoard", flags)!
                    .GetValue(recoveryWindow)!;
                var recoveredNodes = (System.Collections.IList)windowType.GetField(
                    "trustedPositionNodes", flags)!.GetValue(recoveryWindow)!;
                var recoveredRecord = store.Load()
                    ?? throw new InvalidOperationException("The recovered position was not persisted.");
                if (!recoveredBoard.SequenceEqual(observedCurrent) ||
                    recoveredNodes.Count != 3 ||
                    recoveredRecord.History is not { Count: 3 } ||
                    recoveredRecord.History[^1].LastMove != new ChessMove(1, 18) ||
                    recoveredRecord.History[^1].SideToMove != 1 ||
                    !PositionRecordStore.DecodeBoard(recoveredRecord.Board).SequenceEqual(observedCurrent))
                    throw new InvalidOperationException(
                        "Using the last correction did not apply and persist the latest legal move while preserving stationary pieces.");
            }
            finally
            {
                recoveryWindow.Close();
            }

            windowType.GetField("correctionBoard", flags)!.SetValue(window, next);
            windowType.GetField("pendingBoard", flags)!.SetValue(window, next);
            windowType.GetField("latestObservedBoard", flags)!.SetValue(window, next);
            windowType.GetField("latestObservedOccupancy", flags)!.SetValue(
                window, next.Select(piece => piece != '\0').ToArray());
            windowType.GetField("currentHint", flags)!.SetValue(window, new ChessMove(82, 65));
            windowType.GetField("manualPaused", flags)!.SetValue(window, true);
            windowType.GetField("minimizedPaused", flags)!.SetValue(window, true);
            windowType.GetField("allowResync", flags)!.SetValue(window, true);
            windowType.GetField("bottomIsBlack", flags)!.SetValue(window, true);
            ((bool[])windowType.GetField("manualEdits", flags)!.GetValue(window)!)[5] = true;
            ((HashSet<int>)windowType.GetField("inferredSquares", flags)!.GetValue(window)!).Add(5);

            var reset = windowType.GetMethod("ResetGameTrackingState", flags)
                ?? throw new InvalidOperationException("The game-state reset routine was not found.");
            reset.Invoke(window, new object[] { true });
            if (nodeList.Count != 0 ||
                windowType.GetField("lastBoard", flags)!.GetValue(window) is not null ||
                windowType.GetField("correctionBoard", flags)!.GetValue(window) is not null ||
                windowType.GetField("pendingBoard", flags)!.GetValue(window) is not null ||
                windowType.GetField("latestObservedBoard", flags)!.GetValue(window) is not null ||
                windowType.GetField("currentHint", flags)!.GetValue(window) is not null ||
                ((bool[])windowType.GetField("manualEdits", flags)!.GetValue(window)!).Any(value => value) ||
                ((HashSet<int>)windowType.GetField("inferredSquares", flags)!.GetValue(window)!).Count != 0 ||
                (bool)windowType.GetField("manualPaused", flags)!.GetValue(window)! ||
                (bool)windowType.GetField("minimizedPaused", flags)!.GetValue(window)! ||
                (bool)windowType.GetField("allowResync", flags)!.GetValue(window)! ||
                (bool)windowType.GetField("bottomIsBlack", flags)!.GetValue(window)! ||
                (int)windowType.GetField("sideToMove", flags)!.GetValue(window)! != 1)
                throw new InvalidOperationException("Resetting a new game retained state from the previous game.");

            var trustedBeforeForced = XiangqiEngine.StartingPosition();
            recordNode.Invoke(window, new object[] { trustedBeforeForced, 1, false });
            var observedCandidate = (char[])trustedBeforeForced.Clone();
            observedCandidate[65] = observedCandidate[82];
            observedCandidate[82] = '\0';
            windowType.GetField("latestObservedOccupancy", flags)!.SetValue(
                window, observedCandidate.Select(piece => piece != '\0').ToArray());
            var showTrustedPreview = windowType.GetMethod(
                "ShowTrustedPositionAwaitingReliableObservation", flags)!;
            for (var frame = 0; frame < 3; frame++)
                showTrustedPreview.Invoke(window, new object[] { observedCandidate });
            ((HashSet<int>)windowType.GetField("inferredSquares", flags)!.GetValue(window)!).Add(40);
            windowType.GetField("sideToMove", flags)!.SetValue(window, 0);
            windowType.GetField("manualPaused", flags)!.SetValue(window, true);
            windowType.GetMethod("CompleteCorrection_Click", flags)!.Invoke(
                window, new object[] { window, new System.Windows.RoutedEventArgs() });

            var loaded = store.Load()
                ?? throw new InvalidOperationException("Force-completed board was not persisted.");
            if (!PositionRecordStore.DecodeBoard(loaded.Board).SequenceEqual(observedCandidate) ||
                loaded.SideToMove != -1 ||
                windowType.GetField("correctionBoard", flags)!.GetValue(window) is not null ||
                ((HashSet<int>)windowType.GetField("inferredSquares", flags)!.GetValue(window)!).Count != 0 ||
                ((HashSet<int>)windowType.GetField("correctionConflictSquares", flags)!.GetValue(window)!).Count != 0 ||
                nodeList.Count != 2 ||
                windowType.GetField("pendingBoard", flags)!.GetValue(window) is not null ||
                (int)windowType.GetField("sideToMove", flags)!.GetValue(window)! != -1 ||
                !(bool)windowType.GetField("suppressHint", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "Confirming a preview overwrote the inferred opponent-to-move state.");

            var restoredWindow = new MainWindow(store);
            try
            {
                windowType.GetMethod("UseLastCorrection_Click", flags)!
                    .Invoke(restoredWindow, new object[] { restoredWindow, new System.Windows.RoutedEventArgs() });
                var restoredNodes = (System.Collections.IList)windowType.GetField("trustedPositionNodes", flags)!
                    .GetValue(restoredWindow)!;
                if (restoredNodes.Count != 2 ||
                    !((char[])windowType.GetField("lastBoard", flags)!.GetValue(restoredWindow)!)
                        .SequenceEqual(observedCandidate))
                    throw new InvalidOperationException(
                        "The explicitly confirmed preview was not retained as the latest trusted position.");
            }
            finally
            {
                restoredWindow.Close();
            }

            var correctionOnly = XiangqiEngine.StartingPosition();
            correctionOnly[65] = correctionOnly[82];
            correctionOnly[82] = '\0';
            windowType.GetField("correctionBoard", flags)!.SetValue(window, correctionOnly);
            windowType.GetField("lastBoard", flags)!.SetValue(window, XiangqiEngine.StartingPosition());
            windowType.GetField("sideToMove", flags)!.SetValue(window, 0);
            windowType.GetMethod("MyTurn_Click", flags)!.Invoke(
                window, new object[] { window, new System.Windows.RoutedEventArgs() });
            if (!((char[])windowType.GetField("lastBoard", flags)!.GetValue(window)!)
                    .SequenceEqual(correctionOnly) ||
                windowType.GetField("correctionBoard", flags)!.GetValue(window) is not null ||
                (int)windowType.GetField("sideToMove", flags)!.GetValue(window)! != 1 ||
                (bool)windowType.GetField("suppressHint", flags)!.GetValue(window)!)
                throw new InvalidOperationException(
                    "The turn button did not confirm a pending correction and continue as the red side.");

            var invalidBoard = XiangqiEngine.StartingPosition();
            invalidBoard[85] = '\0';
            windowType.GetField("correctionBoard", flags)!.SetValue(window, invalidBoard);
            ((HashSet<int>)windowType.GetField("inferredSquares", flags)!.GetValue(window)!).Add(85);
            windowType.GetMethod("SaveConfirmedBoard", flags)!.Invoke(
                window, new object?[] { true, null, true });
            loaded = store.Load()
                ?? throw new InvalidOperationException("Rule-invalid force-completed board was not persisted.");
            if (PositionRecordStore.DecodeBoard(loaded.Board)[85] != '\0' ||
                nodeList.Count != 4 ||
                !(bool)windowType.GetField("manuallyConfirmedPositionIsRuleInvalid", flags)!.GetValue(window)!)
                throw new InvalidOperationException("Complete correction rejected the displayed board despite explicit confirmation.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestLatestTrustedBaselineWinsOverStaleConfirmation()
    {
        var directory = Path.Combine(TestTemporaryDirectoryRoot, $"china-chess-latest-baseline-{Guid.NewGuid():N}");
        var window = new MainWindow(new PositionRecordStore(Path.Combine(directory, "position.json")));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var opening = XiangqiEngine.StartingPosition();
            var afterRedMove = ApplyMove(opening, new ChessMove(82, 65));
            var afterBlackMove = ApplyMove(
                afterRedMove, XiangqiEngine.LegalMoves(afterRedMove, -1)[0]);
            var recordNode = typeof(MainWindow).GetMethod("RecordTrustedPositionNode", flags)!;
            recordNode.Invoke(window, new object[] { opening, 1, false });
            recordNode.Invoke(window, new object[] { afterRedMove, -1, false });

            typeof(MainWindow).GetField("manuallyConfirmedBoard", flags)!
                .SetValue(window, opening);
            typeof(MainWindow).GetField("manuallyConfirmedSideToMove", flags)!
                .SetValue(window, 1);
            typeof(MainWindow).GetField("latestObservedBoard", flags)!
                .SetValue(window, afterBlackMove);
            typeof(MainWindow).GetField("latestObservedOccupancy", flags)!
                .SetValue(window, afterBlackMove.Select(piece => piece != '\0').ToArray());
            typeof(MainWindow).GetField("latestObservedUncertainSquares", flags)!
                .SetValue(window, Array.Empty<int>());

            typeof(MainWindow).GetMethod("ApplyPositionChange", flags)!.Invoke(
                window, new object?[] { opening, afterBlackMove, null });

            if (!((char[])typeof(MainWindow).GetField("manuallyConfirmedBoard", flags)!
                    .GetValue(window)!).SequenceEqual(afterRedMove) ||
                !((char[])typeof(MainWindow).GetField("lastBoard", flags)!
                    .GetValue(window)!).SequenceEqual(afterRedMove) ||
                (int)typeof(MainWindow).GetField("manuallyConfirmedSideToMove", flags)!
                    .GetValue(window)! != -1)
                throw new InvalidOperationException(
                    "Automatic recovery used stale confirmation state instead of the latest trusted board and side to move.");
        }
        finally
        {
            window.Close();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void TestSpecialMoveRules()
    {
        var board = MinimalPosition();
        board[45] = 'H';
        board[36] = 'P';
        if (XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(45, 28)))
            throw new InvalidOperationException("A horse moved despite its blocked leg.");

        board = MinimalPosition();
        board[45] = 'C';
        board[49] = 'r';
        if (XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(45, 49)))
            throw new InvalidOperationException("A cannon captured without a screen.");
        board[47] = 'P';
        if (!XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(45, 49)))
            throw new InvalidOperationException("A cannon could not capture over exactly one screen.");

        board = MinimalPosition();
        board[45] = 'E';
        if (XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(45, 29)))
            throw new InvalidOperationException("An elephant crossed the river.");
        board[65] = 'E';
        board[57] = 'P';
        if (XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(65, 49)))
            throw new InvalidOperationException("An elephant moved through a blocked eye.");

        board = MinimalPosition();
        board[45] = 'P';
        if (XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(45, 46)))
            throw new InvalidOperationException("A pawn moved sideways before crossing the river.");
        board[45] = '\0';
        board[36] = 'P';
        if (!XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(36, 37)))
            throw new InvalidOperationException("A pawn could not move sideways after crossing the river.");

        board = new char[90];
        board[85] = 'K';
        board[4] = 'k';
        board[40] = 'R';
        if (XiangqiEngine.LegalMoves(board, 1).Contains(new ChessMove(40, 39)))
            throw new InvalidOperationException("A move left the generals facing each other.");

        var original = XiangqiEngine.StartingPosition();
        var snapshot = (char[])original.Clone();
        _ = new XiangqiEngine().FindBestMove(original, 1, timeLimitMilliseconds: 100);
        if (!original.SequenceEqual(snapshot))
            throw new InvalidOperationException("Search modified the caller's position.");

        board = MinimalPosition();
        board[0] = 'R';
        board[8] = 'R';
        board[9] = 'R';
        if (XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("An excess rook count was accepted.");
        board[0] = '\0';
        board[86] = '\0';
        if (XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("A position without both kings was accepted.");

        board = MinimalPosition();
        board[86] = '\0';
        board[0] = 'K';
        if (XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("A king outside its own palace was accepted.");

        board = MinimalPosition();
        board[0] = 'A';
        if (XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("An advisor outside its own palace was accepted.");

        board = MinimalPosition();
        board[40] = 'E';
        if (XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("An elephant on the opponent's side of the river was accepted.");

        board = MinimalPosition();
        board[67] = 'P';
        if (XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("A red pawn behind its starting rank was accepted.");

        board = new char[90];
        board[85] = 'K';
        board[4] = 'k';
        if (XiangqiEngine.IsValidPosition(board))
            throw new InvalidOperationException("A position with facing generals was accepted.");
    }

    private static char[] MinimalPosition()
    {
        var board = new char[90];
        board[86] = 'K';
        board[3] = 'k';
        return board;
    }

    private static char[] ApplyMove(char[] position, ChessMove move)
    {
        var result = (char[])position.Clone();
        result[move.To] = result[move.From];
        result[move.From] = '\0';
        return result;
    }

    private static bool NearlyEqual(Rect first, Rect second) =>
        Math.Abs(first.Left - second.Left) < 0.001 &&
        Math.Abs(first.Top - second.Top) < 0.001 &&
        Math.Abs(first.Width - second.Width) < 0.001 &&
        Math.Abs(first.Height - second.Height) < 0.001;

    private static char[] ParsePosition(string rows)
    {
        var board = rows.Split('/')
            .SelectMany(row => row.Select(piece => piece == '.' ? '\0' : piece))
            .ToArray();
        if (board.Length != 90)
            throw new InvalidOperationException("The test position must contain exactly 90 squares.");
        return board;
    }

    private static void TestMpOpeningSamples()
    {
        var startingPosition = XiangqiEngine.StartingPosition();
        var samples = new[]
        {
            (FileName: "basic1.png", BottomSideIsBlack: false),
            (FileName: "basic2.png", BottomSideIsBlack: true)
        };

        var exactOpeningOccupancy = startingPosition
            .Select(piece => piece != '\0')
            .ToArray();
        var missingOpeningPiece = (bool[])exactOpeningOccupancy.Clone();
        missingOpeningPiece[0] = false;
        if (!OpeningPositionDetector.MatchesOpeningOccupancy(missingOpeningPiece) ||
            OpeningPositionDetector.MatchesExactOpeningOccupancy(missingOpeningPiece))
            throw new InvalidOperationException(
                "Opening occupancy tolerance incorrectly conflated exact and near-opening layouts.");

        foreach (var sample in samples)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "mp", sample.FileName);
            BitmapFrame image;
            using (var stream = File.OpenRead(path))
                image = BitmapFrame.Create(
                    stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            image.Freeze();

            var board = new BoardVision().Read(
                image,
                out var pieces,
                out _,
                out var uncertainPieces,
                out var uncertainSquares,
                out var occupiedSquares,
                out var bottomSideIsBlack,
                out _,
                out var orientationIsReliable);
            var expectedOccupancy = startingPosition.Select(piece => piece != '\0').ToArray();
            if (pieces != 32 ||
                !occupiedSquares.SequenceEqual(expectedOccupancy) ||
                !board.SequenceEqual(startingPosition) ||
                uncertainPieces != 0 ||
                uncertainSquares.Length != 0 ||
                !orientationIsReliable ||
                bottomSideIsBlack != sample.BottomSideIsBlack)
                throw new InvalidOperationException(
                    $"MP opening sample '{sample.FileName}' was not fully resolved: " +
                    $"pieces={pieces}, uncertain={uncertainPieces}, " +
                    $"orientationReliable={orientationIsReliable}, bottomSideIsBlack={bottomSideIsBlack}.");
        }
    }

    private static void TestMidgamePieceSamples()
    {
        var photographedPosition = ParsePosition(
            "r.eakae.r/........./hc....h../p.p.p.p.p/........./P.c....../....P.P.P/..C.C..../........./RHEAKAEHR");
        AssertVision(photographedPosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "midgame piece samples", useGameSamples: true,
            exactSquares: new[] { 45, 58, 60, 62, 65, 67, 82, 85, 88 });
    }

    private static void TestVision()
    {
        var blank = new RenderTargetBitmap(1280, 1100, 96, 96, PixelFormats.Pbgra32);
        var blankVisual = new DrawingVisual();
        using (var context = blankVisual.RenderOpen())
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 38, 51)), null, new Rect(0, 0, 1280, 1100));
        blank.Render(blankVisual);
        if (BoardVision.FindBoardArea(blank) is not null)
            throw new InvalidOperationException("A plain window was incorrectly treated as a chessboard.");
        var monochromeVisual = new DrawingVisual();
        using (var context = monochromeVisual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 38, 51)), null, new Rect(0, 0, 1280, 1100));
            const double left = 180, top = 50;
            const double boardWidth = 900, boardHeight = 1000, margin = 0.36;
            var pitchX = boardWidth / (8 + 2 * margin);
            var pitchY = boardHeight / (9 + 2 * margin);
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(185, 185, 185)), null,
                new Rect(left, top, boardWidth, boardHeight));
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(45, 50, 55)), 2);
            for (var col = 0; col < 9; col++)
            {
                var x = left + (margin + col) * pitchX;
                context.DrawLine(pen, new Point(x, top + margin * pitchY), new Point(x, top + boardHeight - margin * pitchY));
            }
            for (var row = 0; row < 10; row++)
            {
                var y = top + (margin + row) * pitchY;
                context.DrawLine(pen, new Point(left + margin * pitchX, y), new Point(left + boardWidth - margin * pitchX, y));
            }
        }
        var monochromeWindow = new RenderTargetBitmap(1280, 1100, 96, 96, PixelFormats.Pbgra32);
        monochromeWindow.Render(monochromeVisual);
        if (BoardVision.FindBoardArea(monochromeWindow) is not Rect gridArea ||
            Math.Abs(gridArea.Left - 180) > 25 ||
            Math.Abs(gridArea.Top - 50) > 25 ||
            Math.Abs(gridArea.Width - 900) > 35 ||
            Math.Abs(gridArea.Height - 1000) > 35)
            throw new InvalidOperationException($"Grid-only fallback failed to find a monochrome board: {gridArea}.");

        var opening = XiangqiEngine.StartingPosition();
        var openingPieceSquares = Enumerable.Range(0, opening.Length)
            .Where(square => opening[square] != '\0')
            .ToArray();
        var openingGlyphMasks = new Dictionary<int, bool[]>();
        AssertVision(
            opening, false,
            glyphMaskObserver: (square, mask) => openingGlyphMasks[square] = mask);
        if (openingGlyphMasks.Count != openingPieceSquares.Length ||
            openingGlyphMasks.Values.Any(mask =>
                mask.Length != BoardVision.GlyphTemplateSize * BoardVision.GlyphTemplateSize ||
                !mask.Any(pixel => pixel)))
            throw new InvalidOperationException(
                "The glyph-mask observer did not capture a non-empty 20x20 mask for every opening piece.");
        AssertVision(opening, true);
        var topRedOpeningMove = new ChessMove(33, 42);
        var topRedOpeningSide = MainWindow.GetOpeningSideToMove(bottomSideIsBlack: true);
        if (!XiangqiEngine.LegalMoves(opening, topRedOpeningSide).Contains(topRedOpeningMove))
            throw new InvalidOperationException("The near-opening orientation regression move is not legal.");
        var nearOpeningWithBlackAtBottom = ApplyMove(opening, topRedOpeningMove);
        BitmapSource? nearOpeningImage = null;
        AssertVision(nearOpeningWithBlackAtBottom, bottomIsBlack: true,
            width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "near-opening red move rechecks a stale opposite orientation",
            useGameSamples: true,
            bottomSideIsBlackOverride: false,
            allowOrientationInference: true,
            imageObserver: image => nearOpeningImage = image);
        if (nearOpeningImage is null)
            throw new InvalidOperationException("The near-opening recognition image was not captured.");
        var nearOpeningObservation = new BoardVision().Read(
            nearOpeningImage,
            out _,
            out _,
            out _,
            out var nearOpeningUncertainSquares,
            out var nearOpeningOccupancy,
            out var inferredBottomIsBlack,
            out var nearOpeningScores,
            out _,
            bottomSideIsBlackOverride: false,
            allowOrientationInference: true);
        if (!inferredBottomIsBlack)
            throw new InvalidOperationException(
                "The near-opening scan kept the stale red-at-bottom orientation.");
        var nearOpeningUncertain = nearOpeningUncertainSquares.ToHashSet();
        for (var square = 0; square < 90; square++)
            if ((nearOpeningObservation[square] != '\0') != nearOpeningOccupancy[square])
                nearOpeningUncertain.Add(square);
        if (!OpeningPositionDetector.TryResolveOpeningPosition(
                nearOpeningObservation,
                nearOpeningOccupancy,
                nearOpeningUncertain,
                nearOpeningScores,
                out var recoveredNearOpening,
                out var recoveredNearOpeningSide,
                initialSideToMove: topRedOpeningSide) ||
            !recoveredNearOpening.SequenceEqual(nearOpeningWithBlackAtBottom) ||
            recoveredNearOpeningSide != -topRedOpeningSide)
            throw new InvalidOperationException(
                "A one-ply red opening move at the top was not recovered with black at the bottom.");
        var partialOpening = (char[])opening.Clone();
        var missedOpeningSquares = new[] { 0, 1, 2, 6, 7, 8 };
        foreach (var square in missedOpeningSquares)
            partialOpening[square] = '\0';
        AssertVision(partialOpening, false, scenario: "opening with six missed discs",
            expectedUncertainSquares: missedOpeningSquares);
        AssertVision(opening, false, width: 730, height: 810,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "compact traditional opening");
        var warmPalettePosition = ParsePosition(
            "r..akaehr/........./.ch.e..c./p.p.p.p.p/........./......P../P.P.P...P/.C..C..../........./RHEAKAEHR");
        if (!XiangqiEngine.IsValidPosition(warmPalettePosition))
            throw new InvalidOperationException("The warm-palette regression position is not a valid game position.");
        AssertVision(warmPalettePosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "warm game-piece palette", warmGamePalette: true);
        AssertVision(warmPalettePosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "board-cropped reference samples on a non-opening position", useGameSamples: true);
        AssertVision(opening, true, boardBackground: Color.FromRgb(224, 179, 116),
            traditionalGlyphs: true, scenario: "annotated samples with black at bottom", useGameSamples: true);
        var partialSampleOpening = (char[])opening.Clone();
        foreach (var square in new[] { 0, 2, 8, 54, 58, 62 })
            partialSampleOpening[square] = '\0';
        AssertVision(partialSampleOpening, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "annotated opening samples with six missed discs",
            useGameSamples: true,
            expectedUncertainSquares: new[] { 0, 2, 8, 54, 58, 62 },
            exactSquares: Enumerable.Range(0, 90).Where(square => partialSampleOpening[square] != '\0').ToArray());
        var noisyPartialOpening = (char[])opening.Clone();
        noisyPartialOpening[0] = '\0';
        AssertVision(noisyPartialOpening, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "opening position prior correcting a noisy advisor sample",
            useGameSamples: true, noisyBlackAdvisorSquare: 3,
            exactSquares: Enumerable.Range(0, 90).Where(square => noisyPartialOpening[square] != '\0').ToArray());
        var confusableBlackPieces = MinimalPosition();
        confusableBlackPieces[0] = 'r';
        confusableBlackPieces[4] = 'h';
        confusableBlackPieces[27] = 'p';
        confusableBlackPieces[49] = 'P';
        AssertVision(confusableBlackPieces, false, width: 620, height: 690,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "black rook, pawn, horse, and king at reduced resolution", useGameSamples: true,
            exactSquares: new[] { 0, 3, 4, 27 });
        var confusableRedPieces = MinimalPosition();
        confusableRedPieces[3] = '\0';
        confusableRedPieces[4] = 'k';
        confusableRedPieces[49] = 'P';
        confusableRedPieces[82] = 'H';
        confusableRedPieces[70] = 'C';
        AssertVision(confusableRedPieces, false, width: 620, height: 690,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "red pawn, horse, cannon, and king at reduced resolution",
            useGameSamples: true, exactSquares: new[] { 49, 70, 86 },
            expectedUncertainSquares: new[] { 82 });
        var redConfusablePieces = MinimalPosition();
        redConfusablePieces[86] = '\0';
        redConfusablePieces[85] = 'K';
        redConfusablePieces[84] = 'A';
        redConfusablePieces[83] = 'E';
        redConfusablePieces[58] = 'H';
        redConfusablePieces[54] = 'P';
        redConfusablePieces[27] = 'R';
        redConfusablePieces[35] = 'C';
        AssertVision(redConfusablePieces, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "red rook, cannon, elephant, king, horse, and pawn distinctions",
            exactSquares: new[] { 27, 35, 54, 58, 83, 84, 85 });
        AssertVision(redConfusablePieces, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "an outlier learned sample cannot override the red rook",
            trustedBaseline: redConfusablePieces,
            exactSquares: new[] { 27 },
            learnedSamples: new Dictionary<char, BitmapSource[]>
            {
                ['P'] = [LoadBoardPieceCrop('R', true)]
            });
        var horseOnPawnStartSquare = MinimalPosition();
        horseOnPawnStartSquare[58] = 'H';
        horseOnPawnStartSquare[54] = 'P';
        horseOnPawnStartSquare[62] = 'P';
        AssertVision(horseOnPawnStartSquare, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "trusted incremental recognition preserves unchanged piece identity",
            useGameSamples: true,
            exactSquares: new[] { 3, 54, 62, 86 }, trustedBaseline: horseOnPawnStartSquare,
            expectedTrustedSquares: new[] { 58 });
        var horseCaptureStart = MinimalPosition();
        horseCaptureStart[40] = 'h';
        horseCaptureStart[57] = 'P';
        var horseCaptureEnd = (char[])horseCaptureStart.Clone();
        horseCaptureEnd[57] = 'h';
        horseCaptureEnd[40] = '\0';
        AssertVision(horseCaptureEnd, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "incremental black-horse capture of a red pawn",
            useGameSamples: true, exactSquares: new[] { 3, 57, 86 },
            trustedBaseline: horseCaptureStart, expectedFirstSide: -1);
        var blackCannonCaptureStart = MinimalPosition();
        blackCannonCaptureStart[40] = 'c';
        blackCannonCaptureStart[49] = 'P';
        blackCannonCaptureStart[58] = 'P';
        var blackCannonCaptureEnd = (char[])blackCannonCaptureStart.Clone();
        blackCannonCaptureEnd[58] = 'c';
        blackCannonCaptureEnd[40] = '\0';
        AssertVision(blackCannonCaptureEnd, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "incremental black-cannon capture of a red pawn",
            useGameSamples: true, exactSquares: new[] { 40, 58, 86 },
            trustedBaseline: blackCannonCaptureStart, expectedFirstSide: -1);
        var redCannonCaptureStart = MinimalPosition();
        redCannonCaptureStart[49] = 'C';
        redCannonCaptureStart[40] = 'p';
        redCannonCaptureStart[31] = 'p';
        var redCannonCaptureEnd = (char[])redCannonCaptureStart.Clone();
        redCannonCaptureEnd[31] = 'C';
        redCannonCaptureEnd[49] = '\0';
        AssertVision(redCannonCaptureEnd, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "incremental red-cannon capture of a black pawn",
            useGameSamples: true, exactSquares: new[] { 3, 31, 49 },
            trustedBaseline: redCannonCaptureStart, expectedFirstSide: 1);
        var pawnAtHomeSquare = MinimalPosition();
        pawnAtHomeSquare[86] = 'H';
        pawnAtHomeSquare[85] = 'K';
        pawnAtHomeSquare[54] = 'P';
        pawnAtHomeSquare[39] = 'R';
        pawnAtHomeSquare[40] = 'P';
        pawnAtHomeSquare[13] = 'c';
        AssertVision(pawnAtHomeSquare, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "pawn on its original square beside a palace horse", useGameSamples: true);
        var photographedPosition = ParsePosition(
            "r.eakae.r/........./hc....h../p.p.p.p.p/........./P.c....../....P.P.P/..C.C..../........./RHEAKAEHR");
        AssertVision(photographedPosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "traditional midgame");
        AssertVision(photographedPosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "midgame piece samples", useGameSamples: true,
            exactSquares: new[] { 45, 58, 60, 62, 65, 67, 82, 85, 88 });
        var coldStartMidgame = MinimalPosition();
        coldStartMidgame[0] = 'r';
        coldStartMidgame[40] = 'R';
        coldStartMidgame[58] = 'H';
        coldStartMidgame[67] = 'H';
        coldStartMidgame[54] = 'P';
        coldStartMidgame[27] = 'r';
        coldStartMidgame[31] = 'c';
        coldStartMidgame[38] = 'e';
        var coldStartSquares = Enumerable.Range(0, coldStartMidgame.Length)
            .Where(square => coldStartMidgame[square] != '\0')
            .ToArray();
        var coldStartValidationError =
            XiangqiEngine.GetPositionValidationError(coldStartMidgame);
        if (coldStartValidationError is not null)
            throw new InvalidOperationException(
                $"The cold-start midgame regression position is invalid: {coldStartValidationError}");
        AssertVision(coldStartMidgame, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "cold-start midgame with captured material",
            useGameSamples: true, exactSquares: coldStartSquares,
            expectedUncertainSquares: new[] { 54, 58 });
        var movedRookHorsePosition = (char[])opening.Clone();
        var movedRookHorseMoves = new (int Side, ChessMove Move)[]
        {
            (-1, new ChessMove(7, 24)),
            (1, new ChessMove(88, 69)),
            (-1, new ChessMove(8, 7)),
            (1, new ChessMove(89, 88))
        };
        foreach (var (side, move) in movedRookHorseMoves)
        {
            if (!XiangqiEngine.LegalMoves(movedRookHorsePosition, side).Contains(move))
                throw new InvalidOperationException($"The rook-horse regression contains an illegal move: {move}.");
            movedRookHorsePosition = ApplyMove(movedRookHorsePosition, move);
        }
        AssertVision(movedRookHorsePosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "rook-horse moves from opening squares remain identifiable",
            useGameSamples: true,
            exactSquares: new[] { 7, 24, 69, 88 });
        var manyMovesPosition = (char[])opening.Clone();
        var plies = new (int Side, ChessMove Move)[]
        {
            (1, new ChessMove(82, 65)), (-1, new ChessMove(1, 20)),
            (1, new ChessMove(54, 45)), (-1, new ChessMove(27, 36)),
            (1, new ChessMove(81, 72)), (-1, new ChessMove(0, 9)),
            (1, new ChessMove(64, 55)), (-1, new ChessMove(19, 28)),
            (1, new ChessMove(83, 67)), (-1, new ChessMove(2, 22)),
            (1, new ChessMove(84, 76)), (-1, new ChessMove(3, 13))
        };
        foreach (var (side, ply) in plies)
        {
            if (!XiangqiEngine.LegalMoves(manyMovesPosition, side).Contains(ply))
                throw new InvalidOperationException($"The recognition regression contains an illegal move: {ply}.");
            var previousPosition = (char[])manyMovesPosition.Clone();
            manyMovesPosition[ply.To] = manyMovesPosition[ply.From];
            manyMovesPosition[ply.From] = '\0';
            if (!XiangqiEngine.TryTrackPositionFromOccupancy(
                    previousPosition, manyMovesPosition.Select(piece => piece != '\0').ToArray(),
                    out var trackedPosition, out var trackedSide, out var trackedMove) ||
                trackedPosition[ply.From] != '\0' ||
                trackedSide != side || trackedMove != ply ||
                !trackedPosition.SequenceEqual(manyMovesPosition))
                throw new InvalidOperationException($"The tracker drifted after legal move {ply}.");
        }
        AssertVision(manyMovesPosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "midgame after multiple moves", useGameSamples: true);
        var afterSixPlies = (char[])opening.Clone();
        foreach (var (_, ply) in plies.Take(6))
        {
            afterSixPlies[ply.To] = afterSixPlies[ply.From];
            afterSixPlies[ply.From] = '\0';
        }
        AssertVision(manyMovesPosition, false, width: 751, height: 819,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "midgame recovered from confirmed identity after six plies",
            useGameSamples: true, trustedBaseline: afterSixPlies, expectedFirstSide: 1);
        var hintedRookPosition = (char[])opening.Clone();
        hintedRookPosition[81] = '\0';
        hintedRookPosition[39] = 'R';
        AssertVision(hintedRookPosition, false, boardBackground: Color.FromRgb(224, 179, 116),
            traditionalGlyphs: true, scenario: "hint arrow crossing a rook glyph",
            useGameSamples: true, hintOverlayAt: 39, expectedUncertainSquare: 39);
        var rookCaptureBaseline = new char[90];
        rookCaptureBaseline[4] = 'k';
        rookCaptureBaseline[40] = 'P';
        rookCaptureBaseline[62] = 'r';
        rookCaptureBaseline[71] = 'R';
        rookCaptureBaseline[85] = 'K';
        var blackRookAfterCapture = (char[])rookCaptureBaseline.Clone();
        blackRookAfterCapture[71] = 'r';
        blackRookAfterCapture[62] = '\0';
        if (!XiangqiEngine.IsValidPosition(rookCaptureBaseline) ||
            !XiangqiEngine.LegalMoves(rookCaptureBaseline, -1)
                .Contains(new ChessMove(62, 71)))
            throw new InvalidOperationException("The rook-capture regression position is invalid.");
        var partialRookCapture = (char[])blackRookAfterCapture.Clone();
        partialRookCapture[71] = '\0';
        var rookCaptureOccupancy = blackRookAfterCapture
            .Select(piece => piece != '\0')
            .ToArray();
        if (!XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                rookCaptureBaseline, partialRookCapture, rookCaptureOccupancy,
                new HashSet<int> { 71 }, out var inferredBlackRook,
                out var inferredRookSide, out var inferredRookMove, -1) ||
            inferredRookSide != -1 || inferredRookMove != new ChessMove(62, 71) ||
            !inferredBlackRook.SequenceEqual(blackRookAfterCapture) ||
            XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                rookCaptureBaseline, partialRookCapture, rookCaptureOccupancy,
                new HashSet<int> { 71 }, out _, out _, out _, 1))
            throw new InvalidOperationException(
                "Partial recognition did not preserve the black rook's side from its trusted legal move.");
        var inconsistentRookCaptureOccupancy = (bool[])rookCaptureOccupancy.Clone();
        inconsistentRookCaptureOccupancy[55] = true;
        if (XiangqiEngine.TryInferLegalMoveFromPartialPosition(
                rookCaptureBaseline, partialRookCapture, inconsistentRookCaptureOccupancy,
                new HashSet<int> { 71 }, out _, out _, out _, -1))
            throw new InvalidOperationException(
                "Partial rook inference accepted a legal move when another square's occupancy disagreed.");
        AssertVision(blackRookAfterCapture, false,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "black rook identity survives a hinted capture",
            useGameSamples: true, hintOverlayAt: 71, expectedUncertainSquare: 71,
            trustedBaseline: rookCaptureBaseline, expectedFirstSide: -1);
        var progressed = (char[])opening.Clone();
        progressed[22] = progressed[2];
        progressed[2] = '\0';
        progressed[51] = progressed[60];
        progressed[60] = '\0';
        AssertVision(progressed, false,
            boardBackground: Color.FromRgb(210, 155, 104), traditionalGlyphs: true);
        var emptyStartingIntersection = (char[])opening.Clone();
        emptyStartingIntersection[1] = '\0';
        emptyStartingIntersection[18] = 'h';
        AssertVision(emptyStartingIntersection, false, width: 700, height: 770, cursorMarkerAt: 1,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "empty square with a cursor ring between adjacent pieces");
        var emptyHighlightedSquare = (char[])opening.Clone();
        emptyHighlightedSquare[6] = '\0';
        AssertVision(emptyHighlightedSquare, false, cursorMarkerAt: 6,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "white move marker on an empty square");
        var reversedOpeningMove = (char[])opening.Clone();
        reversedOpeningMove[22] = reversedOpeningMove[19];
        reversedOpeningMove[19] = '\0';
        AssertVision(reversedOpeningMove, true, width: 700, height: 770,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "first opening move after the board changes orientation",
            cursorMarkerAt: 19, bottomSideIsBlackOverride: false,
            allowOrientationInference: true,
            imageObserver: image =>
            {
                _ = new BoardVision().Read(
                    image, out _, out _, out _, out _, out _, out var staleBottomIsBlack,
                    out _, out var staleOrientationIsReliable,
                    bottomSideIsBlackOverride: false);
                var refreshedBoard = new BoardVision().Read(
                    image, out _, out _, out _, out _, out _, out var refreshedBottomIsBlack,
                    out _, out var refreshedOrientationIsReliable,
                    allowOrientationInference: true);
                if (staleBottomIsBlack ||
                    staleOrientationIsReliable ||
                    !refreshedBottomIsBlack ||
                    !refreshedOrientationIsReliable ||
                    !refreshedBoard.SequenceEqual(reversedOpeningMove))
                    throw new InvalidOperationException(
                        "Fresh opening-line recognition did not resolve a stale orientation conflict after a first move.");
            });
        AssertAnisotropicGridGeometry();
        var ending = new char[90];
        ending[4] = 'k';
        ending[85] = 'K';
        ending[31] = 'R';
        ending[58] = 'p';
        AssertVision(ending, false);
        AssertVision(ending, true);
        AssertVision(ending, false, width: 700, height: 770,
            boardBackground: Color.FromRgb(45, 64, 78), traditionalGlyphs: true,
            scenario: "small board on a dark skin");
        var kingAndCannon = new char[90];
        kingAndCannon[4] = 'k';
        kingAndCannon[13] = 'c';
        kingAndCannon[85] = 'K';
        AssertVision(kingAndCannon, false, width: 700, height: 770,
            boardBackground: Color.FromRgb(224, 179, 116), traditionalGlyphs: true,
            scenario: "king and cannon in the same palace");
    }

    private static void AssertVision(
        char[] expected,
        bool bottomIsBlack,
        int width = 900,
        int height = 1000,
        Color? boardBackground = null,
        bool traditionalGlyphs = false,
        string scenario = "synthetic",
        int? cursorMarkerAt = null,
        bool useGameSamples = false,
        bool warmGamePalette = false,
        int? hintOverlayAt = null,
        int? expectedUncertainSquare = null,
        int? noisyBlackAdvisorSquare = null,
        int[]? exactSquares = null,
        char[]? trustedBaseline = null,
        int expectedFirstSide = 0,
        IReadOnlyDictionary<char, BitmapSource[]>? learnedSamples = null,
        int[]? expectedUncertainSquares = null,
        int[]? expectedTrustedSquares = null,
        Action<int, bool[]>? glyphMaskObserver = null,
        Action<int, string>? uncertaintyReasonObserver = null,
        Action<char[]>? recognizedBoardObserver = null,
        bool? bottomSideIsBlackOverride = null,
        bool allowOrientationInference = false,
        Action<BitmapSource>? imageObserver = null)
    {
        using var timing = LogVisionTimings ? new VisionTestTiming(scenario) : null;
        var visible = expected;
        BitmapSource SampleFor(char piece)
        {
            var isRed = char.IsUpper(piece) != bottomIsBlack;
            return LoadBoardPieceCrop(piece, isRed);
        }
        var gamePieceSamples = useGameSamples
            ? new Dictionary<char, BitmapSource>
            {
                ['K'] = SampleFor('K'),
                ['A'] = SampleFor('A'),
                ['E'] = SampleFor('E'),
                ['a'] = SampleFor('a'),
                ['k'] = SampleFor('k'),
                ['H'] = SampleFor('H'),
                ['h'] = SampleFor('h'),
                ['R'] = SampleFor('R'),
                ['r'] = SampleFor('r'),
                ['C'] = SampleFor('C'),
                ['c'] = SampleFor('c'),
                ['P'] = SampleFor('P'),
                ['p'] = SampleFor('p'),
                ['e'] = SampleFor('e')
            }
            : null;
        var visual = new DrawingVisual();
        const double margin = 0.55;
        var pitchX = (width - 1.0) / (8 + 2 * margin);
        var pitchY = (height - 1.0) / (9 + 2 * margin);
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(boardBackground ?? Color.FromRgb(231, 210, 170)), null,
                new Rect(0, 0, width, height));
            var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(70, 50, 30)), 2);
            for (var col = 0; col < 9; col++)
                context.DrawLine(gridPen, new Point(margin * pitchX + col * pitchX, margin * pitchY),
                    new Point(margin * pitchX + col * pitchX, height - 1 - margin * pitchY));
            for (var row = 0; row < 10; row++)
                context.DrawLine(gridPen, new Point(margin * pitchX, margin * pitchY + row * pitchY),
                    new Point(width - 1 - margin * pitchX, margin * pitchY + row * pitchY));

            for (var i = 0; i < visible.Length; i++)
            {
                var piece = visible[i];
                if (piece == '\0') continue;
                var row = i / 9;
                var col = i % 9;
                var center = new Point(margin * pitchX + col * pitchX, margin * pitchY + row * pitchY);
                if (gamePieceSamples is not null && gamePieceSamples.TryGetValue(piece, out var sample))
                {
                    if (noisyBlackAdvisorSquare == i)
                        sample = LoadBoardPieceCrop('H', false);
                    context.DrawImage(sample, new Rect(center.X - 35, center.Y - 36, 70, 72));
                    continue;
                }
                Brush pieceFill = warmGamePalette
                    ? new RadialGradientBrush(Color.FromRgb(255, 211, 148), Color.FromRgb(228, 147, 82))
                    : new SolidColorBrush(Color.FromRgb(244, 228, 190));
                var pieceBorder = warmGamePalette
                    ? Color.FromRgb(139, 92, 53)
                    : Color.FromRgb(95, 62, 33);
                context.DrawEllipse(pieceFill,
                    new Pen(new SolidColorBrush(pieceBorder), 2), center, 35, 35);
                var isRed = char.IsUpper(piece) != bottomIsBlack;
                var labels = isRed
                    ? traditionalGlyphs ? "帥仕相馬車炮兵" : "帅仕相马车炮兵"
                    : traditionalGlyphs ? "將士象馬車炮卒" : "将士象马车炮卒";
                var types = "KAEHRCP";
                var label = labels[types.IndexOf(char.ToUpperInvariant(piece))].ToString();
                var text = new FormattedText(
                    label, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Microsoft YaHei"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    36,
                    warmGamePalette
                        ? new SolidColorBrush(isRed ? Color.FromRgb(151, 60, 39) : Color.FromRgb(57, 57, 56))
                        : isRed ? Brushes.DarkRed : Brushes.Black,
                    1.0);
                context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
            }
            if (hintOverlayAt is int hintSquare)
            {
                var center = new Point(
                    margin * pitchX + hintSquare % 9 * pitchX,
                    margin * pitchY + hintSquare / 9 * pitchY);
                var destination = new Point(center.X, center.Y - pitchY);
                context.DrawLine(new Pen(Brushes.LimeGreen, 8), center, destination);
                context.DrawEllipse(Brushes.LimeGreen, null, destination, 9, 9);
            }
            if (cursorMarkerAt is int markerSquare)
            {
                var center = new Point(
                    margin * pitchX + markerSquare % 9 * pitchX,
                    margin * pitchY + markerSquare / 9 * pitchY);
                context.DrawEllipse(null,
                    new Pen(new SolidColorBrush(Color.FromRgb(155, 155, 155)), 3),
                    center, pitchX * 0.28, pitchY * 0.28);
                context.DrawEllipse(null,
                    new Pen(Brushes.White, 3), center, pitchX * 0.22, pitchY * 0.22);
                context.DrawEllipse(Brushes.White, null,
                    center, pitchX * 0.055, pitchY * 0.055);
            }
        }

        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        imageObserver?.Invoke(image);
        if (BoardVision.FindBoardArea(image) is not Rect foundArea ||
            Math.Abs(foundArea.Width - width) > width * 0.08 ||
            Math.Abs(foundArea.Height - height) > height * 0.08)
            throw new InvalidOperationException($"Automatic board bounds were not detected correctly: {foundArea}.");
        var expectedGridLeft = margin * pitchX;
        var expectedGridTop = margin * pitchY;
        var expectedGridWidth = (width - 1.0) - 2 * expectedGridLeft;
        var expectedGridHeight = (height - 1.0) - 2 * expectedGridTop;
        void ObserveUncertainty(int square, string reason)
        {
            uncertaintyReasonObserver?.Invoke(square, reason);
        }
        var detectedBoard = new BoardVision(learnedSamples).Read(
            image, out _, out var grid, out var uncertainPieces, out var uncertainSquares,
            out var detectedOccupancy, out var detectedBottomSideIsBlack,
            out _, out _, glyphMaskObserver: glyphMaskObserver,
            bottomSideIsBlackOverride: bottomSideIsBlackOverride,
            allowOrientationInference: allowOrientationInference,
            uncertaintyReasonObserver: ObserveUncertainty);
        recognizedBoardObserver?.Invoke((char[])detectedBoard.Clone());
        if (detectedBottomSideIsBlack != bottomIsBlack)
            throw new InvalidOperationException(
                $"The bottom side color was not detected for {scenario}: expected {bottomIsBlack}, found {detectedBottomSideIsBlack}.");
        if (expectedUncertainSquares is not null)
        {
            var missingUncertainSquares = expectedUncertainSquares
                .Where(square => !uncertainSquares.Contains(square))
                .ToArray();
            if (missingUncertainSquares.Length > 0)
                throw new InvalidOperationException(
                    $"Confusable pieces were not flagged for {scenario}: {string.Join(",", missingUncertainSquares)}.");
        }
        if (trustedBaseline is not null)
        {
            var incrementallyDetectedBoard = new BoardVision(learnedSamples).Read(
                image, out _, out _, out _, out var incrementalUncertainSquares,
                out var incrementalOccupancy, out var incrementalBottomSideIsBlack,
                out var incrementalScores, out _, trustedBaseline, bottomSideIsBlackOverride: bottomIsBlack);
            if (incrementalBottomSideIsBlack != bottomIsBlack ||
                !incrementalOccupancy.SequenceEqual(detectedOccupancy))
                throw new InvalidOperationException(
                    $"Incremental recognition changed occupancy in {scenario}.");
            if (expectedTrustedSquares is not null &&
                expectedTrustedSquares.Any(square =>
                    !incrementalScores.TryGetValue(square, out var scores) ||
                    scores.Count != 1 ||
                    !scores.ContainsKey(trustedBaseline[square])))
                throw new InvalidOperationException(
                    $"A trusted unchanged piece was reclassified from the current image in {scenario}.");
            else if (expectedUncertainSquare is int hintedSquare)
            {
                var uncertain = incrementalUncertainSquares.ToHashSet();
                for (var square = 0; square < incrementallyDetectedBoard.Length; square++)
                    if ((incrementallyDetectedBoard[square] != '\0') != incrementalOccupancy[square])
                        uncertain.Add(square);
                if (!XiangqiEngine.TryTrackPositionFromObservation(
                        trustedBaseline, incrementallyDetectedBoard, incrementalOccupancy,
                        out var recovered, out _, out _, uncertain, expectedFirstSide, true,
                        incrementalScores) ||
                    !recovered.SequenceEqual(expected))
                    throw new InvalidOperationException(
                        $"Trusted history did not recover the hinted rook identity in {scenario}.");
            }
            else
            {
                if (!XiangqiEngine.TryTrackPositionFromObservation(
                        trustedBaseline, incrementallyDetectedBoard, incrementalOccupancy,
                        out var incrementallyRecovered, out _, out _, null, expectedFirstSide, true) ||
                    !incrementallyRecovered.SequenceEqual(expected))
                    throw new InvalidOperationException(
                        $"Incremental recognition did not recover the position from changed squares in {scenario}.");

                var uncertain = uncertainSquares.ToHashSet();
                for (var square = 0; square < detectedBoard.Length; square++)
                    if ((detectedBoard[square] != '\0') != detectedOccupancy[square])
                        uncertain.Add(square);
                if (!XiangqiEngine.TryTrackPositionFromObservation(
                        trustedBaseline, detectedBoard, detectedOccupancy,
                        out var recovered, out _, out _, uncertain, expectedFirstSide, true) ||
                    !recovered.SequenceEqual(expected))
                    throw new InvalidOperationException(
                        $"The confirmed piece identities did not resolve live recognition uncertainty in {scenario}.");
            }
        }
        if (Enumerable.Range(0, 90).Any(square =>
                detectedOccupancy[square] != (expected[square] != '\0')))
        {
            var occupancyMismatches = Enumerable.Range(0, 90)
                .Where(square => detectedOccupancy[square] != (expected[square] != '\0'))
                .Select(square => $"{square}={expected[square]}/{detectedBoard[square]}");
            throw new InvalidOperationException(
                $"Square occupancy was incorrect for {scenario}: {string.Join(",", occupancyMismatches)}.");
        }
        if (expectedUncertainSquare is int ambiguousSquare)
        {
            if (!uncertainSquares.Contains(ambiguousSquare))
                throw new InvalidOperationException(
                    $"A hint-obscured piece was guessed confidently instead of flagged for {scenario}.");
            AssertGrid(grid, expectedGridLeft, expectedGridTop, expectedGridWidth, expectedGridHeight, "tight crop");
            return;
        }
        AssertNoConfidentMismatches(detectedBoard, expected, uncertainSquares, scenario);
        AssertExactSquares(detectedBoard, expected, exactSquares, uncertainSquares, scenario);
        if (cursorMarkerAt is int cursorSquare && detectedBoard[cursorSquare] != '\0')
            throw new InvalidOperationException($"A UI cursor marker was mistaken for a piece on square {cursorSquare}.");
        AssertGrid(grid, expectedGridLeft, expectedGridTop, expectedGridWidth, expectedGridHeight, "tight crop");

        const int cropOffsetX = 67;
        const int cropOffsetY = 43;
        var paddedVisual = new DrawingVisual();
        using (var context = paddedVisual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 38, 51)), null,
                new Rect(0, 0, width + cropOffsetX * 2, height + cropOffsetY * 2));
            context.DrawImage(image, new Rect(cropOffsetX, cropOffsetY, width, height));
        }
        var paddedImage = new RenderTargetBitmap(
            width + cropOffsetX * 2, height + cropOffsetY * 2, 96, 96, PixelFormats.Pbgra32);
        paddedImage.Render(paddedVisual);
        var paddedBoard = new BoardVision(learnedSamples).Read(
            paddedImage, out _, out var paddedGrid, out _, out var paddedUncertainSquares,
            out _, out var paddedBottomSideIsBlack);
        if (paddedBottomSideIsBlack != bottomIsBlack)
            throw new InvalidOperationException($"The bottom side color changed in an offset capture ({scenario}).");
        AssertNoConfidentMismatches(paddedBoard, expected, paddedUncertainSquares, $"offset {scenario}");
        AssertExactSquares(paddedBoard, expected, exactSquares, paddedUncertainSquares, $"offset {scenario}");
        AssertGrid(paddedGrid, expectedGridLeft + cropOffsetX, expectedGridTop + cropOffsetY,
            expectedGridWidth, expectedGridHeight, "offset crop");
        var matchesPaddedCapture = traditionalGlyphs
            ? HasSameOccupancy(paddedBoard, expected)
            : paddedBoard.SequenceEqual(expected);
        if (!matchesPaddedCapture)
        {
            var mismatches = Enumerable.Range(0, 90).Where(i => paddedBoard[i] != expected[i]);
            throw new InvalidOperationException(
                $"The board position changed in an offset capture ({paddedBoard.Count(piece => piece != '\0')}/{expected.Count(piece => piece != '\0')}, grid {paddedGrid}): {string.Join(",", mismatches.Select(i => $"{i}={expected[i]}/{paddedBoard[i]}"))}.");
        }

        var windowVisual = new DrawingVisual();
        using (var context = windowVisual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 38, 51)), null, new Rect(0, 0, 1280, 1100));
            context.DrawImage(image, new Rect(180, 50, width, height));
        }
        var windowImage = new RenderTargetBitmap(1280, 1100, 96, 96, PixelFormats.Pbgra32);
        windowImage.Render(windowVisual);
        if (BoardVision.FindBoardArea(windowImage) is not Rect windowArea ||
            Math.Abs(windowArea.Left - 180) > 25 ||
            Math.Abs(windowArea.Top - 50) > 25 ||
            Math.Abs(windowArea.Width - width) > 35 ||
            Math.Abs(windowArea.Height - height) > 35)
            throw new InvalidOperationException($"Automatic localization failed within a game window: {windowArea}.");
        var recognized = new BoardVision().Read(
            image, out var count, out var recognizedGrid, out _, out var recognizedUncertainSquares,
            out _, out var recognizedBottomSideIsBlack);
        if (recognizedBottomSideIsBlack != bottomIsBlack)
            throw new InvalidOperationException($"The bottom side color was not detected for {scenario}.");
        AssertNoConfidentMismatches(recognized, expected, recognizedUncertainSquares, scenario);
        var expectedCount = expected.Count(piece => piece != '\0');
        if (count != expectedCount)
        {
            var mismatches = Enumerable.Range(0, 90).Where(i => recognized[i] != expected[i]);
            throw new InvalidOperationException($"Vision recognized {count}/{expectedCount} pieces. Grid: {recognizedGrid}; mismatches: {string.Join(",", mismatches.Select(i => $"{i}={expected[i]}/{recognized[i]}"))}");
        }
    }

    private sealed class VisionTestTiming(string scenario) : IDisposable
    {
        private readonly Stopwatch stopwatch = Stopwatch.StartNew();

        public void Dispose()
        {
            stopwatch.Stop();
            Console.WriteLine($"Vision scenario '{scenario}': {stopwatch.Elapsed.TotalMilliseconds:F0} ms");
            Console.Out.Flush();
        }
    }

    private static void AssertNoConfidentMismatches(
        char[] detected,
        char[] expected,
        int[] uncertainSquares,
        string scenario)
    {
        var uncertain = uncertainSquares.ToHashSet();
        var mismatches = Enumerable.Range(0, expected.Length)
            .Where(square => detected[square] != expected[square] && !uncertain.Contains(square))
            .ToArray();
        if (mismatches.Length > 0)
            throw new InvalidOperationException(
                $"Confident pieces changed in {scenario}: {string.Join(",", mismatches.Select(i => $"{i}={expected[i]}/{detected[i]}"))}.");
    }

    private static void AssertExactSquares(
        char[] detected,
        char[] expected,
        IReadOnlyCollection<int>? squares,
        IReadOnlyCollection<int> uncertainSquares,
        string scenario)
    {
        if (squares is null) return;
        var mismatches = squares
            .Where(square => !uncertainSquares.Contains(square) &&
                             detected[square] != expected[square])
            .ToArray();
        if (mismatches.Length > 0)
            throw new InvalidOperationException(
                $"Piece identities were not recognized in {scenario}: mismatches {string.Join(",", mismatches.Select(i => $"{i}={expected[i]}/{detected[i]}"))}.");
    }

    private static BitmapSource LoadBoardPieceCrop(char piece, bool isRed)
    {
        var key = (char.ToUpperInvariant(piece), isRed);
        if (PieceSampleCache.TryGetValue(key, out var cached))
            return cached;

        var pieceType = char.ToUpperInvariant(piece) switch
        {
            'K' => "king",
            'A' => "advisor",
            'E' => "elephant",
            'H' => "horse",
            'R' => "rook",
            'C' => "cannon",
            'P' => "pawn",
            _ => throw new ArgumentException($"Unknown piece type: {piece}", nameof(piece))
        };
        var boardFile = isRed ? "basic2.png" : "basic1.png";
        var boardPath = Path.Combine(AppContext.BaseDirectory, "mp", boardFile);
        BitmapFrame boardImage;
        using (var stream = File.OpenRead(boardPath))
            boardImage = BitmapFrame.Create(
                stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        boardImage.Freeze();

        var grid = BoardVision.FindBoardArea(boardImage)
            ?? throw new InvalidOperationException($"Could not find the grid in {boardFile}.");
        var row = pieceType switch
        {
            "cannon" => 2,
            "pawn" => 3,
            _ => 0
        };
        var column = pieceType switch
        {
            "advisor" => 3,
            "elephant" => 2,
            "horse" => 1,
            "rook" => 0,
            "king" => 4,
            "cannon" => 1,
            _ => 0
        };
        var pitch = Math.Min(grid.Width / 8, grid.Height / 9);
        var cropSize = (int)Math.Round(pitch * 0.88);
        var gridLeft = grid.Left + grid.Width * 0.065;
        var gridTop = grid.Top + grid.Height * 0.054;
        var gridWidth = grid.Width * 0.87;
        var gridHeight = grid.Height * 0.892;
        var centerX = (int)Math.Round(gridLeft + column * gridWidth / 8);
        var centerY = (int)Math.Round(gridTop + row * gridHeight / 9);
        var cropRect = new Int32Rect(
            centerX - cropSize / 2, centerY - cropSize / 2, cropSize, cropSize);
        if (cropRect.X < 0 || cropRect.Y < 0 ||
            cropRect.X + cropRect.Width > boardImage.PixelWidth ||
            cropRect.Y + cropRect.Height > boardImage.PixelHeight)
            throw new InvalidOperationException(
                $"Sample crop {cropRect} is outside {boardFile} ({boardImage.PixelWidth}x{boardImage.PixelHeight}); grid={grid}.");
        var crop = new CroppedBitmap(
            boardImage,
            cropRect);
        crop.Freeze();
        PieceSampleCache[key] = crop;
        return crop;
    }

    private static void AssertGrid(Rect? grid, double left, double top, double width, double height, string scenario)
    {
        if (grid is not Rect found ||
            Math.Abs(found.Left - left) > 4 ||
            Math.Abs(found.Top - top) > 4 ||
            Math.Abs(found.Width - width) > 4 ||
            Math.Abs(found.Height - height) > 4)
            throw new InvalidOperationException(
                $"Grid geometry was imprecise for {scenario}: expected ({left:F1}, {top:F1}, {width:F1}, {height:F1}), found {grid}.");
    }

    private static bool HasSameOccupancy(char[] actual, char[] expected) =>
        actual.Length == expected.Length &&
        Enumerable.Range(0, actual.Length).All(i => (actual[i] == '\0') == (expected[i] == '\0'));

    private static void AssertAnisotropicGridGeometry()
    {
        AssertGeometry(1920, 1080, 600, 290, 700, 500, "landscape");
        AssertGeometry(900, 1800, 270, 200, 360, 1400, "portrait");

        static void AssertGeometry(
            int windowWidth,
            int windowHeight,
            int boardLeft,
            int boardTop,
            int boardWidth,
            int boardHeight,
            string orientation)
        {
            const double margin = 0.55;
            var pitchX = (boardWidth - 1.0) / (8 + 2 * margin);
            var pitchY = (boardHeight - 1.0) / (9 + 2 * margin);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 38, 51)), null,
                    new Rect(0, 0, windowWidth, windowHeight));
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(231, 210, 170)), null,
                    new Rect(boardLeft, boardTop, boardWidth, boardHeight));
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(70, 50, 30)), 2);
                for (var col = 0; col < 9; col++)
                {
                    var x = boardLeft + margin * pitchX + col * pitchX;
                    context.DrawLine(pen, new Point(x, boardTop + margin * pitchY),
                        new Point(x, boardTop + boardHeight - 1 - margin * pitchY));
                }
                for (var row = 0; row < 10; row++)
                {
                    var y = boardTop + margin * pitchY + row * pitchY;
                    context.DrawLine(pen, new Point(boardLeft + margin * pitchX, y),
                        new Point(boardLeft + boardWidth - 1 - margin * pitchX, y));
                }
            }
            var image = new RenderTargetBitmap(
                windowWidth, windowHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            if (BoardVision.FindBoardArea(image) is not Rect area ||
                Math.Abs(area.Left - boardLeft) > 3 ||
                Math.Abs(area.Top - boardTop) > 3 ||
                Math.Abs(area.Width - boardWidth) > 3 ||
                Math.Abs(area.Height - boardHeight) > 3)
                throw new InvalidOperationException(
                    $"Automatic board bounds did not adapt to the {orientation} layout: {area}.");
            var boardImage = new CroppedBitmap(
                image,
                new Int32Rect(boardLeft, boardTop, boardWidth, boardHeight));
            _ = new BoardVision().Read(boardImage, out _, out var grid, out _, out _, out _, out _);
            AssertGrid(grid, margin * pitchX, margin * pitchY,
                boardWidth - 1 - 2 * margin * pitchX,
                boardHeight - 1 - 2 * margin * pitchY,
                $"{orientation} anisotropic grid");
        }
    }

    private sealed class FixedResponseHandler(byte[] payload) : HttpMessageHandler
    {
        internal int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payload),
                RequestMessage = request
            });
        }
    }

    private sealed class CountingRequestHandler : HttpMessageHandler
    {
            internal int RequestCount { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                RequestCount++;
                throw new InvalidOperationException("Startup unexpectedly made a network request.");
            }
    }

    private sealed class RecordingProgress<T> : IProgress<T>
    {
        internal List<T> Values { get; } = new();

        public void Report(T value) => Values.Add(value);
    }
}
