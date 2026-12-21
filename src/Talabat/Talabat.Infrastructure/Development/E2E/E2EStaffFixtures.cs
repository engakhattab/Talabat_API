using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure.Identity;
using Talabat.Infrastructure.Persistence;

namespace Talabat.Infrastructure.Development.E2E;

/// <summary>
/// The test Admin and the approved, online test delivery agent that <c>advance-order</c> acts as (design D14), and
/// the test Restaurant Owner of Cairo Grill (spec 013).
/// All are marker-owned, like the test customer: an existing account that is not owned is never taken over.
/// Passwords come only from configuration (<c>E2E_ADMIN_PASSWORD</c>, <c>E2E_AGENT_PASSWORD</c>,
/// <c>E2E_OWNER_PASSWORD</c>); without one the account still exists but cannot sign in.
/// </summary>
internal sealed class E2EStaffFixtures
{
    internal const string AdminPasswordConfigurationKey = "E2E_ADMIN_PASSWORD";
    internal const string AgentPasswordConfigurationKey = "E2E_AGENT_PASSWORD";
    internal const string OwnerPasswordConfigurationKey = "E2E_OWNER_PASSWORD";

    /// <summary>The test Restaurant Owner owns the seeded restaurant 1, "Cairo Grill".</summary>
    internal const int OwnedRestaurantId = 1;

    private readonly TalabatDbContext _dbContext;
    private readonly UserManager<User> _userManager;
    private readonly IConfiguration _configuration;
    private readonly E2EProvisioningOptions _options;

    public E2EStaffFixtures(
        TalabatDbContext dbContext,
        UserManager<User> userManager,
        IConfiguration configuration,
        E2EProvisioningOptions options)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _configuration = configuration;
        _options = options;
    }

    private string AdminDisplayName => $"Talabat E2E Admin [{_options.Marker}]";

    private string AgentDisplayName => $"Talabat E2E Delivery Agent [{_options.Marker}]";

    private string OwnerDisplayName => $"Talabat E2E Restaurant Owner [{_options.Marker}]";

    /// <summary>Creates or repairs both accounts. An unconfigured email leaves that account out.</summary>
    public async Task<StaffFixture> EnsureAsync(CancellationToken cancellationToken)
    {
        User? admin = null;
        if (IsConfigured(_options.AdminEmail))
        {
            admin = await EnsureUserAsync(
                _options.AdminEmail,
                AdminDisplayName,
                _configuration[AdminPasswordConfigurationKey],
                "admin",
                cancellationToken);

            if (!admin.UserType.HasFlag(UserType.Admin))
            {
                // There is no domain operation that grants Admin (docs/admin-first-user-bootstrap.md is a manual
                // database step); this dev-only fixture performs that same step for its own marker-owned account.
                _dbContext.Entry(admin).Property(user => user.UserType).CurrentValue =
                    admin.UserType | UserType.Admin;
            }

            await EnsureRoleAsync(admin, IdentityRoleNames.Admin, "admin");
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        User? agent = null;
        if (IsConfigured(_options.DeliveryAgentEmail))
        {
            agent = await EnsureUserAsync(
                _options.DeliveryAgentEmail,
                AgentDisplayName,
                _configuration[AgentPasswordConfigurationKey],
                "agent",
                cancellationToken);

            if (agent.AgentApprovalStatus != AgentApprovalStatus.Approved)
            {
                agent.SubmitDeliveryAgentApplication(VehicleType.Motorcycle);
                agent.ApproveDeliveryAgentApplication();
            }

            if (agent.DeliveryAgentStatus == DeliveryAgentStatus.Suspended)
            {
                agent.Reactivate();
            }

            // A Busy agent is mid-delivery; it becomes Available again when that delivery ends.
            if (agent.DeliveryAgentStatus == DeliveryAgentStatus.Offline)
            {
                agent.GoOnline();
            }

            await EnsureRoleAsync(agent, IdentityRoleNames.DeliveryAgent, "agent");
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return new StaffFixture(admin, agent);
    }

    /// <summary>
    /// Creates or repairs the test Restaurant Owner (spec 013, E2E provisioner): marker-owned, granted the capability
    /// through <see cref="IUserCapabilityService"/> (role and security stamp in step), owner of restaurant 1
    /// "Cairo Grill", which is left listed. Returns null when no owner email is configured.
    /// </summary>
    public async Task<RestaurantOwnerFixture?> EnsureRestaurantOwnerAsync(
        IUserCapabilityService capabilityService,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured(_options.RestaurantOwnerEmail))
        {
            return null;
        }

        var owner = await EnsureUserAsync(
            _options.RestaurantOwnerEmail,
            OwnerDisplayName,
            _configuration[OwnerPasswordConfigurationKey],
            "owner",
            cancellationToken);

        // The capability service reads the user through the database (soft-delete filter included), so a restored
        // or newly created owner must be saved first.
        await _dbContext.SaveChangesAsync(cancellationToken);

        var granted = await capabilityService.GrantRestaurantOwnerAsync(owner.Id, cancellationToken);
        if (granted.IsFailure)
        {
            throw new E2EProvisioningException(
                "owner_capability_grant_failed",
                "The test Restaurant Owner could not be granted the Restaurant Owner capability.");
        }

        var restaurant = await _dbContext.Restaurants.SingleOrDefaultAsync(
            candidate => candidate.Id == OwnedRestaurantId,
            cancellationToken)
            ?? throw new E2EProvisioningException(
                "owner_restaurant_missing",
                "Restaurant 1 (Cairo Grill), which the test Restaurant Owner owns, does not exist.");

        restaurant.AssignOwner(owner.Id);
        restaurant.Activate();
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new RestaurantOwnerFixture(owner, restaurant.Id);
    }

    /// <summary>The existing marker-owned test Restaurant Owner and the restaurant they own, without changing them.</summary>
    public async Task<RestaurantOwnerFixture?> FindRestaurantOwnerAsync(CancellationToken cancellationToken)
    {
        var owner = await FindOwnedAsync(_options.RestaurantOwnerEmail, OwnerDisplayName, cancellationToken);
        if (owner is null)
        {
            return null;
        }

        var ownsRestaurant = await _dbContext.Restaurants.AnyAsync(
            restaurant => restaurant.Id == OwnedRestaurantId && restaurant.OwnerId == owner.Id,
            cancellationToken);

        return ownsRestaurant ? new RestaurantOwnerFixture(owner, OwnedRestaurantId) : null;
    }

    /// <summary>The existing marker-owned accounts, without changing them.</summary>
    public async Task<StaffFixture> FindAsync(CancellationToken cancellationToken)
    {
        return new StaffFixture(
            await FindOwnedAsync(_options.AdminEmail, AdminDisplayName, cancellationToken),
            await FindOwnedAsync(_options.DeliveryAgentEmail, AgentDisplayName, cancellationToken));
    }

    private async Task<User?> FindOwnedAsync(
        string email,
        string displayName,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured(email))
        {
            return null;
        }

        var normalizedEmail = _userManager.NormalizeEmail(email.Trim());
        var user = await _dbContext.Users.SingleOrDefaultAsync(
            candidate => candidate.NormalizedEmail == normalizedEmail,
            cancellationToken);

        return user is not null && IsOwned(user, displayName) ? user : null;
    }

    private async Task<User> EnsureUserAsync(
        string configuredEmail,
        string displayName,
        string? password,
        string kind,
        CancellationToken cancellationToken)
    {
        var email = configuredEmail.Trim();
        if (!email.Contains(_options.CustomerEmailMarker, StringComparison.OrdinalIgnoreCase))
        {
            throw new E2EProvisioningException(
                $"{kind}_fixture_not_owned",
                $"The configured E2E {kind} email does not contain the required fixture marker.");
        }

        var normalizedEmail = _userManager.NormalizeEmail(email);
        var matches = await _dbContext.Users
            .IgnoreQueryFilters()
            .Where(user => user.NormalizedEmail == normalizedEmail)
            .ToListAsync(cancellationToken);

        if (matches.Count > 1)
        {
            throw new E2EProvisioningException(
                $"ambiguous_{kind}_fixture",
                $"More than one user matches the configured E2E {kind} email.");
        }

        User user;
        if (matches.Count == 0)
        {
            user = User.Register(email, email, displayName);
            EnsureSucceeded(
                string.IsNullOrEmpty(password)
                    ? await _userManager.CreateAsync(user)
                    : await _userManager.CreateAsync(user, password),
                $"{kind}_create_failed");
            return user;
        }

        user = matches[0];
        if (!IsOwned(user, displayName))
        {
            throw new E2EProvisioningException(
                $"{kind}_fixture_not_owned",
                $"The configured E2E {kind} is not an owned synthetic fixture.");
        }

        user.Restore(DateTime.UtcNow, _options.Marker);
        user.Activate();

        if (!string.IsNullOrEmpty(password) && !await _userManager.CheckPasswordAsync(user, password))
        {
            var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            EnsureSucceeded(
                await _userManager.ResetPasswordAsync(user, resetToken, password),
                $"{kind}_password_repair_failed");
        }

        return user;
    }

    private async Task EnsureRoleAsync(User user, string role, string kind)
    {
        if (!await _userManager.IsInRoleAsync(user, role))
        {
            EnsureSucceeded(await _userManager.AddToRoleAsync(user, role), $"{kind}_role_assignment_failed");
        }
    }

    private bool IsOwned(User user, string displayName)
    {
        return user.Email?.Contains(_options.CustomerEmailMarker, StringComparison.OrdinalIgnoreCase) == true
            && string.Equals(user.FullName, displayName, StringComparison.Ordinal);
    }

    private static bool IsConfigured(string? email) => !string.IsNullOrWhiteSpace(email);

    private static void EnsureSucceeded(IdentityResult result, string code)
    {
        if (!result.Succeeded)
        {
            throw new E2EProvisioningException(code, "ASP.NET Core Identity rejected the E2E fixture operation.");
        }
    }

    internal sealed record StaffFixture(User? Admin, User? Agent);

    internal sealed record RestaurantOwnerFixture(User Owner, int RestaurantId);
}
