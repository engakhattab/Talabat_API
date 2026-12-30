using Microsoft.Extensions.DependencyInjection;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Tests.Shared;

/// <summary>
/// A stored Admin for a test that runs an Admin's action directly: the Record names who did it. It has no password and
/// no role, so nobody can sign in with it.
/// </summary>
public static class TestAdmin
{
    public static async Task<int> AddAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        return await AddAsync(scope.ServiceProvider.GetRequiredService<TalabatDbContext>());
    }

    public static async Task<int> AddAsync(TalabatDbContext db)
    {
        var email = $"acting-admin-{Guid.NewGuid():N}@test.com";
        var admin = User.Register(email, email, "Acting Admin");
        admin.GrantAdmin();
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        return admin.Id;
    }
}
