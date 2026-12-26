using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts.GetPayoutBatch;

internal sealed record GetPayoutBatchQuery(Guid PayoutBatchId) : IQuery<PayoutBatchDto>;

internal sealed class GetPayoutBatchQueryValidator : AbstractValidator<GetPayoutBatchQuery>
{
    public GetPayoutBatchQueryValidator()
    {
        RuleFor(x => x.PayoutBatchId).NotEmpty();
    }
}

internal sealed class GetPayoutBatchQueryHandler(IPayoutBatchReadRepository readRepository)
    : IQueryHandler<GetPayoutBatchQuery, PayoutBatchDto>
{
    public async Task<Result<PayoutBatchDto>> HandleAsync(
        GetPayoutBatchQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        PayoutBatchDto? batch = await readRepository
            .GetBatchByIdAsync(request.PayoutBatchId, cancellationToken)
            .ConfigureAwait(false);

        return batch is null
            ? PayoutErrors.BatchNotFound
            : Result.Success(batch);
    }
}
