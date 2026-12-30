using System.IO;
using System.Text.Json;

namespace ChinaChessAssistant;

internal sealed record SavedPositionRecord(
    string Board,
    int SideToMove,
    bool BottomSideIsBlack,
    DateTime SavedAtUtc,
    IReadOnlyList<SavedPositionNode>? History = null);

internal sealed record SavedPositionNode(
    string Board,
    int SideToMove,
    long Version,
    ChessMove? LastMove);

internal sealed class PositionRecordStore
{
    internal const int MaximumHistoryNodes = 512;

    private readonly string path;

    public PositionRecordStore(string? path = null)
    {
        this.path = path ?? AppDataStorage.PositionRecordPath;
    }

    public SavedPositionRecord? Load()
    {
        if (!File.Exists(path))
            return null;

        var record = JsonSerializer.Deserialize<SavedPositionRecord>(File.ReadAllText(path))
            ?? throw new InvalidDataException("The saved position record is empty.");
        Validate(record);
        ValidateHistoryTransitions(record);
        return record;
    }

    public SavedPositionRecord Save(
        char[] board,
        int sideToMove,
        bool bottomSideIsBlack,
        IReadOnlyList<SavedPositionNode>? history = null)
    {
        if (board.Length != 90 || board.Any(piece => piece != '\0' && !"KAEHRCPkaehrcp".Contains(piece)))
            throw new ArgumentException("A saved Xiangqi board must contain exactly 90 valid squares.", nameof(board));
        if (sideToMove is not (-1 or 0 or 1))
            throw new ArgumentOutOfRangeException(nameof(sideToMove));

        var record = new SavedPositionRecord(
            new string(board.Select(piece => piece == '\0' ? '.' : piece).ToArray()),
            sideToMove,
            bottomSideIsBlack,
            DateTime.UtcNow,
            history?.ToArray());
        Validate(record);
        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("The saved position path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(
            directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(record));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
        return record;
    }

    public void Clear() => File.Delete(path);

    public static char[] DecodeBoard(string? encodedBoard)
    {
        if (encodedBoard is null || encodedBoard.Length != 90 ||
            encodedBoard.Any(piece => piece != '.' && !"KAEHRCPkaehrcp".Contains(piece)))
            throw new InvalidDataException("The saved position record contains an invalid board.");
        return encodedBoard.Select(piece => piece == '.' ? '\0' : piece).ToArray();
    }

    private static void Validate(SavedPositionRecord record)
    {
        _ = DecodeBoard(record.Board);
        if (record.SideToMove is not (-1 or 0 or 1))
            throw new InvalidDataException("The saved position record contains an invalid side to move.");
        if (record.History is not { } history)
            return;
        if (history.Count is 0 || history.Count > MaximumHistoryNodes)
            throw new InvalidDataException("The saved position history has an invalid number of entries.");

        long previousVersion = 0;
        foreach (var node in history)
        {
            _ = DecodeBoard(node.Board);
            if (node.SideToMove is not (-1 or 0 or 1) ||
                node.Version <= previousVersion ||
                node.LastMove is ChessMove move &&
                (move.From is < 0 or >= 90 || move.To is < 0 or >= 90 || move.From == move.To))
                throw new InvalidDataException("The saved position history contains an invalid entry.");
            previousVersion = node.Version;
        }

        var latest = history[^1];
        if (latest.Board != record.Board || latest.SideToMove != record.SideToMove)
            throw new InvalidDataException("The saved position history does not end at the saved position.");
    }

    private static void ValidateHistoryTransitions(SavedPositionRecord record)
    {
        if (record.History is not { } history)
            return;

        for (var index = 1; index < history.Count; index++)
        {
            var node = history[index];
            if (node.LastMove is not ChessMove lastMove)
                continue;

            var previousBoard = DecodeBoard(history[index - 1].Board);
            var currentBoard = DecodeBoard(node.Board);
            if (!XiangqiEngine.TryFindLegalMove(
                    previousBoard, currentBoard, out _, out var actualMove) ||
                actualMove != lastMove)
                throw new InvalidDataException(
                    "The saved position history contains a move that does not match its adjacent boards.");
        }
    }
}
