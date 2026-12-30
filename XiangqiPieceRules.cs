namespace ChinaChessAssistant;

internal static class XiangqiPieceRules
{
    public static bool IsValidSquare(char piece, int square)
    {
        if ((uint)square >= 90)
            return false;

        var isBottomSide = char.IsUpper(piece);
        var row = square / 9;
        var col = square % 9;
        return char.ToUpperInvariant(piece) switch
        {
            'K' => IsInPalace(row, col, isBottomSide),
            'A' => IsAdvisorSquare(row, col, isBottomSide),
            'E' => IsElephantSquare(row, col, isBottomSide),
            'P' => isBottomSide ? row <= 6 : row >= 3,
            'H' or 'R' or 'C' => true,
            _ => false
        };
    }

    private static bool IsInPalace(int row, int col, bool isBottomSide) =>
        col is >= 3 and <= 5 && (isBottomSide ? row is >= 7 and <= 9 : row is >= 0 and <= 2);

    private static bool IsAdvisorSquare(int row, int col, bool isBottomSide)
    {
        if (!IsInPalace(row, col, isBottomSide))
            return false;

        var palaceRow = isBottomSide ? row - 7 : row;
        return palaceRow == 1
            ? col == 4
            : (palaceRow is 0 or 2) && (col is 3 or 5);
    }

    private static bool IsElephantSquare(int row, int col, bool isBottomSide)
    {
        var distanceFromHome = isBottomSide ? 9 - row : row;
        return distanceFromHome switch
        {
            0 or 4 => col is 2 or 6,
            2 => col is 0 or 4 or 8,
            _ => false
        };
    }
}
