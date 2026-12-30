using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;
using Talabat.Infrastructure.Tests.Persistence;
using Talabat.Tests.Shared;

namespace Talabat.Infrastructure.Tests.Identity;

[Collection(SqlServerDatabaseCollection.Name)]
public sealed class UserCapabilityServiceTests : IAsyncLifetime
{
    private readonly SqlServerDatabaseFixture _fixture;
    private TestDatabase? _database;

    public UserCapabilityServiceTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _database = await _fixture.CreateDatabaseAsync();
    }

    public async Task DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [Fact]
    public async Task RegisterCustomerAsync_ReturnsPositiveId_WithCustomerFlagAndRole()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.RegisterCustomerAsync(
            "newcustomer@test.com", "P@ssw0rd123!", "New Customer", 25, "+201000000000");

        Assert.True(result.IsSuccess);
        Assert.True(result.Value > 0);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(result.Value.ToString());
        Assert.NotNull(user);
        Assert.True(user.UserType.HasFlag(UserType.Customer));
        Assert.Equal("New Customer", user.FullName);
        Assert.Equal(25, user.Age);
        Assert.Equal("+201000000000", user.PhoneNumber);
        Assert.True(await userManager.IsInRoleAsync(user, "Customer"));
    }

    [Fact]
    public async Task RegisterCustomerAsync_DuplicateEmail_ReturnsFailureAndRollsBack()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var first = await capabilityService.RegisterCustomerAsync(
            "dup@test.com", "P@ssw0rd123!", "Customer One", 30, null);
        Assert.True(first.IsSuccess);

        var second = await capabilityService.RegisterCustomerAsync(
            "dup@test.com", "P@ssw0rd123!", "Customer Two", 25, null);

        Assert.True(second.IsFailure);
        Assert.Equal(ApplicationErrorCodes.IdentityOperationFailed, second.Error?.Code);
        Assert.Equal(ApplicationErrorCategory.Validation, second.Error?.Category);
    }

    [Fact]
    public async Task GrantCustomerCapabilityAsync_ExistingDeliveryAgent_PreservesBothCapabilitiesAndRoles()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var agentResult = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "agent-customer@test.com", "P@ssw0rd123!", "Agent Customer", VehicleType.Motorcycle, "+201111111111");
        Assert.True(agentResult.IsSuccess);

        var approveResult = await capabilityService.ApproveDeliveryAgentAsync(agentResult.Value, await TestAdmin.AddAsync(provider));
        Assert.True(approveResult.IsSuccess);

        var customerResult = await capabilityService.GrantCustomerCapabilityAsync(
            agentResult.Value, "Agent Customer", 28, "+202222222222");
        Assert.True(customerResult.IsSuccess);
        Assert.Equal(agentResult.Value, customerResult.Value);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.Users
            .FirstOrDefaultAsync(u => u.Id == agentResult.Value);
        Assert.NotNull(user);
        Assert.True(user.UserType.HasFlag(UserType.Customer));
        Assert.True(user.UserType.HasFlag(UserType.DeliveryAgent));
        Assert.Equal(DeliveryAgentStatus.Offline, user.DeliveryAgentStatus);
        Assert.Equal(VehicleType.Motorcycle, user.VehicleType);
        Assert.True(await userManager.IsInRoleAsync(user, "Customer"));
        Assert.True(await userManager.IsInRoleAsync(user, "DeliveryAgent"));
    }

    [Fact]
    public async Task GrantCustomerCapabilityAsync_ExistingCustomer_ReturnsProfileAlreadyExists()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var registerResult = await capabilityService.RegisterCustomerAsync(
            "existing@test.com", "P@ssw0rd123!", "Existing Customer", 30, null);
        Assert.True(registerResult.IsSuccess);

        var result = await capabilityService.GrantCustomerCapabilityAsync(
            registerResult.Value, "Existing Customer", 30, null);

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.ProfileAlreadyExists, result.Error?.Code);
        Assert.Equal(ApplicationErrorCategory.Conflict, result.Error?.Category);
    }

    [Fact]
    public async Task GrantCustomerCapabilityAsync_MissingUser_ReturnsUserNotFound()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.GrantCustomerCapabilityAsync(
            999999, "Ghost User", 25, null);

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.UserNotFound, result.Error?.Code);
        Assert.Equal(ApplicationErrorCategory.NotFound, result.Error?.Category);
    }

    [Fact]
    public async Task RegisterCustomerAsync_MissingRoleDefinition_ReturnsIdentityOperationFailed()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var roleManager = provider.GetRequiredService<RoleManager<IdentityRole<int>>>();

        var customerRole = await roleManager.FindByNameAsync("Customer");
        if (customerRole is not null)
        {
            await roleManager.DeleteAsync(customerRole);
        }

        var result = await capabilityService.RegisterCustomerAsync(
            "norole@test.com", "P@ssw0rd123!", "No Role User", 30, null);

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.IdentityOperationFailed, result.Error?.Code);
        Assert.Equal(ApplicationErrorCategory.Conflict, result.Error?.Category);
    }

    [Fact]
    public async Task RegisterDeliveryAgentApplicantAsync_PersistsVehiclePhonePendingApproval_NoFlagNoRoleNoStatus()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "applicant@test.com", "P@ssw0rd123!", "Applicant Agent", VehicleType.Car, "+201555555555");

        Assert.True(result.IsSuccess);
        Assert.True(result.Value > 0);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(result.Value.ToString());
        Assert.NotNull(user);
        Assert.Equal(VehicleType.Car, user.VehicleType);
        Assert.Equal("+201555555555", user.PhoneNumber);
        Assert.Equal(AgentApprovalStatus.PendingApproval, user.AgentApprovalStatus);
        Assert.False(user.UserType.HasFlag(UserType.DeliveryAgent));
        Assert.Null(user.DeliveryAgentStatus);
        Assert.False(await userManager.IsInRoleAsync(user, "DeliveryAgent"));
    }

    [Fact]
    public async Task RegisterDeliveryAgentApplicantAsync_OmitsPhoneNumber_PersistsNullPhone()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "nophone@test.com", "P@ssw0rd123!", "No Phone Agent", VehicleType.Bike, null);

        Assert.True(result.IsSuccess);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(result.Value.ToString());
        Assert.NotNull(user);
        Assert.Null(user.PhoneNumber);
        Assert.Equal(VehicleType.Bike, user.VehicleType);
    }

    [Fact]
    public async Task ApproveDeliveryAgentAsync_GrantsFlagRoleOffline()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var regResult = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "approve@test.com", "P@ssw0rd123!", "Approve Agent", VehicleType.Motorcycle, null);
        Assert.True(regResult.IsSuccess);

        var approveResult = await capabilityService.ApproveDeliveryAgentAsync(regResult.Value, await TestAdmin.AddAsync(provider));

        Assert.True(approveResult.IsSuccess);
        Assert.Equal(regResult.Value, approveResult.Value);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(regResult.Value.ToString());
        Assert.NotNull(user);
        Assert.True(user.UserType.HasFlag(UserType.DeliveryAgent));
        Assert.Equal(DeliveryAgentStatus.Offline, user.DeliveryAgentStatus);
        Assert.Equal(AgentApprovalStatus.Approved, user.AgentApprovalStatus);
        Assert.True(await userManager.IsInRoleAsync(user, "DeliveryAgent"));
    }

    [Fact]
    public async Task RejectDeliveryAgentAsync_SetsRejected_NoFlagNoRole()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var regResult = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "reject@test.com", "P@ssw0rd123!", "Reject Agent", VehicleType.Bike, null);
        Assert.True(regResult.IsSuccess);

        var rejectResult = await capabilityService.RejectDeliveryAgentAsync(regResult.Value, await TestAdmin.AddAsync(provider));

        Assert.True(rejectResult.IsSuccess);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(regResult.Value.ToString());
        Assert.NotNull(user);
        Assert.Equal(AgentApprovalStatus.Rejected, user.AgentApprovalStatus);
        Assert.False(user.UserType.HasFlag(UserType.DeliveryAgent));
        Assert.Null(user.DeliveryAgentStatus);
        Assert.False(await userManager.IsInRoleAsync(user, "DeliveryAgent"));
    }

    [Fact]
    public async Task ApproveDeliveryAgentAsync_NonPendingUser_ReturnsConflict()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var regResult = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "nonpending@test.com", "P@ssw0rd123!", "Non Pending", VehicleType.Car, null);
        Assert.True(regResult.IsSuccess);
        await capabilityService.RejectDeliveryAgentAsync(regResult.Value, await TestAdmin.AddAsync(provider));

        var result = await capabilityService.ApproveDeliveryAgentAsync(regResult.Value, await TestAdmin.AddAsync(provider));

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ApproveDeliveryAgentAsync_MissingUser_ReturnsUserNotFound()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.ApproveDeliveryAgentAsync(999999, await TestAdmin.AddAsync(provider));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.UserNotFound, result.Error?.Code);
    }

    [Fact]
    public async Task RejectDeliveryAgentAsync_MissingUser_ReturnsUserNotFound()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.RejectDeliveryAgentAsync(999999, await TestAdmin.AddAsync(provider));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.UserNotFound, result.Error?.Code);
    }

    [Fact]
    public async Task RegisterDeliveryAgentApplicantAsync_DuplicateEmail_ReturnsFailure()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var first = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "dup-agent@test.com", "P@ssw0rd123!", "First Agent", VehicleType.Car, null);
        Assert.True(first.IsSuccess);

        var second = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "dup-agent@test.com", "P@ssw0rd123!", "Second Agent", VehicleType.Bike, null);

        Assert.True(second.IsFailure);
        Assert.Equal(ApplicationErrorCodes.IdentityOperationFailed, second.Error?.Code);
    }

    [Fact]
    public async Task GrantCustomerCapabilityAsync_ExistingApprovedAgent_PreservesAgentCapabilitiesAndProfileOnSameUser()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var agentResult = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "agent-to-customer@test.com", "P@ssw0rd123!", "Dual User", VehicleType.Motorcycle, "+201777777777");
        Assert.True(agentResult.IsSuccess);
        await capabilityService.ApproveDeliveryAgentAsync(agentResult.Value, await TestAdmin.AddAsync(provider));

        var customerResult = await capabilityService.GrantCustomerCapabilityAsync(
            agentResult.Value, "Dual User Customer", 30, "+201888888888");
        Assert.True(customerResult.IsSuccess);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(agentResult.Value.ToString());
        Assert.NotNull(user);
        Assert.True(user.UserType.HasFlag(UserType.DeliveryAgent));
        Assert.True(user.UserType.HasFlag(UserType.Customer));
        Assert.Equal(DeliveryAgentStatus.Offline, user.DeliveryAgentStatus);
        Assert.Equal(VehicleType.Motorcycle, user.VehicleType);
        Assert.Equal("Dual User Customer", user.FullName);
        Assert.Equal(30, user.Age);
        Assert.True(await userManager.IsInRoleAsync(user, "DeliveryAgent"));
        Assert.True(await userManager.IsInRoleAsync(user, "Customer"));
    }

    [Fact]
    public async Task ApproveDeliveryAgentAsync_MissingRoleDefinition_ReturnsIdentityOperationFailed()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var roleManager = provider.GetRequiredService<RoleManager<IdentityRole<int>>>();

        var agentRole = await roleManager.FindByNameAsync("DeliveryAgent");
        if (agentRole is not null)
        {
            await roleManager.DeleteAsync(agentRole);
        }

        var regResult = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "norole-agent@test.com", "P@ssw0rd123!", "No Role Agent", VehicleType.Car, null);
        Assert.True(regResult.IsSuccess);

        var result = await capabilityService.ApproveDeliveryAgentAsync(regResult.Value, await TestAdmin.AddAsync(provider));

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.IdentityOperationFailed, result.Error?.Code);
    }

    /// <summary>P8-T2: refused like every other grant whose role is missing, and nobody becomes an Admin.</summary>
    [Fact]
    public async Task BootstrapFirstAdminAsync_MissingRoleDefinition_ReturnsIdentityOperationFailed()
    {
        await using var provider = await CreateServiceProviderAsync();
        var userId = await CreatePlainUserAsync(provider, "first-admin@test.com");
        await ExecuteSqlAsync("DELETE FROM [AspNetRoles] WHERE [Name] = N'Admin'");

        var result = await provider.GetRequiredService<IUserCapabilityService>()
            .BootstrapFirstAdminAsync("first-admin@test.com");

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.IdentityOperationFailed, result.Error?.Code);
        await using var dbContext = _database!.CreateContext();
        Assert.False((await dbContext.Users.SingleAsync(user => user.Id == userId)).UserType.HasFlag(UserType.Admin));
        Assert.Empty(await dbContext.RecordEntries.ToListAsync());
    }

    [Fact]
    public async Task DeactivateUserAsync_SetsIsActiveFalse()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var regResult = await capabilityService.RegisterCustomerAsync(
            "deactivate@test.com", "P@ssw0rd123!", "Deactivate Me", 30, null);
        Assert.True(regResult.IsSuccess);

        var result = await capabilityService.DeactivateUserAsync(regResult.Value);

        Assert.True(result.IsSuccess);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(regResult.Value.ToString());
        Assert.NotNull(user);
        Assert.False(user!.IsActive);
    }

    [Fact]
    public async Task DeactivateUserAsync_Idempotent()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var regResult = await capabilityService.RegisterCustomerAsync(
            "idempotent@test.com", "P@ssw0rd123!", "Idempotent Deactivate", 25, null);
        Assert.True(regResult.IsSuccess);

        var first = await capabilityService.DeactivateUserAsync(regResult.Value);
        Assert.True(first.IsSuccess);

        var second = await capabilityService.DeactivateUserAsync(regResult.Value);
        Assert.True(second.IsSuccess);
    }

    [Fact]
    public async Task DeactivateUserAsync_MissingUser_ReturnsUserNotFound()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.DeactivateUserAsync(999999);

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.UserNotFound, result.Error?.Code);
    }

    [Fact]
    public async Task DeactivateUserAsync_AvailableAgent_GoesOfflineAndEndsTheirPeriod()
    {
        await using var provider = await CreateServiceProviderAsync();
        var agentId = await CreateAvailableAgentAsync(provider);

        var result = await DeactivateAsync(provider, agentId);

        Assert.True(result.IsSuccess);
        await using var dbContext = _database!.CreateContext();
        var agent = await dbContext.Users.SingleAsync(user => user.Id == agentId);
        Assert.False(agent.IsActive);
        Assert.Equal(DeliveryAgentStatus.Offline, agent.DeliveryAgentStatus);
        var periods = await ReadPeriodsAsync(dbContext, agentId);
        Assert.Equal(
            [DeliveryAgentStatus.Offline, DeliveryAgentStatus.Available, DeliveryAgentStatus.Offline],
            periods.Select(period => period.State));
        Assert.NotNull(periods[1].EndedAt);
        Assert.Equal(periods[1].EndedAt, periods[2].StartedAt);
        Assert.Null(periods[2].EndedAt);
    }

    [Fact]
    public async Task DeactivateUserAsync_WhenThePeriodCannotBeSaved_KeepsTheAgentActiveAndAvailable()
    {
        await using var provider = await CreateServiceProviderAsync();
        var agentId = await CreateAvailableAgentAsync(provider);
        await ExecuteSqlAsync(
            "ALTER TABLE [AvailabilityPeriods] WITH NOCHECK ADD CONSTRAINT [CK_NoOfflinePeriod] CHECK ([State] <> 1)");

        await Assert.ThrowsAsync<SqlException>(() => DeactivateAsync(provider, agentId));

        await AssertStillActiveAndAvailableAsync(agentId);
    }

    /// <summary>The security stamp is written last, when the user and the period already are.</summary>
    [Fact]
    public async Task DeactivateUserAsync_WhenTheLastWriteFails_KeepsTheAgentActiveAndAvailable()
    {
        await using var provider = await CreateServiceProviderAsync();
        var agentId = await CreateAvailableAgentAsync(provider);
        var stamp = await ReadSecurityStampAsync(agentId);
        await ExecuteSqlAsync(
            $"ALTER TABLE [AspNetUsers] WITH NOCHECK ADD CONSTRAINT [CK_SameStamp] CHECK ([SecurityStamp] = '{stamp}')");

        await Assert.ThrowsAsync<DbUpdateException>(() => DeactivateAsync(provider, agentId));

        await AssertStillActiveAndAvailableAsync(agentId);
    }

    [Fact]
    public async Task DeactivateUserAsync_PreservesCapabilitiesAndSecurityStampChanges()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var regResult = await capabilityService.RegisterCustomerAsync(
            "preserve@test.com", "P@ssw0rd123!", "Preserve Caps", 30, "+201000000000");
        Assert.True(regResult.IsSuccess);

        var userManager = provider.GetRequiredService<UserManager<User>>();
        var userBefore = await userManager.FindByIdAsync(regResult.Value.ToString());
        Assert.NotNull(userBefore);
        var oldStamp = userBefore!.SecurityStamp;

        await capabilityService.DeactivateUserAsync(regResult.Value);

        var userAfter = await userManager.FindByIdAsync(regResult.Value.ToString());
        Assert.NotNull(userAfter);
        Assert.False(userAfter!.IsActive);
        Assert.True(userAfter.UserType.HasFlag(UserType.Customer));
        Assert.Equal("Preserve Caps", userAfter.FullName);
        Assert.NotEqual(oldStamp, userAfter.SecurityStamp);
    }

    [Fact]
    public async Task GrantRestaurantOwnerAsync_AddsFlagAndRole_AndChangesSecurityStamp()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();
        var userId = await CreatePlainUserAsync(provider, "owner.grant@test.com");
        var stampBefore = await ReadSecurityStampAsync(userId);

        var result = await capabilityService.GrantRestaurantOwnerAsync(userId);

        Assert.True(result.IsSuccess);
        Assert.Equal(userId, result.Value);

        await using var freshProvider = await CreateServiceProviderAsync();
        var userManager = freshProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        Assert.NotNull(user);
        Assert.Equal(UserType.RestaurantOwner, user!.UserType);
        Assert.Equal(["RestaurantOwner"], await userManager.GetRolesAsync(user));
        Assert.NotEqual(stampBefore, user.SecurityStamp);
    }

    [Fact]
    public async Task GrantRestaurantOwnerAsync_ExistingCustomer_KeepsFlagsAndRolesInStep()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();
        var registered = await capabilityService.RegisterCustomerAsync(
            "owner.customer@test.com", "P@ssw0rd123!", "Owner Customer", 35, null);
        Assert.True(registered.IsSuccess);

        var result = await capabilityService.GrantRestaurantOwnerAsync(registered.Value);

        Assert.True(result.IsSuccess);
        await using var freshProvider = await CreateServiceProviderAsync();
        var userManager = freshProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(registered.Value.ToString());
        Assert.NotNull(user);
        Assert.Equal(UserType.Customer | UserType.RestaurantOwner, user!.UserType);
        Assert.Equal(
            ["Customer", "RestaurantOwner"],
            (await userManager.GetRolesAsync(user)).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task GrantRestaurantOwnerAsync_Again_SucceedsWithoutChangingTheUser()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();
        var userId = await CreatePlainUserAsync(provider, "owner.again@test.com");
        Assert.True((await capabilityService.GrantRestaurantOwnerAsync(userId)).IsSuccess);
        var stampAfterFirstGrant = await ReadSecurityStampAsync(userId);

        await using var secondProvider = await CreateServiceProviderAsync();
        var result = await secondProvider.GetRequiredService<IUserCapabilityService>()
            .GrantRestaurantOwnerAsync(userId);

        Assert.True(result.IsSuccess);
        await using var freshProvider = await CreateServiceProviderAsync();
        var userManager = freshProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        Assert.Equal(UserType.RestaurantOwner, user!.UserType);
        Assert.Equal(["RestaurantOwner"], await userManager.GetRolesAsync(user));
        Assert.Equal(stampAfterFirstGrant, user.SecurityStamp);
    }

    [Fact]
    public async Task GrantRestaurantOwnerAsync_FlagWithoutRole_RepairsTheRole()
    {
        await using var provider = await CreateServiceProviderAsync();
        var userId = await CreatePlainUserAsync(provider, "owner.drift@test.com");
        Assert.True((await provider.GetRequiredService<IUserCapabilityService>()
            .GrantRestaurantOwnerAsync(userId)).IsSuccess);

        await using (var driftProvider = await CreateServiceProviderAsync())
        {
            var driftManager = driftProvider.GetRequiredService<UserManager<User>>();
            var drifted = await driftManager.FindByIdAsync(userId.ToString());
            Assert.True((await driftManager.RemoveFromRoleAsync(drifted!, "RestaurantOwner")).Succeeded);
        }

        await using var repairProvider = await CreateServiceProviderAsync();
        var result = await repairProvider.GetRequiredService<IUserCapabilityService>()
            .GrantRestaurantOwnerAsync(userId);

        Assert.True(result.IsSuccess);
        await using var freshProvider = await CreateServiceProviderAsync();
        var userManager = freshProvider.GetRequiredService<UserManager<User>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        Assert.Equal(["RestaurantOwner"], await userManager.GetRolesAsync(user!));
    }

    [Fact]
    public async Task GrantRestaurantOwnerAsync_MissingUser_ReturnsUserNotFound()
    {
        await using var provider = await CreateServiceProviderAsync();
        var capabilityService = provider.GetRequiredService<IUserCapabilityService>();

        var result = await capabilityService.GrantRestaurantOwnerAsync(999999);

        Assert.True(result.IsFailure);
        Assert.Equal(ApplicationErrorCodes.UserNotFound, result.Error?.Code);
    }

    private static async Task<int> CreatePlainUserAsync(ServiceProvider provider, string email)
    {
        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = User.Register(email, email, "Plain User");
        Assert.True((await userManager.CreateAsync(user, "P@ssw0rd123!")).Succeeded);
        return user.Id;
    }

    private async Task<int> CreateAvailableAgentAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var capabilityService = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
        var application = await capabilityService.RegisterDeliveryAgentApplicantAsync(
            "available.agent@test.com", "P@ssw0rd123!", "Available Agent", VehicleType.Motorcycle, "+201111111111");
        Assert.True(application.IsSuccess);
        Assert.True((await capabilityService.ApproveDeliveryAgentAsync(application.Value, await TestAdmin.AddAsync(provider))).IsSuccess);

        await using var dbContext = _database!.CreateContext();
        var agent = await dbContext.Users.SingleAsync(user => user.Id == application.Value);
        agent.GoOnline();
        await dbContext.SaveChangesAsync();
        return agent.Id;
    }

    private static async Task<UseCaseResult<int>> DeactivateAsync(ServiceProvider provider, int userId)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUserCapabilityService>().DeactivateUserAsync(userId);
    }

    private async Task AssertStillActiveAndAvailableAsync(int agentId)
    {
        await using var dbContext = _database!.CreateContext();
        var agent = await dbContext.Users.SingleAsync(user => user.Id == agentId);
        Assert.True(agent.IsActive);
        Assert.Equal(DeliveryAgentStatus.Available, agent.DeliveryAgentStatus);
        var openPeriod = Assert.Single(await ReadPeriodsAsync(dbContext, agentId), period => period.EndedAt is null);
        Assert.Equal(DeliveryAgentStatus.Available, openPeriod.State);
    }

    private static Task<List<AvailabilityPeriod>> ReadPeriodsAsync(TalabatDbContext dbContext, int agentId) =>
        dbContext.AvailabilityPeriods
            .Where(period => period.AgentId == agentId)
            .OrderBy(period => period.Id)
            .ToListAsync();

    private async Task ExecuteSqlAsync(string sql)
    {
        await using var dbContext = _database!.CreateContext();
        await dbContext.Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<string?> ReadSecurityStampAsync(int userId)
    {
        await using var provider = await CreateServiceProviderAsync();
        var userManager = provider.GetRequiredService<UserManager<User>>();
        return (await userManager.FindByIdAsync(userId.ToString()))!.SecurityStamp;
    }

    private async Task<ServiceProvider> CreateServiceProviderAsync()
    {
        var services = new ServiceCollection();

        services.AddDbContext<TalabatDbContext>(options =>
            options.UseSqlServer(_database!.ConnectionString));

        services.AddIdentityCore<User>(options =>
        {
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireNonAlphanumeric = true;
            options.Password.RequiredLength = 8;
        })
            .AddRoles<IdentityRole<int>>()
            .AddEntityFrameworkStores<TalabatDbContext>();

        services.AddScoped<Talabat.Domain.Interfaces.IRecordEntryRepository, Talabat.Infrastructure.Persistence.Repositories.RecordEntryRepository>();
        services.AddSingleton<Talabat.Application.Abstractions.IClock, Talabat.Infrastructure.Time.SystemClock>();
        services.AddScoped<IUserCapabilityService, UserCapabilityService>();

        var provider = services.BuildServiceProvider();

        using var scope = provider.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
        foreach (var roleName in new[] { "Customer", "DeliveryAgent", "Admin", "RestaurantOwner" })
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole<int>(roleName));
            }
        }

        return provider;
    }
}
