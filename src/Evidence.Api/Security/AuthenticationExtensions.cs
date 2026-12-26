using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;

namespace Evidence.Api.Security;

public static class AuthenticationExtensions
{
    /// <summary>Name of the Keycloak resource in the AppHost (also the service-discovery name).</summary>
    public const string KeycloakServiceName = "keycloak";

    public const string Realm = "custodychain";

    /// <summary>The <c>aud</c> a token must carry; the realm adds it through an audience mapper.</summary>
    public const string Audience = "custodychain-api";

    /// <summary>
    /// Configuration key: when true (default) <c>GET /api/verify/evidence/{id}</c> needs no token, so an outside
    /// party can check an item without an account. <c>POST /api/verify/file</c> is always anonymous.
    /// </summary>
    public const string AllowAnonymousVerificationKey = "Verification:AllowAnonymous";

    public static IHostApplicationBuilder AddEvidenceAuthentication(this IHostApplicationBuilder builder)
    {
        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddKeycloakJwtBearer(KeycloakServiceName, Realm, options =>
            {
                options.Audience = Audience;
                // Keep claim names exactly as Keycloak sends them ("sub", "roles") instead of the legacy WS-* URIs.
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "preferred_username";
                options.TokenValidationParameters.RoleClaimType = "roles";
                // Local Keycloak runs over plain HTTP; any other environment must use HTTPS metadata.
                options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
            });

        builder.Services.AddAuthorizationBuilder()
            // Secure by default: an endpoint nobody remembered to annotate still needs a signed-in user.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Register, p => p.RequireRole(Roles.Investigator))
            .AddPolicy(Policies.ReadContent, p => p.RequireRole(Roles.Investigator, Roles.Custodian))
            .AddPolicy(Policies.ChangeCustody, p => p.RequireRole(Roles.Custodian))
            .AddPolicy(Policies.Analyze, p => p.RequireRole(Roles.Investigator))
            .AddPolicy(Policies.Approve, p => p.RequireRole(Roles.Custodian))
            .AddPolicy(Policies.ReadMetadata, p => p.RequireRole(Roles.All))
            .AddPolicy(Policies.Verify, p => p.RequireRole(Roles.All));

        builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Access token issued by the Keycloak realm 'custodychain'.",
            };
            document.Security ??= [];
            document.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] });
            return Task.CompletedTask;
        }));

        return builder;
    }

    /// <summary>
    /// The name written to the custody log as the actor. Keycloak's <c>preferred_username</c> is readable by an
    /// auditor and unique within the realm; the immutable <c>sub</c> is the fallback.
    /// </summary>
    public static string GetActor(this ClaimsPrincipal user) =>
        user.Identity?.Name
        ?? user.FindFirstValue("sub")
        ?? throw new InvalidOperationException("The endpoint requires authentication but the request has no user.");
}
