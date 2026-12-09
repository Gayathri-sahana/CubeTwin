using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CubeTwin.Api.Data;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class HealthController : ControllerBase
{
    private readonly CubeTwinDbContext _db;
    private readonly IConfiguration _config;

    public HealthController(CubeTwinDbContext db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    // GET /api/health
    // "api" is always "Running" if this responds. "database" is checked separately.
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        string database;
        if (string.IsNullOrWhiteSpace(_config.GetConnectionString("DefaultConnection")))
        {
            database = "NotConfigured";
        }
        else
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                database = await _db.Database.CanConnectAsync(cts.Token) ? "Connected" : "Unavailable";
            }
            catch (Exception)
            {
                database = "Unavailable";
            }
        }

        var body = new { api = "Running", database, timestampUtc = DateTime.UtcNow };
        return database == "Connected" ? Ok(body) : StatusCode(StatusCodes.Status503ServiceUnavailable, body);
    }
}
