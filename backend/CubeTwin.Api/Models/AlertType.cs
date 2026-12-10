namespace CubeTwin.Api.Models;

// Stored as text in PostgreSQL so future Truck, Route, Vision, and System alert types
// can be added without a schema migration.
public enum AlertType
{
    // Approved Parcel alert types
    IncompleteParcelInformation,
    ParcelDimensionDetectionFailed,
    ParcelDimensionVerificationRequired,
    ParcelProcessingFailed,
    ParcelDeliveryException,

    // Approved Truck & Route alert types
    TruckWeightCapacityNearLimit,
    RouteCancelledAfterDispatch,
    RouteStopSkipped
}
