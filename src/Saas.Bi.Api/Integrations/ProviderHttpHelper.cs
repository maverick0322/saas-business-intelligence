using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Saas.Bi.Api.Integrations;

internal enum ProviderHttpOutcomeKind
{
    Success = 0,
    Unauthorized = 1,
    Forbidden = 2,
    NotFound = 3,
    Unavailable = 4,
    Timeout = 5,
    TransportError = 6,
    PayloadTooLarge = 7
}

internal sealed record ProviderHttpResult(
    ProviderHttpOutcomeKind Kind,
    HttpStatusCode? StatusCode,
    byte[]? BodyBytes)
{
    public static ProviderHttpResult Success(HttpStatusCode statusCode, byte[] bodyBytes) =>
        new(ProviderHttpOutcomeKind.Success, statusCode, bodyBytes);

    public static ProviderHttpResult Failure(ProviderHttpOutcomeKind kind, HttpStatusCode? statusCode = null) =>
        new(kind, statusCode, null);
}

internal static class ProviderHttpHelper
{
    public static SocketsHttpHandler CreateSecurePrimaryHandler() =>
        new()
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false
        };

    public static Uri ResolveAndValidateTargetUri(Uri? baseAddress, string relativePath)
    {
        if (baseAddress is null
            || !baseAddress.IsAbsoluteUri
            || !string.Equals(baseAddress.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(baseAddress.UserInfo))
        {
            throw new ArgumentException("Provider BaseAddress must be an absolute HTTPS URI without credentials.", nameof(baseAddress));
        }

        if (!IsSafeRelativePath(relativePath)
            || !Uri.TryCreate(relativePath, UriKind.Relative, out var relUri)
            || !Uri.TryCreate(baseAddress, relUri, out var targetUri)
            || !targetUri.IsAbsoluteUri
            || !string.Equals(targetUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(targetUri.UserInfo)
            || Uri.Compare(baseAddress, targetUri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
        {
            throw new ArgumentException("Target URI must remain strictly within the configured HTTPS provider origin.", nameof(relativePath));
        }

        return targetUri;
    }

    public static async Task<ProviderHttpResult> SendGetWithBearerAsync(
        HttpClient client,
        string providerName,
        string relativePath,
        string bearerToken,
        int maxResponseBytes,
        TimeSpan timeout,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);
        ArgumentNullException.ThrowIfNull(logger);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");
        }

        var targetUri = ResolveAndValidateTargetUri(client.BaseAddress, relativePath);
        var stopwatch = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Get, targetUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        var effectiveToken = timeoutCts.Token;

        try
        {
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                effectiveToken);

            return await ProcessResponseAsync(
                response,
                providerName,
                relativePath,
                maxResponseBytes,
                stopwatch,
                logger,
                effectiveToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning(
                "Provider request timed out (Provider={Provider}, Path={Path}, ElapsedMs={ElapsedMs}).",
                providerName,
                relativePath,
                stopwatch.ElapsedMilliseconds);
            return ProviderHttpResult.Failure(ProviderHttpOutcomeKind.Timeout);
        }
        catch (HttpRequestException ex)
        {
            return LogAndReturnTransportError(logger, providerName, relativePath, stopwatch, ex);
        }
        catch (IOException ex)
        {
            return LogAndReturnTransportError(logger, providerName, relativePath, stopwatch, ex);
        }
    }

    private static bool IsSafeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)
            || !relativePath.StartsWith('/')
            || relativePath.StartsWith("//", StringComparison.Ordinal)
            || relativePath.Contains('\\', StringComparison.Ordinal)
            || relativePath.Contains("://", StringComparison.Ordinal))
        {
            return false;
        }

        return !relativePath.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch));
    }

    private static ProviderHttpResult LogAndReturnTransportError(
        ILogger logger,
        string providerName,
        string relativePath,
        Stopwatch stopwatch,
        Exception ex)
    {
        logger.LogWarning(
            "Provider transport error (Provider={Provider}, Path={Path}, ElapsedMs={ElapsedMs}, ErrorType={ErrorType}).",
            providerName,
            relativePath,
            stopwatch.ElapsedMilliseconds,
            ex.GetType().Name);
        return ProviderHttpResult.Failure(ProviderHttpOutcomeKind.TransportError);
    }

    private static async Task<ProviderHttpResult> ProcessResponseAsync(
        HttpResponseMessage response,
        string providerName,
        string relativePath,
        int maxResponseBytes,
        Stopwatch stopwatch,
        ILogger logger,
        CancellationToken effectiveToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var failureKind = MapNonSuccessStatus(response.StatusCode);
            logger.LogWarning(
                "Provider returned non-success status (Provider={Provider}, Path={Path}, StatusCode={StatusCode}, Outcome={Outcome}, ElapsedMs={ElapsedMs}).",
                providerName,
                relativePath,
                (int)response.StatusCode,
                failureKind,
                stopwatch.ElapsedMilliseconds);
            return ProviderHttpResult.Failure(failureKind, response.StatusCode);
        }

        if (response.Content.Headers.ContentLength is long contentLength && contentLength > maxResponseBytes)
        {
            logger.LogWarning(
                "Provider response exceeded Content-Length limit (Provider={Provider}, Path={Path}, MaxBytes={MaxBytes}, ElapsedMs={ElapsedMs}).",
                providerName,
                relativePath,
                maxResponseBytes,
                stopwatch.ElapsedMilliseconds);
            return ProviderHttpResult.Failure(ProviderHttpOutcomeKind.PayloadTooLarge, response.StatusCode);
        }

        var bodyBytes = await ReadBoundedBytesAsync(response.Content, maxResponseBytes, effectiveToken);
        if (bodyBytes is null)
        {
            logger.LogWarning(
                "Provider response stream exceeded byte limit (Provider={Provider}, Path={Path}, MaxBytes={MaxBytes}, ElapsedMs={ElapsedMs}).",
                providerName,
                relativePath,
                maxResponseBytes,
                stopwatch.ElapsedMilliseconds);
            return ProviderHttpResult.Failure(ProviderHttpOutcomeKind.PayloadTooLarge, response.StatusCode);
        }

        logger.LogInformation(
            "Provider request succeeded (Provider={Provider}, Path={Path}, StatusCode={StatusCode}, Bytes={Bytes}, ElapsedMs={ElapsedMs}).",
            providerName,
            relativePath,
            (int)response.StatusCode,
            bodyBytes.Length,
            stopwatch.ElapsedMilliseconds);

        return ProviderHttpResult.Success(response.StatusCode, bodyBytes);
    }

    private static ProviderHttpOutcomeKind MapNonSuccessStatus(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized => ProviderHttpOutcomeKind.Unauthorized,
            HttpStatusCode.Forbidden => ProviderHttpOutcomeKind.Forbidden,
            HttpStatusCode.NotFound => ProviderHttpOutcomeKind.NotFound,
            _ => ProviderHttpOutcomeKind.Unavailable
        };

    private static async Task<byte[]?> ReadBoundedBytesAsync(
        HttpContent content,
        int maxResponseBytes,
        CancellationToken effectiveToken)
    {
        await using var stream = await content.ReadAsStreamAsync(effectiveToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        var totalBytes = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk, effectiveToken);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            totalBytes += read;
            if (totalBytes > maxResponseBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }
    }
}
