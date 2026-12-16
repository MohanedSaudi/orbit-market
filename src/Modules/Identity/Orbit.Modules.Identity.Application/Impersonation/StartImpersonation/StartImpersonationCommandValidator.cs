using FluentValidation;

namespace Orbit.Modules.Identity.Application.Impersonation.StartImpersonation;

internal sealed class StartImpersonationCommandValidator : AbstractValidator<StartImpersonationCommand>
{
    public StartImpersonationCommandValidator()
    {
        RuleFor(x => x.ActorSubjectId)
            .NotEmpty()
            .WithErrorCode(ImpersonationErrors.ActorSubjectRequired.Code);

        RuleFor(x => x.TargetUserId)
            .NotEmpty()
            .WithErrorCode(ImpersonationErrors.TargetUserIdRequired.Code);

        RuleFor(x => x.Reason)
            .Must(static r => !string.IsNullOrWhiteSpace(r))
            .WithErrorCode(ImpersonationErrors.ReasonRequired.Code)
            .WithMessage(ImpersonationErrors.ReasonRequired.Description)
            .MaximumLength(500)
            .WithErrorCode(ImpersonationErrors.ReasonTooLong.Code);

        RuleFor(x => x.DurationMinutes)
            .InclusiveBetween(1, ImpersonationOptions.AbsoluteMaxDurationMinutes)
            .When(x => x.DurationMinutes.HasValue)
            .WithErrorCode("Identity.Impersonation.InvalidDuration");
    }
}
