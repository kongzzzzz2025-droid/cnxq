using System.IO;
using System.Security.Cryptography;

namespace ChinaChessAssistant;

internal sealed record AppDataCleanupResult(
    int DeletedFiles,
    long DeletedBytes,
    IReadOnlyList<string> Failures);

internal sealed record AppDataInitializationResult(AppDataCleanupResult Cleanup);

internal static class AppDataStorage
{
    private const string LegacyMigrationMarker = ".legacy-localappdata-migrated";

    private static readonly string[] ProtectedRelativePaths =
    [
        "engine-settings.json",
        "license-state.json",
        Path.Combine("Updates", "installed-manifest.json"),
        Path.Combine("Updates", "last-update-actions.json"),
        LegacyMigrationMarker
    ];

    public static string DataDirectory => Path.Combine(AppContext.BaseDirectory, "Data");
    public static string DiagnosticsDirectory => Path.Combine(DataDirectory, "Diagnostics");
    public static string RecognitionSamplesDirectory => Path.Combine(DataDirectory, "RecognitionSamples");
    public static string UpdatesDirectory => Path.Combine(DataDirectory, "Updates");
    public static string InstalledReleaseManifestPath =>
        Path.Combine(UpdatesDirectory, "installed-manifest.json");
    public static string LastUpdateActionsPath =>
        Path.Combine(UpdatesDirectory, "last-update-actions.json");
    public static string ScreenshotsDirectory => Path.Combine(DataDirectory, "Screenshots");
    public static string TemporaryDirectory => Path.Combine(DataDirectory, "Temp");
    public static string EngineSettingsPath => Path.Combine(DataDirectory, "engine-settings.json");
    public static string PositionRecordPath => Path.Combine(DataDirectory, "last-confirmed-position.json");
    public static string BoardScanLogPath => Path.Combine(DiagnosticsDirectory, "board-scan.log");

    public static AppDataInitializationResult Initialize(
        string? dataDirectory = null,
        string? legacyDirectory = null,
        DateTime? nowUtc = null,
        bool cleanupExpiredData = true)
    {
        var root = Path.GetFullPath(dataDirectory ?? DataDirectory);
        var legacyRoot = Path.GetFullPath(legacyDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ChinaChessAssistant"));

        Directory.CreateDirectory(root);
        MigrateLegacyData(root, legacyRoot);
        foreach (var directory in new[]
                 {
                     "Diagnostics",
                     "RecognitionSamples",
                     "Updates",
                     "Screenshots",
                     "Temp"
                 })
            Directory.CreateDirectory(Path.Combine(root, directory));

        var cleanup = cleanupExpiredData
            ? CleanupExpiredFiles(
                root,
                nowUtc ?? DateTime.UtcNow,
                TimeSpan.FromDays(2),
                ProtectedRelativePaths)
            : new AppDataCleanupResult(0, 0, Array.Empty<string>());
        return new AppDataInitializationResult(cleanup);
    }

    public static AppDataCleanupResult CleanupExpiredData(DateTime? nowUtc = null) =>
        CleanupExpiredFiles(
            DataDirectory,
            nowUtc ?? DateTime.UtcNow,
            TimeSpan.FromDays(2),
            ProtectedRelativePaths);

    internal static AppDataCleanupResult CleanupExpiredFiles(
        string rootDirectory,
        DateTime nowUtc,
        TimeSpan retention,
        IReadOnlyCollection<string>? protectedRelativePaths = null)
    {
        if (retention < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(retention));

        var root = Path.GetFullPath(rootDirectory);
        if (!Directory.Exists(root))
            return new AppDataCleanupResult(0, 0, Array.Empty<string>());
        EnsureNotReparsePoint(root);

        var protectedPaths = new HashSet<string>(
            protectedRelativePaths ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
        var cutoffUtc = nowUtc.ToUniversalTime() - retention;
        var (files, directories) = EnumerateTree(root);
        var deletedFiles = 0;
        long deletedBytes = 0;
        var failures = new List<string>();

        foreach (var file in files)
        {
            var relativePath = Path.GetRelativePath(root, file);
            if (protectedPaths.Contains(relativePath))
                continue;

            try
            {
                if (!File.Exists(file))
                    continue;

                var fileInfo = new FileInfo(file);
                if (fileInfo.LastWriteTimeUtc >= cutoffUtc)
                    continue;

                var fileLength = fileInfo.Length;
                File.Delete(file);
                deletedFiles++;
                deletedBytes += fileLength;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException)
            {
                failures.Add($"{relativePath}: {ex.Message}");
            }
        }

        foreach (var directory in directories.OrderByDescending(path => path.Length))
        {
            try
            {
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    Directory.Delete(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                       System.Security.SecurityException)
            {
                failures.Add($"{Path.GetRelativePath(root, directory)}: {ex.Message}");
            }
        }

        return new AppDataCleanupResult(deletedFiles, deletedBytes, failures);
    }

    private static void MigrateLegacyData(string dataRoot, string legacyRoot)
    {
        var markerPath = Path.Combine(dataRoot, LegacyMigrationMarker);
        if (File.Exists(markerPath))
            return;

        EnsureNotReparsePoint(dataRoot);
        if (Directory.Exists(legacyRoot))
        {
            EnsureNotReparsePoint(legacyRoot);
            var (files, _) = EnumerateTree(legacyRoot, dataRoot);
            foreach (var sourcePath in files)
            {
                var relativePath = Path.GetRelativePath(legacyRoot, sourcePath);
                var destinationPath = Path.GetFullPath(Path.Combine(dataRoot, relativePath));
                if (!IsWithinDirectory(dataRoot, destinationPath))
                    throw new IOException("Legacy data migration resolved a file outside the application data directory.");
                if (File.Exists(destinationPath))
                    continue;

                var destinationDirectory = Path.GetDirectoryName(destinationPath)
                    ?? throw new IOException("Unable to resolve the migrated file directory.");
                Directory.CreateDirectory(destinationDirectory);
                CopyAndVerify(sourcePath, destinationPath);
            }
        }

        File.WriteAllText(markerPath, $"Migration completed at {DateTime.UtcNow:O}");
    }

    private static void CopyAndVerify(string sourcePath, string destinationPath)
    {
        var temporaryPath = destinationPath + $".{Guid.NewGuid():N}.migrating";
        try
        {
            File.Copy(sourcePath, temporaryPath, overwrite: false);
            using (var source = File.OpenRead(sourcePath))
            using (var copy = File.OpenRead(temporaryPath))
            {
                if (source.Length != copy.Length ||
                    !CryptographicOperations.FixedTimeEquals(
                        SHA256.HashData(source),
                        SHA256.HashData(copy)))
                    throw new IOException($"Legacy data verification failed for {sourcePath}.");
            }

            File.Move(temporaryPath, destinationPath);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static (List<string> Files, List<string> Directories) EnumerateTree(
        string root,
        string? excludedDirectory = null)
    {
        var files = new List<string>();
        var directories = new List<string>();
        var pendingDirectories = new Stack<string>();
        pendingDirectories.Push(root);

        while (pendingDirectories.Count > 0)
        {
            var currentDirectory = pendingDirectories.Pop();
            foreach (var entry in Directory.EnumerateFileSystemEntries(currentDirectory))
            {
                var fullPath = Path.GetFullPath(entry);
                if (excludedDirectory is not null &&
                    IsWithinDirectory(excludedDirectory, fullPath))
                    continue;

                var attributes = File.GetAttributes(fullPath);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    continue;

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    directories.Add(fullPath);
                    pendingDirectories.Push(fullPath);
                }
                else
                    files.Add(fullPath);
            }
        }

        return (files, directories);
    }

    private static bool IsWithinDirectory(string root, string path)
    {
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedPath = Path.GetFullPath(path);
        return normalizedPath.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
               normalizedPath.StartsWith(
                   normalizedRoot + Path.DirectorySeparatorChar,
                   StringComparison.OrdinalIgnoreCase) ||
               normalizedPath.StartsWith(
                   normalizedRoot + Path.AltDirectorySeparatorChar,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureNotReparsePoint(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Application data directory cannot be a reparse point: {directory}");
    }
}
