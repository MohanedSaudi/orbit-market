using System.Reflection;

using Dapper;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;
using Orbit.Modules.Ordering.Infrastructure.Persistence;
using Orbit.Modules.Ordering.IntegrationTests.Fixtures;

namespace Orbit.Modules.Ordering.IntegrationTests;

[Collection(OrderingIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class SubOrderPartitionFkIntegrationTests(OrderingIntegrationFixture fixture)
{
    [Fact]
    public async Task Migration0006_BackfillsSyncsTriggerEnforcesCompositeFkAndCutsOverViaMonthlyPartitionMigrator()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string tempDb = $"orbit_ord_part_{Guid.NewGuid():N}"[..24];
        NpgsqlConnectionStringBuilder adminCsb = new(fixture.ConnectionString) { Database = "postgres" };
        NpgsqlConnectionStringBuilder tempCsb = new(fixture.ConnectionString) { Database = tempDb };

        await using NpgsqlConnection adminConn = new(adminCsb.ConnectionString);
        await adminConn.OpenAsync(ct);
        await adminConn.ExecuteAsync(new CommandDefinition($"""CREATE DATABASE "{tempDb}";""", cancellationToken: ct));

        try
        {
            DbContextOptions<OrderingDbContext> options = new DbContextOptionsBuilder<OrderingDbContext>()
                .UseNpgsql(tempCsb.ConnectionString, npgsql =>
                    npgsql.MigrationsHistoryTable("__ef_migrations_history", OrderingDbContext.SchemaName))
                .Options;

            await using OrderingDbContext db = new(options, fixture.Clock);

            // Apply 0001..0005 explicitly (EF Core short-ID FindMigrationId rejects "0005_..."),
            // seed historical rows, then apply 0006 via real Database.MigrateAsync().
            await ApplyMigrationsBeforeAsync(db, "0006_MakeSubOrderFksPartitionReady", ct);

            Guid orderGroupId = Guid.CreateVersion7();
            Guid subOrderId = Guid.CreateVersion7();
            Guid lineId = Guid.CreateVersion7();
            DateTimeOffset placedAt = new(2026, 10, 12, 8, 30, 0, TimeSpan.Zero);

            await using NpgsqlConnection tempConn = new(tempCsb.ConnectionString);
            await tempConn.OpenAsync(ct);
            await InsertOrderGroupAsync(tempConn, orderGroupId, placedAt, ct);
            await InsertSubOrderAsync(tempConn, subOrderId, orderGroupId, placedAt, ct);
            await tempConn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO ordering.order_lines (
                    id, sub_order_id, sku_id, sku_code, quantity,
                    unit_price_minor_units, unit_price_currency,
                    gross_amount_minor_units, gross_amount_currency,
                    discount_amount_minor_units, discount_amount_currency,
                    net_amount_minor_units, net_amount_currency,
                    tax_rate, tax_amount_minor_units, tax_amount_currency,
                    commission_rate, min_item_commission_fee_minor_units, priced_at,
                    is_cancelled)
                VALUES (
                    @Id, @SubOrderId, @SkuId, 'SKU-OLD', 1,
                    1000, 'EGP', 1000, 'EGP', 0, 'EGP', 1000, 'EGP',
                    0.14, 123, 'EGP', 0.10, 0, @PlacedAt, false);
                """,
                new { Id = lineId, SubOrderId = subOrderId, SkuId = Guid.CreateVersion7(), PlacedAt = placedAt },
                cancellationToken: ct));

            // Apply 0006 additive expand-contract inbound FK migration via real EF Core MigrateAsync().
            await db.Database.MigrateAsync(ct);

            // Backfill populated sub_order_placed_at accurately.
            DateTime backfilled = await tempConn.QuerySingleAsync<DateTime>(new CommandDefinition(
                "SELECT sub_order_placed_at FROM ordering.order_lines WHERE id = @Id;",
                new { Id = lineId },
                cancellationToken: ct));
            Assert.Equal(placedAt, new DateTimeOffset(DateTime.SpecifyKind(backfilled, DateTimeKind.Utc), TimeSpan.Zero));

            // Verify no single-column inbound FK remains targeting ordering.sub_orders.
            string[] singleColFks = [.. await tempConn.QueryAsync<string>(new CommandDefinition(
                """
                SELECT con.conname
                FROM pg_constraint con
                JOIN pg_class target ON target.oid = con.confrelid
                JOIN pg_namespace target_ns ON target_ns.oid = target.relnamespace
                WHERE con.contype = 'f'
                  AND con.conparentid = 0
                  AND target_ns.nspname = 'ordering'
                  AND target.relname = 'sub_orders'
                  AND array_length(con.confkey, 1) < 2;
                """,
                cancellationToken: ct))];
            Assert.Empty(singleColFks);

            // Raw insert omitting sub_order_placed_at is auto-populated by trigger.
            Guid triggeredLineId = Guid.CreateVersion7();
            await tempConn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO ordering.order_lines (
                    id, sub_order_id, sku_id, sku_code, quantity,
                    unit_price_minor_units, unit_price_currency,
                    gross_amount_minor_units, gross_amount_currency,
                    discount_amount_minor_units, discount_amount_currency,
                    net_amount_minor_units, net_amount_currency,
                    tax_rate, tax_amount_minor_units, tax_amount_currency,
                    commission_rate, min_item_commission_fee_minor_units, priced_at,
                    is_cancelled)
                VALUES (
                    @Id, @SubOrderId, @SkuId, 'SKU-TRG', 1,
                    1000, 'EGP', 1000, 'EGP', 0, 'EGP', 1000, 'EGP',
                    0.14, 123, 'EGP', 0.10, 0, @PlacedAt, false);
                """,
                new { Id = triggeredLineId, SubOrderId = subOrderId, SkuId = Guid.CreateVersion7(), PlacedAt = placedAt },
                cancellationToken: ct));

            DateTime triggerValue = await tempConn.QuerySingleAsync<DateTime>(new CommandDefinition(
                "SELECT sub_order_placed_at FROM ordering.order_lines WHERE id = @Id;",
                new { Id = triggeredLineId },
                cancellationToken: ct));
            Assert.Equal(placedAt, new DateTimeOffset(DateTime.SpecifyKind(triggerValue, DateTimeKind.Utc), TimeSpan.Zero));

            // Mismatched sub_order_placed_at is rejected by the composite FK.
            PostgresException mismatchEx = await Assert.ThrowsAsync<PostgresException>(() =>
                tempConn.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO ordering.order_lines (
                        id, sub_order_id, sub_order_placed_at, sku_id, sku_code, quantity,
                        unit_price_minor_units, unit_price_currency,
                        gross_amount_minor_units, gross_amount_currency,
                        discount_amount_minor_units, discount_amount_currency,
                        net_amount_minor_units, net_amount_currency,
                        tax_rate, tax_amount_minor_units, tax_amount_currency,
                        commission_rate, min_item_commission_fee_minor_units, priced_at,
                        is_cancelled)
                    VALUES (
                        @Id, @SubOrderId, @WrongAt, @SkuId, 'SKU-BAD', 1,
                        1000, 'EGP', 1000, 'EGP', 0, 'EGP', 1000, 'EGP',
                        0.14, 123, 'EGP', 0.10, 0, @PlacedAt, false);
                    """,
                    new { Id = Guid.CreateVersion7(), SubOrderId = subOrderId, WrongAt = placedAt.AddDays(5), SkuId = Guid.CreateVersion7(), PlacedAt = placedAt },
                    cancellationToken: ct)));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, mismatchEx.SqlState);

            // End-to-end MonthlyPartitionMigrator expand + cutover + contract succeeds cleanly.
            var partitionMigrator = new MonthlyPartitionMigrator(fixture.Clock, NullLogger<MonthlyPartitionMigrator>.Instance);
            PartitionExpandResult expand = await partitionMigrator.ExpandAndBackfillAsync(
                tempConn, OrbitPartitionedTables.SubOrders, new PartitionExpandOptions(MonthsAhead: 2), ct);
            Assert.False(expand.AlreadyPartitioned);
            Assert.Equal(1, expand.RowsBackfilled);

            PartitionCutoverResult cutover = await partitionMigrator.CutoverAsync(
                tempConn, OrbitPartitionedTables.SubOrders, TimeSpan.FromSeconds(5), ct);
            Assert.Equal(1, cutover.VerifiedRowCount);

            string? relkind = await tempConn.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
                """
                SELECT c.relkind::text
                FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'ordering' AND c.relname = 'sub_orders';
                """,
                cancellationToken: ct));
            Assert.Equal("p", relkind);

            // Post-cutover insert omitting sub_order_placed_at resolves against the new partitioned sub_orders table.
            Guid postCutoverSubOrderId = Guid.CreateVersion7();
            DateTimeOffset postCutoverAt = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
            await InsertSubOrderAsync(tempConn, postCutoverSubOrderId, orderGroupId, postCutoverAt, ct);
            await tempConn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO ordering.order_lines (
                    id, sub_order_id, sku_id, sku_code, quantity,
                    unit_price_minor_units, unit_price_currency,
                    gross_amount_minor_units, gross_amount_currency,
                    discount_amount_minor_units, discount_amount_currency,
                    net_amount_minor_units, net_amount_currency,
                    tax_rate, tax_amount_minor_units, tax_amount_currency,
                    commission_rate, min_item_commission_fee_minor_units, priced_at,
                    is_cancelled)
                VALUES (
                    @Id, @SubOrderId, @SkuId, 'SKU-NEW', 1,
                    1000, 'EGP', 1000, 'EGP', 0, 'EGP', 1000, 'EGP',
                    0.14, 123, 'EGP', 0.10, 0, @PlacedAt, false);
                """,
                new { Id = Guid.CreateVersion7(), SubOrderId = postCutoverSubOrderId, SkuId = Guid.CreateVersion7(), PlacedAt = postCutoverAt },
                cancellationToken: ct));

            Assert.True(await partitionMigrator.ContractAsync(tempConn, OrbitPartitionedTables.SubOrders, ct));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await adminConn.ExecuteAsync(new CommandDefinition($"""DROP DATABASE IF EXISTS "{tempDb}" WITH (FORCE);""", cancellationToken: ct));
        }
    }

    private static Task<int> InsertOrderGroupAsync(NpgsqlConnection conn, Guid orderGroupId, DateTimeOffset now, CancellationToken ct) =>
        conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ordering.order_groups (
                id, buyer_id, cart_id, idempotency_key, step, currency_code,
                grand_total_minor_units, grand_total_currency,
                shipping_recipient_name, shipping_phone, shipping_line1, shipping_city,
                shipping_governorate_code, shipping_country_code,
                started_at, expires_at, is_expired_failure, updated_at, reservation_ids, sub_order_ids)
            VALUES (
                @Id, @BuyerId, @CartId, @Key, 'Completed', 'EGP',
                1000, 'EGP', 'Buyer', '+201000000000', 'Street 1', 'Cairo', 'C', 'EG',
                @Now, @Now, false, @Now, '[]'::jsonb, '[]'::jsonb);
            """,
            new { Id = orderGroupId, BuyerId = Guid.CreateVersion7(), CartId = Guid.CreateVersion7(), Key = $"key-{orderGroupId:N}", Now = now },
            cancellationToken: ct));

    private static Task<int> InsertSubOrderAsync(NpgsqlConnection conn, Guid subOrderId, Guid orderGroupId, DateTimeOffset placedAt, CancellationToken ct) =>
        conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ordering.sub_orders (
                id, order_group_id, buyer_id, store_id, status, currency_code,
                shipping_recipient_name, shipping_phone, shipping_line1, shipping_city,
                shipping_governorate_code, shipping_country_code,
                shipping_fee_minor_units, shipping_fee_currency,
                subtotal_minor_units, subtotal_currency,
                total_minor_units, total_currency,
                return_window_days, placed_at, is_flagged_for_review, updated_at)
            VALUES (
                @Id, @OrderGroupId, @BuyerId, @StoreId, 'Placed', 'EGP',
                'Buyer', '+201000000000', 'Street 1', 'Cairo', 'C', 'EG',
                0, 'EGP', 1000, 'EGP', 1000, 'EGP',
                14, @PlacedAt, false, @PlacedAt);
            """,
            new { Id = subOrderId, OrderGroupId = orderGroupId, BuyerId = Guid.CreateVersion7(), StoreId = Guid.CreateVersion7(), PlacedAt = placedAt },
            cancellationToken: ct));

    private static async Task ApplyMigrationsBeforeAsync(OrderingDbContext db, string stopBeforeMigrationId, CancellationToken ct)
    {
        IMigrationsAssembly migrationsAssembly = db.GetService<IMigrationsAssembly>();
        IMigrationsSqlGenerator sqlGenerator = db.GetService<IMigrationsSqlGenerator>();
        IHistoryRepository historyRepository = db.GetService<IHistoryRepository>();
        ICurrentDbContext currentDbContext = db.GetService<ICurrentDbContext>();

        await db.Database.ExecuteSqlRawAsync(
            """CREATE SCHEMA IF NOT EXISTS "ordering";""",
            ct);
        await db.Database.ExecuteSqlRawAsync(historyRepository.GetCreateIfNotExistsScript(), ct);

        foreach ((string id, TypeInfo typeInfo) in migrationsAssembly.Migrations.OrderBy(static m => m.Key, StringComparer.Ordinal))
        {
            if (string.Equals(id, stopBeforeMigrationId, StringComparison.Ordinal))
            {
                break;
            }

            Migration migration = migrationsAssembly.CreateMigration(typeInfo, currentDbContext.Context.Database.ProviderName!);
            IReadOnlyList<MigrationCommand> commands = sqlGenerator.Generate(migration.UpOperations);
            foreach (MigrationCommand command in commands)
            {
                await db.Database.ExecuteSqlRawAsync(command.CommandText, ct);
            }

            await db.Database.ExecuteSqlRawAsync(
                historyRepository.GetInsertScript(new HistoryRow(id, ProductInfo.GetVersion())),
                ct);
        }
    }
}
