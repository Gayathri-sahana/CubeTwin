using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Controllers;

[ApiController]
[Route("api/conveyor-vision")]
[Authorize(Policy = AuthPolicies.OperationsStaffOrAdmin)]
public class ConveyorVisionController : ControllerBase
{
    private readonly IParcelRegistrationService _registration;
    private readonly ConveyorVisionOptions _options;

    public ConveyorVisionController(
        IParcelRegistrationService registration,
        IOptions<ConveyorVisionOptions> options)
    {
        _registration = registration;
        _options = options.Value;
    }

    // GET /api/conveyor-vision/dashboard
    [HttpGet("dashboard")]
    public async Task<ActionResult<ConveyorVisionDashboardDto>> GetDashboard(CancellationToken ct)
    {
        return await _registration.GetDashboardAsync(ct);
    }

    // GET /api/conveyor-vision/parcels
    [HttpGet("parcels")]
    public async Task<ActionResult<List<ConveyorVisionParcelResponse>>> GetParcels(
        [FromQuery] string? search,
        [FromQuery] RegistrationMethod? method,
        [FromQuery] MeasurementStatus? status,
        [FromQuery] bool excludeVerified = false,
        CancellationToken ct = default)
    {
        return await _registration.GetAllAsync(search, method, status, excludeVerified, ct);
    }

    // GET /api/conveyor-vision/parcels/{id}
    [HttpGet("parcels/{id:guid}")]
    public async Task<ActionResult<ConveyorVisionParcelResponse>> GetParcel(Guid id, CancellationToken ct)
    {
        var parcel = await _registration.GetByIdAsync(id, ct);
        if (parcel is null) return NotFound(NotFoundProblem(id));
        return parcel;
    }

    // GET /api/conveyor-vision/load-planner-ready
    [HttpGet("load-planner-ready")]
    public async Task<ActionResult<List<ParcelResponse>>> GetLoadPlannerReadyParcels(CancellationToken ct)
    {
        return await _registration.GetLoadPlannerReadyParcelsAsync(ct);
    }

    // POST /api/conveyor-vision/parcels/manual
    [HttpPost("parcels/manual")]
    [ValidateCsrf]
    public async Task<ActionResult<ConveyorVisionParcelResponse>> RegisterManual(
        ManualParcelRegistrationRequest request,
        CancellationToken ct)
    {
        try
        {
            var created = await _registration.RegisterManualAsync(request, ct);
            return CreatedAtAction(nameof(GetParcel), new { id = created.Id }, created);
        }
        catch (ParcelRegistrationConflictException ex)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = ex.Title,
                Detail = ex.Message
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid parcel registration",
                Detail = ex.Message
            });
        }
    }

    // POST /api/conveyor-vision/parcels/upload
    [HttpPost("parcels/upload")]
    [ValidateCsrf]
    [RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<ActionResult<ConveyorVisionParcelResponse>> UploadImage(
        IFormFile file,
        [FromForm] string? name,
        [FromForm] string? category,
        [FromForm] string? description,
        [FromForm] decimal? weightKg,
        [FromForm] bool fragile = false,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "No image uploaded",
                Detail = "Please select a parcel photograph (.jpg, .jpeg, .png, or .webp)."
            });

        if (file.Length > _options.MaxUploadBytes)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "File too large",
                Detail = $"Image exceeds the maximum allowed size of {_options.MaxUploadBytes / (1024 * 1024)} MB."
            });

        try
        {
            await using var stream = file.OpenReadStream();
            var draft = await _registration.CreateImageDraftAsync(
                stream,
                file.FileName,
                name,
                category,
                description,
                weightKg,
                fragile,
                ct);

            return CreatedAtAction(nameof(GetParcel), new { id = draft.Id }, draft);
        }
        catch (ParcelRegistrationConflictException ex)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = ex.Title,
                Detail = ex.Message
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid image upload",
                Detail = ex.Message
            });
        }
    }

    // POST /api/conveyor-vision/parcels/{id}/process
    [HttpPost("parcels/{id:guid}/process")]
    [ValidateCsrf]
    public async Task<ActionResult<ConveyorVisionParcelResponse>> ProcessImage(
        Guid id,
        [FromBody] ProcessParcelImageRequest? request,
        CancellationToken ct)
    {
        try
        {
            var result = await _registration.ProcessImageAsync(id, request, ct);
            if (result is null) return NotFound(NotFoundProblem(id));
            return result;
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Image processing failed",
                Detail = ex.Message
            });
        }
    }

    // PUT /api/conveyor-vision/parcels/{id}/measurements
    [HttpPut("parcels/{id:guid}/measurements")]
    [ValidateCsrf]
    public async Task<ActionResult<ConveyorVisionParcelResponse>> UpdateMeasurements(
        Guid id,
        UpdateEstimatedDimensionsRequest request,
        CancellationToken ct)
    {
        try
        {
            var updated = await _registration.UpdateMeasurementsAsync(id, request, ct);
            if (updated is null) return NotFound(NotFoundProblem(id));
            return updated;
        }
        catch (ParcelRegistrationConflictException ex)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = ex.Title,
                Detail = ex.Message
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid measurement update",
                Detail = ex.Message
            });
        }
    }

    // POST /api/conveyor-vision/parcels/{id}/verify
    [HttpPost("parcels/{id:guid}/verify")]
    [ValidateCsrf]
    public async Task<ActionResult<ConveyorVisionParcelResponse>> VerifyMeasurements(
        Guid id,
        VerifyParcelMeasurementsRequest request,
        CancellationToken ct)
    {
        try
        {
            var verified = await _registration.VerifyMeasurementsAsync(id, request, ct);
            if (verified is null) return NotFound(NotFoundProblem(id));
            return verified;
        }
        catch (ParcelRegistrationConflictException ex)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = ex.Title,
                Detail = ex.Message
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Verification confirmation required",
                Detail = ex.Message
            });
        }
    }

    // GET /api/conveyor-vision/parcels/{id}/image
    [HttpGet("parcels/{id:guid}/image")]
    public async Task<IActionResult> GetImage(Guid id, CancellationToken ct)
    {
        var file = await _registration.OpenImageAsync(id, ct);
        if (file is null) return NotFound(NotFoundProblem(id));
        return File(file.Value.Stream, file.Value.ContentType);
    }

    private static ProblemDetails NotFoundProblem(Guid id) => new()
    {
        Status = StatusCodes.Status404NotFound,
        Title = "Parcel not found",
        Detail = $"No parcel exists with id '{id}'."
    };
}
