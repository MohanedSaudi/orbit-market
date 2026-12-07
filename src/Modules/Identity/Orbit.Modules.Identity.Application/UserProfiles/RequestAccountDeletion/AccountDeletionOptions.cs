namespace Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;

internal sealed class AccountDeletionOptions
{
    public const string SectionName = "Identity:AccountDeletion";

    public TimeSpan GracePeriod { get; set; } = TimeSpan.FromDays(30);
}
