namespace Saas.Bi.Api.Configuration;

public sealed class ProvidersOptions
{
    public const string SectionName = "Providers";

    public ProviderEndpointOptions Identity { get; set; } = new();

    public ProviderEndpointOptions Platform { get; set; } = new();

    public ProviderEndpointOptions Agenda { get; set; } = new();

    public ProviderEndpointOptions Documents { get; set; } = new();

    public ProviderEndpointOptions Clinical { get; set; } = new();

    public ProviderEndpointOptions Billing { get; set; } = new();
}

public sealed class ProviderEndpointOptions
{
    public const int DefaultTimeoutSeconds = 5;
    public const int DefaultMaxResponseBytes = 1_048_576;

    public string BaseUrl { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    public int MaxResponseBytes { get; set; } = DefaultMaxResponseBytes;
}

internal static class ProviderEndpointValidator
{
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 30;
    public const int MinResponseBytes = 1_024;
    public const int MaxResponseBytesLimit = 5_242_880;

    public static Uri ValidateAndCreateUri(ProviderEndpointOptions options, string providerName)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);

        if (string.IsNullOrWhiteSpace(options.BaseUrl)
            || !Uri.TryCreate(options.BaseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException(
                $"Provider '{providerName}' BaseUrl must be a valid absolute HTTPS URI.");
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Provider '{providerName}' BaseUrl must use HTTPS.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException(
                $"Provider '{providerName}' BaseUrl must not contain userinfo, query, or fragment.");
        }

        if (options.TimeoutSeconds < MinTimeoutSeconds || options.TimeoutSeconds > MaxTimeoutSeconds)
        {
            throw new InvalidOperationException(
                $"Provider '{providerName}' TimeoutSeconds must be between {MinTimeoutSeconds} and {MaxTimeoutSeconds}.");
        }

        if (options.MaxResponseBytes < MinResponseBytes || options.MaxResponseBytes > MaxResponseBytesLimit)
        {
            throw new InvalidOperationException(
                $"Provider '{providerName}' MaxResponseBytes must be between {MinResponseBytes} and {MaxResponseBytesLimit}.");
        }

        return uri;
    }
}
