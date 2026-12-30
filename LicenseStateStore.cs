using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ChinaChessAssistant;

internal sealed record LicenseStateReadResult(
    string? DeviceToken,
    string? Lease,
    string? Warning);

internal sealed class LicenseStateStore
{
    private static readonly byte[] Entropy =
        Encoding.UTF8.GetBytes("ChinaChessAssistant:license-state:v1");
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private readonly string path;

    public LicenseStateStore(string? path = null)
    {
        this.path = path ?? Path.Combine(AppDataStorage.DataDirectory, "license-state.json");
    }

    public LicenseStateReadResult Load()
    {
        if (!File.Exists(path))
            return new LicenseStateReadResult(null, null, null);

        try
        {
            var stored = JsonSerializer.Deserialize<StoredLicenseState>(
                File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("The saved license state is empty.");
            var encryptedToken = Convert.FromBase64String(stored.ProtectedDeviceToken);
            var tokenBytes = ProtectedData.Unprotect(
                encryptedToken, Entropy, DataProtectionScope.CurrentUser);
            var deviceToken = Encoding.UTF8.GetString(tokenBytes);
            if (deviceToken.Length != 43 || string.IsNullOrWhiteSpace(stored.Lease))
                throw new InvalidDataException("The saved license state is invalid.");

            return new LicenseStateReadResult(deviceToken, stored.Lease, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   CryptographicException or FormatException or
                                   JsonException or ArgumentException)
        {
            return new LicenseStateReadResult(
                null,
                null,
                $"无法读取本机授权记录：{ex.Message}");
        }
    }

    public void Save(string deviceToken, string lease)
    {
        if (deviceToken.Length != 43)
            throw new ArgumentException("Invalid device token.", nameof(deviceToken));
        if (string.IsNullOrWhiteSpace(lease))
            throw new ArgumentException("A signed license lease is required.", nameof(lease));

        var directory = Path.GetDirectoryName(path)
            ?? throw new IOException("Unable to resolve the license state directory.");
        Directory.CreateDirectory(directory);
        var encryptedToken = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(deviceToken),
            Entropy,
            DataProtectionScope.CurrentUser);
        var state = new StoredLicenseState(
            Convert.ToBase64String(encryptedToken),
            lease);
        var temporaryPath = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public void Delete()
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private sealed record StoredLicenseState(
        string ProtectedDeviceToken,
        string Lease);
}
