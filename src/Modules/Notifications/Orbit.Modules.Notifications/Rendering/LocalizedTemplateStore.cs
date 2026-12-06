using System.Collections.Frozen;

using Microsoft.EntityFrameworkCore;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Notifications.Persistence;

namespace Orbit.Modules.Notifications.Rendering;

internal static class TemplateKeys
{
    public const string VerifyEmail = "user.registered.verify_email";
    public const string VendorApplicationSubmitted = "vendor.application.submitted";
}

internal sealed record NotificationTemplateDefinition(
    string Key,
    string Locale,
    string SubjectTemplate,
    string BodyTemplate);

internal interface ILocalizedTemplateStore
{
    Task<Result<NotificationTemplateDefinition>> ResolveAsync(
        string templateKey,
        string locale,
        CancellationToken cancellationToken);
}

internal sealed class LocalizedTemplateStore(NotificationsDbContext? dbContext = null) : ILocalizedTemplateStore
{
    private static readonly FrozenDictionary<(string Key, string Locale), NotificationTemplateDefinition> BuiltInTemplates =
        new Dictionary<(string, string), NotificationTemplateDefinition>
        {
            [(TemplateKeys.VerifyEmail, "en")] = new(
                TemplateKeys.VerifyEmail,
                "en",
                "Verify your Orbit Market email",
                "<p>Hello {{name}},</p><p>Please verify your email to start placing orders: <a href=\"{{verificationUrl}}\">Verify Email</a></p>"),
            [(TemplateKeys.VerifyEmail, "ar")] = new(
                TemplateKeys.VerifyEmail,
                "ar",
                "تأكيد بريدك الإلكتروني في أوربت ماركت",
                "<p>مرحباً {{name}}،</p><p>يرجى تأكيد بريدك الإلكتروني للبدء في إتمام الطلبات: <a href=\"{{verificationUrl}}\">تأكيد البريد الإلكتروني</a></p>"),
            [(TemplateKeys.VendorApplicationSubmitted, "en")] = new(
                TemplateKeys.VendorApplicationSubmitted,
                "en",
                "New vendor application submitted: {{storeName}}",
                "<p>Store <strong>{{storeName}}</strong> submitted application <strong>{{applicationId}}</strong> for review.</p>"),
            [(TemplateKeys.VendorApplicationSubmitted, "ar")] = new(
                TemplateKeys.VendorApplicationSubmitted,
                "ar",
                "تم تقديم طلب بائع جديد: {{storeName}}",
                "<p>قام المتجر <strong>{{storeName}}</strong> بتقديم الطلب رقم <strong>{{applicationId}}</strong> للمراجعة.</p>"),
        }.ToFrozenDictionary();

    public async Task<Result<NotificationTemplateDefinition>> ResolveAsync(
        string templateKey,
        string locale,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(templateKey))
        {
            return Error.Validation("Notifications.EmptyTemplateKey", "Template key is required.");
        }

        string normalizedKey = templateKey.Trim();
        string normalizedLocale = NotificationRequest.NormalizeLocale(locale);

        if (dbContext is not null)
        {
            Template? dbTemplate = await dbContext.Templates
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    t => t.Key == normalizedKey && t.Locale == normalizedLocale && t.IsActive,
                    cancellationToken)
                .ConfigureAwait(false);

            if (dbTemplate is not null)
            {
                return Result.Success(new NotificationTemplateDefinition(
                    dbTemplate.Key,
                    dbTemplate.Locale,
                    dbTemplate.SubjectTemplate,
                    dbTemplate.BodyTemplate));
            }
        }

        if (BuiltInTemplates.TryGetValue((normalizedKey, normalizedLocale), out NotificationTemplateDefinition? builtIn))
        {
            return Result.Success(builtIn);
        }

        if (!string.Equals(normalizedLocale, "en", StringComparison.Ordinal)
            && BuiltInTemplates.TryGetValue((normalizedKey, "en"), out NotificationTemplateDefinition? fallback))
        {
            return Result.Success(fallback);
        }

        return Error.NotFound("Notifications.TemplateNotFound", $"Template '{normalizedKey}' was not found.");
    }
}
