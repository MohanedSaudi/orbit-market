using System.Text.RegularExpressions;

using FluentValidation;

namespace Orbit.Api.Admin;

internal sealed record DlqReplayRequest(
    string QueueName,
    int MaxMessages = 10,
    string? Reason = null);

internal sealed record DlqReplayCommand(
    string QueueName,
    int MaxMessages,
    string ActorId,
    string? Reason);

internal sealed record ReplayedDlqMessageDto(
    string MessageId,
    string? EventType,
    string? CorrelationId);

internal sealed record DlqReplayResult(
    string QueueName,
    string DlqQueueName,
    IReadOnlyList<ReplayedDlqMessageDto> ReplayedMessages);

internal sealed record DlqReplayResponse(
    string QueueName,
    string DlqQueueName,
    string ActorId,
    int ReplayedCount,
    DateTimeOffset ReplayedAtUtc,
    IReadOnlyList<ReplayedDlqMessageDto> ReplayedMessages);

internal sealed partial class DlqReplayRequestValidator : AbstractValidator<DlqReplayRequest>
{
    public const int MaxBatchSize = 100;
    public const int MaxQueueNameLength = 200;
    public const int MaxReasonLength = 500;

    public DlqReplayRequestValidator()
    {
        RuleFor(x => x.QueueName)
            .NotEmpty()
            .MaximumLength(MaxQueueNameLength)
            .Must(BeValidQueueName)
            .WithMessage("QueueName must contain only lowercase letters, digits, dots, or hyphens (e.g. 'ordering.on-vendors').");

        RuleFor(x => x.MaxMessages)
            .InclusiveBetween(1, MaxBatchSize);

        RuleFor(x => x.Reason)
            .MaximumLength(MaxReasonLength)
            .When(x => !string.IsNullOrWhiteSpace(x.Reason));
    }

    private static bool BeValidQueueName(string? queueName)
    {
        if (string.IsNullOrWhiteSpace(queueName))
        {
            return false;
        }

        string trimmed = queueName.Trim();
        return ValidQueueNameRegex().IsMatch(trimmed)
            && !trimmed.Contains("..", StringComparison.Ordinal);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{1,198}[a-z0-9]$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidQueueNameRegex();
}
