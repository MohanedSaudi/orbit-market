using System.Text;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Identity.Domain.UserProfiles;

internal sealed record PhoneNumber
{
    public const int MaxLength = 16;
    private const int MinE164Digits = 8;
    private const int MaxE164Digits = 15;

    private PhoneNumber(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static Result<PhoneNumber> Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return UserProfileErrors.PhoneNumberRequired;
        }

        string? normalized = Normalize(value);
        if (normalized is null)
        {
            return UserProfileErrors.PhoneNumberInvalidFormat;
        }

        if (!IsValidE164(normalized))
        {
            return UserProfileErrors.PhoneNumberInvalidFormat;
        }

        if (normalized.StartsWith("+20", StringComparison.Ordinal) && !IsValidEgyptianNumber(normalized))
        {
            return UserProfileErrors.PhoneNumberInvalidEgyptianFormat;
        }

        return Result.Success(new PhoneNumber(normalized));
    }

    internal static PhoneNumber FromPersisted(string value) => new(value);

    public override string ToString() => Value;

    private static string? Normalize(string raw)
    {
        StringBuilder builder = new(raw.Length);
        foreach (char ch in raw.Trim())
        {
            if (ch is ' ' or '-' or '(' or ')' or '.')
            {
                continue;
            }

            if (ch == '+')
            {
                if (builder.Length > 0)
                {
                    return null;
                }

                builder.Append(ch);
                continue;
            }

            if (ch is < '0' or > '9')
            {
                return null;
            }

            builder.Append(ch);
        }

        string cleaned = builder.ToString();
        if (cleaned.Length == 0)
        {
            return null;
        }

        if (cleaned[0] == '+')
        {
            return cleaned;
        }

        // Normalize local Egyptian mobile shorthand (010/011/012/015 + 8 digits -> +201X...)
        if (cleaned.Length == 11
            && cleaned[0] == '0'
            && cleaned[1] == '1'
            && cleaned[2] is '0' or '1' or '2' or '5')
        {
            return "+20" + cleaned[1..];
        }

        return null;
    }

    private static bool IsValidE164(string normalized)
    {
        if (normalized.Length < MinE164Digits + 1 || normalized.Length > MaxE164Digits + 1)
        {
            return false;
        }

        if (normalized[0] != '+' || normalized[1] == '0')
        {
            return false;
        }

        for (int i = 1; i < normalized.Length; i++)
        {
            if (normalized[i] is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidEgyptianNumber(string normalized)
    {
        ReadOnlySpan<char> national = normalized.AsSpan(3);
        if (national.Length == 0 || national[0] == '0')
        {
            return false;
        }

        // Egyptian mobile: +20 1[0,1,2,5] + 8 digits (10 national digits)
        if (national[0] == '1')
        {
            return national.Length == 10 && national[1] is '0' or '1' or '2' or '5';
        }

        // Egyptian landline: Cairo/Alexandria (+20 2/3 + 7..8 digits) or governorates (+20 [4-9] + 7..8 digits)
        return national.Length is 8 or 9;
    }
}
