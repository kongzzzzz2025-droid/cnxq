namespace ChinaChessAssistant;

internal readonly record struct ChessMove(int From, int To);
internal readonly record struct XiangqiAnalysisResult(ChessMove? BestMove, int Score);
internal readonly record struct RecommendationSearchLimits(int TimeLimitMilliseconds, int MaximumDepth);
internal sealed record XiangqiPositionHistoryEntry(char[] Board, int SideToMove);

internal enum PositionTrackingFailureReason
{
    None,
    InvalidObservation,
    NoLegalPath,
    AmbiguousLegalPath,
    SearchLimitReached
}

internal sealed class XiangqiEngine
{
    internal const int PositionRecoverySearchNodeLimit = 20_000;
    private static readonly int[] PieceValue = { 0, 10000, 120, 120, 300, 600, 300, 70 };
    private static readonly char[] PieceKinds = { '\0', 'K', 'A', 'E', 'H', 'R', 'C', 'P' };
    private static readonly int[] PieceValueByCode = CreatePieceValueLookup();
    private const int MateScore = 1_000_000;
    private const double VisualEvidenceAmbiguityMargin = 0.06;
    private const int MaximumQuiescenceDepth = 10;
    private const int MaximumQuiescenceCheckExtension = 8;
    private static readonly ulong[,] Zobrist = CreateZobrist();
    private static readonly ulong SideHash = CreateSideHash();

    private enum Bound : byte { Exact, Lower, Upper }

    private readonly record struct TableEntry(int Depth, int Score, Bound Bound, ChessMove BestMove);

    private sealed class SearchContext
    {
        public readonly Dictionary<ulong, TableEntry> Table = new(8_192);
        public readonly ChessMove[,] KillerMoves = new ChessMove[128, 2];
        public readonly int[,,] HistoryScores = new int[2, 90, 90];
        private readonly Dictionary<ulong, int> PositionOccurrences = new();
        public readonly CancellationToken CancellationToken;
        public readonly long Deadline;
        public int Nodes;
        public bool Aborted;

        public SearchContext(
            long deadline,
            CancellationToken cancellationToken,
            IReadOnlyList<XiangqiPositionHistoryEntry>? positionHistory,
            char[] currentPosition, int currentSideToMove)
        {
            CancellationToken = cancellationToken;
            Deadline = deadline;
            if (positionHistory is not null)
            {
                foreach (var entry in positionHistory)
                {
                    if (entry.SideToMove is not (1 or -1) ||
                        !IsValidPosition(entry.Board))
                        throw new ArgumentException(
                            "Search history contains an invalid Xiangqi position.",
                            nameof(positionHistory));
                    AddHistoricalPosition(HashPosition(entry.Board, entry.SideToMove));
                }
            }

            var historyEndsAtCurrent = positionHistory is { Count: > 0 } &&
                positionHistory[^1].SideToMove == currentSideToMove &&
                positionHistory[^1].Board.AsSpan().SequenceEqual(currentPosition);
            var currentHash = HashPosition(currentPosition, currentSideToMove);
            if (!historyEndsAtCurrent)
                AddHistoricalPosition(currentHash);
        }

        private void AddHistoricalPosition(ulong hash)
        {
            PositionOccurrences.TryGetValue(hash, out var count);
            PositionOccurrences[hash] = count + 1;
        }

        public bool IsThirdOccurrence(ulong hash) =>
            PositionOccurrences.TryGetValue(hash, out var count) && count >= 3;

        public void PushPosition(ulong hash) => AddHistoricalPosition(hash);

        public void PopPosition(ulong hash)
        {
            var count = PositionOccurrences[hash];
            if (count == 1) PositionOccurrences.Remove(hash);
            else PositionOccurrences[hash] = count - 1;
        }

        public int KillerScore(int ply, ChessMove move)
        {
            if ((uint)ply >= KillerMoves.GetLength(0)) return 0;
            if (KillerMoves[ply, 0] == move) return 900_000;
            return KillerMoves[ply, 1] == move ? 800_000 : 0;
        }

        public int HistoryScore(int side, ChessMove move) =>
            HistoryScores[side == 1 ? 0 : 1, move.From, move.To];

        public void RecordQuietCutoff(int side, int ply, ChessMove move, int depth)
        {
            if ((uint)ply < KillerMoves.GetLength(0) && KillerMoves[ply, 0] != move)
            {
                KillerMoves[ply, 1] = KillerMoves[ply, 0];
                KillerMoves[ply, 0] = move;
            }

            var sideIndex = side == 1 ? 0 : 1;
            ref var score = ref HistoryScores[sideIndex, move.From, move.To];
            score = Math.Min(200_000, score + Math.Min(depth * depth * 16, 4_096));
        }

        public bool CheckStop(bool force = false)
        {
            Nodes++;
            if (!force && (Nodes & 255) != 0)
                return Aborted;
            if (CancellationToken.IsCancellationRequested || Environment.TickCount64 >= Deadline)
                Aborted = true;
            return Aborted;
        }
    }

    public static char[] StartingPosition()
    {
        var board = new char[90];
        const string back = "RHEAKAEHR";
        for (var c = 0; c < 9; c++)
        {
            board[c] = char.ToLowerInvariant(back[c]);
            board[81 + c] = back[c];
        }

        foreach (var c in new[] { 1, 7 })
        {
            board[2 * 9 + c] = 'c';
            board[7 * 9 + c] = 'C';
        }

        for (var c = 0; c < 9; c += 2)
        {
            board[3 * 9 + c] = 'p';
            board[6 * 9 + c] = 'P';
        }

        return board;
    }

    public static bool IsValidPosition(char[] position)
        => GetPositionValidationError(position) is null;

    internal static string? GetPositionTurnValidationError(char[] position, int sideToMove)
    {
        var positionError = GetPositionValidationError(position);
        if (positionError is not null)
            return positionError;
        if (sideToMove is not (1 or -1))
            return "行棋方未知。";

        var opposingKing = sideToMove == 1 ? 'k' : 'K';
        var kingSquare = Array.IndexOf(position, opposingKing);
        return IsAttacked(position, kingSquare, sideToMove)
            ? $"{(sideToMove == 1 ? "红方" : "黑方")}行棋时，其棋子已经攻击对方将帅；请核对棋盘识别和行棋方。"
            : null;
    }

    public static int? GetWinner(char[] position, int sideToMove)
    {
        if (sideToMove is not (1 or -1) || !IsValidPosition(position))
            return null;
        return LegalMoves(position, sideToMove).Count == 0 ? -sideToMove : null;
    }

    internal static int EvaluatePosition(char[] position, int sideToMove)
    {
        if (!IsValidPosition(position) || sideToMove is not (1 or -1))
            throw new ArgumentException("Evaluation requires a valid position and side to move.");
        return Evaluate(position, sideToMove);
    }

    public static string? GetPositionValidationError(char[] position)
        => GetPositionValidationErrorCore(position, null);

    internal static string? GetPositionValidationError(
        char[] position,
        out IReadOnlySet<int> invalidSquares)
    {
        var squares = new HashSet<int>();
        var error = GetPositionValidationErrorCore(position, squares);
        invalidSquares = squares;
        return error;
    }

    private static string? GetPositionValidationErrorCore(
        char[] position,
        HashSet<int>? invalidSquares)
    {
        if (position.Length != 90)
            return "棋盘必须包含 90 个交叉点。";

        var redKings = Enumerable.Range(0, position.Length)
            .Where(square => position[square] == 'K')
            .ToArray();
        if (redKings.Length != 1)
        {
            if (redKings.Length > 1)
                foreach (var square in redKings)
                    invalidSquares?.Add(square);
            return redKings.Length == 0 ? "缺少红帅。" : "红帅数量不为 1。";
        }

        var blackKings = Enumerable.Range(0, position.Length)
            .Where(square => position[square] == 'k')
            .ToArray();
        if (blackKings.Length != 1)
        {
            if (blackKings.Length > 1)
                foreach (var square in blackKings)
                    invalidSquares?.Add(square);
            return blackKings.Length == 0 ? "缺少黑将。" : "黑将数量不为 1。";
        }

        var upperKing = redKings[0];
        var lowerKing = blackKings[0];
        if (!XiangqiPieceRules.IsValidSquare('K', upperKing))
        {
            invalidSquares?.Add(upperKing);
            return $"红帅位于九宫外（第 {SquareCoordinate(upperKing)} 格）。";
        }
        if (!XiangqiPieceRules.IsValidSquare('k', lowerKing))
        {
            invalidSquares?.Add(lowerKing);
            return $"黑将位于九宫外（第 {SquareCoordinate(lowerKing)} 格）。";
        }

        if (upperKing % 9 == lowerKing % 9)
        {
            var kingsFace = true;
            for (var square = Math.Min(upperKing, lowerKing) + 9;
                 square < Math.Max(upperKing, lowerKing);
                 square += 9)
            {
                if (position[square] != '\0')
                {
                    kingsFace = false;
                    break;
                }
            }

            if (kingsFace)
            {
                invalidSquares?.Add(upperKing);
                invalidSquares?.Add(lowerKing);
                return "红帅与黑将同列且中间无棋子（将帅照面）。";
            }
        }

        var counts = new int[2, 8];
        string? firstError = null;
        string? RecordError(string message, int square = -1)
        {
            firstError ??= message;
            if (square >= 0)
                invalidSquares?.Add(square);
            return invalidSquares is null ? message : null;
        }

        for (var square = 0; square < position.Length; square++)
        {
            var piece = position[square];
            if (piece == '\0') continue;
            var type = PieceTypeIndex(piece);
            if (type <= 0 || type >= PieceKinds.Length)
            {
                var error = RecordError($"第 {SquareCoordinate(square)} 格的棋子编码无效。", square);
                if (error is not null) return error;
                continue;
            }

            var side = char.IsUpper(piece) ? 0 : 1;
            counts[side, type]++;
            if (counts[side, type] > (type == 7 ? 5 : type == 1 ? 1 : 2))
            {
                var error = RecordError(
                    $"{PieceSideName(side)}{PieceName(type)}数量超过规则上限（第 {SquareCoordinate(square)} 格）。",
                    square);
                if (error is not null) return error;
            }

            if (type == 1 && !XiangqiPieceRules.IsValidSquare(piece, square))
            {
                var error = RecordError(
                    $"{PieceSideName(side)}{PieceName(type)}位于九宫外（第 {SquareCoordinate(square)} 格）。",
                    square);
                if (error is not null) return error;
            }
            if (type == 2 && !XiangqiPieceRules.IsValidSquare(piece, square))
            {
                var error = RecordError(
                    $"{PieceSideName(side)}{PieceName(type)}无法沿斜线到达该九宫位置（第 {SquareCoordinate(square)} 格）。",
                    square);
                if (error is not null) return error;
            }
            if (type == 3 && !XiangqiPieceRules.IsValidSquare(piece, square))
            {
                var error = RecordError(
                    $"{PieceSideName(side)}{PieceName(type)}不在本方象眼可达的位置（第 {SquareCoordinate(square)} 格）。",
                    square);
                if (error is not null) return error;
            }
            if (type == 7 && !XiangqiPieceRules.IsValidSquare(piece, square))
            {
                var error = RecordError(
                    $"{PieceSideName(side)}{PieceName(type)}退回本方底线（第 {SquareCoordinate(square)} 格）。",
                    square);
                if (error is not null) return error;
            }
        }

        if (invalidSquares is not null)
        {
            for (var square = 0; square < position.Length; square++)
            {
                var piece = position[square];
                if (piece == '\0') continue;
                var type = PieceTypeIndex(piece);
                if (type <= 0 || type >= PieceKinds.Length) continue;
                var side = char.IsUpper(piece) ? 0 : 1;
                var maximum = type == 7 ? 5 : type == 1 ? 1 : 2;
                if (counts[side, type] > maximum)
                    invalidSquares.Add(square);
            }
        }

        return firstError;
    }

    private static string PieceSideName(int side) => side == 0 ? "红方" : "黑方";

    private static string PieceName(int type) => type switch
    {
        1 => "帅/将",
        2 => "仕/士",
        3 => "相/象",
        4 => "马",
        5 => "车",
        6 => "炮",
        7 => "兵/卒",
        _ => "棋子"
    };

    private static string SquareCoordinate(int square) =>
        $"{(char)('a' + square % 9)}{9 - square / 9}";

    public ChessMove? FindBestMove(
        char[] position,
        int side,
        CancellationToken cancellationToken = default,
        int timeLimitMilliseconds = 2200) =>
        AnalyzeBestMove(position, side, cancellationToken, timeLimitMilliseconds).BestMove;

    internal static RecommendationSearchLimits GetAdaptiveSearchLimits(
        char[] position,
        int side,
        int maximumThinkingTimeSeconds = EngineSettingsStore.DefaultThinkingTimeSeconds)
    {
        if (position.Length != 90 || side is not (1 or -1) || !IsValidPosition(position))
            throw new ArgumentException("Invalid Xiangqi position.");
        if (maximumThinkingTimeSeconds is <
                EngineSettingsStore.MinimumThinkingTimeSeconds or >
                EngineSettingsStore.MaximumThinkingTimeSeconds)
            throw new ArgumentOutOfRangeException(nameof(maximumThinkingTimeSeconds));

        var legalMoves = LegalMoves(position, side);
        var complexity = 0;
        if (IsInCheck(position, side))
            complexity += 2;
        if (legalMoves.Count <= 8)
            complexity++;

        var captures = 0;
        var checkingMoves = 0;
        foreach (var move in legalMoves)
        {
            if (position[move.To] != '\0')
                captures++;

            var moving = position[move.From];
            var captured = position[move.To];
            position[move.To] = moving;
            position[move.From] = '\0';
            try
            {
                if (IsInCheck(position, -side))
                    checkingMoves++;
            }
            finally
            {
                position[move.From] = moving;
                position[move.To] = captured;
            }
        }

        if (captures > 0)
            complexity++;
        if (captures >= 3)
            complexity++;
        if (checkingMoves > 0)
            complexity++;
        if (checkingMoves >= 3)
            complexity++;
        var pieceCount = position.Count(piece => piece != '\0');
        if ((pieceCount >= 24 && legalMoves.Count >= 30) || pieceCount <= 14)
            complexity++;

        return new RecommendationSearchLimits(
            Math.Min(maximumThinkingTimeSeconds * 1_000, 4_000 + complexity * 1_200),
            Math.Min(40, 24 + complexity * 3));
    }

    internal XiangqiAnalysisResult AnalyzeBestMove(
        char[] position,
        int side,
        CancellationToken cancellationToken = default,
        int timeLimitMilliseconds = 2200,
        IReadOnlySet<ChessMove>? excludedRootMoves = null,
        IReadOnlyList<XiangqiPositionHistoryEntry>? positionHistory = null,
        int? maximumDepth = null,
        Action<XiangqiAnalysisResult>? progress = null)
    {
        if (position.Length != 90 || side is not (1 or -1))
            throw new ArgumentException("Invalid Xiangqi position.");
        if (!IsValidPosition(position))
            throw new ArgumentException("Position must contain one king per side and no excess or invalid pieces.", nameof(position));
        if (timeLimitMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeLimitMilliseconds));
        if (maximumDepth is <= 0 or > 64)
            throw new ArgumentOutOfRangeException(nameof(maximumDepth));
        cancellationToken.ThrowIfCancellationRequested();

        var legal = LegalMoves(position, side);
        if (excludedRootMoves is not null)
            legal.RemoveAll(excludedRootMoves.Contains);
        if (legal.Count == 0)
            return new XiangqiAnalysisResult(null, Evaluate(position, side));

        var best = legal[0];
        var bestScore = Evaluate(position, side);
        var context = new SearchContext(
            Environment.TickCount64 + timeLimitMilliseconds,
            cancellationToken,
            positionHistory,
            position,
            side);
        var hash = HashPosition(position, side);
        for (var depth = 1; depth <= (maximumDepth ?? 16); depth++)
        {
            var currentBest = best;
            var currentScore = -MateScore;
            var alpha = -MateScore;
            var preferredMove = context.Table.TryGetValue(hash, out var previousEntry)
                ? previousEntry.BestMove
                : (ChessMove?)null;
            OrderMoves(position, legal, preferredMove, side, 0, context);
            var firstMove = true;
            foreach (var move in legal)
            {
                if (context.CheckStop(force: true))
                    break;
                var captured = position[move.To];
                var moving = position[move.From];
                var nextHash = MoveHash(hash, move, moving, captured);
                position[move.To] = position[move.From];
                position[move.From] = '\0';
                int score;
                context.PushPosition(nextHash);
                try
                {
                    score = firstMove
                        ? -Search(position, -side, depth - 1, -MateScore, -alpha, 1, nextHash, context)
                        : -Search(position, -side, depth - 1, -alpha - 1, -alpha, 1, nextHash, context);
                    if (!context.Aborted && !firstMove && score > alpha && score < MateScore)
                        score = -Search(position, -side, depth - 1, -MateScore, -alpha, 1, nextHash, context);
                }
                finally
                {
                    context.PopPosition(nextHash);
                    position[move.From] = moving;
                    position[move.To] = captured;
                }
                if (context.Aborted)
                    break;
                if (score > currentScore)
                {
                    currentScore = score;
                    currentBest = move;
                }
                alpha = Math.Max(alpha, score);
                firstMove = false;
            }

            if (context.Aborted)
                break;
            best = currentBest;
            bestScore = currentScore;
            if (context.Table.Count < 100_000)
                context.Table[hash] = new TableEntry(depth, currentScore, Bound.Exact, best);
            progress?.Invoke(new XiangqiAnalysisResult(best, bestScore));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new XiangqiAnalysisResult(best, bestScore);
    }

    public static List<ChessMove> LegalMoves(char[] board, int side)
    {
        var moves = GenerateMoves(board, side);
        for (var index = moves.Count - 1; index >= 0; index--)
        {
            var move = moves[index];
            var captured = board[move.To];
            board[move.To] = board[move.From];
            board[move.From] = '\0';
            var inCheck = IsInCheck(board, side);
            board[move.From] = board[move.To];
            board[move.To] = captured;
            if (inCheck)
                moves.RemoveAt(index);
        }
        return moves;
    }

    public static bool TryFindLegalMove(char[] previous, char[] current, out int movingSide, out ChessMove move)
    {
        movingSide = 0;
        move = default;
        if (!IsValidPosition(previous) || !IsValidPosition(current))
            return false;

        for (var sideIndex = 0; sideIndex < 2; sideIndex++)
        {
            var side = sideIndex == 0 ? 1 : -1;
            foreach (var candidate in LegalMoves(previous, side))
            {
                var moving = previous[candidate.From];
                var captured = previous[candidate.To];
                previous[candidate.To] = moving;
                previous[candidate.From] = '\0';
                var matches = previous.SequenceEqual(current);
                previous[candidate.From] = moving;
                previous[candidate.To] = captured;
                if (!matches)
                    continue;

                movingSide = side;
                move = candidate;
                return true;
            }
        }
        return false;
    }

    public static bool TryFindLegalMoveFromOccupancy(
        char[] previous,
        bool[] occupiedSquares,
        int side,
        out char[] nextPosition,
        out ChessMove move)
    {
        nextPosition = Array.Empty<char>();
        move = default;
        if (!IsValidPosition(previous) || occupiedSquares.Length != 90 || side is not (1 or -1))
            return false;

        char[]? matchingPosition = null;
        ChessMove matchingMove = default;
        foreach (var candidate in LegalMoves(previous, side))
        {
            var next = (char[])previous.Clone();
            next[candidate.To] = next[candidate.From];
            next[candidate.From] = '\0';
            if (!Enumerable.Range(0, next.Length)
                    .All(square => (next[square] != '\0') == occupiedSquares[square]))
                continue;

            if (matchingPosition is not null)
                return false;
            matchingPosition = next;
            matchingMove = candidate;
        }

        if (matchingPosition is null)
            return false;
        nextPosition = matchingPosition;
        move = matchingMove;
        return true;
    }

    public static bool TryTrackPositionFromOccupancy(
        char[] previous,
        bool[] occupiedSquares,
        out char[] nextPosition,
        out int movingSide,
        out ChessMove move)
    {
        nextPosition = Array.Empty<char>();
        movingSide = 0;
        move = default;
        if (!IsValidPosition(previous) || occupiedSquares.Length != 90)
            return false;

        if (Enumerable.Range(0, previous.Length)
            .All(square => (previous[square] != '\0') == occupiedSquares[square]))
        {
            nextPosition = (char[])previous.Clone();
            return true;
        }

        char[]? matchingPosition = null;
        foreach (var side in new[] { 1, -1 })
        foreach (var candidate in LegalMoves(previous, side))
        {
            var next = (char[])previous.Clone();
            next[candidate.To] = next[candidate.From];
            next[candidate.From] = '\0';
            if (!Enumerable.Range(0, next.Length)
                .All(square => (next[square] != '\0') == occupiedSquares[square]))
                continue;

            if (matchingPosition is not null)
            {
                movingSide = 0;
                move = default;
                return false;
            }
            matchingPosition = next;
            movingSide = side;
            move = candidate;
        }

        if (matchingPosition is null)
            return false;
        nextPosition = matchingPosition;
        return true;
    }

    public static bool TryTrackPositionFromObservation(
        char[] previous,
        char[] observedPosition,
        bool[] occupiedSquares,
        out char[] nextPosition,
        out int movingSide,
        out ChessMove move,
        IReadOnlySet<int>? uncertainSquares = null,
        int expectedFirstSide = 0,
        bool trustPreviousPosition = false,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores = null) =>
        TryTrackPositionFromObservationWithDiagnostics(
            previous, observedPosition, occupiedSquares,
            out nextPosition, out movingSide, out move, out _,
            uncertainSquares, expectedFirstSide, trustPreviousPosition, pieceScores);

    public static bool TryTrackPositionFromObservationWithDiagnostics(
        char[] previous,
        char[] observedPosition,
        bool[] occupiedSquares,
        out char[] nextPosition,
        out int movingSide,
        out ChessMove move,
        out PositionTrackingFailureReason failureReason,
        IReadOnlySet<int>? uncertainSquares = null,
        int expectedFirstSide = 0,
        bool trustPreviousPosition = false,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores = null)
    {
        nextPosition = Array.Empty<char>();
        movingSide = 0;
        move = default;
        failureReason = PositionTrackingFailureReason.NoLegalPath;
        if (observedPosition.Length != 90 || occupiedSquares.Length != 90)
        {
            failureReason = PositionTrackingFailureReason.InvalidObservation;
            return false;
        }

        if (trustPreviousPosition)
        {
            if (TryTrackTrustedSinglePlyFromObservation(
                    previous, observedPosition, occupiedSquares, uncertainSquares,
                    expectedFirstSide, pieceScores, out var hasSinglePlyCandidates,
                    out nextPosition, out movingSide, out move))
            {
                failureReason = PositionTrackingFailureReason.None;
                return true;
            }
            if (hasSinglePlyCandidates)
            {
                failureReason = PositionTrackingFailureReason.AmbiguousLegalPath;
                return false;
            }

            return TryTrackMultiPlyPositionFromObservation(
                previous, observedPosition, occupiedSquares, uncertainSquares,
                expectedFirstSide, true, pieceScores,
                out nextPosition, out movingSide, out move,
                out failureReason);
        }

        if (TryTrackPositionFromOccupancy(previous, occupiedSquares,
                out var trackedPosition, out var trackedSide, out var trackedMove))
        {
            if (trackedSide != 0 &&
                ((!IsUncertain(trackedMove.From, uncertainSquares) &&
                  observedPosition[trackedMove.From] != '\0') ||
                 (!IsUncertain(trackedMove.To, uncertainSquares) &&
                  (observedPosition[trackedMove.To] == '\0' ||
                   char.IsUpper(observedPosition[trackedMove.To]) != (trackedSide == 1)))))
                return false;

            nextPosition = trackedPosition;
            movingSide = trackedSide;
            move = trackedMove;
            failureReason = PositionTrackingFailureReason.None;
            return true;
        }

        return TryTrackMultiPlyPositionFromObservation(
            previous, observedPosition, occupiedSquares, uncertainSquares, expectedFirstSide,
            false, pieceScores,
            out nextPosition, out movingSide, out move, out failureReason);
    }

    internal static bool IsCaptureObservationVisuallyConfirmed(
        char[] previous,
        char[] observedPosition,
        bool[] occupiedSquares,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores,
        bool allowUniqueCaptureInference = false)
    {
        if (!IsValidPosition(previous) || observedPosition.Length != 90 ||
            occupiedSquares.Length != 90)
            return false;

        var removedSquare = -1;
        for (var square = 0; square < previous.Length; square++)
        {
            if ((previous[square] != '\0') == occupiedSquares[square]) continue;
            if (previous[square] == '\0' || removedSquare >= 0)
                return true;
            removedSquare = square;
        }
        if (removedSquare < 0)
            return true;

        var captureCandidates = 0;
        ChessMove? visuallyConfirmedMove = null;
        foreach (var candidate in LegalMoves(previous, SideOf(previous[removedSquare])))
        {
            if (candidate.From != removedSquare || previous[candidate.To] == '\0' ||
                !occupiedSquares[candidate.To])
                continue;

            var occupancyMatches = true;
            for (var square = 0; square < previous.Length; square++)
            {
                if (square == candidate.From) continue;
                if ((previous[square] != '\0') == occupiedSquares[square]) continue;
                occupancyMatches = false;
                break;
            }
            if (!occupancyMatches) continue;

            captureCandidates++;
            if (!HasCaptureDestinationEvidence(
                    previous, observedPosition, candidate, pieceScores))
                continue;
            if (visuallyConfirmedMove is ChessMove confirmed && confirmed != candidate)
                return false;
            visuallyConfirmedMove = candidate;
        }

        return captureCandidates == 0 ||
               allowUniqueCaptureInference && captureCandidates == 1 ||
               visuallyConfirmedMove.HasValue;
    }

    private static bool HasCaptureDestinationEvidence(
        char[] previous,
        char[] observedPosition,
        ChessMove move,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores)
    {
        var movingPiece = previous[move.From];
        var capturedPiece = previous[move.To];
        if (pieceScores is null || !pieceScores.TryGetValue(move.To, out var scores))
            return observedPosition[move.To] == movingPiece;
        if (!scores.TryGetValue(movingPiece, out var movingScore) || movingScore > 0.45)
            return false;
        return !scores.TryGetValue(capturedPiece, out var capturedScore) ||
               movingScore + 0.06 < capturedScore;
    }

    internal static bool TryTrackTrustedSinglePlyFromObservation(
        char[] previous,
        char[] observedPosition,
        bool[] occupiedSquares,
        IReadOnlySet<int>? uncertainSquares,
        int expectedFirstSide,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores,
        out bool hasMatchingMove,
        out char[] nextPosition,
        out int movingSide,
        out ChessMove move)
    {
        nextPosition = Array.Empty<char>();
        movingSide = 0;
        move = default;
        hasMatchingMove = false;
        if (!IsValidPosition(previous) || occupiedSquares.Length != 90 ||
            expectedFirstSide is not (0 or 1 or -1))
            return false;

        if (Enumerable.Range(0, previous.Length)
            .All(square => (previous[square] != '\0') == occupiedSquares[square]))
        {
            if (HasStrongVisualPositionConflict(previous, observedPosition, uncertainSquares, pieceScores))
                return false;

            nextPosition = (char[])previous.Clone();
            return true;
        }

        char[]? bestPosition = null;
        var bestSide = 0;
        var bestMove = default(ChessMove);
        var bestMismatchCount = int.MaxValue;
        var bestVisualCost = double.MaxValue;
        var ambiguousBest = false;
        Span<bool> potentialCaptureDestinations = stackalloc bool[90];
        MarkPotentialCaptureDestinations(previous, observedPosition, potentialCaptureDestinations);
        foreach (var side in new[] { 1, -1 })
        {
            if (expectedFirstSide != 0 && side != expectedFirstSide)
                continue;
            foreach (var candidate in LegalMoves(previous, side))
            {
                var next = (char[])previous.Clone();
                next[candidate.To] = next[candidate.From];
                next[candidate.From] = '\0';
                if (!Enumerable.Range(0, next.Length)
                    .All(square => (next[square] != '\0') == occupiedSquares[square]))
                    continue;
                hasMatchingMove = true;

                var observationMismatches = 0;
                for (var square = 0; square < next.Length; square++)
                    if (next[square] != previous[square] &&
                        !IsUncertain(square, uncertainSquares) &&
                        (!potentialCaptureDestinations[square] || pieceScores is null) &&
                        observedPosition[square] != next[square])
                        observationMismatches++;
                var visualCost = ScoreChangedPieceEvidence(previous, next, pieceScores);

                if (observationMismatches < bestMismatchCount ||
                    observationMismatches == bestMismatchCount &&
                    visualCost < bestVisualCost - VisualEvidenceAmbiguityMargin)
                {
                    bestPosition = next;
                    bestSide = side;
                    bestMove = candidate;
                    bestMismatchCount = observationMismatches;
                    bestVisualCost = visualCost;
                    ambiguousBest = false;
                }
                else if (observationMismatches == bestMismatchCount &&
                         Math.Abs(visualCost - bestVisualCost) <= VisualEvidenceAmbiguityMargin &&
                         (bestSide != side || !bestPosition!.SequenceEqual(next)))
                    ambiguousBest = true;
            }
        }

        if (bestPosition is null || ambiguousBest)
            return false;
        nextPosition = bestPosition;
        movingSide = bestSide;
        move = bestMove;
        return true;
    }

    private static bool TryTrackMultiPlyPositionFromObservation(
        char[] previous,
        char[] observedPosition,
        bool[] occupiedSquares,
        IReadOnlySet<int>? uncertainSquares,
        int expectedFirstSide,
        bool trustPreviousPosition,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores,
        out char[] nextPosition,
        out int movingSide,
        out ChessMove move,
        out PositionTrackingFailureReason failureReason,
        bool allowEqualMismatch = false)
    {
        nextPosition = Array.Empty<char>();
        movingSide = 0;
        move = default;
        failureReason = PositionTrackingFailureReason.NoLegalPath;
        if (!IsValidPosition(previous) || expectedFirstSide is not (0 or 1 or -1))
        {
            failureReason = PositionTrackingFailureReason.InvalidObservation;
            return false;
        }

        var initialMismatchCount = CountOccupancyMismatches(previous, occupiedSquares);
        if (initialMismatchCount == 0)
            return false;
        var maxPlies = trustPreviousPosition
            ? Math.Max(32, initialMismatchCount * 2 + 8)
            : 8;

        char[]? matchingPosition = null;
        var matchingSide = 0;
        var matchingMove = default(ChessMove);
        var ambiguous = false;
        var searchLimitReached = false;
        var completeVisualPositionMatched = false;
        var searchNodes = 0;
        var bestObservationMismatchCount = int.MaxValue;
        var bestObservationVisualCost = double.MaxValue;
        var path = new HashSet<string>();
        var visitedDepth = new Dictionary<string, int>();

        void Search(char[] position, int side, int ply, int mismatchCount, ChessMove lastMove)
        {
            if ((!trustPreviousPosition && ambiguous) || searchLimitReached ||
                completeVisualPositionMatched)
                return;
            if (++searchNodes > PositionRecoverySearchNodeLimit)
            {
                searchLimitReached = true;
                return;
            }
            var stateKey = new string(position) + (side == 1 ? 'r' : 'b');
            if (visitedDepth.TryGetValue(stateKey, out var previousDepth) &&
                previousDepth <= ply)
                return;
            visitedDepth[stateKey] = ply;
            if (!path.Add(stateKey))
                return;

            try
            {
                if (mismatchCount == 0)
                {
                    if (ply < 2)
                        return;
                    if (!trustPreviousPosition)
                    {
                        if ((!IsUncertain(lastMove.From, uncertainSquares) &&
                             observedPosition[lastMove.From] != '\0') ||
                            (!IsUncertain(lastMove.To, uncertainSquares) &&
                             (observedPosition[lastMove.To] == '\0' ||
                              char.IsUpper(observedPosition[lastMove.To]) != (side == -1))))
                            return;
                        for (var square = 0; square < position.Length; square++)
                            if (!IsUncertain(square, uncertainSquares) &&
                                observedPosition[square] != position[square])
                                return;
                    }

                    var observationMismatchCount = 0;
                    if (trustPreviousPosition)
                    {
                        for (var square = 0; square < position.Length; square++)
                            if (position[square] != previous[square] &&
                                !IsUncertain(square, uncertainSquares) &&
                                observedPosition[square] != position[square])
                                observationMismatchCount++;
                    }
                    var visualCost = ScoreChangedPieceEvidence(previous, position, pieceScores);
                    if (expectedFirstSide is 1 or -1 &&
                        (uncertainSquares is null || uncertainSquares.Count == 0) &&
                        position.SequenceEqual(observedPosition))
                    {
                        matchingPosition = position;
                        matchingSide = side == -1 ? 1 : -1;
                        matchingMove = lastMove;
                        bestObservationMismatchCount = observationMismatchCount;
                        bestObservationVisualCost = visualCost;
                        ambiguous = false;
                        completeVisualPositionMatched = true;
                        return;
                    }

                    if (matchingPosition is null ||
                        trustPreviousPosition &&
                        (observationMismatchCount < bestObservationMismatchCount ||
                         observationMismatchCount == bestObservationMismatchCount &&
                         visualCost < bestObservationVisualCost - VisualEvidenceAmbiguityMargin))
                    {
                        matchingPosition = position;
                        matchingSide = side == -1 ? 1 : -1;
                        matchingMove = lastMove;
                        bestObservationMismatchCount = observationMismatchCount;
                        bestObservationVisualCost = visualCost;
                        ambiguous = false;
                    }
                    else if ((!trustPreviousPosition ||
                              observationMismatchCount == bestObservationMismatchCount &&
                              Math.Abs(visualCost - bestObservationVisualCost) <= VisualEvidenceAmbiguityMargin) &&
                             (matchingSide != (side == -1 ? 1 : -1) ||
                              !matchingPosition.SequenceEqual(position)))
                        ambiguous = true;
                    return;
                }
                if (ply >= maxPlies)
                    return;

                var candidates = new List<(
                    ChessMove Move,
                    char[] Position,
                    int MismatchCount,
                    int ObservationMismatchCount,
                    double VisualCost)>();
                foreach (var candidate in LegalMoves(position, side))
                {
                    var touchesMismatch =
                        ((position[candidate.From] != '\0') != occupiedSquares[candidate.From]) ||
                        ((position[candidate.To] != '\0') != occupiedSquares[candidate.To]);
                    if (!touchesMismatch)
                        continue;

                    var next = (char[])position.Clone();
                    next[candidate.To] = next[candidate.From];
                    next[candidate.From] = '\0';
                    var nextMismatchCount = CountOccupancyMismatches(next, occupiedSquares);
                    if (nextMismatchCount > mismatchCount ||
                        nextMismatchCount == mismatchCount &&
                        (!trustPreviousPosition || !allowEqualMismatch))
                        continue;

                    var observationMismatchCount = 0;
                    if (!IsUncertain(candidate.From, uncertainSquares) &&
                        next[candidate.From] != observedPosition[candidate.From])
                        observationMismatchCount++;
                    if (!IsUncertain(candidate.To, uncertainSquares) &&
                        next[candidate.To] != observedPosition[candidate.To])
                        observationMismatchCount++;
                    candidates.Add((candidate, next, nextMismatchCount, observationMismatchCount,
                        ScoreChangedPieceEvidence(position, next, pieceScores)));
                }

                foreach (var candidate in candidates
                             .OrderBy(item => item.MismatchCount)
                             .ThenBy(item => item.ObservationMismatchCount)
                             .ThenBy(item => item.VisualCost))
                {
                    Search(candidate.Position, -side, ply + 1, candidate.MismatchCount, candidate.Move);
                    if ((!trustPreviousPosition && ambiguous) || searchLimitReached ||
                        completeVisualPositionMatched)
                        return;
                }
            }
            finally
            {
                path.Remove(stateKey);
            }
        }

        if ((expectedFirstSide == 0 || expectedFirstSide == 1) &&
            !completeVisualPositionMatched)
            Search((char[])previous.Clone(), 1, 0, initialMismatchCount, default);
        if ((expectedFirstSide == 0 || expectedFirstSide == -1) &&
            !completeVisualPositionMatched)
            Search((char[])previous.Clone(), -1, 0, initialMismatchCount, default);
        if (matchingPosition is null && trustPreviousPosition &&
            !allowEqualMismatch && !searchLimitReached)
        {
            return TryTrackMultiPlyPositionFromObservation(
                previous, observedPosition, occupiedSquares, uncertainSquares,
                expectedFirstSide, true, pieceScores,
                out nextPosition, out movingSide, out move,
                out failureReason,
                allowEqualMismatch: true);
        }
        if (ambiguous && !completeVisualPositionMatched)
        {
            failureReason = PositionTrackingFailureReason.AmbiguousLegalPath;
            return false;
        }
        if (searchLimitReached && !completeVisualPositionMatched)
        {
            failureReason = PositionTrackingFailureReason.SearchLimitReached;
            return false;
        }
        if (matchingPosition is null)
            return false;

        nextPosition = matchingPosition;
        movingSide = matchingSide;
        move = matchingMove;
        failureReason = PositionTrackingFailureReason.None;
        return true;
    }

    private static int CountOccupancyMismatches(char[] position, bool[] occupiedSquares)
    {
        var mismatchCount = 0;
        for (var square = 0; square < position.Length; square++)
            if ((position[square] != '\0') != occupiedSquares[square])
                mismatchCount++;
        return mismatchCount;
    }

    private static bool IsUncertain(int square, IReadOnlySet<int>? uncertainSquares) =>
        uncertainSquares?.Contains(square) == true;

    internal static bool HasStrongVisualPositionConflict(
        char[] trustedPosition,
        char[] observedPosition,
        IReadOnlySet<int>? uncertainSquares,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores)
    {
        if (trustedPosition.Length != 90 || observedPosition.Length != 90 || pieceScores is null)
            return false;

        Span<bool> potentialCaptureDestinations = stackalloc bool[90];
        MarkPotentialCaptureDestinations(
            trustedPosition, observedPosition, potentialCaptureDestinations);
        var conflictingSquares = 0;
        for (var square = 0; square < trustedPosition.Length; square++)
        {
            var trustedPiece = trustedPosition[square];
            var observedPiece = observedPosition[square];
            if (trustedPiece == '\0' || observedPiece == '\0' || trustedPiece == observedPiece ||
                IsUncertain(square, uncertainSquares) ||
                potentialCaptureDestinations[square] ||
                !pieceScores.TryGetValue(square, out var scores) ||
                !scores.TryGetValue(observedPiece, out var observedScore) ||
                observedScore > 0.34)
                continue;

            if (scores.TryGetValue(trustedPiece, out var trustedScore) &&
                observedScore + 0.06 >= trustedScore)
                continue;

            if (++conflictingSquares >= 2)
                return true;
        }

        return false;
    }

    private static void MarkPotentialCaptureDestinations(
        char[] trustedPosition,
        char[] observedPosition,
        Span<bool> destinations)
    {
        destinations.Clear();
        var removedSquare = -1;
        for (var square = 0; square < trustedPosition.Length; square++)
        {
            var wasOccupied = trustedPosition[square] != '\0';
            var isObservedOccupied = observedPosition[square] != '\0';
            if (wasOccupied == isObservedOccupied) continue;
            if (!wasOccupied || removedSquare >= 0)
                return;
            removedSquare = square;
        }

        if (removedSquare < 0)
            return;

        foreach (var candidate in LegalMoves(
                     trustedPosition, SideOf(trustedPosition[removedSquare])))
        {
            if (candidate.From == removedSquare &&
                trustedPosition[candidate.To] != '\0' &&
                observedPosition[candidate.To] != '\0')
                destinations[candidate.To] = true;
        }
    }

    private static double ScoreChangedPieceEvidence(
        char[] previous,
        char[] candidate,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores)
    {
        if (pieceScores is null)
            return 0;

        var totalCost = 0.0;
        var scoredSquares = 0;
        for (var square = 0; square < candidate.Length; square++)
        {
            if (candidate[square] == '\0' || candidate[square] == previous[square])
                continue;

            scoredSquares++;
            totalCost += pieceScores.TryGetValue(square, out var scores) &&
                         scores.TryGetValue(candidate[square], out var score)
                ? Math.Clamp(score, 0, 1)
                : 1;
        }

        return scoredSquares == 0 ? 0 : totalCost / scoredSquares;
    }

    public static bool TryPreservePositionDuringPieceLift(
        char[] previous,
        char[] observedPosition,
        bool[] occupiedSquares,
        IReadOnlySet<int> uncertainSquares,
        out char[] stablePosition)
    {
        stablePosition = Array.Empty<char>();
        if (previous.Length != 90 || observedPosition.Length != 90 ||
            occupiedSquares.Length != 90 || uncertainSquares.Count > 4)
            return false;

        var liftedSquare = -1;
        for (var square = 0; square < previous.Length; square++)
        {
            var wasOccupied = previous[square] != '\0';
            var isOccupied = occupiedSquares[square];
            if (wasOccupied && !isOccupied)
            {
                if (liftedSquare >= 0)
                    return false;
                liftedSquare = square;
                continue;
            }
            if (wasOccupied != isOccupied)
                return false;
            if (!uncertainSquares.Contains(square) && observedPosition[square] != previous[square])
                return false;
        }

        if (liftedSquare < 0 || observedPosition[liftedSquare] != '\0')
            return false;

        if (LegalMoves(previous, SideOf(previous[liftedSquare]))
            .Any(move => move.From == liftedSquare &&
                         previous[move.To] != '\0' &&
                         uncertainSquares.Contains(move.To)))
            return false;

        stablePosition = (char[])previous.Clone();
        return true;
    }

    public static bool TryInferLegalMoveFromPartialPosition(
        char[] previous,
        char[] observed,
        bool[] occupiedSquares,
        IReadOnlySet<int> uncertainSquares,
        out char[] inferred,
        out int movingSide,
        out ChessMove move,
        int expectedSide = 0)
    {
        inferred = Array.Empty<char>();
        movingSide = 0;
        move = default;
        if (!IsValidPosition(previous) || observed.Length != 90 || occupiedSquares.Length != 90 ||
            uncertainSquares.Count == 0 ||
            expectedSide is not (0 or 1 or -1) ||
            uncertainSquares.Any(square => square is < 0 or >= 90))
            return false;

        char[]? matchingPosition = null;
        foreach (var side in new[] { 1, -1 })
        {
            if (expectedSide != 0 && side != expectedSide)
                continue;
            foreach (var candidate in LegalMoves(previous, side))
            {
                var next = (char[])previous.Clone();
                next[candidate.To] = next[candidate.From];
                next[candidate.From] = '\0';
                var matches = true;
                for (var square = 0; square < next.Length; square++)
                {
                    if ((next[square] != '\0') != occupiedSquares[square] ||
                        !uncertainSquares.Contains(square) && next[square] != observed[square])
                    {
                        matches = false;
                        break;
                    }
                }
                if (!matches) continue;

                if (matchingPosition is not null &&
                    (!matchingPosition.SequenceEqual(next) || movingSide != side))
                    return false;

                matchingPosition = next;
                movingSide = side;
                move = candidate;
            }
        }

        if (matchingPosition is null)
            return false;
        inferred = matchingPosition;
        return true;
    }

    private static int Search(
        char[] board,
        int side,
        int depth,
        int alpha,
        int beta,
        int ply,
        ulong hash,
        SearchContext context)
    {
        if (context.CheckStop())
            return 0;
        if (context.IsThirdOccurrence(hash))
            return 0;
        var alphaOriginal = alpha;
        var betaOriginal = beta;
        ChessMove? preferredMove = null;
        if (context.Table.TryGetValue(hash, out var entry))
        {
            preferredMove = entry.BestMove;
            if (entry.Depth >= depth)
            {
                var cachedScore = ScoreFromTable(entry.Score, ply);
                if (entry.Bound == Bound.Exact)
                    return cachedScore;
                if (entry.Bound == Bound.Lower) alpha = Math.Max(alpha, cachedScore);
                else beta = Math.Min(beta, cachedScore);
                if (alpha >= beta)
                    return cachedScore;
            }
        }

        var moves = LegalMoves(board, side);
        if (moves.Count == 0)
            return -MateScore + ply;
        if (depth == 0)
            return Quiescence(board, side, moves, alpha, beta, ply, 0, hash, context);

        OrderMoves(board, moves, preferredMove, side, ply, context);
        var value = -MateScore;
        var bestMove = moves[0];
        var firstMove = true;
        foreach (var move in moves)
        {
            var captured = board[move.To];
            var moving = board[move.From];
            var nextHash = MoveHash(hash, move, moving, captured);
            board[move.To] = board[move.From];
            board[move.From] = '\0';
            int score;
            context.PushPosition(nextHash);
            try
            {
                score = firstMove
                    ? -Search(board, -side, depth - 1, -beta, -alpha, ply + 1, nextHash, context)
                    : -Search(board, -side, depth - 1, -alpha - 1, -alpha, ply + 1, nextHash, context);
                if (!context.Aborted && !firstMove && score > alpha && score < beta)
                    score = -Search(board, -side, depth - 1, -beta, -alpha, ply + 1, nextHash, context);
            }
            finally
            {
                context.PopPosition(nextHash);
                board[move.From] = moving;
                board[move.To] = captured;
            }
            if (context.Aborted)
                return 0;
            value = Math.Max(value, score);
            if (score == value)
                bestMove = move;
            alpha = Math.Max(alpha, score);
            if (alpha >= beta)
            {
                if (captured == '\0')
                    context.RecordQuietCutoff(side, ply, move, depth);
                break;
            }
            firstMove = false;
        }

        if (context.Table.Count < 100_000)
        {
            var bound = value <= alphaOriginal ? Bound.Upper
                : value >= betaOriginal ? Bound.Lower
                : Bound.Exact;
            context.Table[hash] = new TableEntry(depth, ScoreForTable(value, ply), bound, bestMove);
        }
        return value;
    }

    private static int Quiescence(
        char[] board,
        int side,
        List<ChessMove> legal,
        int alpha,
        int beta,
        int ply,
        int qDepth,
        ulong hash,
        SearchContext context)
    {
        if (context.CheckStop())
            return 0;
        if (context.IsThirdOccurrence(hash))
            return 0;
        var inCheck = IsInCheck(board, side);
        var standPat = Evaluate(board, side);
        if (!inCheck)
        {
            if (standPat >= beta) return beta;
            alpha = Math.Max(alpha, standPat);
            if (qDepth >= MaximumQuiescenceDepth) return alpha;
            legal.RemoveAll(move => board[move.To] == '\0');
            if (legal.Count == 0) return alpha;
        }
        else if (qDepth >= MaximumQuiescenceDepth + MaximumQuiescenceCheckExtension)
            return EvaluateCheckEvasionsAtQuiescenceLimit(board, side, legal, ply);

        OrderMoves(board, legal, null, side, ply, context);
        foreach (var move in legal)
        {
            var captured = board[move.To];
            var moving = board[move.From];
            var nextHash = MoveHash(hash, move, moving, captured);
            board[move.To] = moving;
            board[move.From] = '\0';
            int score;
            context.PushPosition(nextHash);
            try
            {
                var nextMoves = LegalMoves(board, -side);
                score = nextMoves.Count == 0
                    ? MateScore - (ply + 1)
                    : -Quiescence(board, -side, nextMoves, -beta, -alpha, ply + 1, qDepth + 1, nextHash, context);
            }
            finally
            {
                context.PopPosition(nextHash);
                board[move.From] = moving;
                board[move.To] = captured;
            }
            if (context.Aborted)
                return 0;
            if (score >= beta) return beta;
            alpha = Math.Max(alpha, score);
        }
        return alpha;
    }

    internal static int EvaluateCheckEvasionsAtQuiescenceLimit(
        char[] board,
        int side,
        int ply = 0)
    {
        if (!IsValidPosition(board) || side is not (1 or -1) || !IsInCheck(board, side))
            throw new ArgumentException("A valid checked position is required.");
        return EvaluateCheckEvasionsAtQuiescenceLimit(
            board, side, LegalMoves(board, side), ply);
    }

    private static int EvaluateCheckEvasionsAtQuiescenceLimit(
        char[] board,
        int side,
        List<ChessMove> legal,
        int ply)
    {
        if (legal.Count == 0)
            return -MateScore + ply;

        var bestScore = -MateScore;
        foreach (var move in legal)
        {
            var captured = board[move.To];
            var moving = board[move.From];
            board[move.To] = moving;
            board[move.From] = '\0';
            int score;
            try
            {
                var replies = LegalMoves(board, -side);
                score = replies.Count == 0
                    ? MateScore - (ply + 1)
                    : -Evaluate(board, -side);
            }
            finally
            {
                board[move.From] = moving;
                board[move.To] = captured;
            }
            bestScore = Math.Max(bestScore, score);
        }

        return bestScore;
    }

    private static List<ChessMove> GenerateMoves(char[] board, int side)
    {
        var moves = new List<ChessMove>(64);
        for (var from = 0; from < 90; from++)
        {
            var piece = board[from];
            if (piece == '\0' || SideOf(piece) != side)
                continue;
            var row = from / 9;
            var col = from % 9;
            var kind = char.ToUpperInvariant(piece);

            if (kind == 'R' || kind == 'C')
            {
                foreach (var (dr, dc) in Directions)
                {
                    var screened = false;
                    for (int r = row + dr, c = col + dc; Inside(r, c); r += dr, c += dc)
                    {
                        var to = r * 9 + c;
                        if (kind == 'R')
                        {
                            if (board[to] == '\0')
                                moves.Add(new ChessMove(from, to));
                            else
                            {
                                AddCapture(moves, board, side, from, to);
                                break;
                            }
                        }
                        else if (!screened)
                        {
                            if (board[to] == '\0')
                                moves.Add(new ChessMove(from, to));
                            else
                                screened = true;
                        }
                        else if (board[to] != '\0')
                        {
                            AddCapture(moves, board, side, from, to);
                            break;
                        }
                    }
                }
            }
            else if (kind == 'H')
            {
                foreach (var (dr, dc) in HorseSteps)
                {
                    var legRow = row + (Math.Abs(dr) == 2 ? Math.Sign(dr) : 0);
                    var legCol = col + (Math.Abs(dc) == 2 ? Math.Sign(dc) : 0);
                    var r = row + dr;
                    var c = col + dc;
                    if (Inside(r, c) && board[legRow * 9 + legCol] == '\0')
                        AddMove(moves, board, side, from, r * 9 + c);
                }
            }
            else if (kind == 'E')
            {
                foreach (var (dr, dc) in ElephantSteps)
                {
                    var r = row + dr;
                    var c = col + dc;
                    if (Inside(r, c) && board[(row + dr / 2) * 9 + col + dc / 2] == '\0' &&
                        (side == 1 ? r >= 5 : r <= 4))
                        AddMove(moves, board, side, from, r * 9 + c);
                }
            }
            else if (kind == 'A')
            {
                foreach (var (dr, dc) in GuardSteps)
                {
                    var r = row + dr;
                    var c = col + dc;
                    if (Inside(r, c) && InPalace(r, c, side))
                        AddMove(moves, board, side, from, r * 9 + c);
                }
            }
            else if (kind == 'K')
            {
                foreach (var (dr, dc) in Directions)
                {
                    var r = row + dr;
                    var c = col + dc;
                    if (Inside(r, c) && InPalace(r, c, side))
                        AddMove(moves, board, side, from, r * 9 + c);
                }

                var step = side == 1 ? -1 : 1;
                for (var r = row + step; r >= 0 && r < 10; r += step)
                {
                    var to = r * 9 + col;
                    if (board[to] != '\0')
                    {
                        if (char.ToUpperInvariant(board[to]) == 'K' && SideOf(board[to]) != side)
                            moves.Add(new ChessMove(from, to));
                        break;
                    }
                }
            }
            else if (kind == 'P')
            {
                var forward = side == 1 ? -1 : 1;
                var r = row + forward;
                if (Inside(r, col))
                    AddMove(moves, board, side, from, r * 9 + col);
                if (side == 1 ? row <= 4 : row >= 5)
                {
                    if (col > 0) AddMove(moves, board, side, from, row * 9 + col - 1);
                    if (col < 8) AddMove(moves, board, side, from, row * 9 + col + 1);
                }
            }
        }
        return moves;
    }

    private static bool IsInCheck(char[] board, int side)
    {
        var king = side == 1 ? 'K' : 'k';
        var square = Array.IndexOf(board, king);
        return square < 0 || IsAttacked(board, square, -side);
    }

    private static bool IsAttacked(char[] board, int target, int bySide)
    {
        var tr = target / 9;
        var tc = target % 9;
        for (var from = 0; from < 90; from++)
        {
            var piece = board[from];
            if (piece == '\0' || SideOf(piece) != bySide)
                continue;
            var row = from / 9;
            var col = from % 9;
            var dr = tr - row;
            var dc = tc - col;
            var kind = char.ToUpperInvariant(piece);
            if (kind == 'R' || kind == 'C')
            {
                if (row != tr && col != tc) continue;
                var stepRow = Math.Sign(dr);
                var stepCol = Math.Sign(dc);
                var blockers = 0;
                for (int r = row + stepRow, c = col + stepCol; r != tr || c != tc; r += stepRow, c += stepCol)
                    if (board[r * 9 + c] != '\0') blockers++;
                if (kind == 'R' ? blockers == 0 : blockers == 1) return true;
            }
            else if (kind == 'H' && HorseSteps.Contains((dr, dc)))
            {
                var legRow = row + (Math.Abs(dr) == 2 ? Math.Sign(dr) : 0);
                var legCol = col + (Math.Abs(dc) == 2 ? Math.Sign(dc) : 0);
                if (board[legRow * 9 + legCol] == '\0') return true;
            }
            else if (kind == 'E' && ElephantSteps.Contains((dr, dc)) &&
                     (bySide == 1 ? tr >= 5 : tr <= 4) &&
                     board[(row + dr / 2) * 9 + col + dc / 2] == '\0') return true;
            else if (kind == 'A' && GuardSteps.Contains((dr, dc)) && InPalace(tr, tc, bySide)) return true;
            else if (kind == 'K')
            {
                if ((Math.Abs(dr) + Math.Abs(dc) == 1 && InPalace(tr, tc, bySide)) ||
                    (dc == 0 && ClearFile(board, from, target))) return true;
            }
            else if (kind == 'P')
            {
                var forward = bySide == 1 ? -1 : 1;
                if ((dr == forward && dc == 0) ||
                    ((bySide == 1 ? row <= 4 : row >= 5) && dr == 0 && Math.Abs(dc) == 1))
                    return true;
            }
        }
        return false;
    }

    private static bool ClearFile(char[] board, int from, int to)
    {
        if (from % 9 != to % 9) return false;
        var step = Math.Sign(to - from) * 9;
        for (var at = from + step; at != to; at += step)
            if (board[at] != '\0') return false;
        return true;
    }

    private static int Evaluate(char[] board, int side)
    {
        var score = 0;
        for (var i = 0; i < board.Length; i++)
        {
            var piece = board[i];
            if (piece == '\0') continue;
            var sign = SideOf(piece);
            var row = i / 9;
            var col = i % 9;
            var positional = char.ToUpperInvariant(piece) switch
            {
                'P' => (sign == 1 ? 9 - row : row) * 4 + (4 - Math.Abs(4 - col)) * 2,
                'H' or 'R' or 'C' => 8 - Math.Abs(4 - col) * 2,
                _ => 0
            };
            score += sign * (PieceValueByCode[piece] + positional);
        }
        return score * side;
    }

    private static int[] CreatePieceValueLookup()
    {
        var lookup = new int[128];
        for (var index = 1; index < PieceKinds.Length; index++)
        {
            lookup[PieceKinds[index]] = PieceValue[index];
            lookup[char.ToLowerInvariant(PieceKinds[index])] = PieceValue[index];
        }
        return lookup;
    }

    private static void OrderMoves(
        char[] board,
        List<ChessMove> moves,
        ChessMove? preferredMove,
        int side,
        int ply,
        SearchContext context)
    {
        moves.Sort((first, second) =>
            MoveOrderScore(board, second, preferredMove, side, ply, context)
                .CompareTo(MoveOrderScore(board, first, preferredMove, side, ply, context)));
    }

    private static int MoveOrderScore(
        char[] board,
        ChessMove move,
        ChessMove? preferredMove,
        int side,
        int ply,
        SearchContext context)
    {
        if (preferredMove == move) return 2_000_000;
        var captured = board[move.To];
        if (captured != '\0')
            return 1_000_000 + PieceValue[PieceTypeIndex(captured)] * 16 -
                   PieceValue[PieceTypeIndex(board[move.From])];
        var killerScore = context.KillerScore(ply, move);
        return killerScore != 0 ? killerScore : context.HistoryScore(side, move);
    }

    private static int PieceIndex(char piece)
    {
        var index = PieceTypeIndex(piece) - 1;
        return char.IsUpper(piece) ? index : index + 7;
    }

    private static int PieceTypeIndex(char piece) => Array.IndexOf(PieceKinds, char.ToUpperInvariant(piece));

    private static ulong HashPosition(char[] board, int side)
    {
        var hash = side == -1 ? SideHash : 0UL;
        for (var square = 0; square < board.Length; square++)
            if (board[square] != '\0')
                hash ^= Zobrist[square, PieceIndex(board[square])];
        return hash;
    }

    private static ulong MoveHash(ulong hash, ChessMove move, char moving, char captured)
    {
        hash ^= Zobrist[move.From, PieceIndex(moving)];
        hash ^= Zobrist[move.To, PieceIndex(moving)];
        if (captured != '\0')
            hash ^= Zobrist[move.To, PieceIndex(captured)];
        return hash ^ SideHash;
    }

    private static ulong[,] CreateZobrist()
    {
        var random = new Random(20240517);
        var result = new ulong[90, 14];
        for (var square = 0; square < 90; square++)
        for (var piece = 0; piece < 14; piece++)
            result[square, piece] = (ulong)random.NextInt64();
        return result;
    }

    private static ulong CreateSideHash() => (ulong)new Random(20240518).NextInt64();

    private static int ScoreForTable(int score, int ply) =>
        score > MateScore - 1000 ? score + ply :
        score < -MateScore + 1000 ? score - ply : score;

    private static int ScoreFromTable(int score, int ply) =>
        score > MateScore - 1000 ? score - ply :
        score < -MateScore + 1000 ? score + ply : score;

    private static void AddMove(List<ChessMove> moves, char[] board, int side, int from, int to)
    {
        if (board[to] == '\0' || SideOf(board[to]) != side)
            moves.Add(new ChessMove(from, to));
    }

    private static void AddCapture(List<ChessMove> moves, char[] board, int side, int from, int to) =>
        AddMove(moves, board, side, from, to);

    private static int SideOf(char piece) => char.IsUpper(piece) ? 1 : -1;
    private static bool Inside(int row, int col) => row is >= 0 and < 10 && col is >= 0 and < 9;
    private static bool InPalace(int row, int col, int side) =>
        col is >= 3 and <= 5 && (side == 1 ? row is >= 7 and <= 9 : row is >= 0 and <= 2);

    private static readonly (int, int)[] Directions = { (-1, 0), (1, 0), (0, -1), (0, 1) };
    private static readonly (int, int)[] HorseSteps =
    {
        (-2, -1), (-2, 1), (2, -1), (2, 1), (-1, -2), (1, -2), (-1, 2), (1, 2)
    };
    private static readonly (int, int)[] ElephantSteps = { (-2, -2), (-2, 2), (2, -2), (2, 2) };
    private static readonly (int, int)[] GuardSteps = { (-1, -1), (-1, 1), (1, -1), (1, 1) };
}
