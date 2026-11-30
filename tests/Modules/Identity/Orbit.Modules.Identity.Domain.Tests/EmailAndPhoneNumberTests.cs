using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Domain.Tests;

public sealed class EmailAndPhoneNumberTests
{
    [Theory]
    [InlineData("User@Example.COM", "user@example.com")]
    [InlineData("  alice.smith+tag@orbit.eg  ", "alice.smith+tag@orbit.eg")]
    [InlineData("buyer_123@sub.domain.co.uk", "buyer_123@sub.domain.co.uk")]
    public void Email_Create_NormalizesValidInput(string raw, string expected)
    {
        Result<Email> result = Email.Create(raw);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value.Value);
        Assert.Equal(expected, result.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    [InlineData("missing-domain@")]
    [InlineData("@missing-local.com")]
    [InlineData("two@@example.com")]
    [InlineData("user@nodot")]
    [InlineData("user@.example.com")]
    [InlineData("user@example.com.")]
    [InlineData("user..name@example.com")]
    [InlineData("user name@example.com")]
    [InlineData("user@example..com")]
    [InlineData("user@example.c")]
    [InlineData("user@-example.com")]
    [InlineData("user@example-.com")]
    [InlineData("user@exa_mple.com")]
    [InlineData("user\tname@example.com")]
    [InlineData("user(name)@example.com")]
    public void Email_Create_ReturnsValidationError_ForInvalidInput(string? raw)
    {
        Result<Email> result = Email.Create(raw);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public void Email_Create_ReturnsValidationError_WhenExceedingMaxLengths()
    {
        string tooLongLocal = new string('a', 65) + "@example.com";
        string tooLongTotal = new string('a', 60) + "@" + new string('b', 190) + ".com";

        Result<Email> localResult = Email.Create(tooLongLocal);
        Result<Email> totalResult = Email.Create(tooLongTotal);

        Assert.True(localResult.IsFailure);
        Assert.Equal(ErrorType.Validation, localResult.Error.Type);
        Assert.True(totalResult.IsFailure);
        Assert.Equal(ErrorType.Validation, totalResult.Error.Type);
    }

    [Fact]
    public void Email_Equality_IsCaseInsensitiveAfterNormalization()
    {
        Email first = Email.Create("Buyer@Orbit.EG").Value;
        Email second = Email.Create("  buyer@orbit.eg ").Value;

        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData("+201012345678", "+201012345678")]
    [InlineData("+20 11 1234-5678", "+201112345678")]
    [InlineData("+20 (12) 1234 5678", "+201212345678")]
    [InlineData("+201512345678", "+201512345678")]
    [InlineData("01012345678", "+201012345678")]
    [InlineData("012-1234-5678", "+201212345678")]
    [InlineData("015 1234 5678", "+201512345678")]
    [InlineData("+20223456789", "+20223456789")]
    [InlineData("+2035123456", "+2035123456")]
    [InlineData("+966501234567", "+966501234567")]
    [InlineData("+44 20 7946 0958", "+442079460958")]
    public void PhoneNumber_Create_NormalizesValidE164AndEgyptianNumbers(string raw, string expected)
    {
        Result<PhoneNumber> result = PhoneNumber.Create(raw);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value.Value);
        Assert.Equal(expected, result.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("123456789")]
    [InlineData("+0123456789")]
    [InlineData("+2001012345678")]
    [InlineData("+201912345678")]
    [InlineData("+20101234567")]
    [InlineData("+2010123456789")]
    [InlineData("01912345678")]
    [InlineData("0101234567")]
    [InlineData("+12345")]
    [InlineData("+1234567890123456")]
    [InlineData("+2010abc45678")]
    [InlineData("+20+1012345678")]
    public void PhoneNumber_Create_ReturnsValidationError_ForMalformedNumbers(string? raw)
    {
        Result<PhoneNumber> result = PhoneNumber.Create(raw);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }
}
