using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Payouts;

namespace Orbit.Modules.Payments.Application.Payouts.ListPayoutBatches;

internal sealed record ListPayoutBatchesQuery(string? Status) : IQuery<IReadOnlyList<PayoutBatchDto>>;

internal sealed class ListPayoutBatchesQueryValidator : AbstractValidator<ListPayoutBatchesQuery>
{
    public ListPayoutBatchesQueryValidator()
    {
        RuleFor(x => x.Status)
            .Must(BeNullOrValidStatus)
            .WithMessage("Status must be a valid payout batch status when provided.");
    }

    private static bool BeNullOrValidStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return true;
        }

        return Enum.TryParse(status.Trim(), ignoreCase: true, out PayoutBatchStatus parsed)
            && Enum.IsDefined(parsed);
    }
}

internal sealed class ListPayoutBatchesQueryHandler(IPayoutBatchReadRepository readRepository)
    : IQueryHandler<ListPayoutBatchesQuery, IReadOnlyList<PayoutBatchDto>>
{
    public async Task<Result<IReadOnlyList<PayoutBatchDto>>> HandleAsync(
        ListPayoutBatchesQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? normalizedStatus = string.IsNullOrWhiteSpace(request.Status)
            ? null
            : request.Status.Trim();

        IReadOnlyList<PayoutBatchDto> batches = await readRepository
            .ListBatchesAsync(normalizedStatus, cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(batches);
    }
}
