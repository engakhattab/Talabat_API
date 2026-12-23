using System.ComponentModel.DataAnnotations;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Talabat.Application.Abstractions;
using Talabat.Application.Common.Results;
using Talabat.Domain.Aggregates.Users;

namespace Talabat.Identity.Pages.Account;

[AllowAnonymous]
public class RegisterModel : PageModel
{
    private readonly IUserCapabilityService _capabilityService;
    private readonly SignInManager<User> _signInManager;
    private readonly IIdentityServerInteractionService _interaction;
    private readonly ILogger<RegisterModel> _logger;

    public RegisterModel(
        IUserCapabilityService capabilityService,
        SignInManager<User> signInManager,
        IIdentityServerInteractionService interaction,
        ILogger<RegisterModel> logger)
    {
        _capabilityService = capabilityService;
        _signInManager = signInManager;
        _interaction = interaction;
        _logger = logger;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public RegistrationVariant Variant { get; private set; } = RegistrationVariant.Customer;

    /// <summary>A mistake that belongs to no field (the account could not be made); shown above the form.</summary>
    public FormMessage? FormError { get; private set; }

    public static readonly FormMessage AccountNotCreated =
        new("We couldn’t create your account", "Something went wrong on our side. Try again in a moment.");

    public static readonly FormMessage SignInAfterRegisterFailed =
        new("Your account is ready", "We couldn’t sign you in. Sign in with your email and password.");

    public async Task OnGetAsync()
    {
        Variant = await DeriveVariantAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Variant = await DeriveVariantAsync();

        // Each mistake is keyed by its field ("Input.Age", not "Age"), so it shows once, next to that field
        // (design 008, user story 61, test 14).
        ReplaceBindingError(FieldKey(nameof(Input.Age)), "Type your age in years, like 29.");
        ReplaceBindingError(FieldKey(nameof(Input.VehicleType)), "Choose how you ride.");

        if (Variant == RegistrationVariant.Customer && IsStillValid(FieldKey(nameof(Input.Age))))
        {
            if (Input.Age is null)
                ModelState.AddModelError(FieldKey(nameof(Input.Age)), "Type your age.");
            else if (Input.Age < 1)
                ModelState.AddModelError(FieldKey(nameof(Input.Age)), "Type your age in years, like 29.");
        }

        if (Variant == RegistrationVariant.DeliveryAgent && IsStillValid(FieldKey(nameof(Input.VehicleType))) &&
            (Input.VehicleType is null || !Enum.IsDefined(Input.VehicleType.Value)))
        {
            ModelState.AddModelError(FieldKey(nameof(Input.VehicleType)), "Choose how you ride.");
        }

        CheckEmailCharacters();
        await CheckPasswordRulesAsync();

        // Whether an email has an account is said only for a form that is otherwise ready to send, as before B3:
        // a half-filled form must not become a way to test emails one by one (D29).
        if (ModelState.IsValid)
            await CheckEmailIsFreeAsync();

        if (!ModelState.IsValid)
            return Page();

        UseCaseResult<int> result;

        if (Variant == RegistrationVariant.Customer)
        {
            result = await _capabilityService.RegisterCustomerAsync(
                Input.Email,
                Input.Password,
                Input.FullName,
                Input.Age!.Value,
                Input.PhoneNumber);
        }
        else
        {
            result = await _capabilityService.RegisterDeliveryAgentApplicantAsync(
                Input.Email,
                Input.Password,
                Input.FullName,
                Input.VehicleType!.Value,
                Input.PhoneNumber);
        }

        if (result.IsFailure)
        {
            // Someone else may have taken the email between our check and the service's (two people racing):
            // that is still the email field's mistake.
            if (await CheckEmailIsFreeAsync())
                return Page();

            // The checks above catch the mistakes a person can fix. What is left is ours: log the code for us (not
            // the message, which can hold the email), and show plain words that name no code.
            _logger.LogWarning(
                "Registration failed: {ErrorCode} ({ErrorCategory})", result.Error!.Code, result.Error.Category);
            FormError = AccountNotCreated;
            return Page();
        }

        var signInResult = await _signInManager.PasswordSignInAsync(
            Input.Email, Input.Password, isPersistent: false, lockoutOnFailure: false);

        if (!signInResult.Succeeded)
        {
            FormError = SignInAfterRegisterFailed;
            return Page();
        }

        var authContext = await _interaction.GetAuthorizationContextAsync(ReturnUrl, CancellationToken.None);
        if (authContext is not null)
            return Redirect(ReturnUrl!);
        if (Url.IsLocalUrl(ReturnUrl))
            return Redirect(ReturnUrl!);
        return Redirect("~/");
    }

    /// <summary>
    /// A taken email is a mistake of the email field; returns true when it adds that error. It runs before the
    /// account is made, and again after the capability service refused it, because someone else may have taken the
    /// email in between (UserManager then reports a duplicate user name). If both requests pass UserManager's check
    /// too, the database's unique index refuses the second insert, and the service rethrows that exception, as it
    /// did before B3.
    /// </summary>
    private async Task<bool> CheckEmailIsFreeAsync()
    {
        var key = FieldKey(nameof(Input.Email));
        if (!IsStillValid(key) || string.IsNullOrWhiteSpace(Input.Email))
            return false;

        var userManager = _signInManager.UserManager;
        if (await userManager.FindByEmailAsync(Input.Email) is null &&
            await userManager.FindByNameAsync(Input.Email) is null)
            return false;

        ModelState.AddModelError(key, "There is already an account with this email. Sign in instead.");
        return true;
    }

    /// <summary>
    /// The email is also the user name, and Identity accepts only its allowed user-name characters there, even in
    /// an address [EmailAddress] accepts (o'brien@example.com). The characters come from the configured options,
    /// so the sentence can't drift from the rule.
    /// </summary>
    private void CheckEmailCharacters()
    {
        var key = FieldKey(nameof(Input.Email));
        var allowed = _signInManager.UserManager.Options.User.AllowedUserNameCharacters;
        if (!IsStillValid(key) || string.IsNullOrEmpty(Input.Email) || string.IsNullOrEmpty(allowed))
            return;

        var refused = Input.Email.Where(c => !allowed.Contains(c)).Distinct().ToList();
        if (refused.Count > 0)
            ModelState.AddModelError(key, EmailCharactersRule(refused, allowed));
    }

    /// <summary>"Your email can’t contain an apostrophe ( ' ). Use only letters a to z, numbers and - . _ @ +"</summary>
    public static string EmailCharactersRule(IReadOnlyCollection<char> refused, string allowed)
    {
        var shown = string.Join(", ", refused.Select(CharacterName));
        var parts = new List<string>();
        if ("abcdefghijklmnopqrstuvwxyz".All(allowed.Contains))
            parts.Add("letters a to z");
        if ("0123456789".All(allowed.Contains))
            parts.Add("numbers");
        var symbols = allowed.Where(c => !char.IsAsciiLetterOrDigit(c)).ToList();
        if (symbols.Count > 0)
            parts.Add(string.Join(" ", symbols));

        var use = parts.Count switch
        {
            0 => string.Empty,
            1 => parts[0],
            _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1]
        };
        return use.Length == 0 ? $"Your email can’t contain {shown}." : $"Your email can’t contain {shown}. Use only {use}";
    }

    // A thin character such as ' disappears between quotes, so the common ones are named in words too.
    private static string CharacterName(char c) => c switch
    {
        ' ' => "a space",
        '\'' => "an apostrophe ( ' )",
        '"' => "a quotation mark ( \" )",
        ',' => "a comma ( , )",
        _ => $"“{c}”"
    };

    /// <summary>
    /// Runs the configured password rules before the account is made, so a weak password is explained next to the
    /// password field, in one sentence built from the same rules, instead of Identity's list of rule names.
    /// </summary>
    private async Task CheckPasswordRulesAsync()
    {
        var key = FieldKey(nameof(Input.Password));
        if (!IsStillValid(key) || string.IsNullOrEmpty(Input.Password))
            return;

        var userManager = _signInManager.UserManager;
        foreach (var validator in userManager.PasswordValidators)
        {
            // The default PasswordValidator reads only the password; no user exists yet.
            var check = await validator.ValidateAsync(userManager, null!, Input.Password);
            if (!check.Succeeded)
            {
                ModelState.AddModelError(key, PasswordRule(userManager.Options.Password));
                return;
            }
        }
    }

    /// <summary>"Use at least 6 characters, with a capital letter, a small letter, a number and a symbol."</summary>
    public static string PasswordRule(PasswordOptions options)
    {
        var parts = new List<string>();
        if (options.RequireUppercase) parts.Add("a capital letter");
        if (options.RequireLowercase) parts.Add("a small letter");
        if (options.RequireDigit) parts.Add("a number");
        if (options.RequireNonAlphanumeric) parts.Add("a symbol");

        var rule = $"Use at least {options.RequiredLength} characters";
        if (parts.Count == 0)
            return rule + ".";
        var list = parts.Count == 1
            ? parts[0]
            : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
        return $"{rule}, with {list}.";
    }

    /// <summary>
    /// Model binding words a value it can't read as "The value 'abc' is not valid for Age.", which names the
    /// property. Text that isn't a number or a vehicle gets the field's own plain sentence instead.
    /// </summary>
    private void ReplaceBindingError(string key, string message)
    {
        if (ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0 &&
            !string.IsNullOrEmpty(entry.AttemptedValue))
        {
            entry.Errors.Clear();
            entry.Errors.Add(message);
        }
    }

    private bool IsStillValid(string key) =>
        ModelState.GetFieldValidationState(key) != ModelValidationState.Invalid;

    private static string FieldKey(string property) => $"{nameof(Input)}.{property}";

    private async Task<RegistrationVariant> DeriveVariantAsync()
    {
        var authContext = await _interaction.GetAuthorizationContextAsync(ReturnUrl, CancellationToken.None);
        var clientId = authContext?.Client?.ClientId;

        return clientId switch
        {
            "talabat-customer-spa" => RegistrationVariant.Customer,
            "talabat-delivery-spa" => RegistrationVariant.DeliveryAgent,
            _ => RegistrationVariant.Customer
        };
    }

    public enum RegistrationVariant
    {
        Customer,
        DeliveryAgent
    }

    // Every rule names its message, so a person never reads a property name such as "ConfirmPassword"
    // (design 008, test 14).
    public class InputModel
    {
        [Required(ErrorMessage = "Type your email.")]
        [EmailAddress(ErrorMessage = "Type an email like name@example.com.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a password.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Type your password again.")]
        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "The two passwords don’t match")]
        public string ConfirmPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Type your full name.")]
        public string FullName { get; set; } = string.Empty;

        public string? PhoneNumber { get; set; }

        public int? Age { get; set; }

        public VehicleType? VehicleType { get; set; }
    }
}
