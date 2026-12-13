using System.Diagnostics;

using FluentValidation;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Disputes;

namespace Orbit.Modules.Payments.Application.Disputes.SubmitEvidence;

internal sealed record SubmitEvidenceCommand(
    Guid ChargebackId,
    string EvidenceType,
    string Summary,
    string? DocumentUri,
    Guid SubmittedBy) : ICommand<SubmitEvidenceResponse>;

internal sealed record SubmitEvidenceResponse(
    Guid ChargebackId,
    Guid EvidenceId,
    string ChargebackStatus,
    DateTimeOffset SubmittedAt);

internal sealed class SubmitEvidenceCommandValidator : AbstractValidator<SubmitEvidenceCommand>
{
    public SubmitEvidenceCommandValidator()
    {
        RuleFor(x => x.ChargebackId).NotEmpty();
        RuleFor(x => x.EvidenceType).NotEmpty().MaximumLength(Evidence.MaxEvidenceTypeLength);
        RuleFor(x => x.Summary).NotEmpty().MaximumLength(Evidence.MaxSummaryLength);
        RuleFor(x => x.DocumentUri)
            .MaximumLength(Evidence.MaxDocumentUriLength)
            .When(x => !string.IsNullOrWhiteSpace(x.DocumentUri));
        RuleFor(x => x.SubmittedBy).NotEmpty();
    }
}

internal sealed class SubmitEvidenceCommandHandler(
    IChargebackRepository chargebackRepository,
    TimeProvider timeProvider,
    ILogger<SubmitEvidenceCommandHandler> logger)
    : ICommandHandler<SubmitEvidenceCommand, SubmitEvidenceResponse>
{
    public async Task<Result<SubmitEvidenceResponse>> HandleAsync(
        SubmitEvidenceCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.disputes.submit_evidence");
        activity?.SetTag("orbit.payments.chargeback_id", request.ChargebackId);

        Chargeback? chargeback = await chargebackRepository
            .GetByIdAsync(ChargebackId.From(request.ChargebackId), cancellationToken)
            .ConfigureAwait(false);
        if (chargeback is null)
        {
            return DisputeErrors.ChargebackNotFound;
        }

        Result<Evidence> evidenceResult = chargeback.SubmitEvidence(
            request.EvidenceType,
            request.Summary,
            request.DocumentUri,
            request.SubmittedBy,
            timeProvider);
        if (evidenceResult.IsFailure)
        {
            return evidenceResult.Error;
        }

        Evidence evidence = evidenceResult.Value;

        PaymentsApplicationTelemetry.DisputeOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "submit_evidence"),
            new KeyValuePair<string, object?>("outcome", "ok"));
        PaymentsApplicationTelemetry.ChargebackEvidenceSubmitted(
            logger,
            chargeback.Id.Value,
            evidence.Id.Value,
            evidence.EvidenceType,
            evidence.SubmittedBy);

        return Result.Success(new SubmitEvidenceResponse(
            chargeback.Id.Value,
            evidence.Id.Value,
            chargeback.Status.ToString(),
            evidence.SubmittedAt));
    }
}
