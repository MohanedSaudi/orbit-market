using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Disputes;

namespace Orbit.Modules.Payments.Application.Disputes.SupportRefunds;

internal sealed record GetSupportRefundQuery(Guid SupportRefundRequestId) : IQuery<SupportRefundRequestDto>;

internal sealed class GetSupportRefundQueryValidator : AbstractValidator<GetSupportRefundQuery>
{
    public GetSupportRefundQueryValidator()
    {
        RuleFor(x => x.SupportRefundRequestId).NotEmpty();
    }
}

internal sealed class GetSupportRefundQueryHandler(IDisputeReadRepository readRepository)
    : IQueryHandler<GetSupportRefundQuery, SupportRefundRequestDto>
{
    public async Task<Result<SupportRefundRequestDto>> HandleAsync(
        GetSupportRefundQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        SupportRefundRequestDto? dto = await readRepository
            .GetSupportRefundAsync(request.SupportRefundRequestId, cancellationToken)
            .ConfigureAwait(false);
        return dto is null
            ? DisputeErrors.SupportRefundNotFound
            : Result.Success(dto);
    }
}
