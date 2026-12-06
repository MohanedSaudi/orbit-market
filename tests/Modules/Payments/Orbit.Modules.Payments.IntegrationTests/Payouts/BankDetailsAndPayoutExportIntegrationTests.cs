using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Payments.Application.Ledger.ReleaseEscrow;
using Orbit.Modules.Payments.Application.Payouts;
using Orbit.Modules.Payments.Application.Payouts.ChangeBankDetails;
using Orbit.Modules.Payments.Application.Payouts.ExportVendorPayouts;
using Orbit.Modules.Payments.Infrastructure;
using Orbit.Modules.Payments.IntegrationTests.Fixtures;

namespace Orbit.Modules.Payments.IntegrationTests.Payouts;

[Collection(PaymentsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class BankDetailsAndPayoutExportIntegrationTests(PaymentsIntegrationFixture fixture)
{
    private const string ValidEgyptIban1 = "EG380019000500000000263180002";
    private const string ValidEgyptIban2 = "EG110019000500000000263180003";

    [Fact]
    public async Task ChangeBankDetails_PersistsCoolingOff_AndBlocksVendorInPayoutCsvUntil72hElapse()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        Guid vendorBlocked = Guid.CreateVersion7();
        Guid vendorEligible = Guid.CreateVersion7();
        Guid vendorMissingBank = Guid.CreateVersion7();
        Guid actorId = Guid.CreateVersion7();

        // T0 - 80h: register vendorEligible's bank account so its 72h cooling-off has already expired at T0.
        fixture.Clock.SetUtcNow(PaymentsIntegrationFixture.BaseUtcNow.AddHours(-80));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<ChangeBankDetailsResponse> reg = await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(
                    vendorEligible,
                    actorId,
                    "Alexandria Goods",
                    "Banque Misr",
                    ValidEgyptIban1,
                    "BMISEGCX",
                    "EGP"),
                ct);
            Assert.True(reg.IsSuccess);
        }

        // T0: credit payable balances for all 3 vendors via ReleaseEscrow, and change vendorBlocked's bank details.
        fixture.Clock.SetUtcNow(PaymentsIntegrationFixture.BaseUtcNow);
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorEligible, 150_000, "EGP", "rel-elig-1", "Release eligible"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorBlocked, 275_000, "EGP", "rel-blk-1", "Release blocked"), ct)).IsSuccess);
            Assert.True((await dispatcher.SendAsync(
                new ReleaseEscrowCommand(Guid.CreateVersion7(), vendorMissingBank, 90_000, "EGP", "rel-miss-1", "Release missing bank"), ct)).IsSuccess);

            Result<ChangeBankDetailsResponse> changed = await dispatcher.SendAsync(
                new ChangeBankDetailsCommand(
                    vendorBlocked,
                    actorId,
                    "Cairo Crafts LLC",
                    "Commercial International Bank",
                    ValidEgyptIban2,
                    "CIBEEGCX",
                    "EGP"),
                ct);
            Assert.True(changed.IsSuccess);
            Assert.True(changed.Value.IsInCoolingOff);
            Assert.Equal(PaymentsIntegrationFixture.BaseUtcNow.AddHours(72), changed.Value.CoolingOffUntil);
        }

        // T0 + 71h 59m 59s: vendorBlocked MUST still be excluded by cooling-off.
        fixture.Clock.SetUtcNow(PaymentsIntegrationFixture.BaseUtcNow.AddHours(72).AddSeconds(-1));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<ExportVendorPayoutsResponse> beforeExpiry = await dispatcher.SendAsync(
                new ExportVendorPayoutsQuery("EGP", AsOfUtc: null),
                ct);

            Assert.True(beforeExpiry.IsSuccess);
            Assert.Equal(1, beforeExpiry.Value.EligibleCount);
            Assert.Equal(1, beforeExpiry.Value.BlockedCoolingOffCount);
            Assert.Equal(1, beforeExpiry.Value.MissingBankAccountCount);
            Assert.Equal(150_000, beforeExpiry.Value.TotalEligibleMinorUnits);
            Assert.Contains(vendorEligible.ToString("D"), beforeExpiry.Value.CsvContent, StringComparison.Ordinal);
            Assert.DoesNotContain(vendorBlocked.ToString("D"), beforeExpiry.Value.CsvContent, StringComparison.Ordinal);
            Assert.DoesNotContain(vendorMissingBank.ToString("D"), beforeExpiry.Value.CsvContent, StringComparison.Ordinal);
        }

        // T0 + 72h: cooling-off elapsed -> vendorBlocked is now included in the bank CSV export.
        fixture.Clock.SetUtcNow(PaymentsIntegrationFixture.BaseUtcNow.AddHours(72));
        await using (AsyncServiceScope scope = fixture.CreateScope())
        {
            IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
            Result<ExportVendorPayoutsResponse> afterExpiry = await dispatcher.SendAsync(
                new ExportVendorPayoutsQuery("EGP", AsOfUtc: null),
                ct);

            Assert.True(afterExpiry.IsSuccess);
            Assert.Equal(2, afterExpiry.Value.EligibleCount);
            Assert.Equal(0, afterExpiry.Value.BlockedCoolingOffCount);
            Assert.Equal(1, afterExpiry.Value.MissingBankAccountCount);
            Assert.Equal(425_000, afterExpiry.Value.TotalEligibleMinorUnits);
            Assert.Contains(vendorEligible.ToString("D"), afterExpiry.Value.CsvContent, StringComparison.Ordinal);
            Assert.Contains(vendorBlocked.ToString("D"), afterExpiry.Value.CsvContent, StringComparison.Ordinal);
            Assert.Contains(",EGP,275000,2750.00,", afterExpiry.Value.CsvContent, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ChangeBankDetails_HonorsConfiguredCustomCoolingOffPeriod()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await fixture.ResetDatabaseAsync(ct);

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{PayoutOptions.SectionName}:BankChangeCoolingOffHours"] = "24",
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(fixture.Clock);
        services.AddOrbitPersistence();
        services.AddPaymentsModule(fixture.ConnectionString, configuration);

        await using ServiceProvider sp = services.BuildServiceProvider();
        await using AsyncServiceScope scope = sp.CreateAsyncScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result<ChangeBankDetailsResponse> result = await dispatcher.SendAsync(
            new ChangeBankDetailsCommand(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                "Giza Electronics",
                "QNB Alahli",
                ValidEgyptIban1,
                null,
                "EGP"),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(PaymentsIntegrationFixture.BaseUtcNow.AddHours(24), result.Value.CoolingOffUntil);
    }
}
