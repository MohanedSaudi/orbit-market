namespace Orbit.Modules.Ordering.Domain.Returns;

internal enum ReturnReason
{
    Defective = 0,
    DamagedInTransit = 1,
    WrongItem = 2,
    NotAsDescribed = 3,
    ChangedMind = 4,
    Other = 5,
}
