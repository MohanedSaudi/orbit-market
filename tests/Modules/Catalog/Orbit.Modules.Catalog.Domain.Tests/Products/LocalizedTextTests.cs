using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Domain.Products;

namespace Orbit.Modules.Catalog.Domain.Tests.Products;

public sealed class LocalizedTextTests
{
    [Fact]
    public void Create_ShouldSucceedAndTrim_WhenBothArabicAndEnglishAreProvided()
    {
        Result<LocalizedText> result = LocalizedText.Create("  هاتف ذكي  ", "  Smartphone  ");

        Assert.True(result.IsSuccess);
        Assert.Equal("هاتف ذكي", result.Value.Ar);
        Assert.Equal("Smartphone", result.Value.En);
        Assert.True(result.Value.IsComplete);
    }

    [Theory]
    [InlineData(null, "Smartphone", "ar")]
    [InlineData("   ", "Smartphone", "ar")]
    [InlineData("هاتف", null, "en")]
    [InlineData("هاتف", "   ", "en")]
    public void Create_ShouldFailWithExpectedKey_WhenOneLanguageIsMissing(
        string? ar,
        string? en,
        string expectedViolationKey)
    {
        Result<LocalizedText> result = LocalizedText.Create(ar, en);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.True(result.Error.ValidationErrors.ContainsKey(expectedViolationKey));
    }

    [Fact]
    public void Create_ShouldReturnBothViolations_WhenBothLanguagesAreMissing()
    {
        Result<LocalizedText> result = LocalizedText.Create(" ", null);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.True(result.Error.ValidationErrors.ContainsKey("ar"));
        Assert.True(result.Error.ValidationErrors.ContainsKey("en"));
    }

    [Fact]
    public void Create_ShouldFail_WhenEitherLanguageExceedsMaxLength()
    {
        string tooLong = new('a', LocalizedText.DefaultMaxLength + 1);

        Result<LocalizedText> result = LocalizedText.Create(tooLong, tooLong);

        Assert.True(result.IsFailure);
        Assert.True(result.Error.ValidationErrors.ContainsKey("ar"));
        Assert.True(result.Error.ValidationErrors.ContainsKey("en"));
    }

    [Fact]
    public void CreateDraft_ShouldAllowIncompleteLanguages_WhileTrimmingAndTrackingCompleteness()
    {
        Result<LocalizedText> partial = LocalizedText.CreateDraft("  هاتف ذكي  ", "   ");

        Assert.True(partial.IsSuccess);
        Assert.Equal("هاتف ذكي", partial.Value.Ar);
        Assert.Equal(string.Empty, partial.Value.En);
        Assert.False(partial.Value.IsComplete);
    }

    [Fact]
    public void CreateDraft_ShouldFail_WhenProvidedTextExceedsMaxLength()
    {
        string tooLong = new('x', 50);

        Result<LocalizedText> result = LocalizedText.CreateDraft(tooLong, null, maxLength: 20);

        Assert.True(result.IsFailure);
        Assert.True(result.Error.ValidationErrors.ContainsKey("ar"));
    }
}
