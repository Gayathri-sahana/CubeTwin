using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly IAuthService _auth;
    private readonly IAntiforgery _antiforgery;
    private readonly IHostEnvironment _environment;

    public AuthController(
        IAuthService auth,
        IAntiforgery antiforgery,
        IHostEnvironment environment)
    {
        _auth = auth;
        _antiforgery = antiforgery;
        _environment = environment;
    }

    // GET /api/auth/csrf
    [HttpGet("csrf")]
    [AllowAnonymous]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        Response.Headers.CacheControl = "no-store";
        var token = IssueCsrfCookie();
        return Ok(new CsrfTokenResponse(token));
    }

    // POST /api/auth/login
    [HttpPost("login")]
    [AllowAnonymous]
    [ValidateCsrf]
    public async Task<ActionResult<CurrentUserResponse>> Login(
        [FromBody] LoginRequest request,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await _auth.LoginAsync(request, ct);
        if (!result.Succeeded)
            return ToErrorResult(result);

        // Refresh CSRF token so the authenticated session receives a user-bound request token.
        IssueCsrfCookie();
        return Ok(result.Data);
    }

    // POST /api/auth/logout
    [HttpPost("logout")]
    [Authorize]
    [ValidateCsrf]
    public async Task<ActionResult<LogoutResponse>> Logout()
    {
        Response.Headers.CacheControl = "no-store";
        await _auth.LogoutAsync();
        IssueCsrfCookie();
        return Ok(new LogoutResponse("Signed out successfully."));
    }

    // GET /api/auth/me
    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<CurrentUserResponse>> Me(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await _auth.GetCurrentUserAsync(User, ct);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    // POST /api/auth/invitations/validate
    // Uses POST body (never query strings) so invitation tokens do not appear in URLs or server logs.
    [HttpPost("invitations/validate")]
    [AllowAnonymous]
    public async Task<ActionResult<ValidateInvitationResponse>> ValidateInvitation(
        [FromBody] ValidateInvitationRequest request,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await _auth.ValidateInvitationAsync(request, ct);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    // POST /api/auth/invitations/accept
    [HttpPost("invitations/accept")]
    [AllowAnonymous]
    [ValidateCsrf]
    public async Task<ActionResult<AcceptInvitationResponse>> AcceptInvitation(
        [FromBody] AcceptInvitationRequest request,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var result = await _auth.AcceptInvitationAsync(request, ct);
        return result.Succeeded ? Ok(result.Data) : ToErrorResult(result);
    }

    private string IssueCsrfCookie()
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        var requestToken = tokens.RequestToken ?? string.Empty;
        Response.Cookies.Append(
            IdentityAuthConfiguration.CsrfReadableCookieName,
            requestToken,
            IdentityAuthConfiguration.BuildReadableCsrfCookieOptions(_environment, Request));
        return requestToken;
    }

    private ActionResult ToErrorResult<T>(AuthServiceResult<T> result)
    {
        if (result.ValidationErrors is { Count: > 0 })
        {
            foreach (var message in result.ValidationErrors)
                ModelState.AddModelError("password", message);
            return ValidationProblem(ModelState);
        }

        return StatusCode(result.StatusCode, new ProblemDetails
        {
            Status = result.StatusCode,
            Title = result.ErrorTitle ?? "Authentication error",
            Detail = result.ErrorDetail
        });
    }
}
