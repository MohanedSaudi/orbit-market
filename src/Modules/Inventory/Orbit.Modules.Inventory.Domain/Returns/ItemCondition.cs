namespace Orbit.Modules.Inventory.Domain.Returns;

internal enum ItemCondition
{
    Good = 1,
    Damaged = 2,
}

internal enum InspectionStatus
{
    Pending = 0,
    Restocked = 1,
    MarkedDamaged = 2,
}
