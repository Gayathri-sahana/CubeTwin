using CubeTwin.Api.Models;

namespace CubeTwin.Api.Services;

public interface IParcelDimensionService
{
    void UpdateCalculatedVolume(Parcel parcel);
    (decimal VolumeM3, decimal VolumeCm3) CalculateVolumeFromMetres(decimal lengthM, decimal widthM, decimal heightM);
    bool IsReadyForLoadPlanner(Parcel parcel);
}

public class ParcelDimensionService : IParcelDimensionService
{
    public void UpdateCalculatedVolume(Parcel parcel)
    {
        var (volumeM3, volumeCm3) = CalculateVolumeFromMetres(parcel.Length, parcel.Width, parcel.Height);
        parcel.VolumeM3 = volumeM3;
        parcel.VolumeCm3 = volumeCm3;
    }

    public (decimal VolumeM3, decimal VolumeCm3) CalculateVolumeFromMetres(
        decimal lengthM,
        decimal widthM,
        decimal heightM)
    {
        if (lengthM <= 0 || widthM <= 0 || heightM <= 0)
            return (0m, 0m);

        var volumeM3 = Math.Round(lengthM * widthM * heightM, 6, MidpointRounding.AwayFromZero);
        var volumeCm3 = Math.Round(volumeM3 * 1_000_000m, 2, MidpointRounding.AwayFromZero);
        return (volumeM3, volumeCm3);
    }

    public bool IsReadyForLoadPlanner(Parcel parcel)
    {
        var statusValid = parcel.MeasurementStatus is MeasurementStatus.MANUAL or MeasurementStatus.VERIFIED;
        return statusValid
            && parcel.Status != ParcelStatus.Delivered
            && parcel.Length > 0
            && parcel.Width > 0
            && parcel.Height > 0
            && parcel.Weight > 0;
    }
}
