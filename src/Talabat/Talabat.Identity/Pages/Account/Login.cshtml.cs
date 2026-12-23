using System.ComponentModel.DataAnnotations;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Identity.Pages.Account;

[AllowAnonymous]
public class LoginModel : PageModel
{
    private readonly SignInManager<User> _signInManager;
    private readonly IIdentityServerInteractionService _interaction;

    public LoginModel(SignInManager<User> signInManager, IIdentityServerInteractionService interaction)
    {
        _signInManager = signInManager;
        _interaction = interaction;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
            return Page();

        var result = await _signInManager.PasswordSignInAsync(
            Input.Email, Input.Password, Input.RememberLogin, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            var authContext = await _interaction.GetAuthorizationContextAsync(ReturnUrl, CancellationToken.None);
            if (authContext is not null)
                return Redirect(ReturnUrl!);
            if (Url.IsLocalUrl(ReturnUrl))
                return Redirect(ReturnUrl!);
            return Redirect("~/");
        }

        // One sentence for the form, never a field marked wrong: saying which of the two is wrong would tell a
        // stranger which emails have an account (design 008, user story 60, test 13).
        FormError = result.IsLockedOut ? LockedOut : WrongEmailOrPassword;
        return Page();
    }

    public static readonly FormMessage WrongEmailOrPassword = new("Email or password is wrong", "Check both and try again.");

    public static readonly FormMessage LockedOut = new("Too many tries", "Wait a few minutes, then try again.");

    /// <summary>The one mistake about the whole form, shown above it; null when there is none.</summary>
    public FormMessage? FormError { get; private set; }

    public class InputModel
    {
        [Required(ErrorMessage = "Type your email.")]
        [EmailAddress(ErrorMessage = "Type an email like name@example.com.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Type your password.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Remember me?")]
        public bool RememberLogin { get; set; }
    }
}
