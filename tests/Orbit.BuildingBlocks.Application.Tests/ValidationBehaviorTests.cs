using FluentValidation;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Application.Validation;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tests;

public sealed class ValidationBehaviorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Failing_rule_short_circuits_before_idempotency_unit_of_work_and_handler()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new CreateWidget(string.Empty, 2, "key-1"), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Widget.NameRequired", result.Error.Code);
        Assert.Contains("Name:", result.Error.Description, StringComparison.Ordinal);
        Assert.Equal(["Logging", "Authorization", "Validation"], provider.Log().Entries);
        Assert.Equal(0, provider.GetRequiredService<FakeUnitOfWork>().Commits);
    }

    [Fact]
    public async Task Multiple_failures_from_one_validator_are_aggregated()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new CreateWidget(string.Empty, 0, "key-1"), Ct);

        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal(ValidationBehaviorErrors.AggregateCode, result.Error.Code);
        Assert.Contains("Name:", result.Error.Description, StringComparison.Ordinal);
        Assert.Contains("Quantity:", result.Error.Description, StringComparison.Ordinal);
        Assert.Equal(2, result.Error.ValidationErrors.Count);
        Assert.Single(result.Error.ValidationErrors["Name"]);
        Assert.Single(result.Error.ValidationErrors["Quantity"]);
    }

    [Fact]
    public async Task Multiple_failures_on_the_same_property_are_grouped_together()
    {
        var validator = new InlineValidator<ArchiveWidget>();
        validator.RuleFor(x => x.Id).NotEmpty().WithMessage("Id is required.");
        validator.RuleFor(x => x.Id).Must(_ => false).WithMessage("Id must be known.");
        var behavior = new ValidationBehavior<ArchiveWidget, Result>([validator]);

        var result = await behavior.HandleAsync(new ArchiveWidget(Guid.Empty), _ => Task.FromResult(Result.Success()), Ct);

        Assert.Equal(ValidationBehaviorErrors.AggregateCode, result.Error.Code);
        Assert.Equal(["Id is required.", "Id must be known."], result.Error.ValidationErrors["Id"]);
    }

    [Fact]
    public async Task Failures_from_several_validators_are_aggregated()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(new CreateWidget("reserved", 0, "key-1"), Ct);

        Assert.Equal(ValidationBehaviorErrors.AggregateCode, result.Error.Code);
        var lines = result.Error.Description.Split("; ");
        Assert.Equal(2, lines.Length);
        Assert.Contains(lines, line => line.StartsWith("Quantity:", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Name:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Valid_request_reaches_the_handler()
    {
        await using var provider = TestHost.Create();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.Dispatcher().SendAsync(Widgets.Valid(), Ct);

        Assert.True(result.IsSuccess);
        Assert.Contains("Handler", provider.Log().Entries);
    }

    [Fact]
    public async Task Request_without_validators_passes_through()
    {
        var behavior = new ValidationBehavior<ArchiveWidget, Result>([]);
        var called = false;

        var result = await behavior.HandleAsync(
            new ArchiveWidget(Widgets.Id),
            _ =>
            {
                called = true;
                return Task.FromResult(Result.Success());
            },
            Ct);

        Assert.True(result.IsSuccess);
        Assert.True(called);
    }

    [Fact]
    public async Task Non_generic_result_failure_is_created_without_invoking_next()
    {
        var validator = new InlineValidator<ArchiveWidget>();
        validator.RuleFor(x => x.Id).NotEmpty().WithErrorCode("Widget.IdRequired");
        var behavior = new ValidationBehavior<ArchiveWidget, Result>([validator]);
        RequestHandlerContinuation<Result> continuation = _ => throw new InvalidOperationException("Handler must not run.");

        var result = await behavior.HandleAsync(new ArchiveWidget(Guid.Empty), continuation, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Widget.IdRequired", result.Error.Code);
        Assert.Equal("Id: 'Id' must not be empty.", result.Error.Description);
        Assert.Equal(["'Id' must not be empty."], result.Error.ValidationErrors["Id"]);
    }
}
