using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Abstractions;

namespace Talabat.RestaurantOwner.API.Tests;

/// <summary>
/// The Owner host must start from its own <c>Program.cs</c>: in Development ASP.NET Core validates every registration at
/// startup, so a missing dependency of a controller or handler fails here, not on the first request in production.
/// </summary>
public sealed class HostStartupTests
{
    [Fact]
    public void Owner_host_starts_in_development_with_only_its_own_registrations()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));

        var startup = Record.Exception(() => factory.Services);

        Assert.Null(startup);
        using var scope = factory.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<ICurrentUser>());
    }
}
