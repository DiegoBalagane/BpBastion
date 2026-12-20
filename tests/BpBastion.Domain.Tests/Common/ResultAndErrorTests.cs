using BpBastion.Domain.Common;

namespace BpBastion.Domain.Tests.Common;

public class ResultAndErrorTests
{
    [Fact]
    public void Success_HasNoErrorAndAccessingItThrows()
    {
        var result = Result.Success();

        result.IsSuccess.ShouldBeTrue();
        result.IsFailure.ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => _ = result.Error);
    }

    [Fact]
    public void Failure_CarriesTheError()
    {
        var error = Error.NotFound("x.y", "missing");

        var result = Result.Failure(error);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeSameAs(error);
    }

    [Fact]
    public void GenericSuccess_ExposesValue()
    {
        Result.Success(42).Value.ShouldBe(42);
    }

    [Fact]
    public void GenericFailure_ValueAccessThrows()
    {
        var result = Result.Failure<int>(Error.Validation("x.y", "bad"));

        result.IsFailure.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => _ = result.Value);
    }

    [Fact]
    public void ImplicitConversions_FromValueAndFromError()
    {
        Result<string> ok = "value";
        Result<string> failed = Error.Conflict("a.b", "c");
        Result nonGeneric = Error.Unauthorized("a.b", "c");

        ok.IsSuccess.ShouldBeTrue();
        failed.Error.Type.ShouldBe(ErrorType.Conflict);
        nonGeneric.Error.Type.ShouldBe(ErrorType.Unauthorized);
    }

    [Fact]
    public void Failure_NullError_Throws()
    {
        Should.Throw<ArgumentNullException>(() => Result.Failure(null!));
        Should.Throw<ArgumentNullException>(() => Result.Failure<int>(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Error_BlankCodeOrDescription_Throws(string blank)
    {
        Should.Throw<ArgumentException>(() => Error.Validation(blank, "desc"));
        Should.Throw<ArgumentException>(() => Error.Validation("code", blank));
    }

    [Fact]
    public void ErrorFactories_SetTheMatchingType()
    {
        Error.Validation("c", "d").Type.ShouldBe(ErrorType.Validation);
        Error.NotFound("c", "d").Type.ShouldBe(ErrorType.NotFound);
        Error.Conflict("c", "d").Type.ShouldBe(ErrorType.Conflict);
        Error.Unauthorized("c", "d").Type.ShouldBe(ErrorType.Unauthorized);
    }

    [Fact]
    public void UserId_IsEmptyOnlyForEmptyGuid()
    {
        new UserId(Guid.Empty).IsEmpty.ShouldBeTrue();
        new UserId(Guid.NewGuid()).IsEmpty.ShouldBeFalse();
    }
}
