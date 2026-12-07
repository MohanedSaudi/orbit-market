using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Inventory.Domain.StockItems;

internal sealed class Warehouse : Entity<WarehouseId>
{
    public const int MaxCodeLength = 32;
    public const int MaxNameLength = 120;

    private Warehouse()
    {
        Code = string.Empty;
        Name = string.Empty;
    }

    private Warehouse(
        WarehouseId id,
        Guid storeId,
        string code,
        string name,
        bool isDefault,
        DateTimeOffset createdAt)
        : base(id)
    {
        StoreId = storeId;
        Code = code;
        Name = name;
        IsDefault = isDefault;
        IsActive = true;
        CreatedAt = createdAt;
    }

    public Guid StoreId { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public bool IsDefault { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<Warehouse> Create(
        Guid storeId,
        string code,
        string name,
        bool isDefault,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (storeId == Guid.Empty)
        {
            return StockErrors.InvalidStoreId;
        }

        string trimmedCode = code?.Trim().ToUpperInvariant() ?? string.Empty;
        string trimmedName = name?.Trim() ?? string.Empty;

        if (trimmedCode.Length is 0 or > MaxCodeLength || trimmedName.Length is 0 or > MaxNameLength)
        {
            return StockErrors.InvalidWarehouse;
        }

        return Result.Success(new Warehouse(
            WarehouseId.New(timeProvider),
            storeId,
            trimmedCode,
            trimmedName,
            isDefault,
            timeProvider.GetUtcNow()));
    }

    public bool Deactivate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (!IsActive)
        {
            return false;
        }

        IsActive = false;
        return true;
    }

    public bool Activate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (IsActive)
        {
            return false;
        }

        IsActive = true;
        return true;
    }
}
