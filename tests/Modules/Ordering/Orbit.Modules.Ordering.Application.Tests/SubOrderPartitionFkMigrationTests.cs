using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

using Orbit.BuildingBlocks.Infrastructure.Persistence.Partitioning;
using Orbit.Modules.Ordering.Infrastructure.Persistence;
using Orbit.Modules.Ordering.Infrastructure.Persistence.Migrations;

namespace Orbit.Modules.Ordering.Application.Tests;

public sealed class SubOrderPartitionFkMigrationTests
{
    [Fact]
    public void OrderingDbContext_HasNoPendingModelChanges_AndUsesCompositeSubOrderForeignKeysOnly()
    {
        OrderingDbContextFactory factory = new();
        using OrderingDbContext dbContext = factory.CreateDbContext([]);

        AssertNoPendingModelChanges(dbContext);

        IEntityType subOrderEntity = dbContext.Model.FindEntityType("Orbit.Modules.Ordering.Domain.Orders.SubOrder")!;
        Assert.Contains(
            subOrderEntity.GetKeys(),
            key => key.GetName() == "ak_sub_orders_placed_at_id"
                && key.Properties.Select(p => p.GetColumnName()).SequenceEqual(["placed_at", "id"]));

        IForeignKey[] inboundFks =
        [
            .. dbContext.Model.GetEntityTypes()
                .SelectMany(e => e.GetForeignKeys())
                .Where(fk => fk.PrincipalEntityType == subOrderEntity),
        ];

        Assert.NotEmpty(inboundFks);
        Assert.All(inboundFks, fk =>
        {
            string[] principalColumns = [.. fk.PrincipalKey.Properties.Select(p => p.GetColumnName())];
            Assert.True(
                MonthlyPartitionMigrator.IsPartitionCompatibleForeignKey(principalColumns, OrbitPartitionedTables.SubOrders),
                $"FK '{fk.GetConstraintName()}' references [{string.Join(", ", principalColumns)}], which is not partition-compatible.");
        });
    }

    [Fact]
    public void Migration0006_GeneratesBackfillTriggerAndCompositeFkWithoutSingleColumnInboundFk()
    {
        OrderingDbContextFactory factory = new();
        using OrderingDbContext dbContext = factory.CreateDbContext([]);

        IMigrationsSqlGenerator sqlGenerator = dbContext.GetService<IMigrationsSqlGenerator>();
        MakeSubOrderFksPartitionReady migration = new();
        IReadOnlyList<MigrationCommand> commands = sqlGenerator.Generate(
            migration.UpOperations,
            dbContext.Model);
        string sql = string.Join('\n', commands.Select(c => c.CommandText));

        Assert.Contains("ak_sub_orders_placed_at_id", sql, StringComparison.Ordinal);
        Assert.Contains("UNIQUE (placed_at, id)", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sub_order_placed_at", sql, StringComparison.Ordinal);
        Assert.Contains("UPDATE ordering.order_lines", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FROM ordering.sub_orders", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ALTER COLUMN sub_order_placed_at SET NOT NULL", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("trg_order_lines_sync_sub_order_placed_at", sql, StringComparison.Ordinal);
        Assert.Contains("DROP CONSTRAINT \"FK_order_lines_sub_orders_sub_order_id\"", sql, StringComparison.Ordinal);
        Assert.Contains("fk_order_lines_sub_order_placed_at_id", sql, StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY (sub_order_placed_at, sub_order_id)", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("REFERENCES ordering.sub_orders (placed_at, id)", sql, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertNoPendingModelChanges(OrderingDbContext dbContext)
    {
        IMigrationsAssembly migrationsAssembly = dbContext.GetService<IMigrationsAssembly>();
        IModelRuntimeInitializer modelRuntimeInitializer = dbContext.GetService<IModelRuntimeInitializer>();
        IDesignTimeModel designTimeModel = dbContext.GetService<IDesignTimeModel>();
        IMigrationsModelDiffer differ = dbContext.GetService<IMigrationsModelDiffer>();
        IRelationalModel? snapshotModel = migrationsAssembly.ModelSnapshot is null
            ? null
            : modelRuntimeInitializer.Initialize(migrationsAssembly.ModelSnapshot.Model).GetRelationalModel();
        IReadOnlyList<MigrationOperation> diffs = differ.GetDifferences(snapshotModel, designTimeModel.Model.GetRelationalModel());
        Assert.True(
            diffs.Count == 0,
            "Pending EF Core model changes detected: " + string.Join("; ", diffs.Select(DescribeOperation)));
    }

    private static string DescribeOperation(MigrationOperation operation) => operation switch
    {
        DropColumnOperation op => $"DropColumn({op.Schema}.{op.Table}.{op.Name})",
        AddColumnOperation op => $"AddColumn({op.Schema}.{op.Table}.{op.Name})",
        AlterColumnOperation op => $"AlterColumn({op.Schema}.{op.Table}.{op.Name})",
        _ => operation.ToString() ?? operation.GetType().Name,
    };
}
