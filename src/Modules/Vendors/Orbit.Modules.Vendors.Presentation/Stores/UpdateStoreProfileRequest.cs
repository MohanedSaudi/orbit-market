namespace Orbit.Modules.Vendors.Presentation.Stores;

internal sealed record UpdateStoreProfileRequest(
    string Name,
    string? NameAr,
    string? ReturnPolicy,
    string? ShippingPolicy,
    string? SupportEmail,
    string? SupportPhone);
