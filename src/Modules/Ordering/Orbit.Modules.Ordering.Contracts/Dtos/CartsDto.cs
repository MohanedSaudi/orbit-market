namespace Orbit.Modules.Ordering.Contracts.Dtos;

public sealed record CartItemDto(
    Guid CartItemId,
    Guid SkuId,
    Guid StoreId,
    int Quantity);

public sealed record CartDto(
    Guid CartId,
    Guid? BuyerId,
    string? GuestToken,
    string Status,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<CartItemDto> Items);
