using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Services.Auth;

/// <summary>
/// Centralized Identity cookie and CSRF/antiforgery configuration shared by Program.cs and tests.
/// </summary>
public static class IdentityAuthConfiguration
{
    public const string DevAuthCookieName = "cubetwin.auth";
    public const string ProdAuthCookieName = "__Host-cubetwin.auth";

    public const string CsrfHeaderName = "X-CSRF-TOKEN";
    public const string CsrfReadableCookieName = "XSRF-TOKEN";
    public const string DevAntiforgeryCookieName = "cubetwin.antiforgery";
    public const string ProdAntiforgeryCookieName = "__Host-cubetwin.antiforgery";

    public static readonly TimeSpan AuthCookieLifetime = TimeSpan.FromHours(8);
    public static readonly TimeSpan SecurityStampValidationInterval = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan InvitationTokenLifespan = TimeSpan.FromHours(24);

    public static void ConfigureApplicationCookie(
        CookieAuthenticationOptions options,
        IHostEnvironment environment)
    {
        var isDev = environment.IsDevelopment();

        // __Host- prefix in Production requires Path="/", no Domain attribute, and Secure=Always.
        options.Cookie.Name = isDev ? DevAuthCookieName : ProdAuthCookieName;
        options.Cookie.Path = "/";
        options.Cookie.Domain = null;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = isDev
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.Cookie.IsEssential = true;

        options.SlidingExpiration = true;
        options.ExpireTimeSpan = AuthCookieLifetime;

        // Preserve Identity's built-in SecurityStampValidator hook (which resolves ISecurityStampValidator).
        options.Events.OnValidatePrincipal ??= SecurityStampValidator.ValidatePrincipalAsync;

        // Return JSON ProblemDetails instead of HTML 302 redirects for API clients.
        options.Events.OnRedirectToLogin = async context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Authentication required",
                Detail = "You must be signed in to access this resource."
            });
        };

        options.Events.OnRedirectToAccessDenied = async context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/problem+json";
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Access denied",
                Detail = "You do not have permission to perform this action."
            });
        };
    }

    public static void ConfigureAntiforgery(
        AntiforgeryOptions options,
        IHostEnvironment environment)
    {
        var isDev = environment.IsDevelopment();

        options.HeaderName = CsrfHeaderName;
        // Internal server-side antiforgery cookie remains HttpOnly; XSRF-TOKEN (non-HttpOnly)
        // carries the request token for the same-origin frontend.
        options.Cookie.Name = isDev ? DevAntiforgeryCookieName : ProdAntiforgeryCookieName;
        options.Cookie.Path = "/";
        options.Cookie.Domain = null;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = isDev
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.Cookie.IsEssential = true;
    }

    public static CookieOptions BuildReadableCsrfCookieOptions(IHostEnvironment environment, HttpRequest request)
    {
        return new CookieOptions
        {
            Path = "/",
            HttpOnly = false,
            SameSite = SameSiteMode.Lax,
            Secure = !environment.IsDevelopment() || request.IsHttps,
            IsEssential = true
        };
    }
}
