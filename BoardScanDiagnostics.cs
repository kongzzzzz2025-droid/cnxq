using System.Diagnostics;
using System.IO;
using System.Text;

namespace ChinaChessAssistant;

internal sealed class BoardScanDiagnostics
{
    private const int DefaultMaximumBytes = 512 * 1024;
    private readonly object gate = new();
    private readonly Dictionary<string, DateTime> lastThrottledWrites = new(StringComparer.Ordinal);
    private readonly string path;
    private readonly int maximumBytes;
    private string? writeFailure;
    private bool disabled;

    public string LogPath => path;

    public BoardScanDiagnostics(
        string? path = null,
        int maximumBytes = DefaultMaximumBytes,
        bool enabled = true)
    {
        if (maximumBytes < 128)
            throw new ArgumentOutOfRangeException(nameof(maximumBytes));

        this.path = path ?? AppDataStorage.BoardScanLogPath;
        this.maximumBytes = maximumBytes;
        disabled = !enabled;
    }

    public void Write(string eventName, string details)
    {
        var entry = $"{DateTime.UtcNow:O}|{Sanitize(eventName)}|{Sanitize(details)}{Environment.NewLine}";
        var bytes = Encoding.UTF8.GetBytes(entry);
        if (bytes.Length > maximumBytes)
        {
            var start = bytes.Length - maximumBytes;
            while (start < bytes.Length && (bytes[start] & 0xC0) == 0x80)
                start++;
            bytes = bytes[start..];
        }

        lock (gate)
        {
            if (disabled)
                return;

            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                var currentLength = File.Exists(path) ? new FileInfo(path).Length : 0;
                if (currentLength + bytes.Length > maximumBytes)
                    File.WriteAllBytes(path, bytes);
                else
                {
                    using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                    stream.Write(bytes);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException or ArgumentException or
                                       NotSupportedException)
            {
                disabled = true;
                writeFailure = $"{ex.GetType().Name}: {ex.Message}";
                Trace.TraceError($"Board scan diagnostics could not write '{path}': {writeFailure}");
            }
        }
    }

    public void WriteThrottled(
        string key,
        TimeSpan minimumInterval,
        string eventName,
        string details)
    {
        lock (gate)
        {
            if (disabled)
                return;
            if (lastThrottledWrites.TryGetValue(key, out var previousWrite) &&
                DateTime.UtcNow - previousWrite < minimumInterval)
                return;
            lastThrottledWrites[key] = DateTime.UtcNow;
        }

        Write(eventName, details);
    }

    public string? TakeWriteFailure()
    {
        lock (gate)
        {
            var failure = writeFailure;
            writeFailure = null;
            return failure;
        }
    }

    private static string Sanitize(string value)
    {
        var sanitized = value.Replace('\r', ' ').Replace('\n', ' ').Replace('|', '/');
        return sanitized.Length <= 1024 ? sanitized : sanitized[..1024];
    }
}
