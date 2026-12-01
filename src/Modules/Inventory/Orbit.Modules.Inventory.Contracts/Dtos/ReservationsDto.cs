namespace Orbit.Modules.Inventory.Contracts.Dtos;

public sealed record ReservationLineDto(
    Guid LineId,
    Guid StockItemId,
    Guid SkuId,
    int Quantity);

public sealed record ReservationDto(
    Guid ReservationId,
    Guid OrderGroupId,
    Guid BuyerId,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? CommittedAt,
    DateTimeOffset? ReleasedAt,
    DateTimeOffset? ExpiredAt,
    string? ReleaseReason,
    IReadOnlyList<ReservationLineDto> Lines);

public sealed record ReserveStockLineRequestDto(
    Guid SkuId,
    int Quantity);

public sealed record ReserveStockRequestDto(
    Guid OrderGroupId,
    Guid BuyerId,
    IReadOnlyList<ReserveStockLineRequestDto> Lines);

public sealed record ReserveStockResultDto(
    bool Succeeded,
    Guid? ReservationId,
    DateTimeOffset? ExpiresAt,
    string? ErrorCode,
    string? ErrorDescription,
    Guid? FailedSkuId);

public sealed record ReservationOperationResultDto(
    bool Succeeded,
    string? ErrorCode,
    string? ErrorDescription);
