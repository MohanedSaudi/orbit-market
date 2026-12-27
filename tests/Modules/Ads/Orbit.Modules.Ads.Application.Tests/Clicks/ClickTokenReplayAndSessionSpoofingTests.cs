using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Ads.Application.Clicks;
using Orbit.Modules.Ads.Application.Clicks.RecordClick;
using Orbit.Modules.Ads.Domain.Auction;
using Orbit.Modules.Ads.Domain.Campaigns;
using Orbit.Modules.Ads.Domain.Clicks;
using Orbit.Modules.Ads.Domain.Wallet;
using Orbit.Modules.Ads.Infrastructure.Fraud;
using Orbit.Modules.Ads.Presentation.Clicks;

namespace Orbit.Modules.Ads.Application.Tests.Clicks;

public sealed class ClickTokenReplayAndSessionSpoofingTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] SigningKey = "orbit-ads-replay-test-key-32byte"u8.ToArray();

    [Fact]
    public async Task RecordClick_ReplayingOneClickTokenTwentyTimesWithRandomSessions_ChargesAtMostOnce()
    {
        FakeTimeProvider clock = new(Now);
        HmacClickTokenSigner signer = new(SigningKey);
        InMemoryDedupStore dedupStore = new();
        ClickFraudFilter fraudFilter = new(new BotSignatureStore(), new ClickDeduplicationPolicy(), dedupStore);
        CountingBudgetCounter budget = new();
        CountingWalletDebit wallet = new();
        RecordingClickLog clickLog = new();
        NoOpOutbox outbox = new();
        FakeAdsUnitOfWork uow = new();

        RecordClickCommandHandler handler = new(
            signer, fraudFilter, budget, wallet, clickLog, outbox, uow, clock, NullLogger<RecordClickCommandHandler>.Instance);

        ClickTokenPayload payload = new(
            Guid.CreateVersion7(Now),
            CampaignId.New(clock),
            Guid.CreateVersion7(Now),
            Guid.CreateVersion7(Now),
            SlotPosition: 1,
            Money.FromMinorUnits(250L, Currency.Egp).Value,
            Now.AddSeconds(-5),
            Now.AddMinutes(15));
        string token = signer.Sign(payload);

        List<Result<RecordClickResult>> results = new(20);
        for (int i = 0; i < 20; i++)
        {
            results.Add(await handler.HandleAsync(
                new RecordClickCommand(token, Guid.NewGuid().ToString("N"), "Mozilla/5.0 Chrome/126.0", $"ip-{i}"),
                TestContext.Current.CancellationToken));
        }

        Assert.Single(results, static r => r.IsSuccess && r.Value.Charged);
        Assert.Equal(19, results.Count(static r => r.IsSuccess && !r.Value.Charged && r.Value.Validity == nameof(ClickValidity.DuplicateSession)));
        Assert.Equal(1, budget.CallCount);
        Assert.Equal(1, wallet.CallCount);
    }

    [Fact]
    public void ClickEndpoints_IgnoresClientSessionSpoofingAndUsesServerDerivedSessionAndKeyedIpHash()
    {
        HmacClickTelemetryHasher hasher = new(SigningKey);
        DefaultHttpContext ctx1 = CreateContext("203.0.113.10", "Mozilla/5.0 Chrome/126.0", "forged-hdr-1", "unsigned-cookie");
        DefaultHttpContext ctx2 = CreateContext("203.0.113.10", "Mozilla/5.0 Chrome/126.0", "forged-hdr-2", "unsigned-cookie-2");

        string anon1 = ClickEndpoints.ResolveSessionId(new RecordAdClickRequest("tok", "forged-body-1"), new ClaimsPrincipal(), ctx1, "Mozilla/5.0 Chrome/126.0", hasher);
        string anon2 = ClickEndpoints.ResolveSessionId(new RecordAdClickRequest("tok", "forged-body-2"), new ClaimsPrincipal(), ctx2, "Mozilla/5.0 Chrome/126.0", hasher);
        Assert.Equal(anon1, anon2);
        Assert.StartsWith("fp:", anon1, StringComparison.Ordinal);

        string signedCookie = hasher.SignSessionCookie("srv-sess-42");
        DefaultHttpContext cookieCtx = CreateContext("203.0.113.10", "Mozilla/5.0", "forged-hdr", signedCookie);
        string cookieSession = ClickEndpoints.ResolveSessionId(new RecordAdClickRequest("tok", "forged-body"), new ClaimsPrincipal(), cookieCtx, "Mozilla/5.0", hasher);
        Assert.Equal("c:srv-sess-42", cookieSession);

        Guid userId = Guid.CreateVersion7(Now);
        ClaimsPrincipal authedUser = new(new ClaimsIdentity([new Claim("sub", userId.ToString("D"))], "Test"));
        string userSession = ClickEndpoints.ResolveSessionId(new RecordAdClickRequest("tok", "forged-body"), authedUser, cookieCtx, "Mozilla/5.0", hasher);
        Assert.Equal($"u:{userId:N}", userSession);

        string? ipHash = ClickEndpoints.ComputeIpHash(ctx1, hasher);
        string rawSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("203.0.113.10")));
        Assert.NotNull(ipHash);
        Assert.Equal(64, ipHash.Length);
        Assert.NotEqual(rawSha256, ipHash);
    }

    private static DefaultHttpContext CreateContext(string ip, string userAgent, string sessionHeader, string cookie)
    {
        DefaultHttpContext ctx = new();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        ctx.Request.Headers.UserAgent = userAgent;
        ctx.Request.Headers["X-Session-Id"] = sessionHeader;
        ctx.Request.Headers.Cookie = $"orbit_session={cookie}";
        return ctx;
    }

    private sealed class InMemoryDedupStore : IClickDedupStore
    {
        private readonly Dictionary<string, DateTimeOffset> _entries = new(StringComparer.Ordinal);

        public Task<bool> TryClaimWindowAsync(string dedupKey, DateTimeOffset now, DateTimeOffset expiresAt, CancellationToken cancellationToken)
        {
            if (_entries.TryGetValue(dedupKey, out DateTimeOffset existing) && existing > now)
            {
                return Task.FromResult(false);
            }

            _entries[dedupKey] = expiresAt;
            return Task.FromResult(true);
        }
    }

    private sealed class CountingBudgetCounter : IAtomicBudgetCounter
    {
        public int CallCount { get; private set; }

        public Task<AtomicBudgetSpendResult> TrySpendAsync(CampaignId campaignId, Guid storeId, Money amount, DateOnly budgetDate, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(AtomicBudgetSpendResult.Success(campaignId, storeId, 100_000L, amount.MinorUnits * CallCount, budgetDate, false));
        }
    }

    private sealed class CountingWalletDebit : IAtomicWalletDebit
    {
        public int CallCount { get; private set; }

        public Task<AtomicWalletDebitResult> TryDebitAsync(Guid storeId, Money amount, string reference, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(AtomicWalletDebitResult.Success(AdWalletId.New(new FakeTimeProvider(Now)), storeId, 50_000L, 1_000L, amount.Currency, false));
        }
    }

    private sealed class RecordingClickLog : IClickLogWriter
    {
        public Task AddAsync(AdClick click, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoOpOutbox : IAdsOutboxWriter
    {
        public void EnqueueCampaignBudgetExhausted(CampaignId campaignId, Guid storeId, DateOnly budgetDate, Money dailyLimit, DateTimeOffset occurredAt) { }
        public void EnqueueAdWalletLow(AdWalletId walletId, Guid storeId, Money balance, Money threshold, DateTimeOffset occurredAt) { }
        public void EnqueueCampaignActivated(CampaignId campaignId, Guid storeId, DateTimeOffset occurredAt) { }
        public void EnqueueAdSpendSettled(Guid settlementBatchId, CampaignId campaignId, Guid storeId, int clickCount, Money totalAmount, DateTimeOffset periodStartsAt, DateTimeOffset periodEndsAt, DateTimeOffset occurredAt) { }
    }
}
