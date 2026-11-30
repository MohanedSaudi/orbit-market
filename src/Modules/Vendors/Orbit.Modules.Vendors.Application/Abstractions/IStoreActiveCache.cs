namespace Orbit.Modules.Vendors.Application.Abstractions;

internal interface IStoreActiveCache
{
    bool TryGet(Guid storeId, out bool isActive);

    void Set(Guid storeId, bool isActive);

    void Invalidate(Guid storeId);
}
