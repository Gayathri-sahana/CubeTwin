using System.ComponentModel.DataAnnotations;

namespace CubeTwin.Api.DTOs;

// Request body for POST /api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}/delivery-exception
public class ReportDeliveryExceptionRequest
{
    [Required(ErrorMessage = "Reason is required when reporting a delivery exception.")]
    [StringLength(1000)]
    public string Reason { get; set; } = string.Empty;

    [StringLength(100)]
    public string? ActorDisplayName { get; set; }
}
