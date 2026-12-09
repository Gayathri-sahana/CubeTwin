using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CubeTwin.Api.Data;
using CubeTwin.Api.Services;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class HealthController : ControllerBase
{
    private readonly CubeTwinDbContext _db;
    private readonly IConfiguration _config;
    private readonly IPythonVisionClient? _pythonVision;

    public HealthController(
        CubeTwinDbContext db,
        IConfiguration config,
        IPythonVisionClient? pythonVision = null)
    {
        _db = db;
        _config = config;
        _pythonVision = pythonVision;
    }

    // GET /api/health
    // Backward-compatible combined health endpoint.
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var database = await CheckDatabaseAsync();
        var body = new { api = "Running", database, timestampUtc = DateTime.UtcNow };
        return database == "Connected" ? Ok(body) : StatusCode(StatusCodes.Status503ServiceUnavailable, body);
    }

    // GET /api/health/live
    // Lightweight liveness probe for container orchestrators (does not query DB or external services).
    [HttpGet("live")]
    public IActionResult Live()
    {
        return Ok(new { status = "Live", timestampUtc = DateTime.UtcNow });
    }

    // GET /api/health/ready
    // Readiness probe checking database connectivity and optional Python Vision availability
    // without leaking internal URLs, connection strings, or exception details.
    [HttpGet("ready")]
    public async Task<IActionResult> Ready(CancellationToken ct)
    {
        var database = await CheckDatabaseAsync(ct);
        var vision = "NotConfigured";

        if (_pythonVision is not null)
        {
            try
            {
                var (available, _) = await _pythonVision.CheckHealthAsync(ct);
                vision = available ? "Online" : "Unavailable";
            }
            catch
            {
                vision = "Unavailable";
            }
        }

        var body = new
        {
            status = database == "Connected" ? "Ready" : "Degraded",
            database,
            pythonVision = vision,
            timestampUtc = DateTime.UtcNow
        };
        return database == "Connected" ? Ok(body) : StatusCode(StatusCodes.Status503ServiceUnavailable, body);
    }

    private async Task<string> CheckDatabaseAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_config.GetConnectionString("DefaultConnection")))
        {
            return "NotConfigured";
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            return await _db.Database.CanConnectAsync(cts.Token) ? "Connected" : "Unavailable";
        }
        catch (Exception)
        {
            return "Unavailable";
        }
    }
}
