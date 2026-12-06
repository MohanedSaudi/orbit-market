using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Notifications;

public sealed record PreferenceId : StronglyTypedId
{
    private PreferenceId(Guid value)
        : base(value)
    {
    }

    public static PreferenceId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static PreferenceId From(Guid value) => new(value);
}

internal sealed class Preference : Entity<PreferenceId>
{
    private Preference()
    {
        PreferredLocale = "ar";
    }

    private Preference(
        PreferenceId id,
        Guid userId,
        bool emailEnabled,
        bool inAppEnabled,
        string preferredLocale,
        DateTimeOffset updatedAtUtc)
        : base(id)
    {
        UserId = userId;
        EmailEnabled = emailEnabled;
        InAppEnabled = inAppEnabled;
        PreferredLocale = preferredLocale;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid UserId { get; private set; }

    public bool EmailEnabled { get; private set; }

    public bool InAppEnabled { get; private set; }

    public string PreferredLocale { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static Result<Preference> CreateDefault(Guid userId, string preferredLocale, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (userId == Guid.Empty)
        {
            return Error.Validation("Notifications.EmptyUserId", "User ID is required.");
        }

        return Result.Success(new Preference(
            PreferenceId.New(timeProvider),
            userId,
            emailEnabled: true,
            inAppEnabled: true,
            NotificationRequest.NormalizeLocale(preferredLocale),
            timeProvider.GetUtcNow()));
    }

    public void Update(bool emailEnabled, bool inAppEnabled, string preferredLocale, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        EmailEnabled = emailEnabled;
        InAppEnabled = inAppEnabled;
        PreferredLocale = NotificationRequest.NormalizeLocale(preferredLocale);
        UpdatedAtUtc = timeProvider.GetUtcNow();
    }
}
