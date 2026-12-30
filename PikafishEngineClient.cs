using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Channels;

namespace ChinaChessAssistant;

internal sealed record PikafishAnalysisResult(ChessMove? BestMove, int? Depth, string? Score);
internal sealed record PikafishPositionHistory(
    char[] InitialBoard,
    int InitialSideToMove,
    IReadOnlyList<ChessMove> Moves);

internal sealed class PikafishEngineException(string message, Exception? innerException = null)
    : Exception(message, innerException);

internal static class PikafishPositionFormat
{
    public static string ToFen(char[] board, int sideToMove)
    {
        if (board.Length != 90 || sideToMove is not (1 or -1))
            throw new ArgumentException("Pikafish requires a 90-square board and a known side to move.");

        var ranks = new string[10];
        for (var row = 0; row < 10; row++)
        {
            var rank = new StringBuilder(9);
            var emptySquares = 0;
            for (var col = 0; col < 9; col++)
            {
                var piece = board[row * 9 + col];
                if (piece == '\0')
                {
                    emptySquares++;
                    continue;
                }

                if (emptySquares > 0)
                {
                    rank.Append(emptySquares);
                    emptySquares = 0;
                }
                rank.Append(ToFenPiece(piece));
            }

            if (emptySquares > 0)
                rank.Append(emptySquares);
            ranks[row] = rank.ToString();
        }

        return $"{string.Join('/', ranks)} {(sideToMove == 1 ? 'w' : 'b')} - - 0 1";
    }

    public static ChessMove? ParseBestMove(string? value)
    {
        if (value is "(none)" or "0000")
            return null;
        if (value is null || value.Length != 4 ||
            value[0] is < 'a' or > 'i' || value[2] is < 'a' or > 'i' ||
            value[1] is < '0' or > '9' || value[3] is < '0' or > '9')
            throw new FormatException("Pikafish returned an invalid UCI move.");

        var from = (9 - (value[1] - '0')) * 9 + value[0] - 'a';
        var to = (9 - (value[3] - '0')) * 9 + value[2] - 'a';
        if (from == to)
            throw new FormatException("Pikafish returned a move to the same square.");
        return new ChessMove(from, to);
    }

    public static string ToUciMove(ChessMove move)
    {
        if (move.From is < 0 or >= 90 || move.To is < 0 or >= 90 || move.From == move.To)
            throw new ArgumentOutOfRangeException(nameof(move));
        return $"{(char)('a' + move.From % 9)}{9 - move.From / 9}" +
               $"{(char)('a' + move.To % 9)}{9 - move.To / 9}";
    }

    public static string ToPositionCommand(
        char[] board,
        int sideToMove,
        PikafishPositionHistory? history = null)
    {
        if (history is null || history.Moves.Count == 0)
            return $"position fen {ToFen(board, sideToMove)}";
        if (!IsValidPosition(history.InitialBoard) ||
            history.InitialSideToMove is not (1 or -1))
            throw new ArgumentException("Pikafish history must start from a valid position.");

        var replay = (char[])history.InitialBoard.Clone();
        var replaySide = history.InitialSideToMove;
        foreach (var move in history.Moves)
        {
            if (!XiangqiEngine.LegalMoves(replay, replaySide).Contains(move))
                throw new ArgumentException("Pikafish history contains an illegal move.");
            replay[move.To] = replay[move.From];
            replay[move.From] = '\0';
            replaySide = -replaySide;
        }

        if (replaySide != sideToMove || !replay.AsSpan().SequenceEqual(board))
            throw new ArgumentException("Pikafish history does not end at the requested position.");

        return $"position fen {ToFen(history.InitialBoard, history.InitialSideToMove)} moves " +
               string.Join(" ", history.Moves.Select(ToUciMove));
    }

    private static bool IsValidPosition(char[] board) =>
        board.Length == 90 && XiangqiEngine.IsValidPosition(board);

    private static char ToFenPiece(char piece)
    {
        var fenPiece = char.ToUpperInvariant(piece) switch
        {
            'K' => 'k',
            'A' => 'a',
            'E' => 'b',
            'H' => 'n',
            'R' => 'r',
            'C' => 'c',
            'P' => 'p',
            _ => throw new ArgumentException($"Unsupported Xiangqi piece code: {piece}.")
        };
        return char.IsUpper(piece) ? char.ToUpperInvariant(fenPiece) : fenPiece;
    }
}

internal static class PikafishEngineClient
{
    public static async Task<PikafishAnalysisResult> FindBestMoveAsync(
        string executablePath,
        char[] board,
        int sideToMove,
        int timeLimitMilliseconds,
        CancellationToken cancellationToken,
        params string[] arguments)
    {
        using var session = new PikafishEngineSession();
        return await session.FindBestMoveAsync(
            executablePath, board, sideToMove, timeLimitMilliseconds,
            cancellationToken, arguments: arguments).ConfigureAwait(false);
    }
}

internal sealed class PikafishEngineSession : IDisposable, IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SearchGracePeriod = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);
    private readonly SemaphoreSlim processGate = new(1, 1);
    private readonly CancellationTokenSource lifetimeCancellation = new();
    private readonly object disposeLock = new();
    private readonly StringBuilder errorOutput = new();
    private readonly object errorOutputLock = new();
    private Process? process;
    private Channel<string>? standardOutput;
    private string? activeExecutablePath;
    private string[] activeArguments = Array.Empty<string>();
    private Task? disposeTask;
    private int disposed;

    public Task<PikafishAnalysisResult> FindBestMoveAsync(
        string executablePath,
        char[] board,
        int sideToMove,
        int timeLimitMilliseconds,
        CancellationToken cancellationToken,
        Action<PikafishAnalysisResult>? progress = null,
        params string[] arguments) =>
        FindBestMoveCoreAsync(
            executablePath, board, sideToMove, timeLimitMilliseconds, cancellationToken,
            null, null, null, progress, arguments);

    public Task<PikafishAnalysisResult> FindBestMoveAsync(
        string executablePath,
        char[] board,
        int sideToMove,
        int timeLimitMilliseconds,
        CancellationToken cancellationToken,
        PikafishPositionHistory? history,
        Action<PikafishAnalysisResult>? progress = null,
        params string[] arguments) =>
        FindBestMoveCoreAsync(
            executablePath, board, sideToMove, timeLimitMilliseconds, cancellationToken,
            null, history, null, progress, arguments);

    public Task<PikafishAnalysisResult> FindBestMoveAsync(
        string executablePath,
        char[] board,
        int sideToMove,
        int timeLimitMilliseconds,
        CancellationToken cancellationToken,
        PikafishPositionHistory? history,
        int maximumDepth,
        Action<PikafishAnalysisResult>? progress = null,
        params string[] arguments) =>
        FindBestMoveCoreAsync(
            executablePath, board, sideToMove, timeLimitMilliseconds, cancellationToken,
            null, history, maximumDepth, progress, arguments);

    public Task<PikafishAnalysisResult> FindBestMoveAsync(
        string executablePath,
        char[] board,
        int sideToMove,
        int timeLimitMilliseconds,
        CancellationToken cancellationToken,
        IReadOnlyCollection<ChessMove> rootMoves,
        Action<PikafishAnalysisResult>? progress = null,
        params string[] arguments) =>
        FindBestMoveCoreAsync(
            executablePath, board, sideToMove, timeLimitMilliseconds, cancellationToken,
            rootMoves, null, null, progress, arguments);

    public Task<PikafishAnalysisResult> FindBestMoveAsync(
        string executablePath,
        char[] board,
        int sideToMove,
        int timeLimitMilliseconds,
        CancellationToken cancellationToken,
        IReadOnlyCollection<ChessMove> rootMoves,
        PikafishPositionHistory? history,
        Action<PikafishAnalysisResult>? progress = null,
        params string[] arguments) =>
        FindBestMoveCoreAsync(
            executablePath, board, sideToMove, timeLimitMilliseconds, cancellationToken,
            rootMoves, history, null, progress, arguments);

    private async Task<PikafishAnalysisResult> FindBestMoveCoreAsync(
        string executablePath,
        char[] board,
        int sideToMove,
        int timeLimitMilliseconds,
        CancellationToken cancellationToken,
        IReadOnlyCollection<ChessMove>? rootMoves,
        PikafishPositionHistory? history,
        int? maximumDepth,
        Action<PikafishAnalysisResult>? progress,
        string[] arguments)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("A Pikafish executable path is required.", nameof(executablePath));
        if (!File.Exists(executablePath))
            throw new PikafishEngineException($"找不到 Pikafish 程序：{executablePath}");
        if (!XiangqiEngine.IsValidPosition(board) || sideToMove is not (1 or -1))
            throw new ArgumentException("Pikafish requires a valid Xiangqi position and known side to move.");
        if (timeLimitMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeLimitMilliseconds));
        if (maximumDepth is <= 0 or > 64)
            throw new ArgumentOutOfRangeException(nameof(maximumDepth));
        if (rootMoves is not null)
        {
            var legalMoves = XiangqiEngine.LegalMoves(board, sideToMove);
            if (rootMoves.Count == 0 || rootMoves.Any(move => !legalMoves.Contains(move)))
                throw new ArgumentException(
                    "Pikafish root moves must contain legal moves.", nameof(rootMoves));
        }

        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, lifetimeCancellation.Token);
        var sessionCancellationToken = linkedCancellation.Token;
        await processGate.WaitAsync(sessionCancellationToken).ConfigureAwait(false);
        var searchStarted = false;
        try
        {
            sessionCancellationToken.ThrowIfCancellationRequested();
            await EnsureStartedAsync(
                executablePath, arguments, sessionCancellationToken).ConfigureAwait(false);
            var activeProcess = process
                ?? throw new PikafishEngineException("Pikafish 进程尚未启动。");

            await SendCommandAsync(
                activeProcess,
                PikafishPositionFormat.ToPositionCommand(board, sideToMove, history),
                sessionCancellationToken).ConfigureAwait(false);
            var searchMoves = rootMoves is null
                ? string.Empty
                : $"searchmoves {string.Join(" ", rootMoves.Select(PikafishPositionFormat.ToUciMove))} ";
            var depthLimit = maximumDepth is int depthLimitValue
                ? $"depth {depthLimitValue} "
                : string.Empty;
            await SendCommandAsync(
                activeProcess, $"go {searchMoves}{depthLimit}movetime {timeLimitMilliseconds}",
                sessionCancellationToken)
                .ConfigureAwait(false);
            searchStarted = true;

            using var searchTimeout =
                CancellationTokenSource.CreateLinkedTokenSource(sessionCancellationToken);
            searchTimeout.CancelAfter(
                TimeSpan.FromMilliseconds(timeLimitMilliseconds) + SearchGracePeriod);
            int? depth = null;
            int? reportedDepth = null;
            string? score = null;
            ChessMove? reportedMove = null;
            while (true)
            {
                var line = await ReadLineAsync(searchTimeout.Token).ConfigureAwait(false);
                if (line is null)
                    throw CreateProcessEndedException(activeProcess);
                if (line.StartsWith("info ", StringComparison.Ordinal))
                {
                    var pvMove = ReadSearchInfo(line, ref depth, ref score);
                    if (pvMove is ChessMove move &&
                        (depth != reportedDepth || move != reportedMove))
                    {
                        reportedDepth = depth;
                        reportedMove = move;
                        progress?.Invoke(new PikafishAnalysisResult(move, depth, score));
                    }
                }
                if (!line.StartsWith("bestmove ", StringComparison.Ordinal))
                    continue;

                var moveText = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Skip(1)
                    .FirstOrDefault();
                try
                {
                    return new PikafishAnalysisResult(
                        PikafishPositionFormat.ParseBestMove(moveText), depth, score);
                }
                catch (FormatException ex)
                {
                    throw new PikafishEngineException(
                        $"Pikafish 返回的着法无法解析：{line}{GetErrorDetails()}",
                        ex);
                }
            }
        }
        catch (OperationCanceledException) when (sessionCancellationToken.IsCancellationRequested)
        {
            if (searchStarted)
            {
                if (!await StopSearchAsync().ConfigureAwait(false))
                    StopCurrentProcess();
            }
            else
                StopCurrentProcess();
            throw;
        }
        catch (OperationCanceledException ex)
        {
            if (searchStarted)
            {
                if (!await StopSearchAsync().ConfigureAwait(false))
                    StopCurrentProcess();
            }
            else
                StopCurrentProcess();
            throw new PikafishEngineException(
                $"Pikafish 在规定时间内没有返回着法。{GetErrorDetails()}",
                ex);
        }
        catch (PikafishEngineException)
        {
            StopCurrentProcess();
            throw;
        }
        catch (Exception ex) when (
            ex is IOException or InvalidOperationException or Win32Exception or ChannelClosedException)
        {
            StopCurrentProcess();
            throw new PikafishEngineException(
                $"Pikafish 通信失败：{ex.Message}{GetErrorDetails()}",
                ex);
        }
        finally
        {
            processGate.Release();
        }
    }

    private async Task EnsureStartedAsync(
        string executablePath,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        var fullPath = Path.GetFullPath(executablePath);
        if (process is { HasExited: false } &&
            string.Equals(activeExecutablePath, fullPath, StringComparison.OrdinalIgnoreCase) &&
            activeArguments.SequenceEqual(arguments, StringComparer.Ordinal))
            return;

        StopCurrentProcess();
        var output = Channel.CreateUnbounded<string>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var startInfo = new ProcessStartInfo
        {
            FileName = fullPath,
            WorkingDirectory = Path.GetDirectoryName(fullPath)
                ?? throw new PikafishEngineException("无法确定 Pikafish 程序所在目录。"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        var startedProcess = new Process { StartInfo = startInfo };
        startedProcess.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null)
                output.Writer.TryComplete();
            else
                output.Writer.TryWrite(eventArgs.Data);
        };
        startedProcess.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is null) return;
            lock (errorOutputLock)
            {
                if (errorOutput.Length > 4096)
                    errorOutput.Clear();
                errorOutput.AppendLine(eventArgs.Data);
            }
        };

        try
        {
            lock (errorOutputLock)
                errorOutput.Clear();
            cancellationToken.ThrowIfCancellationRequested();
            if (!startedProcess.Start())
                throw new PikafishEngineException("无法启动 Pikafish 程序。");

            process = startedProcess;
            standardOutput = output;
            activeExecutablePath = fullPath;
            activeArguments = (string[])arguments.Clone();
            startedProcess.BeginOutputReadLine();
            startedProcess.BeginErrorReadLine();

            await SendCommandAsync(startedProcess, "uci", cancellationToken).ConfigureAwait(false);
            await ReadUntilAsync(
                output, "uciok", HandshakeTimeout, cancellationToken).ConfigureAwait(false);
            var searchThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 8);
            await SendCommandAsync(
                startedProcess, $"setoption name Threads value {searchThreads}", cancellationToken)
                .ConfigureAwait(false);
            await SendCommandAsync(
                startedProcess, "setoption name Hash value 128", cancellationToken)
                .ConfigureAwait(false);
            await SendCommandAsync(startedProcess, "isready", cancellationToken).ConfigureAwait(false);
            await ReadUntilAsync(
                output, "readyok", HandshakeTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (ReferenceEquals(process, startedProcess))
                StopCurrentProcess();
            else
                startedProcess.Dispose();
            throw;
        }
    }

    private async Task<bool> StopSearchAsync()
    {
        var activeProcess = process;
        var output = standardOutput;
        if (activeProcess is null || output is null || activeProcess.HasExited)
            return false;

        try
        {
            await SendCommandAsync(activeProcess, "stop", CancellationToken.None).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(StopTimeout);
            while (true)
            {
                var line = await ReadLineAsync(output, timeout.Token).ConfigureAwait(false);
                if (line is null)
                    return false;
                if (line.StartsWith("bestmove ", StringComparison.Ordinal))
                    return true;
            }
        }
        catch (Exception ex) when (
            ex is OperationCanceledException or IOException or InvalidOperationException or
                  Win32Exception or ChannelClosedException)
        {
            return false;
        }
    }

    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken) =>
        await ReadLineAsync(
            standardOutput ?? throw new PikafishEngineException("Pikafish 输出流不可用。"),
            cancellationToken).ConfigureAwait(false);

    private static async Task<string?> ReadLineAsync(
        Channel<string> output,
        CancellationToken cancellationToken)
    {
        try
        {
            return await output.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    private async Task ReadUntilAsync(
        Channel<string> output,
        string expectedLine,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            while (true)
            {
                var line = await ReadLineAsync(output, timeoutSource.Token).ConfigureAwait(false);
                if (line is null)
                    throw new PikafishEngineException(
                        $"Pikafish 在返回 {expectedLine} 前结束。");
                if (line.Equals(expectedLine, StringComparison.Ordinal))
                    return;
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PikafishEngineException(
                $"Pikafish 初始化超时，没有返回 {expectedLine}。{GetErrorDetails()}",
                ex);
        }
    }

    private static async Task SendCommandAsync(
        Process activeProcess,
        string command,
        CancellationToken cancellationToken)
    {
        await activeProcess.StandardInput.WriteLineAsync(command.AsMemory(), cancellationToken)
            .ConfigureAwait(false);
        await activeProcess.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ChessMove? ReadSearchInfo(
        string line,
        ref int? depth,
        ref string? score)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ChessMove? pvMove = null;
        for (var index = 1; index < parts.Length; index++)
        {
            if (index + 1 < parts.Length && parts[index] == "depth" &&
                int.TryParse(parts[index + 1], out var parsedDepth))
                depth = parsedDepth;
            else if (index + 2 < parts.Length && parts[index] == "score")
                score = $"{parts[index + 1]} {parts[index + 2]}";
            else if (index + 1 < parts.Length && parts[index] == "pv")
            {
                try
                {
                    pvMove = PikafishPositionFormat.ParseBestMove(parts[index + 1]);
                }
                catch (FormatException)
                {
                    pvMove = null;
                }
            }
        }

        return pvMove;
    }

    private PikafishEngineException CreateProcessEndedException(Process activeProcess)
    {
        var exitCode = activeProcess.HasExited ? $"（退出码 {activeProcess.ExitCode}）" : string.Empty;
        return new PikafishEngineException(
            $"Pikafish 在返回分析结果前结束{exitCode}。{GetErrorDetails()}");
    }

    private string GetErrorDetails()
    {
        lock (errorOutputLock)
            return errorOutput.Length == 0 ? string.Empty : $" 引擎信息：{errorOutput.ToString().Trim()}";
    }

    private void StopCurrentProcess()
    {
        var activeProcess = process;
        process = null;
        standardOutput = null;
        activeExecutablePath = null;
        activeArguments = Array.Empty<string>();
        if (activeProcess is null)
            return;

        try
        {
            if (!activeProcess.HasExited)
            {
                activeProcess.Kill(entireProcessTree: true);
                activeProcess.WaitForExit(2000);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception) when (HasExitedOrIsUnavailable(activeProcess))
        {
        }
        finally
        {
            activeProcess.Dispose();
        }
    }

    private static bool HasExitedOrIsUnavailable(Process activeProcess)
    {
        try
        {
            return activeProcess.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    public async Task StopAsync()
    {
        await processGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(StopCurrentProcess).ConfigureAwait(false);
        }
        finally
        {
            processGate.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (disposeLock)
        {
            if (disposeTask is null)
            {
                Volatile.Write(ref disposed, 1);
                lifetimeCancellation.Cancel();
                disposeTask = StopAndDisposeAsync();
            }

            return new ValueTask(disposeTask);
        }
    }

    private async Task StopAndDisposeAsync()
    {
        await processGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(StopCurrentProcess).ConfigureAwait(false);
        }
        finally
        {
            processGate.Release();
        }
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
