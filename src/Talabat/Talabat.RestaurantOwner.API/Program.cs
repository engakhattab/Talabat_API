using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Talabat.Api.Shared.Auth;
using Talabat.Api.Shared.Extensions;
using Talabat.Api.Shared.Middleware;
using Talabat.Application;
using Talabat.Application.Abstractions;
using Talabat.Domain.Aggregates.Users;
using Talabat.Infrastructure;
using Talabat.Infrastructure.Identity;
using Talabat.RestaurantOwner.API.Auth;
using Talabat.RestaurantOwner.API.Extensions;

const string OwnerAudience = "talabat.owner.api";
const string OwnerScope = "owner.api";
const string OwnerSpaCorsPolicy = "OwnerSpaCorsPolicy";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .ConfigureApiBehaviorOptions(options =>
        options.InvalidModelStateResponseFactory = ValidationProblems.ToBadRequest);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi(options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
    options.AddDocumentTransformer((document, _, _) =>
    {
        new OpenApiWalker(new NumericSchemaTypeOpenApiVisitor()).Walk(document);

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["oauth2"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.OAuth2,
            Description = "OIDC authorization code flow with PKCE against Talabat.Identity.",
            Flows = new OpenApiOAuthFlows
            {
                AuthorizationCode = new OpenApiOAuthFlow
                {
                    AuthorizationUrl = new Uri("https://localhost:7237/connect/authorize"),
                    TokenUrl = new Uri("https://localhost:7237/connect/token"),
                    Scopes = new Dictionary<string, string>
                    {
                        ["openid"] = "Subject identifier",
                        ["profile"] = "Profile claims",
                        ["roles"] = "Role claims",
                        [OwnerScope] = "Restaurant Owner API access"
                    }
                }
            }
        };
        return Task.CompletedTask;
    });
    options.AddOperationTransformer((operation, context, _) =>
    {
        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<IAuthorizeData>().Any())
        {
            operation.Security =
            [
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("oauth2", context.Document)] = new List<string> { OwnerScope }
                }
            ];
        }
        return Task.CompletedTask;
    });
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddUnifiedUserIdentityCore();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, TokenCurrentUser>();

// Access = signed in + owner.api scope + RestaurantOwner role + the capability re-read from the database on every
// request, so a revoked owner gets 403 at once even with a valid token (spec 013 "Access policy").
builder.Services.AddSingleton<IAuthorizationHandler, ScopeHandler>();
builder.Services.AddScoped<IAuthorizationHandler, PersistedCapabilityHandler>();
builder.Services.AddAuthorizationBuilder().AddPolicy(AuthorizationPolicies.RestaurantOwnerAccess, policy =>
{
    policy.RequireAuthenticatedUser();
    policy.RequireRole("RestaurantOwner");
    policy.AddRequirements(new ScopeRequirement(OwnerScope), new PersistedCapabilityRequirement(UserType.RestaurantOwner));
});
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
}).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    var authority = builder.Configuration["Identity:Authority"] ?? "https://localhost:7237";
    options.Authority = authority;
    options.Audience = OwnerAudience;
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = authority,
        ValidateAudience = true, ValidAudience = OwnerAudience,
        ValidateLifetime = true, ValidateIssuerSigningKey = true,
        RoleClaimType = "role", NameClaimType = "sub"
    };
});
builder.Services.AddCors(options => options.AddPolicy(OwnerSpaCorsPolicy, policy =>
    policy.WithOrigins("http://localhost:4500").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.AddExceptionHandler<DomainExceptionHandler>();

var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "Talabat Restaurant Owner API v1");
        options.RoutePrefix = "swagger";
        options.OAuthClientId("talabat-owner-spa");
        options.OAuthUsePkce();
        options.OAuthScopes("openid", "profile", "roles", OwnerScope);
    });
}
app.UseExceptionHandler(_ => { });
app.UseHttpsRedirection();
app.UseCors(OwnerSpaCorsPolicy);
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program { }
