namespace Orbit.BuildingBlocks.Domain.Tests;

public sealed class ResultTests
{
    [Fact]
    public void Success_NonGeneric_SetsExpectedState()
    {
        Result result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Equal(Error.None, result.Error);
    }

    [Fact]
    public void Failure_NonGeneric_SetsExpectedError()
    {
        Error error = Error.Validation("Order.Invalid", "Order is invalid.");

        Result result = Result.Failure(error);

        Assert.False(result.IsSuccess);
        Assert.True(result.IsFailure);
        Assert.Equal(error, result.Error);
    }

    [Fact]
    public void Failure_WithErrorNone_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Result.Failure(Error.None));
        Assert.Throws<ArgumentException>(() => Result.Failure<int>(Error.None));
    }

    [Fact]
    public void Success_Generic_ExposesValue()
    {
        Result<int> result = Result.Success(42);

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Equal(42, result.Value);
        Assert.Equal(Error.None, result.Error);
    }

    [Fact]
    public void Failure_Generic_AccessingValueThrowsInvalidOperationException()
    {
        Error error = Error.NotFound("Product.Missing", "Product was not found.");
        Result<int> result = Result.Failure<int>(error);

        Assert.True(result.IsFailure);
        Assert.Equal(error, result.Error);
        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
    }

    [Theory]
    [InlineData(ErrorType.Validation)]
    [InlineData(ErrorType.NotFound)]
    [InlineData(ErrorType.Conflict)]
    [InlineData(ErrorType.Unauthorized)]
    [InlineData(ErrorType.Forbidden)]
    [InlineData(ErrorType.Failure)]
    public void ErrorFactories_CreateExpectedErrorType(ErrorType expectedType)
    {
        Error error = expectedType switch
        {
            ErrorType.Validation => Error.Validation("Code.Val", "Validation desc"),
            ErrorType.NotFound => Error.NotFound("Code.Nf", "Not found desc"),
            ErrorType.Conflict => Error.Conflict("Code.Conf", "Conflict desc"),
            ErrorType.Unauthorized => Error.Unauthorized("Code.Unauth", "Unauthorized desc"),
            ErrorType.Forbidden => Error.Forbidden("Code.Forb", "Forbidden desc"),
            ErrorType.Failure => Error.Failure("Code.Fail", "Failure desc"),
            _ => throw new ArgumentOutOfRangeException(nameof(expectedType))
        };

        Assert.Equal(expectedType, error.Type);
        Assert.False(string.IsNullOrWhiteSpace(error.Code));
        Assert.False(string.IsNullOrWhiteSpace(error.Description));
    }

    [Fact]
    public void ImplicitConversion_FromError_CreatesFailureResult()
    {
        Error error = Error.Conflict("Stock.Conflict", "Concurrent update.");

        Result nonGeneric = error;
        Result<string> generic = error;

        Assert.True(nonGeneric.IsFailure);
        Assert.Equal(error, nonGeneric.Error);
        Assert.True(generic.IsFailure);
        Assert.Equal(error, generic.Error);
    }

    [Fact]
    public void Map_OnSuccess_TransformsValue()
    {
        Result<int> mapped = Result.Success(21).Map(x => x * 2);
        Result<string> fromNonGeneric = Result.Success().Map(() => "ok");

        Assert.True(mapped.IsSuccess);
        Assert.Equal(42, mapped.Value);
        Assert.True(fromNonGeneric.IsSuccess);
        Assert.Equal("ok", fromNonGeneric.Value);
    }

    [Fact]
    public void Map_OnFailure_PropagatesErrorWithoutInvokingMapper()
    {
        Error error = Error.Forbidden("Store.AccessDenied", "No access.");
        bool invoked = false;

        Result<int> mappedGeneric = Result.Failure<int>(error).Map(x =>
        {
            invoked = true;
            return x * 2;
        });

        Result<int> mappedNonGeneric = Result.Failure(error).Map(() =>
        {
            invoked = true;
            return 1;
        });

        Assert.False(invoked);
        Assert.True(mappedGeneric.IsFailure);
        Assert.Equal(error, mappedGeneric.Error);
        Assert.True(mappedNonGeneric.IsFailure);
        Assert.Equal(error, mappedNonGeneric.Error);
    }

    [Fact]
    public void Bind_ChainsSuccessAndShortCircuitsOnFailure()
    {
        Error error = Error.Unauthorized("Auth.Expired", "Token expired.");
        bool secondCalled = false;

        Result<string> chainedSuccess = Result.Success(10)
            .Bind(v => Result.Success(v + 5))
            .Bind(v => Result.Success($"sum={v}"));

        Result nonGenericBindSuccess = Result.Success()
            .Bind(() => Result.Success())
            .Bind(() => Result.Success(7))
            .Bind(v => v == 7 ? Result.Success() : Result.Failure(error));

        Result<int> shortCircuited = Result.Failure<int>(error)
            .Bind(v =>
            {
                secondCalled = true;
                return Result.Success(v + 1);
            });

        Result shortCircuitedNonGeneric = Result.Failure(error)
            .Bind(() =>
            {
                secondCalled = true;
                return Result.Success();
            });

        Result<int> shortCircuitedToGeneric = Result.Failure(error)
            .Bind(() =>
            {
                secondCalled = true;
                return Result.Success(1);
            });

        Result shortCircuitedFromGeneric = Result.Failure<int>(error)
            .Bind(_ =>
            {
                secondCalled = true;
                return Result.Success();
            });

        Assert.True(chainedSuccess.IsSuccess);
        Assert.Equal("sum=15", chainedSuccess.Value);
        Assert.True(nonGenericBindSuccess.IsSuccess);
        Assert.False(secondCalled);
        Assert.Equal(error, shortCircuited.Error);
        Assert.Equal(error, shortCircuitedNonGeneric.Error);
        Assert.Equal(error, shortCircuitedToGeneric.Error);
        Assert.Equal(error, shortCircuitedFromGeneric.Error);
    }

    [Fact]
    public void Match_DispatchesToMatchingBranch()
    {
        Error error = Error.Failure("System.Fault", "Unexpected.");

        string s1 = Result.Success().Match(() => "ok", e => e.Code);
        string f1 = Result.Failure(error).Match(() => "ok", e => e.Code);
        string s2 = Result.Success(9).Match(v => $"v={v}", e => e.Code);
        string f2 = Result.Failure<int>(error).Match(v => $"v={v}", e => e.Code);

        Assert.Equal("ok", s1);
        Assert.Equal("System.Fault", f1);
        Assert.Equal("v=9", s2);
        Assert.Equal("System.Fault", f2);
    }

    [Fact]
    public void Error_ValidationWithFieldErrors_IsImmutableAndComparesByValue()
    {
        List<string> mutableMessages = ["Name is required."];
        Dictionary<string, IReadOnlyList<string>> source = new(StringComparer.Ordinal)
        {
            ["Name"] = mutableMessages,
            ["Quantity"] = ["Quantity must be positive."]
        };

        Error first = Error.Validation("Validation.Failed", "Validation failed.", source);

        // Mutating caller collections after creation must not alter the Error snapshot.
        mutableMessages.Add("Injected");
        source["Extra"] = ["Injected"];

        Error second = Error.Validation(
            "Validation.Failed",
            "Validation failed.",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["Quantity"] = ["Quantity must be positive."],
                ["Name"] = ["Name is required."]
            });

        Error different = Error.Validation(
            "Validation.Failed",
            "Validation failed.",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["Name"] = ["Different message."]
            });

        Assert.Equal(ErrorType.Validation, first.Type);
        Assert.Equal(2, first.ValidationErrors.Count);
        Assert.Equal(["Name is required."], first.ValidationErrors["Name"]);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, different);
        Assert.NotEqual(first, Error.Validation("Validation.Failed", "Validation failed."));
    }

    [Fact]
    public void Error_ValidationWithNullDictionary_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Error.Validation("Validation.Failed", "Invalid.", null!));
    }

    [Fact]
    public void Error_DefaultValidationErrors_IsEmpty()
    {
        Error error = Error.Validation("Order.Invalid", "Order is invalid.");

        Assert.Empty(error.ValidationErrors);
    }
}
