using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Talabat.Identity.Pages.Account;

[AllowAnonymous]
public class ErrorModel : PageModel
{
    private readonly IIdentityServerInteractionService _interaction;
    private readonly ILogger<ErrorModel> _logger;

    public ErrorModel(IIdentityServerInteractionService interaction, ILogger<ErrorModel> logger)
    {
        _interaction = interaction;
        _logger = logger;
    }

    // The page shows the same plain sentence for every error. The protocol's code and description help a
    // developer, not the person signing in, so they go to the log instead of the page (design 008, test 15).
    public async Task OnGetAsync(string? errorId)
    {
        if (string.IsNullOrEmpty(errorId))
        {
            return;
        }

        var errorContext = await _interaction.GetErrorContextAsync(errorId, CancellationToken.None);
        if (errorContext is not null)
        {
            _logger.LogWarning(
                "Sign-in error for client {ClientId}: {Error} {ErrorDescription} (request {RequestId})",
                errorContext.ClientId, errorContext.Error, errorContext.ErrorDescription, errorContext.RequestId);
        }
    }
}
