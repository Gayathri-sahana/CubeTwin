using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Request body for POST /api/routes/{routeId}/stops
public class CreateRouteStopRequest
{
    [Required, StringLength(100)]
    public string StopName { get; set; } = string.Empty;

    [Required, StringLength(200)]
    public string Destination { get; set; } = string.Empty;

    [StringLength(300)]
    public string? Address { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "SequenceNumber must be a positive whole number.")]
    public int SequenceNumber { get; set; }

    // Defaults to Pending when omitted.
    public RouteStopStatus? Status { get; set; }

    public DateTimeOffset? EstimatedArrival { get; set; }
    public DateTimeOffset? ActualArrival { get; set; }
}
