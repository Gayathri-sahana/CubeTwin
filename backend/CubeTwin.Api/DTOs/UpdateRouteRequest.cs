using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.DTOs;

// Request body for PUT /api/routes/{id}
public class UpdateRouteRequest
{
    [Required, StringLength(20)]
    public string RouteCode { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string RouteName { get; set; } = string.Empty;

    [Required(ErrorMessage = "TruckId is required.")]
    public Guid? TruckId { get; set; }

    [Required(ErrorMessage = "Status is required (Planned, InProgress, Completed, Cancelled).")]
    public RouteStatus? Status { get; set; }
}
