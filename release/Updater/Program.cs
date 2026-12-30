using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;

namespace ChinaChessUpdater;

internal sealed record ManifestFile(string Path, string Sha256, long Size, string Url);
internal sealed record ReleaseManifest(
    string BaseVersion,
    string Version,
    string ReleaseNotes,
    ManifestFile[] Files,
    string[] DeletedFiles);
internal sealed record InstalledReleaseManifest(string Version);
internal sealed record UpdateActionRecord(
    string FromVersion,
    string ToVersion,
    DateTimeOffset RecordedAtUtc,
    string[] AddedFiles,
    string[] UpdatedFiles,
    string[] DeletedFiles);

internal static class Program
{
    internal sealed record FileChange(string Path, string Destination, string? StagedPath, string? BackupPath);

    [STAThread]
    private static int Main(string[] args)
    {
        string? installRoot = null;
        string? stageRoot = null;
        IReadOnlyList<FileChange>? appliedChanges = null;
        try
        {
            if (args.Length != 5 || args[0] != "--apply")
                throw new InvalidDataException("The update helper received invalid arguments.");

            var processId = int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture);
            installRoot = Path.GetFullPath(args[2]);
            stageRoot = Path.GetFullPath(args[3]);
            var installedManifestPath = Path.GetFullPath(args[4]);
            ValidateRoots(installRoot, stageRoot, installedManifestPath);
            WaitForProcessExit(processId);
            appliedChanges = ApplyUpdate(installRoot, stageRoot, installedManifestPath);
            try
            {
                StartApplication(installRoot);
            }
            catch (Exception startException)
            {
                var rollbackFailures = RollBack(appliedChanges);
                appliedChanges = null;
                if (rollbackFailures.Count > 0)
                    throw new AggregateException(
                        "The updated application could not start and rollback was incomplete.",
                        new[] { startException }.Concat(rollbackFailures));

                try
                {
                    StartApplication(installRoot);
                }
                catch (Exception restartException)
                {
                    throw new AggregateException(
                        "The updated application could not start. Previous files were restored, but the application could not be restarted.",
                        startException,
                        restartException);
                }
                throw new InvalidOperationException(
                    "The updated application could not start. Previous files were restored and restarted.",
                    startException);
            }

            appliedChanges = null;
            try
            {
                Directory.Delete(stageRoot, recursive: true);
            }
            catch (Exception cleanupException) when (
                cleanupException is IOException or UnauthorizedAccessException or
                    System.Security.SecurityException)
            {
                MessageBox.Show(
                    $"更新已完成，但暂存文件未能清理。它们保留在：{Environment.NewLine}{stageRoot}{Environment.NewLine}{Environment.NewLine}{cleanupException.Message}",
                    "象棋助手更新提示",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            return 0;
        }
        catch (Exception exception)
        {
            if (appliedChanges is not null && installRoot is not null && stageRoot is not null &&
                Directory.Exists(stageRoot))
            {
                var rollbackFailures = RollBack(appliedChanges);
                if (rollbackFailures.Count > 0)
                    exception = new AggregateException(
                        "The update failed and one or more original files could not be restored.",
                        new[] { exception }.Concat(rollbackFailures));
            }
            MessageBox.Show(
                $"无法完成增量更新。已尝试恢复原文件。{Environment.NewLine}{Environment.NewLine}{exception.Message}",
                "象棋助手更新失败",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void ValidateRoots(string installRoot, string stageRoot, string installedManifestPath)
    {
        var updatesRoot = Path.GetFullPath(Path.Combine(installRoot, "Data", "Updates"));
        var expectedManifestPath = Path.GetFullPath(
            Path.Combine(updatesRoot, "installed-manifest.json"));
        if (!IsWithin(installRoot, updatesRoot) ||
            !IsWithin(updatesRoot, stageRoot) ||
            !string.Equals(
                installedManifestPath, expectedManifestPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update paths are outside the application update directory.");
        if (!Directory.Exists(installRoot) || !Directory.Exists(stageRoot))
            throw new DirectoryNotFoundException("The application or staged update directory is missing.");
    }

    private static void WaitForProcessExit(int processId)
    {
        if (processId <= 0 || processId == Environment.ProcessId)
            throw new InvalidDataException("The update helper received an invalid application process ID.");
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.WaitForExit((int)TimeSpan.FromMinutes(2).TotalMilliseconds))
                throw new TimeoutException("The assistant did not close within two minutes.");
        }
        catch (ArgumentException)
        {
            // The application exited before the helper began waiting.
        }
    }

    internal static IReadOnlyList<FileChange> ApplyUpdate(
        string installRoot, string stageRoot, string installedManifestPath)
    {
        var stagedManifestPath = Path.Combine(stageRoot, "release-manifest.json");
        var nextManifest = ReadManifest(stagedManifestPath);
        var previousManifest = File.Exists(installedManifestPath)
            ? ReadInstalledManifest(installedManifestPath)
            : throw new InvalidDataException("The installed release manifest is missing.");
        if (ParseVersion(nextManifest.BaseVersion) != ParseVersion(previousManifest.Version))
            throw new InvalidDataException(
                $"The update is based on {nextManifest.BaseVersion}, but the installed version is {previousManifest.Version}.");

        var changes = new List<FileChange>();
        var addedFiles = new List<string>();
        var updatedFiles = new List<string>();
        var deletedFiles = new List<string>();

        foreach (var file in nextManifest.Files)
        {
            var relativePath = ValidateRelativePath(file.Path);
            var destination = ResolveManagedPath(installRoot, relativePath);
            var stagedPath = ResolveManagedPath(Path.Combine(stageRoot, "files"), relativePath);
            if (!File.Exists(stagedPath))
                throw new InvalidDataException(
                    $"A required update file is missing from staging: {relativePath}");
            VerifyFile(stagedPath, file);
            changes.Add(new FileChange(relativePath, destination, stagedPath, null));
            if (File.Exists(destination))
                updatedFiles.Add(relativePath);
            else
                addedFiles.Add(relativePath);
        }

        foreach (var path in nextManifest.DeletedFiles)
        {
            var relativePath = ValidateRelativePath(path);
            deletedFiles.Add(relativePath);
            var destination = ResolveManagedPath(installRoot, relativePath);
            if (File.Exists(destination))
                changes.Add(new FileChange(relativePath, destination, null, null));
        }

        var actionRecord = new UpdateActionRecord(
            previousManifest.Version,
            nextManifest.Version,
            DateTimeOffset.UtcNow,
            addedFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray(),
            updatedFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray(),
            deletedFiles.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray());
        var stagedActionPath = Path.Combine(stageRoot, "update-actions.json");
        File.WriteAllText(
            stagedActionPath,
            JsonSerializer.Serialize(actionRecord, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = true
            }));
        var actionLogPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(installedManifestPath)
                ?? throw new InvalidDataException("The installed release manifest has no parent directory."),
            "last-update-actions.json"));
        if (!IsWithin(installRoot, actionLogPath))
            throw new InvalidDataException("The update action log path is outside the installation.");
        var actionLogRelativePath = Path.GetRelativePath(installRoot, actionLogPath)
            .Replace(Path.DirectorySeparatorChar, '/');

        var rollbackRoot = Path.Combine(stageRoot, "rollback");
        Directory.CreateDirectory(rollbackRoot);
        var applied = new List<FileChange>();
        var actionLogChange = new FileChange(
            actionLogRelativePath, actionLogPath, stagedActionPath, null);
        var manifestChange = new FileChange(
            "Data/Updates/installed-manifest.json",
            installedManifestPath,
            stagedManifestPath,
            null);
        try
        {
            foreach (var change in changes)
                applied.Add(ApplyFileChange(change, rollbackRoot, installRoot));
            applied.Add(ApplyFileChange(actionLogChange, rollbackRoot, installRoot));
            applied.Add(ApplyFileChange(manifestChange, rollbackRoot, installRoot));
        }
        catch (Exception applyException)
        {
            var rollbackFailures = RollBack(applied);
            if (rollbackFailures.Count > 0)
                throw new AggregateException(
                    "The update failed and one or more original files could not be restored.",
                    new[] { applyException }.Concat(rollbackFailures));
            throw;
        }

        return applied;
    }

    private static FileChange ApplyFileChange(
        FileChange change, string rollbackRoot, string installRoot)
    {
        EnsureNoReparsePoints(installRoot, change.Destination);
        var directory = Path.GetDirectoryName(change.Destination)
            ?? throw new InvalidDataException("An update file has no parent directory.");
        Directory.CreateDirectory(directory);
        EnsureNoReparsePoints(installRoot, change.Destination);

        string? backupPath = null;
        if (File.Exists(change.Destination))
        {
            backupPath = ResolveManagedPath(
                rollbackRoot, change.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
            File.Copy(change.Destination, backupPath, overwrite: false);
        }

        try
        {
            if (change.StagedPath is null)
                File.Delete(change.Destination);
            else
            {
                var temporaryPath = Path.Combine(
                    directory, $".{Path.GetFileName(change.Destination)}.{Guid.NewGuid():N}.updating");
                try
                {
                    File.Copy(change.StagedPath, temporaryPath, overwrite: false);
                    File.Move(temporaryPath, change.Destination, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
            }
        }
        catch (Exception applyException)
        {
            try
            {
                if (backupPath is not null && File.Exists(backupPath))
                    File.Copy(backupPath, change.Destination, overwrite: true);
                else if (File.Exists(change.Destination))
                    File.Delete(change.Destination);
            }
            catch (Exception rollbackException) when (
                rollbackException is IOException or UnauthorizedAccessException or
                    System.Security.SecurityException)
            {
                throw new AggregateException(
                    "A file update failed and its original file could not be restored.",
                    applyException,
                    rollbackException);
            }
            throw;
        }
        return change with { BackupPath = backupPath };
    }

    private static List<Exception> RollBack(IReadOnlyCollection<FileChange> changes)
    {
        var failures = new List<Exception>();
        foreach (var change in changes.Reverse())
        {
            try
            {
                if (change.BackupPath is not null && File.Exists(change.BackupPath))
                {
                    var directory = Path.GetDirectoryName(change.Destination)!;
                    Directory.CreateDirectory(directory);
                    var temporaryPath = Path.Combine(
                        directory, $".{Path.GetFileName(change.Destination)}.{Guid.NewGuid():N}.rollback");
                    try
                    {
                        File.Copy(change.BackupPath, temporaryPath, overwrite: false);
                        File.Move(temporaryPath, change.Destination, overwrite: true);
                    }
                    finally
                    {
                        if (File.Exists(temporaryPath))
                            File.Delete(temporaryPath);
                    }
                }
                else if (File.Exists(change.Destination))
                    File.Delete(change.Destination);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or
                    System.Security.SecurityException)
            {
                failures.Add(exception);
            }
        }
        return failures;
    }

    private static ReleaseManifest ReadManifest(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024)
            throw new InvalidDataException("A release manifest exceeds the 4 MiB limit.");
        var manifest = JsonSerializer.Deserialize<ReleaseManifest>(
                File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("A release manifest is empty.");
        if (string.IsNullOrWhiteSpace(manifest.ReleaseNotes) ||
            manifest.ReleaseNotes.Length > 4000 ||
            manifest.Files is null || manifest.DeletedFiles is null ||
            manifest.Files.Length + manifest.DeletedFiles.Length > 512)
            throw new InvalidDataException("A release manifest has an invalid file count.");
        var baseVersion = ParseVersion(manifest.BaseVersion);
        if (ParseVersion(manifest.Version) <= baseVersion)
            throw new InvalidDataException("A release manifest version must be newer than its base version.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalSize = 0;
        foreach (var file in manifest.Files)
        {
            if (file is null)
                throw new InvalidDataException("A release manifest contains an empty file entry.");
            var relativePath = ValidateRelativePath(file.Path);
            if (!paths.Add(relativePath) || file.Size < 0 ||
                file.Size > 1024L * 1024 * 1024 ||
                file.Size > 2L * 1024 * 1024 * 1024 - totalSize ||
                file.Sha256 is not { Length: 64 } ||
                !file.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("A release manifest contains an invalid file entry.");
            totalSize += file.Size;
        }
        foreach (var deletedFile in manifest.DeletedFiles)
        {
            var relativePath = ValidateRelativePath(deletedFile);
            if (!paths.Add(relativePath))
                throw new InvalidDataException("A release manifest contains duplicate paths.");
        }
        return manifest;
    }

    private static InstalledReleaseManifest ReadInstalledManifest(string path)
    {
        if (new FileInfo(path).Length > 4 * 1024 * 1024)
            throw new InvalidDataException("The installed release manifest exceeds the 4 MiB limit.");
        var manifest = JsonSerializer.Deserialize<InstalledReleaseManifest>(
                File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("The installed release manifest is empty.");
        _ = ParseVersion(manifest.Version);
        return manifest;
    }

    private static Version ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException("A release manifest has no version.");
        var parts = value.Split('.');
        if (parts.Length != 3 ||
            parts.Any(part => part.Length == 0 || part.Any(character => !char.IsAsciiDigit(character))) ||
            !Version.TryParse(value, out var version))
            throw new InvalidDataException("Release versions must use three numeric components.");
        return version;
    }

    private static string ValidateRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 240 || path.Contains('\\') ||
            Path.IsPathRooted(path) || path.Contains(':') ||
            path.Split('/').Any(part => part is "" or "." or "..") ||
            string.Equals(path.Split('/')[0], "Data", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path).StartsWith("ChinaChessUpdater.", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, "release-manifest.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"An update contains an unsafe managed path: {path}");
        return path;
    }

    private static string ResolveManagedPath(string root, string relativePath)
    {
        var fullPath = Path.GetFullPath(Path.Combine(
            root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsWithin(root, fullPath))
            throw new InvalidDataException("An update path resolved outside its allowed directory.");
        return fullPath;
    }

    private static bool IsWithin(string root, string path)
    {
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedPath = Path.GetFullPath(path);
        return normalizedPath.StartsWith(
            normalizedRoot + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureNoReparsePoints(string root, string path)
    {
        var fullRoot = Path.GetFullPath(root);
        var fullPath = Path.GetFullPath(path);
        if (!IsWithin(fullRoot, fullPath))
            throw new InvalidDataException("An update path resolved outside the installation.");

        var current = fullRoot;
        foreach (var segment in Path.GetRelativePath(fullRoot, fullPath)
                     .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if (File.Exists(current) || Directory.Exists(current))
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"An update path contains a reparse point: {current}");
        }
    }

    private static bool MatchesFile(string path, ManifestFile file)
    {
        var info = new FileInfo(path);
        if (info.Length != file.Size)
            return false;
        using var stream = File.OpenRead(path);
        var actualHash = Convert.ToHexString(SHA256.HashData(stream));
        return CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(file.Sha256), Convert.FromHexString(actualHash));
    }

    private static void VerifyFile(string path, ManifestFile file)
    {
        if (!MatchesFile(path, file))
            throw new InvalidDataException($"An update file failed verification: {file.Path}");
    }

    private static void StartApplication(string installRoot)
    {
        var executable = Path.Combine(installRoot, "ChinaChessAssistant.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException("The updated assistant executable is missing.", executable);
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = installRoot,
            UseShellExecute = true
        });
        if (process is null)
            throw new InvalidOperationException("Windows did not start the updated assistant.");
    }
}
