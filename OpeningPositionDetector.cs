namespace ChinaChessAssistant;

internal static class OpeningPositionDetector
{
    internal const int MaximumMissingOpeningPieces = 6;
    internal const int MaximumExtraOpeningOccupancies = 2;
    internal const int MaximumOpeningRecoveryPlies = 3;

    internal static bool MatchesOpeningOccupancy(bool[] occupiedSquares) =>
        MatchesOccupancy(
            occupiedSquares,
            MaximumMissingOpeningPieces,
            MaximumExtraOpeningOccupancies);

    internal static bool MatchesStartingOccupancy(bool[] occupiedSquares)
        => MatchesOccupancy(occupiedSquares, MaximumMissingOpeningPieces, 0);

    private static bool MatchesOccupancy(
        bool[] occupiedSquares,
        int maximumMissingPieces,
        int maximumExtraOccupancies)
    {
        if (occupiedSquares.Length != 90 || !occupiedSquares[4] || !occupiedSquares[85])
            return false;

        var startingPosition = XiangqiEngine.StartingPosition();
        var missingPieces = 0;
        var extraOccupancies = 0;
        for (var square = 0; square < startingPosition.Length; square++)
        {
            var expectedOccupied = startingPosition[square] != '\0';
            if (expectedOccupied && !occupiedSquares[square])
                missingPieces++;
            else if (!expectedOccupied && occupiedSquares[square])
                extraOccupancies++;

            if (missingPieces > maximumMissingPieces ||
                extraOccupancies > maximumExtraOccupancies)
                return false;
        }

        return extraOccupancies == 0 || missingPieces == 0;
    }

    internal static bool MatchesExactOpeningOccupancy(bool[] occupiedSquares)
    {
        if (occupiedSquares.Length != 90)
            return false;
        var startingPosition = XiangqiEngine.StartingPosition();
        return Enumerable.Range(0, startingPosition.Length)
            .All(square => occupiedSquares[square] == (startingPosition[square] != '\0'));
    }

    internal static bool IsPotentialOpeningLineOccupancy(bool[] occupiedSquares)
    {
        if (occupiedSquares.Length != 90 || occupiedSquares.Count(occupied => occupied) != 32 ||
            !occupiedSquares[4] || !occupiedSquares[85])
            return false;

        var opening = XiangqiEngine.StartingPosition();
        var occupancyDifference = 0;
        for (var square = 0; square < opening.Length; square++)
            if ((opening[square] != '\0') != occupiedSquares[square] &&
                ++occupancyDifference > MaximumOpeningRecoveryPlies * 2)
                return false;
        return true;
    }

    internal static bool TryResolveOpeningPosition(
        char[] observedBoard,
        bool[] occupiedSquares,
        IReadOnlySet<int>? uncertainSquares,
        IReadOnlyDictionary<int, Dictionary<char, double>>? pieceScores,
        out char[] resolvedBoard,
        out int sideToMove,
        int initialSideToMove = 1)
    {
        resolvedBoard = Array.Empty<char>();
        sideToMove = 0;
        if (observedBoard.Length != 90 ||
            occupiedSquares.Length != 90 ||
            initialSideToMove is not (1 or -1) ||
            !IsPotentialOpeningLineOccupancy(occupiedSquares))
            return false;

        var opening = XiangqiEngine.StartingPosition();
        var searchLimit = 20_000;
        var searchNodes = 0;
        var searchLimitReached = false;
        var exactIdentityCandidateFound = false;
        var minimumCandidatePly = int.MaxValue;
        var visitedDepth = new Dictionary<string, int>();
        var candidates = new Dictionary<string, (char[] Board, int SideToMove, double Score, bool HasVisualScore)>();

        void Search(char[] position, int side, int ply)
        {
            if (searchLimitReached || exactIdentityCandidateFound ||
                ply > MaximumOpeningRecoveryPlies || ply > minimumCandidatePly)
                return;
            if (++searchNodes > searchLimit)
            {
                searchLimitReached = true;
                return;
            }
            if (CountOccupancyMismatches(position, occupiedSquares) >
                (MaximumOpeningRecoveryPlies - ply) * 2)
                return;

            AddCandidate(position, side, ply);
            if ((uncertainSquares is null || uncertainSquares.Count == 0) &&
                candidates.Count > 0)
            {
                exactIdentityCandidateFound = true;
                return;
            }
            if (ply == MaximumOpeningRecoveryPlies || ply >= minimumCandidatePly)
                return;

            foreach (var move in XiangqiEngine.LegalMoves(position, side))
            {
                var next = (char[])position.Clone();
                next[move.To] = next[move.From];
                next[move.From] = '\0';

                var nextPly = ply + 1;
                var stateKey = new string(next) + (side == 1 ? 'r' : 'b');
                if (visitedDepth.TryGetValue(stateKey, out var previousDepth) &&
                    previousDepth <= nextPly)
                    continue;
                visitedDepth[stateKey] = nextPly;

                Search(next, -side, nextPly);
            }
        }

        void AddCandidate(char[] candidate, int nextSide, int ply)
        {
            if (HasOccupancyMismatch(candidate, occupiedSquares) ||
                HasReliablePieceMismatch(candidate, observedBoard, occupiedSquares, uncertainSquares))
                return;

            if (ply < minimumCandidatePly)
            {
                candidates.Clear();
                minimumCandidatePly = ply;
            }
            else if (ply > minimumCandidatePly)
            {
                return;
            }

            var score = 0.0;
            var hasVisualScore = true;
            for (var square = 0; square < 90; square++)
            {
                if (!occupiedSquares[square] ||
                    uncertainSquares?.Contains(square) != true)
                    continue;
                if (pieceScores is not null &&
                    pieceScores.TryGetValue(square, out var scores) &&
                    scores.TryGetValue(candidate[square], out var distance))
                    score += distance;
                else
                    hasVisualScore = false;
            }

            var stateKey = new string(candidate) + (nextSide == 1 ? 'r' : 'b');
            candidates[stateKey] = ((char[])candidate.Clone(), nextSide, score, hasVisualScore);
        }

        Search(opening, initialSideToMove, 0);
        if (searchLimitReached)
            return false;
        if (candidates.Count == 1)
        {
            var unique = candidates.Values.Single();
            resolvedBoard = unique.Board;
            sideToMove = unique.SideToMove;
            return true;
        }

        var scoredCandidates = candidates.Values
            .Where(candidate => candidate.HasVisualScore)
            .OrderBy(candidate => candidate.Score)
            .Take(2)
            .ToArray();
        if (scoredCandidates.Length < 2 ||
            scoredCandidates[0].Score > 0.45 * Math.Max(1, uncertainSquares?.Count ?? 0) ||
            scoredCandidates[1].Score - scoredCandidates[0].Score < 0.06)
            return false;

        resolvedBoard = scoredCandidates[0].Board;
        sideToMove = scoredCandidates[0].SideToMove;
        return true;
    }

    private static bool HasReliablePieceMismatch(
        char[] candidate,
        char[] observedBoard,
        bool[] occupiedSquares,
        IReadOnlySet<int>? uncertainSquares)
    {
        for (var square = 0; square < 90; square++)
        {
            if (occupiedSquares[square] &&
                candidate[square] != observedBoard[square] &&
                uncertainSquares?.Contains(square) != true)
                return true;
        }
        return false;
    }

    private static bool HasOccupancyMismatch(char[] position, bool[] occupiedSquares)
    {
        for (var square = 0; square < 90; square++)
            if ((position[square] != '\0') != occupiedSquares[square])
                return true;
        return false;
    }

    internal static bool IsLegalContinuation(
        char[] previous,
        char[] current,
        int expectedFirstSide,
        int maximumPlies = MaximumOpeningRecoveryPlies)
    {
        if (!XiangqiEngine.IsValidPosition(previous) ||
            !XiangqiEngine.IsValidPosition(current) ||
            expectedFirstSide is not (0 or 1 or -1) ||
            maximumPlies < 1)
            return false;

        var targetOccupancy = current.Select(piece => piece != '\0').ToArray();
        if (CountOccupancyMismatches(previous, targetOccupancy) > maximumPlies * 2)
            return false;

        var visitedDepth = new Dictionary<string, int>();
        var searchNodes = 0;
        var searchLimitReached = false;
        var found = false;

        void Search(char[] position, int side, int ply)
        {
            if (found || searchLimitReached)
                return;
            if (++searchNodes > 20_000)
            {
                searchLimitReached = true;
                return;
            }
            if (ply > 0 && position.SequenceEqual(current))
            {
                found = true;
                return;
            }
            if (ply >= maximumPlies ||
                CountOccupancyMismatches(position, targetOccupancy) >
                    (maximumPlies - ply) * 2)
                return;

            var stateKey = new string(position) + (side == 1 ? 'r' : 'b');
            if (visitedDepth.TryGetValue(stateKey, out var previousDepth) &&
                previousDepth <= ply)
                return;
            visitedDepth[stateKey] = ply;

            foreach (var move in XiangqiEngine.LegalMoves(position, side))
            {
                var next = (char[])position.Clone();
                next[move.To] = next[move.From];
                next[move.From] = '\0';
                Search(next, -side, ply + 1);
                if (found)
                    return;
            }
        }

        if (expectedFirstSide is 0 or 1)
            Search((char[])previous.Clone(), 1, 0);
        if (!found && expectedFirstSide is 0 or -1)
            Search((char[])previous.Clone(), -1, 0);
        return found || searchLimitReached;
    }

    private static int CountOccupancyMismatches(char[] position, bool[] occupiedSquares)
    {
        var mismatchCount = 0;
        for (var square = 0; square < 90; square++)
            if ((position[square] != '\0') != occupiedSquares[square])
                mismatchCount++;
        return mismatchCount;
    }

    internal static bool TryFindSingleMissingOpeningPiece(
        bool[] occupiedSquares,
        out int missingSquare)
    {
        missingSquare = -1;
        if (occupiedSquares.Length != 90)
            return false;

        var startingPosition = XiangqiEngine.StartingPosition();
        var candidateSquare = -1;
        for (var square = 0; square < startingPosition.Length; square++)
        {
            var expectedOccupied = startingPosition[square] != '\0';
            if (!expectedOccupied && occupiedSquares[square])
                return false;
            if (!expectedOccupied || occupiedSquares[square])
                continue;
            if (candidateSquare >= 0 ||
                char.ToUpperInvariant(startingPosition[square]) == 'K')
                return false;
            candidateSquare = square;
        }

        if (candidateSquare < 0)
            return false;
        missingSquare = candidateSquare;
        return true;
    }
}
