using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.RecordEntries;
using Talabat.Domain.Aggregates.Users;
using Talabat.Identity.Tests.Infrastructure;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Identity.Tests;

/// <summary>
/// P8-T2, spec 014 "The first Admin": <c>--bootstrap-admin &lt;email&gt;</c> makes an existing account the first Admin.
/// It runs in Production here, because that is where it is needed.
/// </summary>
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class BootstrapAdminCommandTests : IAsyncLifetime
{
    private const string Password = "P@ssw0rd123!";

    private readonly IdentityWebApplicationFactory _factory = new("Production");

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public void The_flag_with_one_email_is_a_request()
    {
        var command = BootstrapAdminCommand.Parse(["--bootstrap-admin", "first@example.com"]);

        Assert.True(command.IsRequested);
        Assert.Equal("first@example.com", command.Email);
        Assert.Null(command.Error);
    }

    [Theory]
    [InlineData]
    [InlineData("--e2e-provision", "prepare", "--output", "json")]
    public void Without_the_flag_nothing_is_requested(params string[] args)
    {
        Assert.False(BootstrapAdminCommand.Parse(args).IsRequested);
    }

    [Theory]
    [InlineData("--bootstrap-admin")]
    [InlineData("--bootstrap-admin", " ")]
    [InlineData("--bootstrap-admin", "--output")]
    [InlineData("first@example.com", "--bootstrap-admin")]
    [InlineData("--bootstrap-admin", "a@example.com", "b@example.com")]
    [InlineData("--bootstrap-admin", "a@example.com", "--bootstrap-admin", "b@example.com")]
    [InlineData("--bootstrap-admin", "a@example.com", "--e2e-provision", "prepare", "--output", "json")]
    public void Any_other_use_of_the_flag_is_invalid(params string[] args)
    {
        var command = BootstrapAdminCommand.Parse(args);

        Assert.True(command.IsRequested);
        Assert.Null(command.Email);
        Assert.False(string.IsNullOrWhiteSpace(command.Error));
    }

    [Fact]
    public async Task An_existing_account_becomes_an_admin_and_the_record_says_the_operator_did_it()
    {
        var before = await RegisterAsync("first@example.com");
        await DeleteRolesAsync();

        var (exitCode, output, error) = await RunAsync("FIRST@example.com");

        Assert.Equal(0, exitCode);
        Assert.Empty(error);
        Assert.Contains(before.Id.ToString(), output);
        Assert.Contains("sign in again", output);
        Assert.DoesNotContain(Password, output);
        Assert.DoesNotContain(before.PasswordHash!, output);

        var after = await ReadUserAsync(before.Id);
        Assert.True(after.UserType.HasFlag(UserType.Admin));
        Assert.True(after.UserType.HasFlag(UserType.Customer));
        Assert.True(await IsInAdminRoleAsync(before.Id));
        Assert.NotEqual(before.SecurityStamp, after.SecurityStamp);
        Assert.Equal(before.PasswordHash, after.PasswordHash);

        var entry = Assert.Single(await ReadRecordAsync());
        Assert.Equal(RecordActor.Operator, entry.Actor);
        Assert.Null(entry.ActorId);
        Assert.Equal(RecordAction.AdminGranted, entry.Action);
        Assert.Equal(before.Id, entry.PersonId);
    }

    [Fact]
    public async Task An_unknown_email_is_refused()
    {
        var (exitCode, _, error) = await RunAsync("nobody@example.com");

        Assert.Equal(1, exitCode);
        Assert.Contains("[UserNotFound]", error);
        Assert.Empty(await ReadRecordAsync());
    }

    [Fact]
    public async Task A_deactivated_account_is_refused()
    {
        var user = await RegisterAsync("off@example.com");
        await DeactivateAsync(user.Id);

        var (exitCode, _, error) = await RunAsync("off@example.com");

        Assert.Equal(1, exitCode);
        Assert.Contains("[UserNotFound]", error);
        Assert.False((await ReadUserAsync(user.Id)).UserType.HasFlag(UserType.Admin));
    }

    [Fact]
    public async Task A_second_admin_is_refused_while_the_first_is_active()
    {
        await RegisterAsync("first@example.com");
        var second = await RegisterAsync("second@example.com");
        Assert.Equal(0, (await RunAsync("first@example.com")).ExitCode);

        var (exitCode, _, error) = await RunAsync("second@example.com");

        Assert.Equal(1, exitCode);
        Assert.Contains("[ActiveAdminExists]", error);
        Assert.False((await ReadUserAsync(second.Id)).UserType.HasFlag(UserType.Admin));
        Assert.False(await IsInAdminRoleAsync(second.Id));
        Assert.Single(await ReadRecordAsync());
    }

    [Fact]
    public async Task A_deactivated_admin_does_not_count()
    {
        var first = await RegisterAsync("first@example.com");
        var second = await RegisterAsync("second@example.com");
        Assert.Equal(0, (await RunAsync("first@example.com")).ExitCode);
        await DeactivateAsync(first.Id);

        var (exitCode, _, _) = await RunAsync("second@example.com");

        Assert.Equal(0, exitCode);
        Assert.True((await ReadUserAsync(second.Id)).UserType.HasFlag(UserType.Admin));
    }

    /// <summary>
    /// The command can't promise that nothing changed: it may have made the roles, or lost the connection while it
    /// committed. It can promise that running it again is safe.
    /// </summary>
    [Fact]
    public async Task A_failed_run_says_it_can_be_run_again_and_it_can()
    {
        var user = await RegisterAsync("first@example.com");
        await ExecuteSqlAsync(
            "ALTER TABLE [RecordEntries] WITH NOCHECK ADD CONSTRAINT [CK_Test_RefuseEntries] CHECK ([Id] < 0)");

        var failed = await RunAsync("first@example.com");
        await ExecuteSqlAsync("ALTER TABLE [RecordEntries] DROP CONSTRAINT [CK_Test_RefuseEntries]");
        var again = await RunAsync("first@example.com");

        Assert.Equal(1, failed.ExitCode);
        Assert.Contains("It is safe to run it again.", failed.Error);
        Assert.DoesNotContain("Nothing was changed", failed.Error);
        Assert.Equal(0, again.ExitCode);
        Assert.True(await IsInAdminRoleAsync(user.Id));
        Assert.Single(await ReadRecordAsync());
    }

    [Fact]
    public async Task The_account_is_not_an_admin_when_the_entry_cannot_be_saved()
    {
        var user = await RegisterAsync("first@example.com");
        await ExecuteSqlAsync(
            "ALTER TABLE [RecordEntries] WITH NOCHECK ADD CONSTRAINT [CK_Test_RefuseEntries] CHECK ([Id] < 0)");

        var (exitCode, output, error) = await RunAsync("first@example.com");

        Assert.Equal(1, exitCode);
        Assert.Empty(output);
        Assert.Contains("[DbUpdateException]", error);
        Assert.DoesNotContain("CK_Test_RefuseEntries", error);
        Assert.False((await ReadUserAsync(user.Id)).UserType.HasFlag(UserType.Admin));
        Assert.False(await IsInAdminRoleAsync(user.Id));
    }

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(string email)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await BootstrapAdminCommand.Parse(["--bootstrap-admin", email])
            .RunAsync(_factory.Factory.Services, output, error);
        return (exitCode, output.ToString(), error.ToString());
    }

    private async Task<User> RegisterAsync(string email)
    {
        using var scope = _factory.Factory.Services.CreateScope();
        var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
        var registered = await capabilities.RegisterCustomerAsync(email, Password, "Future Admin", 30, null);
        Assert.True(registered.IsSuccess, registered.Error?.Message);
        return await ReadUserAsync(registered.Value);
    }

    private async Task DeactivateAsync(int userId)
    {
        using var scope = _factory.Factory.Services.CreateScope();
        var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
        Assert.True((await capabilities.DeactivateUserAsync(userId)).IsSuccess);
    }

    /// <summary>A new database has no roles yet; the command must bring its own.</summary>
    private async Task DeleteRolesAsync()
    {
        await ExecuteSqlAsync("DELETE FROM [AspNetUserRoles]; DELETE FROM [AspNetRoles];");
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        using var scope = _factory.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<User> ReadUserAsync(int userId)
    {
        using var scope = _factory.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>().Users
            .IgnoreQueryFilters().AsNoTracking().SingleAsync(user => user.Id == userId);
    }

    private async Task<bool> IsInAdminRoleAsync(int userId)
    {
        using var scope = _factory.Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByIdAsync(userId.ToString());
        return await users.IsInRoleAsync(user!, "Admin");
    }

    private async Task<List<RecordEntry>> ReadRecordAsync()
    {
        using var scope = _factory.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TalabatDbContext>()
            .Set<RecordEntry>().AsNoTracking().ToListAsync();
    }
}
