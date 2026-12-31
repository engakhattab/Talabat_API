using System.Reflection;
using Xunit;

namespace Talabat.ArchitectureTests;

/// <summary>
/// Constitution, principle 4: <c>IQueryable</c> does not leave Infrastructure. A query handed to Domain or Application
/// would let a business rule depend on how the database translates it, and one handed to a host would let a controller
/// decide what is read. Only signatures are checked: a query passed as <c>IEnumerable</c>, or made and used inside one
/// method, is not seen.
/// </summary>
public sealed class QueryableArchitectureTests
{
    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    [Theory]
    [InlineData(typeof(Talabat.Domain.Aggregates.Ordering.Order))]
    [InlineData(typeof(Talabat.Application.Abstractions.ICurrentUser))]
    [InlineData(typeof(Talabat.Api.Shared.Middleware.DomainExceptionHandler))]
    [InlineData(typeof(Talabat.Customer.API.Auth.CurrentUser))]
    [InlineData(typeof(Talabat.Delivery.API.Auth.CurrentUser))]
    [InlineData(typeof(Talabat.Admin.API.Controllers.OrdersController))]
    [InlineData(typeof(Talabat.RestaurantOwner.API.Auth.AuthorizationPolicies))]
    [InlineData(typeof(Talabat.Identity.IdentityServerConfig))]
    public void No_member_takes_or_returns_IQueryable(Type anyTypeOfTheAssembly)
    {
        var violations = anyTypeOfTheAssembly.Assembly.GetTypes()
            .SelectMany(type => SignaturesOf(type)
                .Where(member => member.Types.Any(IsQueryable))
                .Select(member => $"{type.FullName}.{member.Name}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(violations.Count == 0, $"IQueryable in the signature of: {string.Join(", ", violations)}");
    }

    private static IEnumerable<(string Name, IEnumerable<Type> Types)> SignaturesOf(Type type) =>
        type.GetMethods(Declared)
            .Select(method => (method.Name, method.GetParameters().Select(p => p.ParameterType).Append(method.ReturnType)))
            .Concat(type.GetConstructors(Declared)
                .Select(ctor => (ctor.Name, ctor.GetParameters().Select(p => p.ParameterType))))
            .Concat(type.GetProperties(Declared)
                .Select(property => (property.Name, (IEnumerable<Type>)[property.PropertyType])))
            .Concat(type.GetFields(Declared)
                .Select(field => (field.Name, (IEnumerable<Type>)[field.FieldType])));

    // Also inside another type, as in Task<IQueryable<T>> or IQueryable<T>[].
    private static bool IsQueryable(Type type) =>
        type.IsAssignableTo(typeof(IQueryable))
        || (type.HasElementType && IsQueryable(type.GetElementType()!))
        || (type.IsGenericType && type.GetGenericArguments().Any(IsQueryable));
}
