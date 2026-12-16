namespace Orbit.Bff.Impersonation;

internal static class ImpersonationMutationGuardrail
{
    private static readonly HashSet<string> PasswordSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "passwords",
        "change-password",
        "reset-password",
        "update-password",
    };

    private static readonly HashSet<string> MfaSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "mfa",
        "totp",
        "webauthn",
        "passkey",
        "passkeys",
        "2fa",
        "two-factor",
        "recovery-codes",
        "step-up",
    };

    private static readonly HashSet<string> BankSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "bank-details",
        "bank-account",
        "bank-accounts",
        "payout-bank",
        "payout-account",
        "payout-accounts",
        "payout-batches",
    };

    private static readonly HashSet<string> SecurityAdminSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "sessions",
        "roles",
        "suspend",
        "reinstate",
        "deletion-request",
    };

    public static bool TryEvaluate(string method, PathString path, out string category)
    {
        category = string.Empty;

        if (!IsMutatingMethod(method))
        {
            return false;
        }

        string rawPath = path.Value ?? string.Empty;
        if (rawPath.Equals("/bff/impersonation/stop", StringComparison.OrdinalIgnoreCase) ||
            rawPath.Equals("/bff/logout", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] segments = rawPath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (string segment in segments)
        {
            if (PasswordSegments.Contains(segment) ||
                segment.Contains("password", StringComparison.OrdinalIgnoreCase))
            {
                category = "password";
                return true;
            }

            if (MfaSegments.Contains(segment) ||
                segment.StartsWith("mfa-", StringComparison.OrdinalIgnoreCase))
            {
                category = "mfa";
                return true;
            }

            if (BankSegments.Contains(segment) ||
                segment.Contains("bank", StringComparison.OrdinalIgnoreCase))
            {
                category = "bank";
                return true;
            }

            if (SecurityAdminSegments.Contains(segment))
            {
                category = "security";
                return true;
            }
        }

        if (HttpMethods.IsDelete(method) &&
            rawPath.EndsWith("/profiles/me", StringComparison.OrdinalIgnoreCase))
        {
            category = "security";
            return true;
        }

        return false;
    }

    private static bool IsMutatingMethod(string method) =>
        HttpMethods.IsPost(method) ||
        HttpMethods.IsPut(method) ||
        HttpMethods.IsPatch(method) ||
        HttpMethods.IsDelete(method);
}
