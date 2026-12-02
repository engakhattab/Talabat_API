using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Development.E2E;

namespace Talabat.Admin.API.Tests;

/// <summary>
/// The Admin host must start from its own <c>Program.cs</c>. <see cref="Infrastructure.AdminWebApplicationFactory"/>
/// adds Identity itself, which hid a host that could not build in Development: in that environment ASP.NET Core
/// validates every registration at startup, and <c>UserManager&lt;User&gt;</c> was never registered.
/// </summary>
public sealed class HostStartupTests
{
    [Fact]
    public void Admin_host_starts_in_development_with_only_its_own_registrations()
    {
        // No service overrides: only what Program.cs registers. No database is touched at startup.
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Development"));

        var startup = Record.Exception(() => factory.Services);

        Assert.Null(startup);
        using var scope = factory.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<UserManager<User>>());
        Assert.NotNull(scope.ServiceProvider.GetService<IE2EOrderAdvancer>());
    }
}
