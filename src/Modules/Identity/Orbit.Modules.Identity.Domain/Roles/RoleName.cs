using System.Collections.Frozen;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.Roles;

internal sealed record RoleName
{
    public static readonly RoleName Buyer = new("Buyer");
    public static readonly RoleName VendorOwner = new("VendorOwner");
    public static readonly RoleName VendorStaff = new("VendorStaff");
    public static readonly RoleName Admin = new("Admin");
    public static readonly RoleName SupportAgent = new("SupportAgent");

    private static readonly FrozenDictionary<string, RoleName> AllowedByName =
        new Dictionary<string, RoleName>(StringComparer.OrdinalIgnoreCase)
        {
            [Buyer.Value] = Buyer,
            [VendorOwner.Value] = VendorOwner,
            [VendorStaff.Value] = VendorStaff,
            [Admin.Value] = Admin,
            [SupportAgent.Value] = SupportAgent,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private RoleName(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static Result<RoleName> Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return RoleAssignmentErrors.RoleNameRequired;
        }

        string trimmed = value.Trim();
        if (!AllowedByName.TryGetValue(trimmed, out RoleName? canonical))
        {
            return RoleAssignmentErrors.UnknownRole(trimmed);
        }

        return Result.Success(canonical);
    }

    internal static RoleName FromPersisted(string value) =>
        AllowedByName.TryGetValue(value, out RoleName? canonical) ? canonical : new RoleName(value);

    public override string ToString() => Value;
}
