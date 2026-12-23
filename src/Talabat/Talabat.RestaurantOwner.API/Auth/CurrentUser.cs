using System.Security.Claims;
using Talabat.Application.Abstractions;

namespace Talabat.RestaurantOwner.API.Auth;

/// <summary>
/// The caller as the Owner host sees them: only the token's <c>sub</c>. The <c>RestaurantOwnerAccess</c> policy has
/// already re-read the stored capability before any controller runs, so this does not query the database again. The
/// Customer and Delivery Agent capabilities are never used by this host and always read as absent.
/// </summary>
public sealed class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUser(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
    }

    public bool IsAuthenticated => _httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    public int? UserId
    {
        get
        {
            if (!IsAuthenticated)
            {
                return null;
            }

            var user = _httpContextAccessor.HttpContext!.User;
            var subject = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(subject, out var id) && id > 0 ? id : null;
        }
    }

    public bool HasCustomerCapability => false;

    public int? CustomerId => null;

    public bool HasDeliveryAgentCapability => false;

    public int? AgentId => null;
}
