using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Vendors.Domain.Stores;

internal sealed record StoreSettings
{
    public const int MaxPolicyLength = 2000;
    public const int MaxSupportEmailLength = 254;
    public const int MaxSupportPhoneLength = 32;

    public static readonly StoreSettings Empty = new(null, null, null, null);

    private StoreSettings()
    {
    }

    private StoreSettings(
        string? returnPolicy,
        string? shippingPolicy,
        string? supportEmail,
        string? supportPhone)
    {
        ReturnPolicy = returnPolicy;
        ShippingPolicy = shippingPolicy;
        SupportEmail = supportEmail;
        SupportPhone = supportPhone;
    }

    public string? ReturnPolicy { get; private set; }

    public string? ShippingPolicy { get; private set; }

    public string? SupportEmail { get; private set; }

    public string? SupportPhone { get; private set; }

    public static Result<StoreSettings> Create(
        string? returnPolicy,
        string? shippingPolicy,
        string? supportEmail,
        string? supportPhone)
    {
        string? trimmedReturn = NormalizeOptional(returnPolicy);
        if (trimmedReturn is not null && trimmedReturn.Length > MaxPolicyLength)
        {
            return StoreErrors.PolicyTooLong;
        }

        string? trimmedShipping = NormalizeOptional(shippingPolicy);
        if (trimmedShipping is not null && trimmedShipping.Length > MaxPolicyLength)
        {
            return StoreErrors.PolicyTooLong;
        }

        string? trimmedEmail = NormalizeOptional(supportEmail);
        if (trimmedEmail is not null && trimmedEmail.Length > MaxSupportEmailLength)
        {
            return StoreErrors.SupportContactTooLong;
        }

        string? trimmedPhone = NormalizeOptional(supportPhone);
        if (trimmedPhone is not null && trimmedPhone.Length > MaxSupportPhoneLength)
        {
            return StoreErrors.SupportContactTooLong;
        }

        return Result.Success(new StoreSettings(trimmedReturn, trimmedShipping, trimmedEmail, trimmedPhone));
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
