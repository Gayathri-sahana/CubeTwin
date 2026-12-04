namespace CubeTwin.Api.Models;

// Same values as the frontend ParcelStatus type.
public enum ParcelStatus
{
    Received,
    Sorted,
    Loading,
    Loaded,
    Delivered,
    Exception
}
