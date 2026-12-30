using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ChinaChessAssistant;

internal sealed record ReleaseManifest(
    string Version,
    string InstallerUrl,
    string Sha256,
    string ReleaseNotes);

internal sealed record IncrementalFileManifest(
    string Path,
    string Sha256,
    long Size,
    string Url);

internal sealed record IncrementalReleaseManifest(
    string BaseVersion,
    string Version,
    string ReleaseNotes,
    IReadOnlyList<IncrementalFileManifest> Files,
    IReadOnlyList<string> DeletedFiles);

internal readonly record struct InstallerDownloadProgress(
    long BytesReceived,
    long? TotalBytes,
    long BytesPerSecond = 0,
    bool IsVerifying = false);

internal sealed class InstallerDownloadControl : IDisposable
{
    private readonly object sync = new();
    private readonly CancellationTokenSource cancellation = new();
    private TaskCompletionSource<bool> resumeSignal = CreateSignaledSource();
    private bool isPaused;
    private bool isCancellationRequested;
    private bool isVerifying;

    internal CancellationToken CancellationToken => cancellation.Token;
    internal bool IsCancellationRequested
    {
        get
        {
            lock (sync)
                return isCancellationRequested;
        }
    }

    internal bool IsPaused
    {
        get
        {
            lock (sync)
                return isPaused;
        }
    }

    internal bool IsVerifying
    {
        get
        {
            lock (sync)
                return isVerifying;
        }
    }

    internal bool Pause()
    {
        lock (sync)
        {
            if (isVerifying || isCancellationRequested)
                return false;
            if (!isPaused)
            {
                isPaused = true;
                resumeSignal = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            }
            return true;
        }
    }

    internal void Resume()
    {
        TaskCompletionSource<bool>? signal = null;
        lock (sync)
        {
            if (isPaused)
            {
                isPaused = false;
                signal = resumeSignal;
            }
        }
        signal?.TrySetResult(true);
    }

    internal bool TryCancel()
    {
        TaskCompletionSource<bool>? signal;
        lock (sync)
        {
            if (isVerifying || isCancellationRequested)
                return false;
            isCancellationRequested = true;
            isPaused = false;
            signal = resumeSignal;
        }
        signal.TrySetResult(true);
        cancellation.Cancel();
        return true;
    }

    internal bool BeginVerification()
    {
        TaskCompletionSource<bool>? signal;
        lock (sync)
        {
            if (isCancellationRequested)
                return false;
            isVerifying = true;
            isPaused = false;
            signal = resumeSignal;
        }
        signal.TrySetResult(true);
        return true;
    }

    internal async Task<bool> WaitIfPausedAsync(CancellationToken cancellationToken)
    {
        var waited = false;
        while (true)
        {
            Task waitTask;
            lock (sync)
            {
                if (!isPaused)
                    return waited;
                waited = true;
                waitTask = resumeSignal.Task;
            }
            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose() => cancellation.Dispose();

    private static TaskCompletionSource<bool> CreateSignaledSource()
    {
        var source = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult(true);
        return source;
    }
}

internal sealed class UpdateService
{
    private const string GitHubReleasePathPrefix =
        "/kongzzzzz2025-droid/cnxq/releases/";
    internal const string ManifestUrl =
        "https://github.com/kongzzzzz2025-droid/cnxq/releases/download/v1.0.53/latest.json";
    internal const string IncrementalManifestUrl =
        "https://github.com/kongzzzzz2025-droid/cnxq/releases/latest/download/updates-latest-delta.json";
    private const long MaximumManifestBytes = 4 * 1024 * 1024;
    private const long MaximumInstallerBytes = 1024L * 1024 * 1024;
    private const long MaximumUpdateFileBytes = 1024L * 1024 * 1024;
    private const long MaximumUpdateTotalBytes = 2L * 1024 * 1024 * 1024;
    private const int MaximumUpdateFiles = 512;
    private static readonly HttpClient ManifestClient = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(12)
    };
    private static readonly HttpClient InstallerClient = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    private readonly HttpClient manifestClient;
    private readonly HttpClient installerClient;

    internal UpdateService(HttpClient? manifestClient = null, HttpClient? installerClient = null)
    {
        this.manifestClient = manifestClient ?? ManifestClient;
        this.installerClient = installerClient ?? InstallerClient;
    }

    internal Version CurrentVersion { get; } = NormalizeVersion(
        typeof(UpdateService).Assembly.GetName().Version);

    internal async Task<IncrementalReleaseManifest?> CheckForIncrementalUpdateAsync(
        CancellationToken cancellationToken = default)
    {
        var manifest = ParseIncrementalManifest(
            await DownloadManifestBytesAsync(
                new Uri(IncrementalManifestUrl), cancellationToken).ConfigureAwait(false));
        if (!IsNewerVersion(manifest.Version, CurrentVersion))
            return null;
        if (ParseVersion(manifest.BaseVersion) != CurrentVersion)
            throw new InvalidDataException(
                $"此增量更新适用于 {manifest.BaseVersion}，当前版本为 {CurrentVersion}。请先安装对应的完整安装包。");
        return manifest;
    }

    internal async Task<long> DownloadChangedFilesAsync(
        IncrementalReleaseManifest manifest,
        string installDirectory,
        string stagingDirectory,
        CancellationToken cancellationToken = default,
        IProgress<InstallerDownloadProgress>? progress = null,
        InstallerDownloadControl? control = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var installRoot = Path.GetFullPath(installDirectory);
        var stageRoot = Path.GetFullPath(stagingDirectory);
        var updatesRoot = Path.Combine(installRoot, "Data", "Updates");
        if (!IsWithinDirectory(updatesRoot, stageRoot) ||
            string.Equals(stageRoot, Path.GetFullPath(updatesRoot), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update staging directory must be inside the application Data directory.");

        using var linkedCancellation = control is null
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, control.CancellationToken);
        var downloadCancellationToken = linkedCancellation?.Token ?? cancellationToken;
        var downloadStartedTimestamp = Stopwatch.GetTimestamp();
        var changedFiles = new List<(IncrementalFileManifest File, string Destination)>();
        var uniqueBlobSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        long totalStagedBytes = 0;
        foreach (var file in manifest.Files)
        {
            if (file is null)
                throw new InvalidDataException("The incremental update manifest contains an empty file entry.");
            var relativePath = ValidateIncrementalRelativePath(file.Path);
            if (!manifestPaths.Add(relativePath) || !IsValidSha256(file.Sha256))
                throw new InvalidDataException("The incremental update manifest contains a duplicate path or invalid hash.");
            var destination = Path.GetFullPath(Path.Combine(
                installRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsWithinDirectory(installRoot, destination))
                throw new InvalidDataException("An update file resolved outside the application directory.");

            if (file.Size < 0 || file.Size > MaximumUpdateFileBytes)
                throw new InvalidDataException("The incremental update exceeds the allowed download size.");
            if (file.Size > MaximumUpdateTotalBytes - totalStagedBytes)
                throw new InvalidDataException("The incremental update exceeds the allowed staging size.");
            totalStagedBytes += file.Size;
            if (uniqueBlobSizes.TryGetValue(file.Sha256, out var existingSize))
            {
                if (existingSize != file.Size)
                    throw new InvalidDataException(
                        "Files with the same SHA-256 must have the same declared size.");
            }
            else
            {
                if (file.Size > MaximumUpdateTotalBytes - totalBytes)
                    throw new InvalidDataException("The incremental update exceeds the allowed download size.");
                uniqueBlobSizes.Add(file.Sha256, file.Size);
                totalBytes += file.Size;
            }
            changedFiles.Add((file, destination));
        }

        Directory.CreateDirectory(stageRoot);
        var filesRoot = Path.Combine(stageRoot, "files");
        var stagedBlobs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long downloadedBytes = 0;
        progress?.Report(new InstallerDownloadProgress(0, totalBytes));
        try
        {
            foreach (var (file, _) in changedFiles)
            {
                if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var fileUri))
                    throw new InvalidDataException(
                        $"The update file URL is invalid: {file.Path}");
                fileUri = ValidateIncrementalFileUri(fileUri, file);
                var destination = Path.GetFullPath(Path.Combine(
                    filesRoot, file.Path.Replace('/', Path.DirectorySeparatorChar)));
                if (!IsWithinDirectory(filesRoot, destination))
                    throw new InvalidDataException("A staged update file resolved outside its staging directory.");
                var destinationDirectory = Path.GetDirectoryName(destination)
                    ?? throw new InvalidDataException("A staged update file has no parent directory.");
                Directory.CreateDirectory(destinationDirectory);
                if (stagedBlobs.TryGetValue(file.Sha256, out var existingBlobPath))
                {
                    File.Copy(existingBlobPath, destination, overwrite: false);
                    continue;
                }
                var temporaryPath = destination + $".{Guid.NewGuid():N}.partial";
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, fileUri);
                    using var response = await installerClient.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        downloadCancellationToken)
                        .ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();
                    ValidateGitHubResponseUri(
                        response.RequestMessage?.RequestUri
                        ?? throw new InvalidDataException("An update file response has no request URI."),
                        GetUpdateAssetName(file.Sha256));
                    if (response.Content.Headers.ContentLength is long contentLength &&
                        contentLength > file.Size)
                        throw new InvalidDataException(
                            $"The update file exceeds its declared size: {file.Path}");

                    await using var source = await response.Content.ReadAsStreamAsync(
                            downloadCancellationToken)
                        .ConfigureAwait(false);
                    await using var output = new FileStream(
                        temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[81920];
                    long fileBytes = 0;
                    int read;
                    while (true)
                    {
                        if (control is not null)
                            await control.WaitIfPausedAsync(downloadCancellationToken).ConfigureAwait(false);
                        read = await source.ReadAsync(
                                buffer.AsMemory(),
                                downloadCancellationToken)
                            .ConfigureAwait(false);
                        if (read == 0)
                            break;
                        if (fileBytes + read > file.Size ||
                            downloadedBytes + fileBytes + read > MaximumUpdateTotalBytes)
                            throw new InvalidDataException(
                                $"The update file exceeds its declared size: {file.Path}");
                        hash.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), downloadCancellationToken)
                            .ConfigureAwait(false);
                        fileBytes += read;
                        var nowDownloaded = downloadedBytes + fileBytes;
                        var elapsedSeconds = Math.Max(
                            Stopwatch.GetElapsedTime(downloadStartedTimestamp).TotalSeconds,
                            0.001);
                        progress?.Report(new InstallerDownloadProgress(
                            nowDownloaded,
                            totalBytes,
                            (long)(nowDownloaded / elapsedSeconds)));
                    }

                    if (fileBytes != file.Size ||
                        !CryptographicOperations.FixedTimeEquals(
                            Convert.FromHexString(file.Sha256), hash.GetHashAndReset()))
                        throw new InvalidDataException(
                            $"The update file size or SHA-256 does not match the manifest: {file.Path}");
                    await output.FlushAsync(downloadCancellationToken).ConfigureAwait(false);
                    await output.DisposeAsync().ConfigureAwait(false);
                    File.Move(temporaryPath, destination, overwrite: true);
                    stagedBlobs.Add(file.Sha256, destination);
                    downloadedBytes += fileBytes;
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
            }

            downloadCancellationToken.ThrowIfCancellationRequested();
            if (control is not null && !control.BeginVerification())
            {
                downloadCancellationToken.ThrowIfCancellationRequested();
                throw new OperationCanceledException(
                    "The update download was canceled before verification.",
                    control.CancellationToken);
            }
            progress?.Report(new InstallerDownloadProgress(
                downloadedBytes, totalBytes, 0, IsVerifying: true));
            return totalBytes;
        }
        catch (Exception downloadException)
        {
            try
            {
                if (Directory.Exists(stageRoot))
                    Directory.Delete(stageRoot, recursive: true);
            }
            catch (Exception cleanupException) when (
                cleanupException is IOException or UnauthorizedAccessException or
                    System.Security.SecurityException)
            {
                throw new AggregateException(
                    "The update download failed and its partial staging files could not be removed.",
                    downloadException,
                    cleanupException);
            }
            throw;
        }
    }

    internal static IncrementalReleaseManifest ParseIncrementalManifest(byte[] json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length == 0 || json.Length > MaximumManifestBytes)
            throw new InvalidDataException("The incremental update manifest has an invalid size.");

        IncrementalReleaseManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<IncrementalReleaseManifest>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The incremental update manifest is not valid JSON.", exception);
        }

        if (manifest is null || string.IsNullOrWhiteSpace(manifest.BaseVersion) ||
            string.IsNullOrWhiteSpace(manifest.ReleaseNotes) ||
            manifest.ReleaseNotes.Length > 4000 ||
            manifest.Files is null || manifest.DeletedFiles is null ||
            manifest.Files.Count + manifest.DeletedFiles.Count > MaximumUpdateFiles)
            throw new InvalidDataException("The incremental update manifest has invalid required fields.");
        var baseVersion = ParseVersion(manifest.BaseVersion);
        _ = ParseVersion(manifest.Version);
        if (ParseVersion(manifest.Version) <= baseVersion)
            throw new InvalidDataException("The incremental update version must be newer than its base version.");

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (file is null)
                throw new InvalidDataException("The incremental update manifest contains an empty file entry.");
            var relativePath = ValidateIncrementalRelativePath(file.Path);
            if (!paths.Add(relativePath) || !IsValidSha256(file.Sha256) ||
                file.Size < 0 || file.Size > MaximumUpdateFileBytes)
                throw new InvalidDataException("The incremental update manifest contains an invalid file entry.");
            if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var fileUri))
                throw new InvalidDataException("The incremental update manifest contains an invalid file URL.");
            _ = ValidateIncrementalFileUri(fileUri, file);
        }
        foreach (var deletedFile in manifest.DeletedFiles)
        {
            var relativePath = ValidateIncrementalRelativePath(deletedFile);
            if (!paths.Add(relativePath))
                throw new InvalidDataException("The incremental update manifest contains duplicate paths.");
        }
        return manifest;
    }

    private async Task<byte[]> DownloadManifestBytesAsync(
        Uri manifestUri,
        CancellationToken cancellationToken)
    {
        ValidateIncrementalManifestRequestUri(manifestUri);
        using var request = new HttpRequestMessage(HttpMethod.Get, manifestUri);
        request.Headers.CacheControl = new CacheControlHeaderValue
        {
            NoCache = true,
            NoStore = true
        };
        using var response = await manifestClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        ValidateGitHubResponseUri(
            response.RequestMessage?.RequestUri
            ?? throw new InvalidDataException("The update manifest response has no request URI."),
            "updates-latest-delta.json");
        if (response.Content.Headers.ContentLength is > MaximumManifestBytes)
            throw new InvalidDataException("The update manifest is larger than the allowed limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken)
                   .ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaximumManifestBytes)
                throw new InvalidDataException("The update manifest is larger than the allowed limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
        }
        return buffer.ToArray();
    }

    private static string ValidateIncrementalRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 240 ||
            path.Contains('\\') || path.Contains(':') || Path.IsPathRooted(path) ||
            path.Split('/').Any(part => part is "" or "." or "..") ||
            string.Equals(path.Split('/')[0], "Data", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path).StartsWith("ChinaChessUpdater.", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, "release-manifest.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The update manifest contains an unsafe path: {path}");
        return path;
    }

    private static bool IsWithinDirectory(string root, string path)
    {
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedPath = Path.GetFullPath(path);
        return normalizedPath.StartsWith(
            normalizedRoot + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsNewerVersion(string candidate, Version currentVersion) =>
        ParseVersion(candidate) > currentVersion;

    private static Version NormalizeVersion(Version? version) =>
        version is null
            ? new Version(1, 0, 0)
            : new Version(version.Major, version.Minor, Math.Max(0, version.Build));

    internal async Task<string> DownloadInstallerAsync(
        ReleaseManifest manifest,
        string destinationDirectory,
        CancellationToken cancellationToken = default,
        IProgress<InstallerDownloadProgress>? progress = null,
        InstallerDownloadControl? control = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var installerUri = ValidateReleaseUri(
            new Uri(manifest.InstallerUrl, UriKind.Absolute),
            manifest.Version);
        if (!IsValidSha256(manifest.Sha256))
            throw new InvalidDataException("The update manifest contains an invalid installer SHA-256.");

        using var linkedCancellation = control is null
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken, control.CancellationToken);
        var downloadCancellationToken = linkedCancellation?.Token ?? cancellationToken;
        Directory.CreateDirectory(destinationDirectory);
        var installerPath = Path.Combine(
            destinationDirectory, $"ChinaChessAssistant-update-{Guid.NewGuid():N}.exe");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, installerUri);
            using var response = await installerClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, downloadCancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            ValidateGitHubResponseUri(
                response.RequestMessage?.RequestUri
                ?? throw new InvalidDataException("The installer response has no request URI."),
                $"ChinaChessAssistant-{manifest.Version}-Setup.exe");
            if (response.Content.Headers.ContentLength is > MaximumInstallerBytes)
                throw new InvalidDataException("The update installer exceeds the 1 GiB size limit.");
            var contentLength = response.Content.Headers.ContentLength is > 0
                ? response.Content.Headers.ContentLength
                : null;

            await using var source = await response.Content.ReadAsStreamAsync(downloadCancellationToken)
                .ConfigureAwait(false);
            await using var destination = new FileStream(
                installerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var chunk = new byte[81920];
            long totalBytes = 0;
            long lastReportedBytes = 0;
            var lastReportedAt = Stopwatch.GetTimestamp();
            var lastReportedPercent = 0;
            const long ProgressByteInterval = 256 * 1024;
            var progressTimeInterval = TimeSpan.FromMilliseconds(400);
            progress?.Report(new InstallerDownloadProgress(0, contentLength));
            int read;
            while (true)
            {
                if (control is not null &&
                    await control.WaitIfPausedAsync(downloadCancellationToken).ConfigureAwait(false))
                {
                    lastReportedBytes = totalBytes;
                    lastReportedAt = Stopwatch.GetTimestamp();
                }
                read = await source.ReadAsync(chunk.AsMemory(), downloadCancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                    break;
                var resumedAfterRead = control is not null &&
                    await control.WaitIfPausedAsync(downloadCancellationToken).ConfigureAwait(false);

                totalBytes += read;
                if (totalBytes > MaximumInstallerBytes)
                    throw new InvalidDataException("The update installer exceeds the 1 GiB size limit.");
                hash.AppendData(chunk, 0, read);
                await destination.WriteAsync(
                    chunk.AsMemory(0, read), downloadCancellationToken)
                    .ConfigureAwait(false);

                var now = Stopwatch.GetTimestamp();
                var percent = contentLength is long expectedLength
                    ? Math.Min(99, (int)(totalBytes * 100 / expectedLength))
                    : 0;
                if (resumedAfterRead)
                {
                    progress?.Report(new InstallerDownloadProgress(
                        totalBytes, contentLength, 0));
                    lastReportedBytes = totalBytes;
                    lastReportedAt = now;
                    lastReportedPercent = percent;
                    continue;
                }
                var elapsed = Stopwatch.GetElapsedTime(lastReportedAt, now);
                if (percent > lastReportedPercent ||
                    totalBytes - lastReportedBytes >= ProgressByteInterval ||
                    elapsed >= progressTimeInterval)
                {
                    var bytesPerSecond = elapsed.TotalSeconds > 0
                        ? (long)((totalBytes - lastReportedBytes) / elapsed.TotalSeconds)
                        : 0;
                    progress?.Report(new InstallerDownloadProgress(
                        totalBytes, contentLength, bytesPerSecond));
                    lastReportedBytes = totalBytes;
                    lastReportedAt = now;
                    lastReportedPercent = percent;
                }
            }
            downloadCancellationToken.ThrowIfCancellationRequested();
            if (control is not null && !control.BeginVerification())
            {
                downloadCancellationToken.ThrowIfCancellationRequested();
                throw new OperationCanceledException(
                    "The installer download was canceled before verification.",
                    downloadCancellationToken);
            }
            progress?.Report(new InstallerDownloadProgress(
                totalBytes, contentLength, 0, IsVerifying: true));
            await destination.FlushAsync(downloadCancellationToken).ConfigureAwait(false);

            var expectedHash = Convert.FromHexString(manifest.Sha256);
            var actualHash = hash.GetHashAndReset();
            if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
                throw new InvalidDataException("The downloaded installer SHA-256 does not match the release manifest.");

            progress?.Report(new InstallerDownloadProgress(
                totalBytes, contentLength, 0, IsVerifying: true));
            return installerPath;
        }
        catch (Exception downloadException)
        {
            try
            {
                if (File.Exists(installerPath))
                    File.Delete(installerPath);
            }
            catch (Exception cleanupException) when (
                cleanupException is IOException or UnauthorizedAccessException or
                    System.Security.SecurityException)
            {
                throw new AggregateException(
                    "The installer download failed and its incomplete file could not be removed.",
                    downloadException,
                    cleanupException);
            }
            throw;
        }
    }

    internal static ReleaseManifest ParseManifest(byte[] json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length == 0 || json.Length > MaximumManifestBytes)
            throw new InvalidDataException("The update manifest has an invalid size.");

        ReleaseManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<ReleaseManifest>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The update manifest is not valid JSON.", exception);
        }

        if (manifest is null || string.IsNullOrWhiteSpace(manifest.InstallerUrl) ||
            string.IsNullOrWhiteSpace(manifest.ReleaseNotes) ||
            manifest.ReleaseNotes.Length > 4000)
            throw new InvalidDataException("The update manifest is missing required fields or has oversized release notes.");
        _ = ParseVersion(manifest.Version);
        _ = ValidateReleaseUri(
            new Uri(manifest.InstallerUrl, UriKind.Absolute),
            manifest.Version);
        if (!IsValidSha256(manifest.Sha256))
            throw new InvalidDataException("The update manifest contains an invalid installer SHA-256.");
        return manifest;
    }

    internal static Version ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException("The update manifest has no version.");
        var parts = value.Split('.');
        if (parts.Length != 3 ||
            parts.Any(part => part.Length == 0 || part.Any(character => !char.IsAsciiDigit(character))) ||
            !Version.TryParse(value, out var version))
            throw new InvalidDataException("Release versions must use three numeric components, for example 1.2.3.");
        return version;
    }

    private static Uri ValidateReleaseUri(Uri uri, string version)
    {
        if (!uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.IdnHost, "github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
            uri.Query.Length != 0 ||
            !string.Equals(uri.AbsolutePath, GetInstallerAssetPath(version), StringComparison.Ordinal))
        {
            var rejectedUrl = uri.IsAbsoluteUri
                ? $"{uri.Scheme}://{uri.Host}:{uri.Port}{uri.AbsolutePath}"
                : "<relative URI>";
            throw new InvalidDataException(
                $"Release URL '{rejectedUrl}' is not the expected GitHub installer asset for version {version}.");
        }
        return uri;
    }

    private static Uri ValidateIncrementalFileUri(
        Uri uri,
        IncrementalFileManifest file)
    {
        var expectedAssetName = GetUpdateAssetName(file.Sha256);
        if (!uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.IdnHost, "github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
            uri.Query.Length != 0 ||
            !Regex.IsMatch(
                uri.AbsolutePath,
                "^" + Regex.Escape(GitHubReleasePathPrefix) +
                    "download/v[0-9]+\\.[0-9]+\\.[0-9]+/" +
                    Regex.Escape(expectedAssetName) + "$",
                RegexOptions.CultureInvariant))
            throw new InvalidDataException(
                $"The incremental update URL for '{file.Path}' is not an allowed GitHub release asset.");
        return uri;
    }

    private static void ValidateIncrementalManifestRequestUri(Uri uri)
    {
        var expectedPath =
            "/kongzzzzz2025-droid/cnxq/releases/latest/download/updates-latest-delta.json";
        if (!uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.IdnHost, "github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
            uri.Query.Length != 0 ||
            !string.Equals(uri.AbsolutePath, expectedPath, StringComparison.Ordinal))
            throw new InvalidDataException("The incremental update manifest URL is not allowed.");
    }

    private static void ValidateGitHubResponseUri(Uri uri, string expectedAssetName)
    {
        if (!uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
            uri.Port != 443)
            throw new InvalidDataException("The GitHub release response URL is not allowed.");

        if (string.Equals(uri.IdnHost, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            var isVersionedAsset = Regex.IsMatch(
                uri.AbsolutePath,
                "^" + Regex.Escape(GitHubReleasePathPrefix) +
                    "download/v[0-9]+\\.[0-9]+\\.[0-9]+/" +
                    Regex.Escape(expectedAssetName) + "$",
                RegexOptions.CultureInvariant);
            var isLatestManifest = expectedAssetName == "updates-latest-delta.json" &&
                string.Equals(
                    uri.AbsolutePath,
                    "/kongzzzzz2025-droid/cnxq/releases/latest/download/updates-latest-delta.json",
                    StringComparison.Ordinal);
            if (uri.Query.Length != 0 || (!isVersionedAsset && !isLatestManifest))
                throw new InvalidDataException("The GitHub release response is not the expected asset.");
            return;
        }

        if (uri.IdnHost is not ("release-assets.githubusercontent.com" or
            "objects.githubusercontent.com" or
            "github-production-release-asset-2e65be.s3.amazonaws.com"))
            throw new InvalidDataException("The GitHub release redirected to an untrusted host.");
    }

    private static string GetInstallerAssetPath(string version) =>
        $"{GitHubReleasePathPrefix}download/v{version}/ChinaChessAssistant-{version}-Setup.exe";

    private static string GetUpdateAssetName(string sha256) =>
        $"update-{sha256.ToLowerInvariant()}.blob";

    private static bool IsValidSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
