namespace CubeTwin.Api.Services;

/// <summary>
/// Converts between canonical storage/API units (metres) and internal algorithm units (millimetres).
/// Weight values are kept in kilograms (kg) without conversion.
/// </summary>
public static class MeasurementUnitConverter
{
    public const decimal MillimetresPerMetre = 1000m;

    public static decimal MetresToMm(decimal metres) => metres * MillimetresPerMetre;

    public static decimal MmToMetres(decimal millimetres) => millimetres / MillimetresPerMetre;
}

