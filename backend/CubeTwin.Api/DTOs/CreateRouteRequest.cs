using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Request body for POST /api/routes
public class CreateRouteRequest
{
    [Required, StringLength(20)]
    public string RouteCode { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string RouteName { get; set; } = string.Empty;

    [Required(ErrorMessage = "TruckId is required.")]
    public Guid? TruckId { get; set; }

    // Defaults to Planned when omitted.
    public RouteStatus? Status { get; set; }
}
