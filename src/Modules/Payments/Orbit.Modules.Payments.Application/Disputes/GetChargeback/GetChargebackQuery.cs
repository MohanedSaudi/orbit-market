using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Contracts.Dtos;
using Orbit.Modules.Payments.Domain.Disputes;

namespace Orbit.Modules.Payments.Application.Disputes.GetChargeback;

internal sealed record GetChargebackQuery(Guid ChargebackId) : IQuery<ChargebackDto>;

internal sealed class GetChargebackQueryValidator : AbstractValidator<GetChargebackQuery>
{
    public GetChargebackQueryValidator()
    {
        RuleFor(x => x.ChargebackId).NotEmpty();
    }
}

internal sealed class GetChargebackQueryHandler(IDisputeReadRepository readRepository)
    : IQueryHandler<GetChargebackQuery, ChargebackDto>
{
    public async Task<Result<ChargebackDto>> HandleAsync(
        GetChargebackQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        ChargebackDto? dto = await readRepository
            .GetChargebackAsync(request.ChargebackId, cancellationToken)
            .ConfigureAwait(false);
        return dto is null
            ? DisputeErrors.ChargebackNotFound
            : Result.Success(dto);
    }
}
