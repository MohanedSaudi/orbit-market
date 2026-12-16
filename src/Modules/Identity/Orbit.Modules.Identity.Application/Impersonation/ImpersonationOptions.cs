namespace Orbit.Modules.Identity.Application.Impersonation;

internal sealed class ImpersonationOptions
{
    public const string SectionName = "Identity:Impersonation";
    public const int AbsoluteMaxDurationMinutes = 30;

    public int DefaultDurationMinutes { get; set; } = 15;

    public int MaxDurationMinutes { get; set; } = 30;
}
