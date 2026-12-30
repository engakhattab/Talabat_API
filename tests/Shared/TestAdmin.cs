using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Tests.Shared;

/// <summary>
/// A real account for a test that runs an Admin's action directly: the Record names who did it, and that must be a
/// stored user.
/// </summary>
public static class TestAdmin
{
    public static async Task<int> AddAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TalabatDbContext>();
        var email = $"acting-admin-{Guid.NewGuid():N}@test.com";
        var admin = User.Register(email, email, "Acting Admin");
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        return admin.Id;
    }
}
