using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services;

public interface ILoadPackingService
{
    LoadPackingResult Pack(PackingTruckInput truck, IEnumerable<PackingParcelInput> parcels);
}
