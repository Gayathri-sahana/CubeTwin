using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CubeTwin.Api.Services.Auth;

/// <summary>
/// Validates the ASP.NET Core antiforgery request token (<c>X-CSRF-TOKEN</c> header against the
/// HttpOnly antiforgery cookie) on state-changing API endpoints and returns JSON ProblemDetails on failure.
/// Applied explicitly per action/controller in Stage 2A so existing operational endpoints remain unaffected.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ValidateCsrfAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new BadRequestObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid CSRF token",
                Detail = "Missing or invalid CSRF token. Fetch a fresh token from /api/auth/csrf and retry."
            });
        }
    }
}
