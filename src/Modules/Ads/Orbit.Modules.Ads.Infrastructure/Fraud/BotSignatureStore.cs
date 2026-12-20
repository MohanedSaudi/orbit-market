namespace Orbit.Modules.Ads.Infrastructure.Fraud;

internal sealed class BotSignatureStore
{
    private static readonly string[] DefaultSignatures =
    [
        "bot",
        "crawler",
        "spider",
        "slurp",
        "bingpreview",
        "headlesschrome",
        "playwright",
        "selenium",
        "puppeteer",
        "phantomjs",
        "curl/",
        "wget/",
        "python-requests",
        "scrapy",
        "go-http-client",
        "httpclient/",
        "lighthouse",
    ];

    private readonly string[] _signatures;

    public BotSignatureStore(IEnumerable<string>? additionalSignatures = null)
    {
        if (additionalSignatures is null)
        {
            _signatures = DefaultSignatures;
            return;
        }

        HashSet<string> combined = new(DefaultSignatures, StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in additionalSignatures)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                combined.Add(candidate.Trim());
            }
        }

        _signatures = [.. combined];
    }

    public bool IsBot(string? userAgent, out string? matchedSignature)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            matchedSignature = null;
            return false;
        }

        foreach (string signature in _signatures)
        {
            if (userAgent.Contains(signature, StringComparison.OrdinalIgnoreCase))
            {
                matchedSignature = signature;
                return true;
            }
        }

        matchedSignature = null;
        return false;
    }
}
