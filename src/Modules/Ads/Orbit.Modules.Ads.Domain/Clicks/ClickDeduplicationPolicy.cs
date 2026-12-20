using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Orbit.Modules.Ads.Domain.Campaigns;

namespace Orbit.Modules.Ads.Domain.Clicks;

internal sealed class ClickDeduplicationPolicy
{
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(15);

    public ClickDeduplicationPolicy(TimeSpan? window = null)
    {
        TimeSpan resolved = window ?? DefaultWindow;
        if (resolved <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "Deduplication window must be strictly positive.");
        }

        Window = resolved;
    }

    public TimeSpan Window { get; }

    public static string BuildKey(string sessionId, CampaignId campaignId, Guid productId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(campaignId);

        string normalizedSession = sessionId.Trim().ToLowerInvariant();
        string raw = string.Create(
            CultureInfo.InvariantCulture,
            $"v1|{normalizedSession}|{campaignId.Value:N}|{productId:N}");

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }

    public DateTimeOffset ComputeExpiresAt(DateTimeOffset now) => now.ToUniversalTime().Add(Window);
}
