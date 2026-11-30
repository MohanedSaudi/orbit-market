namespace Orbit.Modules.Vendors.Contracts.Dtos;

public sealed record StoreDto(
    Guid Id,
    Guid ApplicationId,
    string Name,
    string? NameAr,
    string Status,
    string? ReturnPolicy,
    string? ShippingPolicy,
    string? SupportEmail,
    string? SupportPhone,
    DateTimeOffset CreatedAt);

public sealed record StoreMemberDto(
    Guid Id,
    Guid StoreId,
    Guid? UserId,
    string Email,
    string Role,
    string Status,
    DateTimeOffset InvitedAt,
    DateTimeOffset? AcceptedAt);
