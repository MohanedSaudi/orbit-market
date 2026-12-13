using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Ledger;

namespace Orbit.Modules.Payments.Application.Ledger.ReverseEntry;

internal sealed record ReverseEntryCommand(
    Guid OriginalJournalEntryId,
    string IdempotencyKey,
    string Reason) : ICommand<Guid>;

internal sealed class ReverseEntryCommandValidator : AbstractValidator<ReverseEntryCommand>
{
    public ReverseEntryCommandValidator()
    {
        RuleFor(x => x.OriginalJournalEntryId).NotEmpty();
        RuleFor(x => x.IdempotencyKey).NotEmpty().MaximumLength(JournalEntry.MaxIdempotencyKeyLength);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(JournalEntry.MaxDescriptionLength);
    }
}

internal sealed class ReverseEntryCommandHandler(
    IJournalEntryRepository journalEntryRepository,
    TimeProvider timeProvider,
    ILogger<ReverseEntryCommandHandler> logger)
    : ICommandHandler<ReverseEntryCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(
        ReverseEntryCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.reverse_entry");
        activity?.SetTag("orbit.payments.original_journal_entry_id", request.OriginalJournalEntryId);

        string normalizedKey = request.IdempotencyKey.Trim();
        JournalEntry? existingByKey = await journalEntryRepository
            .GetByIdempotencyKeyAsync(normalizedKey, cancellationToken)
            .ConfigureAwait(false);
        if (existingByKey is not null)
        {
            return Result.Success(existingByKey.Id.Value);
        }

        JournalEntryId originalId = JournalEntryId.From(request.OriginalJournalEntryId);
        JournalEntry? original = await journalEntryRepository
            .GetByIdAsync(originalId, cancellationToken)
            .ConfigureAwait(false);
        if (original is null)
        {
            return Error.NotFound(
                "Ledger.JournalEntryNotFound",
                $"Journal entry '{request.OriginalJournalEntryId}' was not found.");
        }

        if (await journalEntryRepository.ExistsReversalForAsync(original.Id, cancellationToken).ConfigureAwait(false))
        {
            return Error.Conflict(
                "Ledger.AlreadyReversed",
                $"Journal entry '{request.OriginalJournalEntryId}' has already been reversed.");
        }

        Result<JournalEntry> reversalResult = original.CreateReversal(normalizedKey, request.Reason, timeProvider);
        if (reversalResult.IsFailure)
        {
            return reversalResult.Error;
        }

        JournalEntry reversal = reversalResult.Value;
        await journalEntryRepository.AddAsync(reversal, cancellationToken).ConfigureAwait(false);

        PaymentsApplicationTelemetry.PaymentOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "reverse_entry"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.LedgerEntryReversed(
            logger,
            reversal.Id.Value,
            original.Id.Value,
            reversal.TotalDebits.MinorUnits,
            reversal.Currency.Code);

        return Result.Success(reversal.Id.Value);
    }
}
