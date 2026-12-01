using Orbit.Modules.Pricing.Contracts.Dtos;

namespace Orbit.Modules.Pricing.Contracts;

public interface IPricingApi
{
    Task<PriceCartResultDto> PriceCartAsync(
        PriceCartRequestDto request,
        CancellationToken cancellationToken);

    Task<SkuPriceDto?> GetSkuPriceAsync(
        Guid skuId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SkuPriceDto>> GetSkuPricesAsync(
        IReadOnlyCollection<Guid> skuIds,
        CancellationToken cancellationToken);
}
