using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Catalog.Domain.Products;

internal sealed record LocalizedText
{
    public const int DefaultMaxLength = 200;
    public const int MaxDescriptionLength = 2000;

    public static readonly LocalizedText Empty = new(string.Empty, string.Empty);

    private LocalizedText()
    {
        Ar = string.Empty;
        En = string.Empty;
    }

    private LocalizedText(string ar, string en)
    {
        Ar = ar;
        En = en;
    }

    public string Ar { get; private set; }

    public string En { get; private set; }

    public bool IsComplete => !string.IsNullOrWhiteSpace(Ar) && !string.IsNullOrWhiteSpace(En);

    public static Result<LocalizedText> Create(string? ar, string? en, int maxLength = DefaultMaxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);

        Dictionary<string, IReadOnlyList<string>> violations = new(StringComparer.Ordinal);
        string trimmedAr = ValidateRequiredLanguage(ar, "ar", "Arabic", maxLength, violations);
        string trimmedEn = ValidateRequiredLanguage(en, "en", "English", maxLength, violations);

        return violations.Count > 0
            ? Result.Failure<LocalizedText>(ProductErrors.InvalidLocalizedText(violations))
            : Result.Success(new LocalizedText(trimmedAr, trimmedEn));
    }

    public static Result<LocalizedText> CreateDraft(string? ar, string? en, int maxLength = DefaultMaxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);

        Dictionary<string, IReadOnlyList<string>> violations = new(StringComparer.Ordinal);
        string trimmedAr = ValidateOptionalLanguage(ar, "ar", "Arabic", maxLength, violations);
        string trimmedEn = ValidateOptionalLanguage(en, "en", "English", maxLength, violations);

        return violations.Count > 0
            ? Result.Failure<LocalizedText>(ProductErrors.InvalidLocalizedText(violations))
            : Result.Success(new LocalizedText(trimmedAr, trimmedEn));
    }

    private static string ValidateRequiredLanguage(
        string? value,
        string key,
        string languageLabel,
        int maxLength,
        Dictionary<string, IReadOnlyList<string>> violations)
    {
        string trimmed = string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        if (trimmed.Length == 0)
        {
            violations[key] = [$"{languageLabel} text is required."];
        }
        else if (trimmed.Length > maxLength)
        {
            violations[key] = [$"{languageLabel} text cannot exceed {maxLength} characters."];
        }

        return trimmed;
    }

    private static string ValidateOptionalLanguage(
        string? value,
        string key,
        string languageLabel,
        int maxLength,
        Dictionary<string, IReadOnlyList<string>> violations)
    {
        string trimmed = string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        if (trimmed.Length > maxLength)
        {
            violations[key] = [$"{languageLabel} text cannot exceed {maxLength} characters."];
        }

        return trimmed;
    }
}
