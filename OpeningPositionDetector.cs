namespace ChinaChessAssistant;

internal static class OpeningPositionDetector
{
    internal const int MaximumMissingOpeningPieces = 6;
    internal const int MaximumExtraOpeningOccupancies = 2;

    internal static bool MatchesOpeningOccupancy(bool[] occupiedSquares)
        => MatchesOccupancy(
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
}
