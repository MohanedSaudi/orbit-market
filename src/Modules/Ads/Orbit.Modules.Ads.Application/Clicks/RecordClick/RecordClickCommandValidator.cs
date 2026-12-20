using FluentValidation;

using Orbit.Modules.Ads.Domain.Clicks;

namespace Orbit.Modules.Ads.Application.Clicks.RecordClick;

internal sealed class RecordClickCommandValidator : AbstractValidator<RecordClickCommand>
{
    public const int MaxClickTokenLength = 2048;
    public const int MaxUserAgentLength = 512;

    public RecordClickCommandValidator()
    {
        RuleFor(x => x.ClickToken)
            .NotEmpty()
            .MaximumLength(MaxClickTokenLength);

        RuleFor(x => x.SessionId)
            .NotEmpty()
            .MaximumLength(AdClick.MaxSessionIdLength);

        RuleFor(x => x.UserAgent)
            .MaximumLength(MaxUserAgentLength)
            .When(x => x.UserAgent is not null);

        RuleFor(x => x.IpHash)
            .MaximumLength(AdClick.MaxIpHashLength)
            .When(x => x.IpHash is not null);
    }
}
