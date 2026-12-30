using System.IO;
using System.Text.Json;

namespace ChinaChessAssistant;

internal sealed record EngineSettingsRecord(
    string? PikafishExecutablePath,
    bool UseBuiltInEngine = false,
    int? ThinkingTimeSeconds = null,
    bool CleanupBeforeStartup = false,
    int? AnalysisFontSize = null);

internal sealed class EngineSettingsStore
{
    public const int DefaultThinkingTimeSeconds = 10;
    public const int MinimumThinkingTimeSeconds = 2;
    public const int MaximumThinkingTimeSeconds = 10;
    public const int DefaultAnalysisFontSize = 15;
    private readonly string path;
    private readonly string defaultPikafishDirectory;

    public EngineSettingsStore(string? path = null, string? defaultPikafishDirectory = null)
    {
        this.path = path ?? AppDataStorage.EngineSettingsPath;
        this.defaultPikafishDirectory = defaultPikafishDirectory ??
            DefaultPikafishDirectory;
    }

    public static string DefaultPikafishDirectory
    {
        get
        {
            var processPath = Environment.ProcessPath;
            return processPath is not null
                ? Path.GetDirectoryName(Path.GetFullPath(processPath)) ?? AppContext.BaseDirectory
                : AppContext.BaseDirectory;
        }
    }

    public static string DefaultPikafishExecutablePath =>
        Path.Combine(DefaultPikafishDirectory, "pikafish.exe");

    public EngineSettingsRecord Load() => Load(out _);

    public EngineSettingsRecord Load(out string? warning)
    {
        warning = null;
        var defaultEnginePath = Path.Combine(defaultPikafishDirectory, "pikafish.exe");
        if (!File.Exists(path))
            return new EngineSettingsRecord(
                defaultEnginePath,
                ThinkingTimeSeconds: DefaultThinkingTimeSeconds,
                AnalysisFontSize: DefaultAnalysisFontSize);

        var settings = JsonSerializer.Deserialize<EngineSettingsRecord>(File.ReadAllText(path))
            ?? throw new InvalidDataException("The saved engine settings are empty.");
        if (settings.PikafishExecutablePath is { Length: > 32_768 })
            throw new InvalidDataException("The saved Pikafish path is too long.");
        var thinkingTimeSeconds = settings.ThinkingTimeSeconds ?? DefaultThinkingTimeSeconds;
        if (thinkingTimeSeconds is < MinimumThinkingTimeSeconds or > MaximumThinkingTimeSeconds)
        {
            AddWarning(ref warning, "保存的思考时间无效，已恢复为 10 秒。");
            thinkingTimeSeconds = DefaultThinkingTimeSeconds;
        }
        var analysisFontSize = settings.AnalysisFontSize ?? DefaultAnalysisFontSize;
        if (analysisFontSize is not (11 or 15 or 20))
        {
            AddWarning(ref warning, "保存的显示字号无效，已恢复为中号。");
            analysisFontSize = DefaultAnalysisFontSize;
        }
        if (settings.UseBuiltInEngine)
            return new EngineSettingsRecord(
                null,
                true,
                thinkingTimeSeconds,
                settings.CleanupBeforeStartup,
                analysisFontSize);

        if (string.IsNullOrWhiteSpace(settings.PikafishExecutablePath))
            return new EngineSettingsRecord(
                defaultEnginePath,
                ThinkingTimeSeconds: thinkingTimeSeconds,
                CleanupBeforeStartup: settings.CleanupBeforeStartup,
                AnalysisFontSize: analysisFontSize);

        var configuredPath = Path.IsPathRooted(settings.PikafishExecutablePath)
            ? settings.PikafishExecutablePath
            : Path.Combine(defaultPikafishDirectory, settings.PikafishExecutablePath);
        var fullConfiguredPath = Path.GetFullPath(configuredPath);
        if (File.Exists(fullConfiguredPath))
            return new EngineSettingsRecord(
                fullConfiguredPath,
                ThinkingTimeSeconds: thinkingTimeSeconds,
                CleanupBeforeStartup: settings.CleanupBeforeStartup,
                AnalysisFontSize: analysisFontSize);

        AddWarning(
            ref warning,
            $"找不到此前选择的 Pikafish 引擎：{fullConfiguredPath}。已改用应用目录中的引擎。");
        return new EngineSettingsRecord(
            defaultEnginePath,
            ThinkingTimeSeconds: thinkingTimeSeconds,
            CleanupBeforeStartup: settings.CleanupBeforeStartup,
            AnalysisFontSize: analysisFontSize);
    }

    public void Save(
        string? pikafishExecutablePath,
        int thinkingTimeSeconds = DefaultThinkingTimeSeconds,
        bool cleanupBeforeStartup = false,
        int analysisFontSize = DefaultAnalysisFontSize)
    {
        if (thinkingTimeSeconds is < MinimumThinkingTimeSeconds or > MaximumThinkingTimeSeconds)
            throw new ArgumentOutOfRangeException(nameof(thinkingTimeSeconds));
        if (analysisFontSize is not (11 or 15 or 20))
            throw new ArgumentOutOfRangeException(nameof(analysisFontSize));

        var normalizedPath = string.IsNullOrWhiteSpace(pikafishExecutablePath)
            ? null
            : Path.GetFullPath(pikafishExecutablePath);
        if (normalizedPath is { Length: > 32_768 })
            throw new ArgumentException("The Pikafish path is too long.", nameof(pikafishExecutablePath));

        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("The engine settings path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(
            directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(
                temporaryPath,
                JsonSerializer.Serialize(new EngineSettingsRecord(
                    normalizedPath,
                    UseBuiltInEngine: normalizedPath is null,
                    ThinkingTimeSeconds: thinkingTimeSeconds,
                    CleanupBeforeStartup: cleanupBeforeStartup,
                    AnalysisFontSize: analysisFontSize)));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static void AddWarning(ref string? warning, string message) =>
        warning = string.IsNullOrWhiteSpace(warning) ? message : $"{warning} {message}";
}
