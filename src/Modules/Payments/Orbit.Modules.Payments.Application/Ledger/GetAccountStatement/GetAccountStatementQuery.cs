using FluentValidation;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Payments.Application.Ledger.GetAccountStatement;

internal sealed record GetAccountStatementQuery(
    Guid LedgerAccountId,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Limit = 50,
    DateTimeOffset? CursorPostedAt = null,
    Guid? CursorLineId = null) : IQuery<AccountStatementDto>;

internal sealed class GetAccountStatementQueryValidator : AbstractValidator<GetAccountStatementQuery>
{
    public const int MaxLimit = 200;

    public GetAccountStatementQueryValidator()
    {
        RuleFor(x => x.LedgerAccountId).NotEmpty();
        RuleFor(x => x.Limit).InclusiveBetween(1, MaxLimit);
        RuleFor(x => x.ToUtc)
            .GreaterThanOrEqualTo(x => x.FromUtc!.Value)
            .When(x => x.FromUtc.HasValue && x.ToUtc.HasValue);
        RuleFor(x => x)
            .Must(x => x.CursorPostedAt.HasValue == x.CursorLineId.HasValue)
            .WithMessage("CursorPostedAt and CursorLineId must both be provided or both omitted.");
        RuleFor(x => x.CursorLineId)
            .NotEqual(Guid.Empty)
            .When(x => x.CursorLineId.HasValue);
    }
}

internal sealed class GetAccountStatementQueryHandler(
    ILedgerReadRepository ledgerReadRepository)
    : IQueryHandler<GetAccountStatementQuery, AccountStatementDto>
{
    public async Task<Result<AccountStatementDto>> HandleAsync(
        GetAccountStatementQuery request,
        CancellationToken cancellationToken)
    {
        AccountStatementDto? statement = await ledgerReadRepository
            .GetAccountStatementAsync(
                request.LedgerAccountId,
                request.FromUtc?.ToUniversalTime(),
                request.ToUtc?.ToUniversalTime(),
                request.Limit,
                request.CursorPostedAt?.ToUniversalTime(),
                request.CursorLineId,
                cancellationToken)
            .ConfigureAwait(false);

        if (statement is null)
        {
            return Error.NotFound(
                "Ledger.AccountNotFound",
                $"Ledger account '{request.LedgerAccountId}' was not found.");
        }

        return Result.Success(statement);
    }
}
