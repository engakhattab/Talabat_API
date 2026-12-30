using System.Reflection;
using Xunit;

namespace Talabat.ArchitectureTests;

public sealed class ApiArchitectureTests
{
    private static readonly Assembly CustomerApiAssembly = typeof(Talabat.Customer.API.Auth.CurrentUser).Assembly;
    private static readonly Assembly DeliveryApiAssembly = typeof(Talabat.Delivery.API.Auth.CurrentUser).Assembly;
    private static readonly Assembly OwnerApiAssembly = typeof(Talabat.RestaurantOwner.API.Auth.AuthorizationPolicies).Assembly;
    private static readonly Type DbContextType = typeof(Talabat.Infrastructure.Persistence.TalabatDbContext);

    [Fact]
    public void Customer_API_Types_ShouldNotReference_TalabatDbContext_Directly()
    {
        var violations = new List<string>();

        foreach (var type in CustomerApiAssembly.GetTypes())
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.FieldType == DbContextType)
                    violations.Add($"{type.Name}.{field.Name} (field)");
            }

            foreach (var prop in type.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (prop.PropertyType == DbContextType)
                    violations.Add($"{type.Name}.{prop.Name} (property)");
            }

            foreach (var ctor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                foreach (var param in ctor.GetParameters())
                {
                    if (param.ParameterType == DbContextType)
                        violations.Add($"{type.Name} constructor param '{param.Name}'");
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"Customer API types directly reference TalabatDbContext: {string.Join(", ", violations)}");
    }

    [Fact]
    public void Delivery_API_Types_ShouldNotReference_TalabatDbContext_Directly()
    {
        var violations = new List<string>();

        foreach (var type in DeliveryApiAssembly.GetTypes())
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.FieldType == DbContextType)
                    violations.Add($"{type.Name}.{field.Name} (field)");
            }

            foreach (var prop in type.GetProperties(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (prop.PropertyType == DbContextType)
                    violations.Add($"{type.Name}.{prop.Name} (property)");
            }

            foreach (var ctor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                foreach (var param in ctor.GetParameters())
                {
                    if (param.ParameterType == DbContextType)
                        violations.Add($"{type.Name} constructor param '{param.Name}'");
                }
            }
        }

        Assert.True(violations.Count == 0,
            $"Delivery API types directly reference TalabatDbContext: {string.Join(", ", violations)}");
    }

    // P6-T3: owner reads go through IRestaurantOwnerQueries (Application), never through the DbContext in the host.
    [Fact]
    public void Owner_API_Types_ShouldNotReference_TalabatDbContext_Directly()
    {
        var violations = new List<string>();

        foreach (var type in OwnerApiAssembly.GetTypes())
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            violations.AddRange(type.GetFields(all)
                .Where(field => field.FieldType == DbContextType)
                .Select(field => $"{type.Name}.{field.Name} (field)"));
            violations.AddRange(type.GetProperties(all)
                .Where(prop => prop.PropertyType == DbContextType)
                .Select(prop => $"{type.Name}.{prop.Name} (property)"));
            violations.AddRange(type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SelectMany(ctor => ctor.GetParameters())
                .Where(param => param.ParameterType == DbContextType)
                .Select(param => $"{type.Name} constructor param '{param.Name}'"));
        }

        Assert.True(violations.Count == 0,
            $"Owner API types directly reference TalabatDbContext: {string.Join(", ", violations)}");
    }
}
