using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles;

internal sealed record Email
{
    public const int MaxLength = 254;
    private const int MaxLocalLength = 64;

    private Email(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static Result<Email> Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return UserProfileErrors.EmailRequired;
        }

        string normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length > MaxLength)
        {
            return UserProfileErrors.EmailTooLong;
        }

        if (!IsValidEmail(normalized))
        {
            return UserProfileErrors.EmailInvalidFormat;
        }

        return Result.Success(new Email(normalized));
    }

    internal static Email FromPersisted(string value) => new(value);

    public override string ToString() => Value;

    private static bool IsValidEmail(string value)
    {
        int atIndex = value.IndexOf('@', StringComparison.Ordinal);
        if (atIndex <= 0 || atIndex != value.LastIndexOf('@') || atIndex == value.Length - 1)
        {
            return false;
        }

        ReadOnlySpan<char> local = value.AsSpan(0, atIndex);
        ReadOnlySpan<char> domain = value.AsSpan(atIndex + 1);

        if (local.Length > MaxLocalLength || !IsValidLocalPart(local))
        {
            return false;
        }

        return IsValidDomainPart(domain);
    }

    private static bool IsValidLocalPart(ReadOnlySpan<char> local)
    {
        if (local[0] == '.' || local[^1] == '.')
        {
            return false;
        }

        bool previousWasDot = false;
        foreach (char ch in local)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                return false;
            }

            if (ch == '.')
            {
                if (previousWasDot)
                {
                    return false;
                }

                previousWasDot = true;
                continue;
            }

            previousWasDot = false;
            if (!IsAllowedLocalChar(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAllowedLocalChar(char ch) =>
        (ch is >= 'a' and <= 'z')
        || (ch is >= '0' and <= '9')
        || ch is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '/' or '=' or '?' or '^' or '_' or '`' or '{' or '|' or '}' or '~';

    private static bool IsValidDomainPart(ReadOnlySpan<char> domain)
    {
        if (domain.Length < 3 || domain[0] == '.' || domain[^1] == '.')
        {
            return false;
        }

        int dotCount = 0;
        int labelLength = 0;
        int lastLabelLength = 0;
        char previous = '\0';

        foreach (char ch in domain)
        {
            if (ch == '.')
            {
                if (labelLength == 0 || previous == '-')
                {
                    return false;
                }

                dotCount++;
                labelLength = 0;
                previous = ch;
                continue;
            }

            bool isAlphanumeric = (ch is >= 'a' and <= 'z') || (ch is >= '0' and <= '9');
            bool isHyphen = ch == '-';
            if (!isAlphanumeric && !isHyphen)
            {
                return false;
            }

            if (isHyphen && labelLength == 0)
            {
                return false;
            }

            labelLength++;
            if (labelLength > 63)
            {
                return false;
            }

            lastLabelLength = labelLength;
            previous = ch;
        }

        return dotCount >= 1 && lastLabelLength >= 2 && previous != '-';
    }
}
