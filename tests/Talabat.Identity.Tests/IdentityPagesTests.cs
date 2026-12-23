using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Talabat.Application.Abstractions;
using Talabat.Infrastructure.Identity;

namespace Talabat.Identity.Tests;

// Phase 6b, ticket B3 (issue #94): the Otlob look for the sign-in, register, logout and error pages.
// Test catalogue 12 to 15 of talabat-frontend specs/008-otlob-first-version/design.md, decision D29:
// the pages change their look and their words, never their routes, fields or results.
[Collection(SqlServerDatabaseCollection.Name)]
public sealed class IdentityPagesTests : IAsyncLifetime
{
    private const string StrongPassword = "P@ssw0rd123!";

    private readonly SqlServerDatabaseFixture _fixture;
    private TestDatabase? _database;

    public IdentityPagesTests(SqlServerDatabaseFixture fixture)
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

    // ---------- 12. Sign-in, register, logout and error keep their fields, routes and results ----------

    [Fact]
    public async Task Login_page_keeps_its_route_fields_and_submit_button()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/auth/login?ReturnUrl=%2F");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var form = Form(html);
        // The Playwright suites fill #Input_Email and #Input_Password.
        AssertInput(form, "Input_Email", "Input.Email", "email");
        AssertInput(form, "Input_Password", "Input.Password", "password");
        AssertInput(form, "Input_RememberLogin", "Input.RememberLogin", "checkbox");
        Assert.Matches("<input\\b[^>]*type=\"hidden\"[^>]*name=\"ReturnUrl\"", form);
        Assert.Matches("<button\\b[^>]*type=\"submit\"", form);
    }

    [Fact]
    public async Task Register_page_keeps_the_customer_fields()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);
        var returnUrl = await GetAuthorizeReturnUrlAsync(client, "talabat-customer-spa");

        var html = await GetStringAsync(client, $"/auth/register?ReturnUrl={Uri.EscapeDataString(returnUrl)}");

        var form = Form(html);
        AssertInput(form, "Input_FullName", "Input.FullName", "text");
        AssertInput(form, "Input_Email", "Input.Email", "email");
        AssertInput(form, "Input_Password", "Input.Password", "password");
        AssertInput(form, "Input_ConfirmPassword", "Input.ConfirmPassword", "password");
        AssertInput(form, "Input_PhoneNumber", "Input.PhoneNumber", "tel");
        AssertInput(form, "Input_Age", "Input.Age", "number");
        Assert.DoesNotContain("Input.VehicleType", form);
    }

    [Fact]
    public async Task Register_page_for_an_agent_keeps_its_fields_and_offers_every_vehicle()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);
        var returnUrl = await GetAuthorizeReturnUrlAsync(client, "talabat-delivery-spa");

        var html = await GetStringAsync(client, $"/auth/register?ReturnUrl={Uri.EscapeDataString(returnUrl)}");

        var form = Form(html);
        AssertInput(form, "Input_FullName", "Input.FullName", "text");
        AssertInput(form, "Input_Email", "Input.Email", "email");
        AssertInput(form, "Input_Password", "Input.Password", "password");
        AssertInput(form, "Input_ConfirmPassword", "Input.ConfirmPassword", "password");
        AssertInput(form, "Input_PhoneNumber", "Input.PhoneNumber", "tel");
        Assert.DoesNotContain("Input.Age", form);

        // VehicleType: Bike = 1, Motorcycle = 2, Car = 3.
        foreach (var value in new[] { "1", "2", "3" })
        {
            Assert.Matches($"<(input|option)\\b[^>]*value=\"{value}\"", VehicleChoices(form));
        }
    }

    [Fact]
    public async Task Logout_page_asks_once_and_a_post_signs_out()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);

        var prompt = await client.GetAsync("/auth/logout");
        var promptHtml = await prompt.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, prompt.StatusCode);
        var form = Form(promptHtml);
        Assert.Matches("<input\\b[^>]*name=\"LogoutId\"", form);
        Assert.Matches("<button\\b[^>]*type=\"submit\"[^>]*>\\s*Sign out\\s*</button>", form);

        var token = AntiforgeryToken(promptHtml);
        var done = await client.PostAsync("/auth/logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["LogoutId"] = string.Empty,
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        var text = VisibleText(await done.Content.ReadAsStringAsync());
        Assert.Contains("You’re signed out", text);
        Assert.Contains("You can close this page.", text);
    }

    [Fact]
    public async Task Valid_sign_in_still_redirects_to_the_local_return_url()
    {
        using var factory = CreateFactory();
        var email = await RegisterCustomerAsync(factory);
        using var client = CreateNoRedirectClient(factory);

        var response = await PostLoginAsync(client, email, StrongPassword, returnUrl: "/somewhere");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/somewhere", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Every_field_on_every_page_has_a_label_linked_to_it()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);
        var customer = await GetAuthorizeReturnUrlAsync(client, "talabat-customer-spa");
        var agent = await GetAuthorizeReturnUrlAsync(client, "talabat-delivery-spa");

        foreach (var url in new[]
                 {
                     "/auth/login",
                     $"/auth/register?ReturnUrl={Uri.EscapeDataString(customer)}",
                     $"/auth/register?ReturnUrl={Uri.EscapeDataString(agent)}"
                 })
        {
            var form = Form(await GetStringAsync(client, url));
            var fields = Regex.Matches(form, "<(input|select|textarea)\\b[^>]*>")
                .Select(m => m.Value)
                .Where(tag => !tag.Contains("type=\"hidden\""))
                .ToList();

            Assert.NotEmpty(fields);
            foreach (var field in fields)
            {
                var id = Attribute(field, "id");
                Assert.False(string.IsNullOrEmpty(id), $"[{url}] field without an id: {field}");
                Assert.Matches($"<label\\b[^>]*for=\"{Regex.Escape(id!)}\"[^>]*>\\s*\\S", form);
            }
        }
    }

    [Fact]
    public async Task Every_page_says_Otlob_and_never_Talabat()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);
        var agent = await GetAuthorizeReturnUrlAsync(client, "talabat-delivery-spa");

        foreach (var url in new[]
                 {
                     "/auth/login", "/auth/register", $"/auth/register?ReturnUrl={Uri.EscapeDataString(agent)}",
                     "/auth/logout", "/auth/error"
                 })
        {
            var html = await GetStringAsync(client, url);

            var title = WebUtility.HtmlDecode(Regex.Match(html, "<title>(.*?)</title>", RegexOptions.Singleline).Groups[1].Value);
            Assert.Contains("Otlob", title);
            Assert.DoesNotContain("Talabat", title);
            Assert.DoesNotContain("Talabat", VisibleText(html));
            // The logo is a picture of the word, so a screen reader says "Otlob".
            Assert.Matches("role=\"img\"[^>]*aria-label=\"Otlob\"|aria-label=\"Otlob\"[^>]*role=\"img\"", html);
        }
    }

    [Fact]
    public async Task Register_page_for_an_agent_says_Deliver_with_Otlob_and_that_a_person_reads_it()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);
        var returnUrl = await GetAuthorizeReturnUrlAsync(client, "talabat-delivery-spa");

        var html = await GetStringAsync(client, $"/auth/register?ReturnUrl={Uri.EscapeDataString(returnUrl)}");

        Assert.Equal("Deliver with Otlob", H1(html));
        Assert.Contains("We read every application before you start.", VisibleText(html));
    }

    [Fact]
    public async Task Register_page_for_a_customer_says_Create_your_account()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var html = await GetStringAsync(client, "/auth/register");

        Assert.Equal("Create your account", H1(html));
    }

    [Fact]
    public async Task Pages_load_only_self_hosted_files_and_the_stylesheet_follows_the_layout_rules()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var html = await GetStringAsync(client, "/auth/login");
        Assert.DoesNotMatch("(src|href)=\"(https?:)?//", html);

        var css = await StylesheetAsync(client, html);
        Assert.False(string.IsNullOrWhiteSpace(css), "the page links no stylesheet");
        Assert.DoesNotMatch("url\\(\\s*['\"]?(https?:)?//", css);
        Assert.DoesNotContain("@import", css);

        // Every file the stylesheet needs (fonts, the floor tile) is served by the Identity host itself.
        var urls = Regex.Matches(css, "url\\(\\s*['\"]?([^'\")]+)['\"]?\\s*\\)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Contains(urls, u => u.EndsWith(".woff2", StringComparison.Ordinal));
        foreach (var url in urls.Where(u => !u.StartsWith("data:", StringComparison.Ordinal)))
        {
            var file = await client.GetAsync(url);
            Assert.True(file.StatusCode == HttpStatusCode.OK, $"{url} returned {(int)file.StatusCode}");
        }

        // On a wide screen the sheet is 30rem at most (DESIGN.md §8.4).
        Assert.Contains("max-inline-size: 30rem", css);
        // A visible focus ring.
        Assert.Matches(":focus-visible[^{]*\\{[^}]*outline:", css);
        // Logical properties only (DESIGN.md §6).
        Assert.DoesNotMatch("(?<![\\w-])(margin|padding|border)-(left|right)\\s*:", css);
        Assert.DoesNotMatch("(?<![\\w-])(left|right|float)\\s*:", css);
        Assert.DoesNotMatch("text-align\\s*:\\s*(left|right)", css);
    }

    [Fact]
    public async Task Stylesheet_declares_Baloo_Bhaijaan_2_at_weight_800_and_the_host_serves_its_file()
    {
        // DESIGN.md §3: headlines are Baloo Bhaijaan 2, weight 800 only, self-hosted woff2. StylesheetAsync drops
        // comments, so a rule that is only written down inside a comment doesn't count.
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var css = await StylesheetAsync(client, await GetStringAsync(client, "/auth/login"));

        var baloo = Regex.Matches(css, "@font-face\\s*\\{([^}]*)\\}")
            .Select(m => m.Groups[1].Value)
            .Where(rule => Regex.IsMatch(rule, "font-family\\s*:\\s*['\"]Baloo Bhaijaan 2['\"]"))
            .ToList();
        var rule = Assert.Single(baloo);
        Assert.Matches("font-weight\\s*:\\s*800\\s*;", rule);
        Assert.Contains("font-display: swap", rule);

        var url = Regex.Match(rule, "url\\(\\s*['\"]?([^'\")]+\\.woff2)['\"]?\\s*\\)").Groups[1].Value;
        Assert.StartsWith("/fonts/", url);
        var file = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("font/woff2", file.Content.Headers.ContentType?.MediaType);
        // A real woff2 file starts with the signature "wOF2".
        var bytes = await file.Content.ReadAsByteArrayAsync();
        Assert.Equal("wOF2", Encoding.ASCII.GetString(bytes, 0, 4));
    }

    // ---------- 13. A wrong password shows one sentence that doesn't say which of the two is wrong ----------

    [Fact]
    public async Task Wrong_password_and_unknown_email_show_the_same_single_sentence()
    {
        using var factory = CreateFactory();
        var email = await RegisterCustomerAsync(factory);
        using var client = CreateNoRedirectClient(factory);

        var wrongPassword = await PostLoginAsync(client, email, "Wrong-Passw0rd!");
        var unknownEmail = await PostLoginAsync(client, $"nobody_{Guid.NewGuid():N}@example.com", StrongPassword);

        foreach (var response in new[] { wrongPassword, unknownEmail })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            var text = VisibleText(html);

            Assert.Equal(1, Occurrences(text, "Email or password is wrong"));
            Assert.Contains("Check both and try again.", text);
            Assert.DoesNotMatch("(?i)invalid|incorrect|not found|no account|unknown", text);
            // The page announces the sentence, and marks neither field as the wrong one.
            Assert.Matches("role=\"alert\"[^>]*>[\\s\\S]*Email or password is wrong", html);
            Assert.DoesNotContain("aria-invalid", html);
        }
    }

    // ---------- 14. A register error shows once, next to its field, without code names ----------

    [Fact]
    public async Task Empty_customer_form_explains_each_mistake_once_next_to_its_field()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);

        var response = await PostRegisterAsync(client, "/auth/register", new Dictionary<string, string>
        {
            ["Input.FullName"] = "",
            ["Input.Email"] = "",
            ["Input.Password"] = "",
            ["Input.ConfirmPassword"] = "",
            ["Input.PhoneNumber"] = "",
            ["Input.Age"] = ""
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        foreach (var id in new[] { "Input_FullName", "Input_Email", "Input_Password", "Input_ConfirmPassword", "Input_Age" })
        {
            AssertErrorOnceNextTo(html, id);
        }
        AssertNoErrorOn(html, "Input_PhoneNumber");
        AssertNoCodeNames(html);
    }

    [Fact]
    public async Task Different_passwords_are_explained_once_next_to_the_second_password()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);

        var response = await PostRegisterAsync(client, "/auth/register", CustomerForm(confirmPassword: "Different-Passw0rd!"));

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("The two passwords don’t match", AssertErrorOnceNextTo(html, "Input_ConfirmPassword"));
        AssertNoErrorOn(html, "Input_Password");
        AssertNoCodeNames(html);
    }

    [Fact]
    public async Task Taken_email_is_explained_once_next_to_the_email()
    {
        using var factory = CreateFactory();
        var email = await RegisterCustomerAsync(factory);
        using var client = CreateNoRedirectClient(factory);

        var response = await PostRegisterAsync(client, "/auth/register", CustomerForm(email: email));

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var message = AssertErrorOnceNextTo(html, "Input_Email");
        Assert.Contains("already", message);
        AssertNoCodeNames(html);
    }

    [Fact]
    public async Task Weak_password_is_explained_once_next_to_the_password()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);

        var response = await PostRegisterAsync(client, "/auth/register",
            CustomerForm(password: "short", confirmPassword: "short"));

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertErrorOnceNextTo(html, "Input_Password");
        AssertNoErrorOn(html, "Input_ConfirmPassword");
        AssertNoCodeNames(html);
        Assert.DoesNotContain("alphanumeric", VisibleText(html));
    }

    [Fact]
    public async Task Email_with_a_character_Identity_refuses_is_explained_next_to_the_email()
    {
        // o'brien@example.com is a valid address, but the apostrophe is not among Identity's allowed user-name
        // characters, and the user name is the email. That is the person's to fix, not "something on our side".
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);

        var response = await PostRegisterAsync(client, "/auth/register", CustomerForm(email: "o'brien@example.com"));

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var message = AssertErrorOnceNextTo(html, "Input_Email");
        Assert.Contains("'", message);
        Assert.DoesNotContain("on our side", VisibleText(html));
        Assert.DoesNotContain("role=\"alert\"", html);
        AssertNoCodeNames(html);
    }

    [Fact]
    public async Task Taken_email_in_an_otherwise_unfinished_form_does_not_say_an_account_exists()
    {
        // Before B3 the page could only reveal a taken email for an otherwise valid form; D29 keeps that.
        using var factory = CreateFactory();
        var email = await RegisterCustomerAsync(factory);
        using var client = CreateNoRedirectClient(factory);

        var response = await PostRegisterAsync(client, "/auth/register", new Dictionary<string, string>
        {
            ["Input.FullName"] = "",
            ["Input.Email"] = email,
            ["Input.Password"] = "",
            ["Input.ConfirmPassword"] = "",
            ["Input.PhoneNumber"] = "",
            ["Input.Age"] = ""
        });

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertErrorOnceNextTo(html, "Input_Password");
        AssertNoErrorOn(html, "Input_Email");
        Assert.DoesNotContain("already", VisibleText(html));
    }

    [Fact]
    public async Task Email_taken_by_someone_else_during_the_post_is_explained_next_to_the_email()
    {
        // Two people race for one email: the other account is made after the page's own check, so only the
        // capability service refuses it. The page still explains it on the email field.
        using var factory = CreateFactory(services => services.AddScoped<IUserCapabilityService>(provider =>
            RacingCapabilityService.Create(ActivatorUtilities.CreateInstance<UserCapabilityService>(provider),
                provider.GetRequiredService<IServiceScopeFactory>())));
        using var client = CreateNoRedirectClient(factory);

        var response = await PostRegisterAsync(client, "/auth/register", CustomerForm());

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var message = AssertErrorOnceNextTo(html, "Input_Email");
        Assert.Contains("already", message);
        Assert.DoesNotContain("on our side", VisibleText(html));
    }

    [Fact]
    public async Task Agent_without_a_vehicle_is_told_once_next_to_the_vehicle_choice()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);
        var returnUrl = await GetAuthorizeReturnUrlAsync(client, "talabat-delivery-spa");
        var url = $"/auth/register?ReturnUrl={Uri.EscapeDataString(returnUrl)}";

        var form = CustomerForm();
        form.Remove("Input.Age");
        var response = await PostRegisterAsync(client, url, form);

        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertErrorOnceNextTo(html, "Input_VehicleType");
        AssertNoCodeNames(html);
    }

    // ---------- 15. The error page shows no technical detail ----------

    [Fact]
    public async Task Error_page_shows_no_protocol_error_code_or_description()
    {
        using var factory = CreateFactory();
        using var client = CreateNoRedirectClient(factory);

        // An unknown client can't be sent back, so the server shows its own error page with an errorId.
        var authorize = await client.GetAsync(
            "/connect/authorize?client_id=no-such-client&response_type=code&scope=openid" +
            "&redirect_uri=http%3A%2F%2Flocalhost%3A4200%2Fsignin-callback&state=s&nonce=n");
        var location = authorize.Headers.Location?.ToString() ?? string.Empty;
        Assert.Contains("/auth/error", location);
        Assert.Contains("errorId=", location);

        var response = await client.GetAsync(location);
        var html = await response.Content.ReadAsStringAsync();
        var text = VisibleText(html);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("We couldn’t sign you in", H1(html));
        Assert.Contains("Something went wrong on our side. Go back to Otlob and try again.", text);
        Assert.DoesNotMatch("\\b[a-z]+_[a-z_]+\\b", text);
        Assert.DoesNotMatch("(?i)client|invalid|unauthori[sz]ed|redirect_uri|errorId", text);
    }

    [Fact]
    public async Task Error_page_without_an_error_id_says_the_same_plain_words()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var html = await GetStringAsync(client, "/auth/error");

        Assert.Equal("We couldn’t sign you in", H1(html));
        Assert.Contains("Something went wrong on our side. Go back to Otlob and try again.", VisibleText(html));
    }

    // ---------- helpers ----------

    private static void AssertInput(string form, string id, string name, string type)
    {
        var tag = Regex.Match(form, $"<input\\b[^>]*\\bid=\"{Regex.Escape(id)}\"[^>]*>").Value;
        Assert.False(string.IsNullOrEmpty(tag), $"no input with id {id}");
        Assert.Equal(name, Attribute(tag, "name"));
        Assert.Equal(type, Attribute(tag, "type"));
    }

    // The field marks itself invalid, points at its message with aria-describedby, and the message appears once.
    private static string AssertErrorOnceNextTo(string html, string id)
    {
        var field = FieldTag(html, id);
        Assert.Equal("true", Attribute(field, "aria-invalid"));
        var describedBy = (Attribute(field, "aria-describedby") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var errorId = Assert.Single(describedBy, d => d.EndsWith("-error", StringComparison.Ordinal));

        var message = VisibleText(ElementById(html, errorId));
        Assert.False(string.IsNullOrWhiteSpace(message), $"{id}: empty error message");
        Assert.Equal(1, Occurrences(VisibleText(html), message));
        return message;
    }

    private static void AssertNoErrorOn(string html, string id)
    {
        Assert.Null(Attribute(FieldTag(html, id), "aria-invalid"));
    }

    private static void AssertNoCodeNames(string html)
    {
        var text = VisibleText(html);
        foreach (var codeName in new[]
                 {
                     "FullName", "ConfirmPassword", "PhoneNumber", "VehicleType", "Input.", "field is required",
                     "is not valid", "DuplicateUserName", "Username '"
                 })
        {
            Assert.DoesNotContain(codeName, text);
        }
    }

    private static string FieldTag(string html, string id)
    {
        var tag = Regex.Match(html, $"<(input|select|fieldset)\\b[^>]*\\bid=\"{Regex.Escape(id)}\"[^>]*>").Value;
        Assert.False(string.IsNullOrEmpty(tag), $"no field with id {id}");
        return tag;
    }

    private static string ElementById(string html, string id)
    {
        var match = Regex.Match(html, $"<(\\w+)\\b[^>]*\\bid=\"{Regex.Escape(id)}\"[^>]*>(.*?)</\\1>", RegexOptions.Singleline);
        Assert.True(match.Success, $"no element with id {id}");
        return match.Groups[2].Value;
    }

    private static string VehicleChoices(string form)
    {
        var select = Regex.Match(form, "<select\\b[^>]*name=\"Input.VehicleType\"[^>]*>.*?</select>", RegexOptions.Singleline);
        if (select.Success)
        {
            return select.Value;
        }

        return string.Join("\n", Regex.Matches(form, "<input\\b[^>]*name=\"Input.VehicleType\"[^>]*>").Select(m => m.Value));
    }

    private static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, $"\\s{Regex.Escape(name)}=\"([^\"]*)\"");
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : null;
    }

    private static string Form(string html)
    {
        var form = Regex.Match(html, "<form\\b[^>]*>(.*?)</form>", RegexOptions.Singleline);
        Assert.True(form.Success, "the page has no form");
        return form.Groups[1].Value;
    }

    private static string H1(string html)
    {
        var h1 = Regex.Match(html, "<h1\\b[^>]*>(.*?)</h1>", RegexOptions.Singleline);
        Assert.True(h1.Success, "the page has no h1");
        return VisibleText(h1.Groups[1].Value);
    }

    // What a person reads: no head, styles, scripts or tags, entities decoded, white space collapsed.
    private static string VisibleText(string html)
    {
        var text = Regex.Replace(html, "<head\\b.*?</head>|<style\\b.*?</style>|<script\\b.*?</script>|<svg\\b.*?</svg>", " ",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        return Regex.Replace(text, "\\s+", " ").Trim();
    }

    private static int Occurrences(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static async Task<string> StylesheetAsync(HttpClient client, string html)
    {
        var link = Regex.Match(html, "<link\\b[^>]*rel=\"stylesheet\"[^>]*>").Value;
        var href = Attribute(link, "href");
        if (string.IsNullOrEmpty(href))
        {
            return string.Empty;
        }

        var css = await GetStringAsync(client, href);
        return Regex.Replace(css, "/\\*.*?\\*/", string.Empty, RegexOptions.Singleline);
    }

    private static async Task<string> GetStringAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url} returned {(int)response.StatusCode}");
        return await response.Content.ReadAsStringAsync();
    }

    private static string AntiforgeryToken(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success, "the page has no antiforgery token");
        return match.Groups[1].Value;
    }

    private static Dictionary<string, string> CustomerForm(
        string? email = null,
        string password = StrongPassword,
        string? confirmPassword = null)
    {
        return new Dictionary<string, string>
        {
            ["Input.FullName"] = "Mona Adel",
            ["Input.Email"] = email ?? $"test_{Guid.NewGuid():N}@example.com",
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = confirmPassword ?? password,
            ["Input.PhoneNumber"] = "",
            ["Input.Age"] = "29"
        };
    }

    private static async Task<HttpResponseMessage> PostRegisterAsync(HttpClient client, string url, Dictionary<string, string> fields)
    {
        var token = AntiforgeryToken(await GetStringAsync(client, url));
        var form = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        return await client.PostAsync(url, new FormUrlEncodedContent(form));
    }

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password, string returnUrl = "/")
    {
        var token = AntiforgeryToken(await GetStringAsync(client, "/auth/login"));
        return await client.PostAsync("/auth/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.RememberLogin"] = "false",
            ["ReturnUrl"] = returnUrl,
            ["__RequestVerificationToken"] = token
        }));
    }

    private static async Task<string> RegisterCustomerAsync(WebApplicationFactory<Program> factory)
    {
        var email = $"test_{Guid.NewGuid():N}@example.com";
        using var scope = factory.Services.CreateScope();
        var capabilities = scope.ServiceProvider.GetRequiredService<IUserCapabilityService>();
        var result = await capabilities.RegisterCustomerAsync(email, StrongPassword, "Mona Adel", 29, null);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return email;
    }

    private static async Task<string> GetAuthorizeReturnUrlAsync(HttpClient client, string clientId)
    {
        var redirectUri = clientId == "talabat-customer-spa"
            ? "http://localhost:4200/signin-callback"
            : "http://localhost:4300/signin-callback";
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        var response = await client.GetAsync("/connect/authorize?" +
            $"client_id={clientId}&response_type=code&scope=openid%20profile" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}&state={Guid.NewGuid():N}&nonce={Guid.NewGuid():N}" +
            $"&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256");

        var location = response.Headers.Location?.ToString() ?? string.Empty;
        var start = location.IndexOf("ReturnUrl=", StringComparison.Ordinal);
        Assert.True(start >= 0, $"authorize did not send to the login page: {location}");
        return Uri.UnescapeDataString(location[(start + "ReturnUrl=".Length)..]);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private WebApplicationFactory<Program> CreateFactory(Action<IServiceCollection>? configure = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(TalabatDbContext));
                if (descriptor is not null)
                    services.Remove(descriptor);

                services.AddDbContext<TalabatDbContext>(options =>
                    options.UseSqlServer(_database!.ConnectionString));

                configure?.Invoke(services);
            });

            builder.UseEnvironment("Development");
        });
    }

    private static HttpClient CreateNoRedirectClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
}
