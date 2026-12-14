using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Commission;

namespace Orbit.Modules.Payments.Application.Commission.ResolveCommissionRate;

internal sealed record ResolveCommissionRateQuery(
    Guid VendorId,
    Guid CategoryId) : IQuery<ResolvedCommissionRateDto>;

internal sealed record ResolveCommissionRatesQuery(
    IReadOnlyList<ResolveCommissionRateRequestDto> Requests) : IQuery<IReadOnlyList<ResolvedCommissionRateDto>>;

internal sealed class ResolveCommissionRateQueryValidator : AbstractValidator<ResolveCommissionRateQuery>
{
    public ResolveCommissionRateQueryValidator()
    {
        RuleFor(x => x.VendorId).NotEmpty();
    }
}

internal sealed class ResolveCommissionRatesQueryValidator : AbstractValidator<ResolveCommissionRatesQuery>
{
    public ResolveCommissionRatesQueryValidator()
    {
        RuleFor(x => x.Requests).NotNull();
        RuleForEach(x => x.Requests).ChildRules(item =>
        {
            item.RuleFor(r => r.VendorId).NotEmpty();
        });
    }
}

internal sealed class ResolveCommissionRateQueryHandler(
    ICategoryCommissionRateRepository categoryRateRepository,
    IVendorCommissionProfileRepository vendorProfileRepository,
    IOptions<CommissionOptions> options)
    : IQueryHandler<ResolveCommissionRateQuery, ResolvedCommissionRateDto>
{
    public async Task<Result<ResolvedCommissionRateDto>> HandleAsync(
        ResolveCommissionRateQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.commission.resolve_rate");
        activity?.SetTag("orbit.payments.vendor_id", request.VendorId);
        activity?.SetTag("orbit.payments.category_id", request.CategoryId);

        Result<CommissionPolicy> policyResult = options.Value.ToPolicy();
        if (policyResult.IsFailure)
        {
            return policyResult.Error;
        }

        CategoryCommissionRate? categoryRate = request.CategoryId == Guid.Empty
            ? null
            : await categoryRateRepository
                .GetByCategoryIdAsync(request.CategoryId, cancellationToken)
                .ConfigureAwait(false);
        VendorCommissionProfile? vendorProfile = await vendorProfileRepository
            .GetByVendorIdAsync(request.VendorId, cancellationToken)
            .ConfigureAwait(false);

        CommissionRateResolution resolution = CommissionRateResolver.Resolve(
            categoryRate,
            vendorProfile,
            policyResult.Value);

        PaymentsApplicationTelemetry.CommissionOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "resolve_rate"),
            new KeyValuePair<string, object?>("outcome", "ok"));

        return Result.Success(ToDto(request.VendorId, request.CategoryId, resolution));
    }

    internal static ResolvedCommissionRateDto ToDto(
        Guid vendorId,
        Guid categoryId,
        CommissionRateResolution resolution) =>
        new(
            vendorId,
            categoryId,
            resolution.EffectiveRate,
            resolution.CategoryBaseRate,
            resolution.TierReductionRate,
            resolution.PlanReductionRate,
            resolution.GlobalFloorRate,
            resolution.MinItemFee.MinorUnits,
            resolution.MinItemFee.Currency.Code);
}

internal sealed class ResolveCommissionRatesQueryHandler(
    ICategoryCommissionRateRepository categoryRateRepository,
    IVendorCommissionProfileRepository vendorProfileRepository,
    IOptions<CommissionOptions> options)
    : IQueryHandler<ResolveCommissionRatesQuery, IReadOnlyList<ResolvedCommissionRateDto>>
{
    public async Task<Result<IReadOnlyList<ResolvedCommissionRateDto>>> HandleAsync(
        ResolveCommissionRatesQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Requests.Count == 0)
        {
            return Result.Success<IReadOnlyList<ResolvedCommissionRateDto>>([]);
        }

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.commission.resolve_rates_batch");
        activity?.SetTag("orbit.payments.request_count", request.Requests.Count);

        Result<CommissionPolicy> policyResult = options.Value.ToPolicy();
        if (policyResult.IsFailure)
        {
            return policyResult.Error;
        }

        Guid[] categoryIds =
        [
            .. request.Requests
                .Select(static r => r.CategoryId)
                .Where(static id => id != Guid.Empty)
                .Distinct(),
        ];
        Guid[] vendorIds =
        [
            .. request.Requests
                .Select(static r => r.VendorId)
                .Where(static id => id != Guid.Empty)
                .Distinct(),
        ];

        IReadOnlyDictionary<Guid, CategoryCommissionRate> categoryRates = categoryIds.Length == 0
            ? new Dictionary<Guid, CategoryCommissionRate>()
            : await categoryRateRepository.GetByCategoryIdsAsync(categoryIds, cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<Guid, VendorCommissionProfile> vendorProfiles = vendorIds.Length == 0
            ? new Dictionary<Guid, VendorCommissionProfile>()
            : await vendorProfileRepository.GetByVendorIdsAsync(vendorIds, cancellationToken).ConfigureAwait(false);

        List<ResolvedCommissionRateDto> resolved = new(request.Requests.Count);
        foreach (ResolveCommissionRateRequestDto item in request.Requests)
        {
            categoryRates.TryGetValue(item.CategoryId, out CategoryCommissionRate? categoryRate);
            vendorProfiles.TryGetValue(item.VendorId, out VendorCommissionProfile? vendorProfile);

            CommissionRateResolution resolution = CommissionRateResolver.Resolve(
                categoryRate,
                vendorProfile,
                policyResult.Value);
            resolved.Add(ResolveCommissionRateQueryHandler.ToDto(item.VendorId, item.CategoryId, resolution));
        }

        PaymentsApplicationTelemetry.CommissionOperations.Add(
            resolved.Count,
            new KeyValuePair<string, object?>("operation", "resolve_rates_batch"),
            new KeyValuePair<string, object?>("outcome", "ok"));

        return Result.Success<IReadOnlyList<ResolvedCommissionRateDto>>(resolved);
    }
}
