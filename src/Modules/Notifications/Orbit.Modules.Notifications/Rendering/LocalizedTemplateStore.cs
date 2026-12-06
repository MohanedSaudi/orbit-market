using System.Collections.Frozen;

using Microsoft.EntityFrameworkCore;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Notifications.Persistence;

namespace Orbit.Modules.Notifications.Rendering;

internal static class TemplateKeys
{
    public const string VerifyEmail = "user.registered.verify_email";
    public const string EmailVerified = "user.email_verified";
    public const string SecurityIncidentRaised = "security.incident_raised";
    public const string VendorApplicationSubmitted = "vendor.application.submitted";
    public const string VendorApproved = "vendor.approved";
    public const string VendorRejected = "vendor.rejected";
    public const string VendorSuspended = "vendor.suspended";
    public const string OrderGroupPlaced = "order.group_placed";
    public const string OrderConfirmed = "order.confirmed";
    public const string OrderShipped = "order.shipped";
    public const string OrderCancelled = "order.cancelled";
    public const string PaymentFailed = "payment.failed";
    public const string RefundIssued = "payment.refund_issued";
    public const string StockLow = "inventory.stock_low";
    public const string ReconciliationDiscrepancyFound = "payments.reconciliation_discrepancy";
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
            [(TemplateKeys.EmailVerified, "en")] = new(
                TemplateKeys.EmailVerified,
                "en",
                "Your Orbit Market email is verified",
                "<p>Your email <strong>{{email}}</strong> is now verified and you can place orders.</p>"),
            [(TemplateKeys.EmailVerified, "ar")] = new(
                TemplateKeys.EmailVerified,
                "ar",
                "تم تأكيد بريدك الإلكتروني في أوربت ماركت",
                "<p>تم تأكيد بريدك الإلكتروني <strong>{{email}}</strong> ويمكنك الآن إتمام الطلبات.</p>"),
            [(TemplateKeys.SecurityIncidentRaised, "en")] = new(
                TemplateKeys.SecurityIncidentRaised,
                "en",
                "Security alert ({{severity}}): {{eventType}}",
                "<p>A security event was detected on your account: {{summary}}</p>"),
            [(TemplateKeys.SecurityIncidentRaised, "ar")] = new(
                TemplateKeys.SecurityIncidentRaised,
                "ar",
                "تنبيه أمني ({{severity}}): {{eventType}}",
                "<p>تم رصد نشاط أمني على حسابك: {{summary}}</p>"),
            [(TemplateKeys.VendorApproved, "en")] = new(
                TemplateKeys.VendorApproved,
                "en",
                "Your vendor store {{storeName}} is approved",
                "<p>Congratulations! Store <strong>{{storeName}}</strong> ({{storeId}}) is approved to sell on Orbit Market.</p>"),
            [(TemplateKeys.VendorApproved, "ar")] = new(
                TemplateKeys.VendorApproved,
                "ar",
                "تمت الموافقة على متجرك {{storeName}}",
                "<p>تهانينا! تمت الموافقة على متجر <strong>{{storeName}}</strong> ({{storeId}}) للبيع على أوربت ماركت.</p>"),
            [(TemplateKeys.VendorRejected, "en")] = new(
                TemplateKeys.VendorRejected,
                "en",
                "Vendor application {{applicationId}} update",
                "<p>Your vendor application <strong>{{applicationId}}</strong> was rejected: {{reason}}</p>"),
            [(TemplateKeys.VendorRejected, "ar")] = new(
                TemplateKeys.VendorRejected,
                "ar",
                "تحديث بشأن طلب البائع {{applicationId}}",
                "<p>تم رفض طلب البائع رقم <strong>{{applicationId}}</strong> للسبب التالي: {{reason}}</p>"),
            [(TemplateKeys.VendorSuspended, "en")] = new(
                TemplateKeys.VendorSuspended,
                "en",
                "Store {{storeName}} has been suspended",
                "<p>Store <strong>{{storeName}}</strong> has been suspended. Reason: {{reason}}</p>"),
            [(TemplateKeys.VendorSuspended, "ar")] = new(
                TemplateKeys.VendorSuspended,
                "ar",
                "تم تعليق المتجر {{storeName}}",
                "<p>تم تعليق المتجر <strong>{{storeName}}</strong>. السبب: {{reason}}</p>"),
            [(TemplateKeys.OrderGroupPlaced, "en")] = new(
                TemplateKeys.OrderGroupPlaced,
                "en",
                "Order {{orderGroupId}} confirmed",
                "<p>Thank you! Order <strong>{{orderGroupId}}</strong> ({{subOrderCount}} shipment(s)) for <strong>{{total}} {{currency}}</strong> has been placed.</p>"),
            [(TemplateKeys.OrderGroupPlaced, "ar")] = new(
                TemplateKeys.OrderGroupPlaced,
                "ar",
                "تم استلام طلبك رقم {{orderGroupId}}",
                "<p>شكراً لك! تم تأكيد طلبك رقم <strong>{{orderGroupId}}</strong> ({{subOrderCount}} شحنات) بإجمالي <strong>{{total}} {{currency}}</strong>.</p>"),
            [(TemplateKeys.OrderConfirmed, "en")] = new(
                TemplateKeys.OrderConfirmed,
                "en",
                "Sub-order {{subOrderId}} confirmed by seller",
                "<p>The seller has confirmed your sub-order <strong>{{subOrderId}}</strong>.</p>"),
            [(TemplateKeys.OrderConfirmed, "ar")] = new(
                TemplateKeys.OrderConfirmed,
                "ar",
                "قام البائع بتأكيد الطلب {{subOrderId}}",
                "<p>قام البائع بتأكيد طلبك الفرعي رقم <strong>{{subOrderId}}</strong>.</p>"),
            [(TemplateKeys.OrderShipped, "en")] = new(
                TemplateKeys.OrderShipped,
                "en",
                "Sub-order {{subOrderId}} has shipped",
                "<p>Your sub-order <strong>{{subOrderId}}</strong> shipped under shipment <strong>{{shipmentId}}</strong>.</p>"),
            [(TemplateKeys.OrderShipped, "ar")] = new(
                TemplateKeys.OrderShipped,
                "ar",
                "تم شحن الطلب {{subOrderId}}",
                "<p>تم شحن طلبك الفرعي <strong>{{subOrderId}}</strong> برقم الشحنة <strong>{{shipmentId}}</strong>.</p>"),
            [(TemplateKeys.OrderCancelled, "en")] = new(
                TemplateKeys.OrderCancelled,
                "en",
                "Sub-order {{subOrderId}} was cancelled",
                "<p>Sub-order <strong>{{subOrderId}}</strong> was cancelled ({{reason}}). Refundable amount: {{refundable}} {{currency}}.</p>"),
            [(TemplateKeys.OrderCancelled, "ar")] = new(
                TemplateKeys.OrderCancelled,
                "ar",
                "تم إلغاء الطلب {{subOrderId}}",
                "<p>تم إلغاء الطلب الفرعي <strong>{{subOrderId}}</strong> ({{reason}}). المبلغ المسترد: {{refundable}} {{currency}}.</p>"),
            [(TemplateKeys.PaymentFailed, "en")] = new(
                TemplateKeys.PaymentFailed,
                "en",
                "Payment failed for order {{orderGroupId}}",
                "<p>Your payment for order <strong>{{orderGroupId}}</strong> failed ({{reason}}). Please retry payment.</p>"),
            [(TemplateKeys.PaymentFailed, "ar")] = new(
                TemplateKeys.PaymentFailed,
                "ar",
                "فشل الدفع للطلب {{orderGroupId}}",
                "<p>فشلت عملية الدفع للطلب <strong>{{orderGroupId}}</strong> ({{reason}}). يرجى إعادة المحاولة.</p>"),
            [(TemplateKeys.RefundIssued, "en")] = new(
                TemplateKeys.RefundIssued,
                "en",
                "Refund issued for order {{orderGroupId}}",
                "<p>A refund of <strong>{{amount}} {{currency}}</strong> has been issued for order <strong>{{orderGroupId}}</strong> ({{reason}}).</p>"),
            [(TemplateKeys.RefundIssued, "ar")] = new(
                TemplateKeys.RefundIssued,
                "ar",
                "تم إصدار استرداد للطلب {{orderGroupId}}",
                "<p>تم إصدار استرداد بمبلغ <strong>{{amount}} {{currency}}</strong> للطلب <strong>{{orderGroupId}}</strong> ({{reason}}).</p>"),
            [(TemplateKeys.StockLow, "en")] = new(
                TemplateKeys.StockLow,
                "en",
                "Low stock alert for {{storeName}}",
                "<p>SKU <strong>{{skuId}}</strong> in <strong>{{storeName}}</strong> has {{available}} units left (threshold: {{threshold}}).</p>"),
            [(TemplateKeys.StockLow, "ar")] = new(
                TemplateKeys.StockLow,
                "ar",
                "تنبيه انخفاض المخزون لمتجر {{storeName}}",
                "<p>المنتج <strong>{{skuId}}</strong> في متجر <strong>{{storeName}}</strong> متبقٍ منه {{available}} وحدة (الحد الأدنى: {{threshold}}).</p>"),
            [(TemplateKeys.ReconciliationDiscrepancyFound, "en")] = new(
                TemplateKeys.ReconciliationDiscrepancyFound,
                "en",
                "Reconciliation discrepancy found ({{provider}} / {{reportDate}})",
                "<p>Detected <strong>{{count}}</strong> discrepancy(ies) for <strong>{{provider}}</strong> on {{reportDate}} with total variance <strong>{{variance}} {{currency}}</strong>.</p>"),
            [(TemplateKeys.ReconciliationDiscrepancyFound, "ar")] = new(
                TemplateKeys.ReconciliationDiscrepancyFound,
                "ar",
                "تم رصد فروقات تسوية مالية ({{provider}} / {{reportDate}})",
                "<p>تم رصد <strong>{{count}}</strong> فرق تسوية لدى <strong>{{provider}}</strong> بتاريخ {{reportDate}} بإجمالي تباين <strong>{{variance}} {{currency}}</strong>.</p>"),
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
