using Talabat.Api.Shared.Auth;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Admin.API.Tests;

public sealed class PersistedCapabilityRequirementTests
{
    [Fact]
    public void Requirement_without_a_capability_is_refused_because_every_user_would_satisfy_it()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PersistedCapabilityRequirement(UserType.None));
    }
}
