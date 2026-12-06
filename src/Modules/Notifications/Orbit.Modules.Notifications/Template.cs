using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Notifications;

public sealed record TemplateId : StronglyTypedId
{
    private TemplateId(Guid value)
        : base(value)
    {
    }

    public static TemplateId New(TimeProvider timeProvider) => new(NewGuid(timeProvider));

    public static TemplateId From(Guid value) => new(value);
}

internal sealed class Template : Entity<TemplateId>
{
    private Template()
    {
        Key = string.Empty;
        Locale = "en";
        SubjectTemplate = string.Empty;
        BodyTemplate = string.Empty;
    }

    private Template(
        TemplateId id,
        string key,
        string locale,
        string subjectTemplate,
        string bodyTemplate,
        DateTimeOffset updatedAtUtc)
        : base(id)
    {
        Key = key;
        Locale = locale;
        SubjectTemplate = subjectTemplate;
        BodyTemplate = bodyTemplate;
        IsActive = true;
        UpdatedAtUtc = updatedAtUtc;
    }

    public string Key { get; private set; }

    public string Locale { get; private set; }

    public string SubjectTemplate { get; private set; }

    public string BodyTemplate { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static Result<Template> Create(
        string key,
        string locale,
        string subjectTemplate,
        string bodyTemplate,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(subjectTemplate) || string.IsNullOrWhiteSpace(bodyTemplate))
        {
            return Error.Validation("Notifications.InvalidTemplate", "Template key, subject, and body are required.");
        }

        return Result.Success(new Template(
            TemplateId.New(timeProvider),
            key.Trim(),
            NotificationRequest.NormalizeLocale(locale),
            subjectTemplate.Trim(),
            bodyTemplate,
            timeProvider.GetUtcNow()));
    }
}
