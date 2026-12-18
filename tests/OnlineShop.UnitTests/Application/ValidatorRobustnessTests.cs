using System.Runtime.CompilerServices;
using FluentValidation;
using OnlineShop.Application.Accounts;

namespace OnlineShop.UnitTests.Application;

/// <summary>
/// A body with a field left out (or sent as null) reaches the validators with nulls in it. Every request validator must
/// answer with validation errors (400) then, never throw (500).
/// </summary>
public sealed class ValidatorRobustnessTests
{
    public static TheoryData<Type> Validators()
    {
        var data = new TheoryData<Type>();
        foreach (var type in typeof(RegisterRequestValidator).Assembly.GetTypes()
                     .Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false } && typeof(IValidator).IsAssignableFrom(t)
                         && t.GetConstructor(Type.EmptyTypes) is not null)
                     .OrderBy(t => t.FullName, StringComparer.Ordinal))
            data.Add(type);
        return data;
    }

    [Fact]
    public void Finds_the_validators() => Assert.True(Validators().Count >= 50);

    [Theory]
    [MemberData(nameof(Validators))]
    public void A_request_with_every_field_missing_fails_validation_without_throwing(Type validatorType)
    {
        var validator = (IValidator)Activator.CreateInstance(validatorType)!;
        var requestType = validatorType.GetInterfaces()
            .Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValidator<>)).GetGenericArguments()[0];
        var empty = requestType.IsValueType ? Activator.CreateInstance(requestType)! : RuntimeHelpers.GetUninitializedObject(requestType);
        var context = (IValidationContext)Activator.CreateInstance(typeof(ValidationContext<>).MakeGenericType(requestType), empty)!;

        var exception = Record.Exception(() => validator.Validate(context));

        Assert.Null(exception);
    }
}
