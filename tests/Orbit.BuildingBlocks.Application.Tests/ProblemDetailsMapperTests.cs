using System.Diagnostics;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using Orbit.BuildingBlocks.Application.Errors;
using Orbit.BuildingBlocks.Domain;

namespace Orbit.BuildingBlocks.Application.Tests;

public sealed class ProblemDetailsMapperTests
{
    public static TheoryData<ErrorType, int> ErrorTypeStatuses => new()
    {
        { ErrorType.Validation, StatusCodes.Status400BadRequest },
        { ErrorType.Unauthorized, StatusCodes.Status401Unauthorized },
        { ErrorType.Forbidden, StatusCodes.Status403Forbidden },
        { ErrorType.NotFound, StatusCodes.Status404NotFound },
        { ErrorType.Conflict, StatusCodes.Status409Conflict },
        { ErrorType.Failure, StatusCodes.Status500InternalServerError }
    };

    [Theory]
    [MemberData(nameof(ErrorTypeStatuses))]
    public void Every_error_type_maps_to_its_http_status_code(ErrorType type, int expectedStatus) =>
        Assert.Equal(expectedStatus, ProblemDetailsMapper.GetStatusCode(type));

    [Theory]
    [MemberData(nameof(ErrorTypeStatuses))]
    public void Every_error_type_maps_to_rfc9457_problem_details_with_trace_id_and_code(ErrorType type, int expectedStatus)
    {
        var error = new Error("Widget.Code", "Something about the widget.", type);

        var problem = ProblemDetailsMapper.ToProblemDetails(error, "00-trace-01", "/widgets/1");

        Assert.IsType<ProblemDetails>(problem);
        Assert.Equal(expectedStatus, problem.Status);
        Assert.StartsWith("https://tools.ietf.org/html/rfc9110#section-15.", problem.Type, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
        Assert.Equal("Something about the widget.", problem.Detail);
        Assert.Equal("/widgets/1", problem.Instance);
        Assert.Equal("00-trace-01", problem.Extensions[ProblemDetailsMapper.TraceIdKey]);
        Assert.Equal("Widget.Code", problem.Extensions[ProblemDetailsMapper.CodeKey]);
    }

    [Fact]
    public void Conflict_maps_to_409_with_trace_id_and_code()
    {
        var problem = ProblemDetailsMapper.ToProblemDetails(Error.Conflict("Order.Concurrency", "Order changed."), "trace-409");

        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal("Conflict", problem.Title);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.10", problem.Type);
        Assert.Equal("trace-409", problem.Extensions[ProblemDetailsMapper.TraceIdKey]);
        Assert.Equal("Order.Concurrency", problem.Extensions[ProblemDetailsMapper.CodeKey]);
    }

    [Fact]
    public void NotFound_maps_to_404_with_trace_id_and_code()
    {
        var problem = ProblemDetailsMapper.ToProblemDetails(Error.NotFound("Order.NotFound", "No order."), "trace-404");

        Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
        Assert.Equal("Not Found", problem.Title);
        Assert.Equal("trace-404", problem.Extensions[ProblemDetailsMapper.TraceIdKey]);
        Assert.Equal("Order.NotFound", problem.Extensions[ProblemDetailsMapper.CodeKey]);
    }

    [Fact]
    public void Validation_can_be_mapped_to_422_unprocessable_entity()
    {
        var problem = ProblemDetailsMapper.ToProblemDetails(
            Error.Validation("Cart.Empty", "Cart is empty."),
            "trace-422",
            validationStatusCode: StatusCodes.Status422UnprocessableEntity);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, problem.Status);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.21", problem.Type);
    }

    [Fact]
    public void Validation_status_other_than_400_or_422_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ProblemDetailsMapper.ToProblemDetails(Error.Validation("X", "Y"), "trace", validationStatusCode: 418));

    [Fact]
    public void Undefined_error_type_maps_to_500() =>
        Assert.Equal(StatusCodes.Status500InternalServerError, ProblemDetailsMapper.GetStatusCode((ErrorType)99));

    [Fact]
    public void Trace_id_defaults_to_the_current_activity()
    {
        using var activity = new Activity("request").Start();

        var problem = ProblemDetailsMapper.ToProblemDetails(Error.Failure("General.Unexpected", "Oops."));

        Assert.Equal(StatusCodes.Status500InternalServerError, problem.Status);
        Assert.Equal(activity.Id, problem.Extensions[ProblemDetailsMapper.TraceIdKey]);
    }

    [Fact]
    public void Failed_result_is_mapped_from_its_error()
    {
        Result result = Result.Failure<int>(Error.Forbidden("Store.NotMember", "Not a member."));

        var problem = ProblemDetailsMapper.ToProblemDetails(result, "trace-403");

        Assert.Equal(StatusCodes.Status403Forbidden, problem.Status);
        Assert.Equal("Store.NotMember", problem.Extensions[ProblemDetailsMapper.CodeKey]);
    }

    [Fact]
    public void Successful_result_cannot_be_mapped() =>
        Assert.Throws<ArgumentException>(() => ProblemDetailsMapper.ToProblemDetails(Result.Success(), "trace"));

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => ProblemDetailsMapper.ToProblemDetails((Error)null!, "trace"));
        Assert.Throws<ArgumentNullException>(() => ProblemDetailsMapper.ToProblemDetails((Result)null!, "trace"));
    }

    [Fact]
    public void Validation_error_with_field_errors_emits_rfc9457_errors_extension()
    {
        var error = Error.Validation(
            "Validation.Failed",
            "Name: Name is required.; Quantity: Quantity must be positive.",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["Name"] = ["Name is required."],
                ["Quantity"] = ["Quantity must be positive.", "Quantity must be <= 10."]
            });

        var problem = ProblemDetailsMapper.ToProblemDetails(error, "trace-val");

        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        var errors = Assert.IsType<Dictionary<string, string[]>>(problem.Extensions[ProblemDetailsMapper.ErrorsKey]);
        Assert.Equal(["Name is required."], errors["Name"]);
        Assert.Equal(["Quantity must be positive.", "Quantity must be <= 10."], errors["Quantity"]);
    }

    [Fact]
    public void Error_without_field_errors_omits_errors_extension()
    {
        var problem = ProblemDetailsMapper.ToProblemDetails(Error.NotFound("Widget.NotFound", "Missing."), "trace-nf");

        Assert.False(problem.Extensions.ContainsKey(ProblemDetailsMapper.ErrorsKey));
    }
}
