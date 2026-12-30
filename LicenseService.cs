using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ChinaChessAssistant;

internal sealed record LicenseLeasePayload(
    int Version,
    string LicenseId,
    string DeviceId,
    long Generation,
    long IssuedAt,
    long ExpiresAt);

internal sealed record LicenseCheckResult(bool IsLicensed, string Message);

internal sealed record LicenseActivationResult(bool IsActivated, string Message);

internal sealed class LicenseService : IDisposable
{
    private const string ApiBaseUrl = "https://api.xq.dalei.uk/api/cnxq-license";
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromDays(3);
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private readonly HttpClient httpClient;
    private readonly LicenseStateStore stateStore;
    private readonly string licensePublicKey;

    public string DeviceId { get; }

    public LicenseService(HttpMessageHandler? messageHandler = null, string? deviceId = null)
        : this(
            messageHandler,
            deviceId,
            new LicenseStateStore(),
            LicensePublicKey.SubjectPublicKeyInfoBase64)
    {
    }

    internal LicenseService(
        HttpMessageHandler? messageHandler,
        string? deviceId,
        LicenseStateStore stateStore,
        string licensePublicKey)
    {
        httpClient = messageHandler is null
            ? new HttpClient()
            : new HttpClient(messageHandler, disposeHandler: true);
        httpClient.Timeout = TimeSpan.FromSeconds(12);
        this.stateStore = stateStore;
        this.licensePublicKey = licensePublicKey;
        DeviceId = deviceId ?? MachineIdentity.GetDeviceId();
    }

    public async Task<LicenseCheckResult> CheckAtStartupAsync(
        CancellationToken cancellationToken = default)
    {
        var state = stateStore.Load();
        if (state.DeviceToken is null || state.Lease is null)
            return new LicenseCheckResult(
                false,
                state.Warning ?? "请联系 QQ 393623434 获取此设备的授权码。");

        try
        {
            _ = LicenseLeaseVerifier.Verify(
                state.Lease,
                DeviceId,
                licensePublicKey,
                DateTimeOffset.UtcNow,
                allowExpired: false);
            return new LicenseCheckResult(true, "本地授权有效。");
        }
        catch (LicenseProofException)
        {
        }

        try
        {
            var response = await SendAsync<RefreshResponse>(
                "/v1/refresh",
                new RefreshRequest(DeviceId, state.DeviceToken),
                cancellationToken);
            _ = LicenseLeaseVerifier.Verify(
                response.Lease,
                DeviceId,
                licensePublicKey,
                DateTimeOffset.UtcNow,
                allowExpired: false);
            stateStore.Save(state.DeviceToken, response.Lease);
            return new LicenseCheckResult(true, "授权有效。");
        }
        catch (LicenseApiException ex) when (ex.IsAuthorizationFailure)
        {
            stateStore.Delete();
            return new LicenseCheckResult(
                false,
                "此设备的授权已撤销或已重置，请联系 QQ 393623434 处理。");
        }
        catch (Exception ex) when (IsServiceUnavailable(ex, cancellationToken))
        {
            return new LicenseCheckResult(
                false,
                "无法连接授权服务器，且本机离线授权已过期；请检查网络后重试。");
        }
        catch (LicenseApiException ex)
        {
            return new LicenseCheckResult(
                false,
                DescribeRefreshApiError(ex));
        }
        catch (LicenseProofException ex)
        {
            return new LicenseCheckResult(false, ex.Message);
        }
    }

    public async Task<LicenseActivationResult> ActivateAsync(
        string activationCode,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await SendAsync<ActivateResponse>(
                "/v1/activate",
                new ActivateRequest(activationCode.Trim(), DeviceId),
                cancellationToken);
            _ = LicenseLeaseVerifier.Verify(
                response.Lease,
                DeviceId,
                licensePublicKey,
                DateTimeOffset.UtcNow,
                allowExpired: false);
            if (string.IsNullOrWhiteSpace(response.DeviceToken) ||
                response.DeviceToken.Length != 43 ||
                response.DeviceToken.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
                throw new LicenseProofException("授权服务器返回了无效的设备凭据。");

            stateStore.Save(response.DeviceToken, response.Lease);
            return new LicenseActivationResult(true, "授权成功，正在启动程序。");
        }
        catch (LicenseApiException ex)
        {
            return new LicenseActivationResult(false, DescribeApiError(ex));
        }
        catch (Exception ex) when (IsServiceUnavailable(ex, cancellationToken))
        {
            return new LicenseActivationResult(
                false,
                "无法连接授权服务器。请检查网络连接后重试。");
        }
        catch (LicenseProofException ex)
        {
            return new LicenseActivationResult(false, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Security.SecurityException or
                                   CryptographicException or ArgumentException)
        {
            return new LicenseActivationResult(
                false,
                $"无法保存本机授权记录：{ex.Message}");
        }
    }

    public async Task<LicenseCheckResult> RefreshAsync(
        CancellationToken cancellationToken = default)
    {
        var state = stateStore.Load();
        if (state.DeviceToken is null || state.Lease is null)
            return new LicenseCheckResult(false, state.Warning ?? "本机授权记录不存在。");

        LicenseLeasePayload? cachedLease = null;
        try
        {
            cachedLease = LicenseLeaseVerifier.Verify(
                state.Lease,
                DeviceId,
                licensePublicKey,
                DateTimeOffset.UtcNow,
                allowExpired: true);
        }
        catch (LicenseProofException)
        {
        }

        try
        {
            var response = await SendAsync<RefreshResponse>(
                "/v1/refresh",
                new RefreshRequest(DeviceId, state.DeviceToken),
                cancellationToken);
            _ = LicenseLeaseVerifier.Verify(
                response.Lease,
                DeviceId,
                licensePublicKey,
                DateTimeOffset.UtcNow,
                allowExpired: false);
            stateStore.Save(state.DeviceToken, response.Lease);
            return new LicenseCheckResult(true, "授权有效。");
        }
        catch (LicenseApiException ex) when (ex.IsAuthorizationFailure)
        {
            stateStore.Delete();
            return new LicenseCheckResult(
                false,
                "服务器已撤销此设备授权，程序即将关闭。");
        }
        catch (Exception ex) when (IsServiceUnavailable(ex, cancellationToken))
        {
            if (cachedLease is not null &&
                cachedLease.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                return new LicenseCheckResult(true, "授权服务器暂时不可用，离线租约仍有效。");

            return new LicenseCheckResult(
                false,
                "授权服务器不可用，且离线租约已过期；程序即将关闭。");
        }
        catch (LicenseApiException ex)
        {
            return new LicenseCheckResult(
                false,
                DescribeRefreshApiError(ex));
        }
        catch (LicenseProofException ex)
        {
            return new LicenseCheckResult(false, ex.Message);
        }
    }

    public void Dispose() => httpClient.Dispose();

    private async Task<TResponse> SendAsync<TResponse>(
        string path,
        object requestBody,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            ApiBaseUrl + path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(requestBody, JsonOptions),
                Encoding.UTF8,
                "application/json")
        };
        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        var responseBody = await ReadLimitedResponseAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            ApiErrorResponse? error;
            try
            {
                error = JsonSerializer.Deserialize<ApiErrorResponse>(responseBody, JsonOptions);
            }
            catch (JsonException ex)
            {
                throw new LicenseProofException("授权服务器错误响应格式无效。", ex);
            }
            throw new LicenseApiException(response.StatusCode, error?.Code ?? "UNKNOWN");
        }

        try
        {
            return JsonSerializer.Deserialize<TResponse>(responseBody, JsonOptions)
                ?? throw new LicenseProofException("授权服务器响应格式无效。");
        }
        catch (JsonException ex)
        {
            throw new LicenseProofException("授权服务器响应格式无效。", ex);
        }
    }

    private static async Task<string> ReadLimitedResponseAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[2048];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
                break;
            if (buffer.Length + read > 8192)
                throw new LicenseProofException("授权服务器响应超出允许大小。");
            buffer.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static bool IsServiceUnavailable(Exception exception, CancellationToken token) =>
        (!token.IsCancellationRequested &&
         exception is HttpRequestException or TaskCanceledException or TimeoutException) ||
        exception is LicenseApiException apiException &&
        ((int)apiException.StatusCode >= 500 ||
         apiException.StatusCode == HttpStatusCode.TooManyRequests);

    private static string DescribeRefreshApiError(LicenseApiException exception) =>
        $"授权服务器无法确认本机许可（{exception.Code}，HTTP {(int)exception.StatusCode}）。" +
        "为保护授权状态，程序不能继续使用；请联系 QQ 393623434。";

    private static string DescribeApiError(LicenseApiException exception) =>
        exception.Code switch
        {
            "LICENSE_BOUND" =>
                "此授权码已绑定另一台电脑。请联系 QQ 393623434 申请该设备的授权。",
            "LICENSE_INVALID" =>
                "授权码无效或已停用。请核对后重试，或联系 QQ 393623434。",
            "INVALID_CODE_FORMAT" =>
                "授权码格式不正确，请检查是否完整复制。",
            _ when (int)exception.StatusCode >= 500 =>
                "授权服务器暂时不可用，请稍后重试。",
            _ => "授权请求未获批准，请联系 QQ 393623434。"
        };

    private sealed record ActivateRequest(string ActivationCode, string DeviceId);
    private sealed record ActivateResponse(string DeviceToken, string Lease);
    private sealed record RefreshRequest(string DeviceId, string DeviceToken);
    private sealed record RefreshResponse(string Lease);
    private sealed record ApiErrorResponse(string Code, string Message);

    private sealed class LicenseApiException(
        HttpStatusCode statusCode,
        string code) : Exception
    {
        public HttpStatusCode StatusCode { get; } = statusCode;
        public string Code { get; } = code;
        public bool IsAuthorizationFailure =>
            StatusCode is HttpStatusCode.Unauthorized or
                HttpStatusCode.Forbidden or
                HttpStatusCode.Conflict;
    }
}

internal static class LicenseLeaseVerifier
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    public static LicenseLeasePayload Verify(
        string compactLease,
        string expectedDeviceId,
        string publicKeyBase64,
        DateTimeOffset now,
        bool allowExpired)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(publicKeyBase64))
                throw new LicenseProofException(
                    "授权验证公钥尚未配置，请联系 QQ 393623434。");
            if (string.IsNullOrWhiteSpace(compactLease))
                throw new LicenseProofException("授权租约格式无效。");

            var parts = compactLease.Split('.');
            if (parts.Length != 2)
                throw new LicenseProofException("授权租约格式无效。");

            var payloadBytes = DecodeBase64Url(parts[0]);
            var signature = DecodeBase64Url(parts[1]);
            using var verifier = ECDsa.Create();
            var publicKey = Convert.FromBase64String(publicKeyBase64);
            verifier.ImportSubjectPublicKeyInfo(publicKey, out var bytesRead);
            if (bytesRead != publicKey.Length ||
                !verifier.VerifyData(
                    payloadBytes,
                    signature,
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new LicenseProofException("授权服务器签名校验失败。");

            var lease = JsonSerializer.Deserialize<LicenseLeasePayload>(
                payloadBytes, JsonOptions)
                ?? throw new LicenseProofException("授权租约内容无效。");
            var nowUnixMs = now.ToUnixTimeMilliseconds();
            if (lease.Version != 1 ||
                !string.Equals(lease.DeviceId, expectedDeviceId, StringComparison.OrdinalIgnoreCase) ||
                lease.Generation < 0 ||
                lease.IssuedAt > nowUnixMs + TimeSpan.FromMinutes(5).TotalMilliseconds ||
                lease.ExpiresAt <= lease.IssuedAt ||
                lease.ExpiresAt - lease.IssuedAt >
                LeaseServiceLeaseDurationMilliseconds + TimeSpan.FromMinutes(1).TotalMilliseconds)
                throw new LicenseProofException("授权租约与本机不匹配或内容无效。");

            if (!allowExpired && lease.ExpiresAt <= nowUnixMs)
                throw new LicenseProofException("本机离线授权已过期，需要连接授权服务器。");

            return lease;
        }
        catch (LicenseProofException)
        {
            throw;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or
                                   JsonException or ArgumentException or
                                   InvalidOperationException)
        {
            throw new LicenseProofException("授权租约无法验证。", ex);
        }
    }

    private const double LeaseServiceLeaseDurationMilliseconds =
        3 * 24 * 60 * 60 * 1000;

    private static byte[] DecodeBase64Url(string value)
    {
        var standard = value.Replace('-', '+').Replace('_', '/');
        standard = standard.PadRight(standard.Length + (4 - standard.Length % 4) % 4, '=');
        return Convert.FromBase64String(standard);
    }
}

internal sealed class LicenseProofException : Exception
{
    public LicenseProofException(string message)
        : base(message)
    {
    }

    public LicenseProofException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
