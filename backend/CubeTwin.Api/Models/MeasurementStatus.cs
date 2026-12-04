namespace CubeTwin.Api.Models;

/// <summary>
/// Verification state of a parcel's physical dimensions.
/// Only VERIFIED or MANUAL parcels are eligible for 3D load optimization.
/// </summary>
public enum MeasurementStatus
{
    PENDING,
    ESTIMATED,
    VERIFIED,
    MANUAL
}
