using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace ChinaChessAssistant;

internal static class MachineIdentity
{
    public static string GetDeviceId()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
        var machineGuid = key?.GetValue("MachineGuid") as string;
        if (!Guid.TryParse(machineGuid, out var parsedGuid))
            throw new InvalidOperationException("Windows machine identity is unavailable.");

        var identity = Encoding.UTF8.GetBytes(
            $"cnxq-device-v1:{parsedGuid:N}".ToLowerInvariant());
        return Convert.ToHexString(SHA256.HashData(identity)).ToLowerInvariant();
    }
}
