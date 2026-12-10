using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services;

/// <summary>
/// Deterministic 3D Extreme-Point / First-Fit Decreasing (FFD) bin-packing engine.
/// Operates exclusively in millimetres (mm) and kilograms (kg).
/// Coordinate system: X = cab->rear door (length), Y = floor->ceiling (height), Z = left->right (width).
/// When EnforceRouteLifo is enabled, enforces swept-volume rear-door (+X) extraction accessibility
/// assuming rigid axis-aligned boxes extracted straight along +X without rotation or tilting.
/// </summary>
public class ExtremePointPackingService : ILoadPackingService
{
    private const decimal MinSupportRatio = 0.70m;
    private const decimal SupportToleranceMm = 0.01m;
    private const decimal Mm3PerM3 = 1_000_000_000m;

    private readonly record struct CandidatePoint(decimal X, decimal Y, decimal Z);
    private readonly record struct OccupiedEntry(PlacedParcelResult Box, int EffectiveStopSequence);

    public LoadPackingResult Pack(PackingTruckInput truck, IEnumerable<PackingParcelInput> parcels)
    {
        ArgumentNullException.ThrowIfNull(truck);
        ArgumentNullException.ThrowIfNull(parcels);

        if (truck.LengthMm <= 0 || truck.WidthMm <= 0 || truck.HeightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(truck), "Truck dimensions must be positive.");
        if (truck.MaxWeightCapacityKg <= 0)
            throw new ArgumentOutOfRangeException(nameof(truck), "Truck max weight capacity must be positive.");

        // Sort parcels:
        // 1. Higher DeliverySequence first (later deliveries packed deeper toward X = 0 cab;
        //    DeliverySequence = 1 packed last, closest to rear door).
        // 2. Non-fragile before fragile so sturdy items form lower layers.
        // 3. Heavier parcels before lighter parcels.
        // 4. Larger volume first, then ParcelId for determinism.
        var orderedParcels = parcels
            .OrderByDescending(p => p.DeliverySequence)
            .ThenBy(p => p.Fragile)
            .ThenByDescending(p => p.WeightKg)
            .ThenByDescending(p => p.LengthMm * p.WidthMm * p.HeightMm)
            .ThenBy(p => p.ParcelId)
            .ToList();

        var obstacles = (truck.ExistingObstacles ?? [])
            .Select(o =>
            {
                var box = new PlacedParcelResult
                {
                    PositionXMm = o.PositionXMm,
                    PositionYMm = o.PositionYMm,
                    PositionZMm = o.PositionZMm,
                    OrientedLengthMm = o.OrientedLengthMm,
                    OrientedWidthMm = o.OrientedWidthMm,
                    OrientedHeightMm = o.OrientedHeightMm,
                    Fragile = o.Fragile
                };

                // Manual, different-route, or unsequenced obstacles are treated as immovable barriers
                // using an internal-only sentinel (never persisted as a route stop sequence).
                var effectiveSeq = ResolveObstacleEffectiveSequence(o, truck);
                return new OccupiedEntry(box, effectiveSeq);
            })
            .ToList();

        var placed = new List<PlacedParcelResult>();
        var allOccupied = obstacles.Select(o => o.Box).ToList();
        var occupiedEntries = new List<OccupiedEntry>(obstacles);
        var unplaced = new List<UnplacedParcelResult>();
        var candidates = new List<CandidatePoint> { new(0m, 0m, 0m) };
        foreach (var obs in obstacles)
        {
            AddExtremePoints(candidates, obs.Box, truck);
        }
        decimal loadedWeightKg = 0m;
        var loadingSequence = 1;

        foreach (var parcel in orderedParcels)
        {
            if (parcel.LengthMm <= 0 || parcel.WidthMm <= 0 || parcel.HeightMm <= 0 || parcel.WeightKg <= 0)
            {
                unplaced.Add(CreateUnplaced(parcel, UnplacedReason.ExceedsBayDimensions,
                    "Parcel must have positive dimensions and weight."));
                continue;
            }

            if (!FitsInBayAnyYaw(parcel, truck))
            {
                unplaced.Add(CreateUnplaced(parcel, UnplacedReason.ExceedsBayDimensions,
                    $"Parcel ({parcel.LengthMm}x{parcel.WidthMm}x{parcel.HeightMm} mm) exceeds truck bay ({truck.LengthMm}x{truck.WidthMm}x{truck.HeightMm} mm)."));
                continue;
            }

            if (loadedWeightKg + parcel.WeightKg > truck.MaxWeightCapacityKg)
            {
                unplaced.Add(CreateUnplaced(parcel, UnplacedReason.ExceedsWeightCapacity,
                    $"Adding {parcel.WeightKg} kg exceeds remaining payload capacity ({truck.MaxWeightCapacityKg - loadedWeightKg} kg)."));
                continue;
            }

            var orientations = GetYawOrientations(parcel);
            var orderedCandidates = candidates
                .Distinct()
                .OrderBy(c => c.X)
                .ThenBy(c => c.Y)
                .ThenBy(c => c.Z)
                .ToList();

            PlacedParcelResult? chosen = null;
            var sawUnsupported = false;
            var sawLifoViolation = false;

            foreach (var pt in orderedCandidates)
            {
                foreach (var (ol, ow, oh, yaw) in orientations)
                {
                    if (!FitsWithinBounds(pt, ol, ow, oh, truck))
                        continue;

                    if (OverlapsAny(pt, ol, ow, oh, allOccupied))
                        continue;

                    var (supported, hasSupportContact) = EvaluateSupport(pt, ol, ow, allOccupied);
                    if (!supported)
                    {
                        if (hasSupportContact)
                            sawUnsupported = true;
                        continue;
                    }

                    if (truck.EnforceRouteLifo &&
                        !IsLifoAccessible(pt, ol, ow, oh, parcel.DeliverySequence, occupiedEntries))
                    {
                        sawLifoViolation = true;
                        continue;
                    }

                    chosen = new PlacedParcelResult
                    {
                        ParcelId = parcel.ParcelId,
                        TrackingNumber = parcel.TrackingNumber,
                        DeliverySequence = parcel.DeliverySequence,
                        Fragile = parcel.Fragile,
                        LoadingSequence = loadingSequence++,
                        PositionXMm = pt.X,
                        PositionYMm = pt.Y,
                        PositionZMm = pt.Z,
                        OrientedLengthMm = ol,
                        OrientedWidthMm = ow,
                        OrientedHeightMm = oh,
                        RotationYawDeg = yaw,
                        WeightKg = parcel.WeightKg,
                        VolumeM3 = Math.Round((ol * ow * oh) / Mm3PerM3, 6, MidpointRounding.AwayFromZero)
                    };
                    break;
                }

                if (chosen is not null)
                    break;
            }

            if (chosen is null)
            {
                var (reason, detail) = sawLifoViolation
                    ? (UnplacedReason.LifoAccessibilityViolation,
                       "Candidate space violated route LIFO rear-door extraction accessibility.")
                    : sawUnsupported
                        ? (UnplacedReason.UnsupportedPlacement,
                           "Candidate space lacked >= 70% non-fragile vertical support.")
                        : (UnplacedReason.NoValidSpace,
                           "No collision-free space remaining inside the truck cargo bay.");
                unplaced.Add(CreateUnplaced(parcel, reason, detail));
                continue;
            }

            placed.Add(chosen);
            allOccupied.Add(chosen);
            occupiedEntries.Add(new OccupiedEntry(chosen, parcel.DeliverySequence));
            loadedWeightKg += parcel.WeightKg;
            AddExtremePoints(candidates, chosen, truck);
        }

        var truckVolMm3 = truck.LengthMm * truck.WidthMm * truck.HeightMm;
        var usedVolMm3 = placed.Sum(p => p.OrientedLengthMm * p.OrientedWidthMm * p.OrientedHeightMm);
        var truckVolM3 = Math.Round(truckVolMm3 / Mm3PerM3, 6, MidpointRounding.AwayFromZero);
        var usedVolM3 = Math.Round(usedVolMm3 / Mm3PerM3, 6, MidpointRounding.AwayFromZero);

        return new LoadPackingResult
        {
            TruckId = truck.TruckId,
            TruckCode = truck.TruckCode,
            TruckLengthMm = truck.LengthMm,
            TruckWidthMm = truck.WidthMm,
            TruckHeightMm = truck.HeightMm,
            MaxWeightCapacityKg = truck.MaxWeightCapacityKg,
            TotalLoadedWeightKg = loadedWeightKg,
            RemainingWeightCapacityKg = Math.Max(0m, truck.MaxWeightCapacityKg - loadedWeightKg),
            TruckVolumeM3 = truckVolM3,
            UsedVolumeM3 = usedVolM3,
            RemainingVolumeM3 = Math.Max(0m, truckVolM3 - usedVolM3),
            VolumeUtilizationPct = truckVolMm3 > 0
                ? Math.Round((usedVolMm3 / truckVolMm3) * 100m, 2, MidpointRounding.AwayFromZero)
                : 0m,
            WeightUtilizationPct = truck.MaxWeightCapacityKg > 0
                ? Math.Round((loadedWeightKg / truck.MaxWeightCapacityKg) * 100m, 2, MidpointRounding.AwayFromZero)
                : 0m,
            PlacedParcels = placed,
            UnplacedParcels = unplaced
        };
    }

    private static bool FitsInBayAnyYaw(PackingParcelInput parcel, PackingTruckInput truck)
    {
        if (parcel.HeightMm > truck.HeightMm)
            return false;

        var fits0 = parcel.LengthMm <= truck.LengthMm && parcel.WidthMm <= truck.WidthMm;
        var fits90 = parcel.WidthMm <= truck.LengthMm && parcel.LengthMm <= truck.WidthMm;
        return fits0 || fits90;
    }

    private static List<(decimal Length, decimal Width, decimal Height, int YawDeg)> GetYawOrientations(
        PackingParcelInput parcel)
    {
        var list = new List<(decimal, decimal, decimal, int)>
        {
            (parcel.LengthMm, parcel.WidthMm, parcel.HeightMm, 0)
        };
        if (parcel.LengthMm != parcel.WidthMm)
            list.Add((parcel.WidthMm, parcel.LengthMm, parcel.HeightMm, 90));

        return list;
    }

    private static bool FitsWithinBounds(
        CandidatePoint pt,
        decimal ol,
        decimal ow,
        decimal oh,
        PackingTruckInput truck)
    {
        return pt.X >= 0m
            && pt.Y >= 0m
            && pt.Z >= 0m
            && pt.X + ol <= truck.LengthMm
            && pt.Y + oh <= truck.HeightMm
            && pt.Z + ow <= truck.WidthMm;
    }

    private static bool OverlapsAny(
        CandidatePoint pt,
        decimal ol,
        decimal ow,
        decimal oh,
        List<PlacedParcelResult> placed)
    {
        foreach (var p in placed)
        {
            var separatedX = pt.X + ol <= p.PositionXMm || p.PositionXMm + p.OrientedLengthMm <= pt.X;
            var separatedY = pt.Y + oh <= p.PositionYMm || p.PositionYMm + p.OrientedHeightMm <= pt.Y;
            var separatedZ = pt.Z + ow <= p.PositionZMm || p.PositionZMm + p.OrientedWidthMm <= pt.Z;

            if (!separatedX && !separatedY && !separatedZ)
                return true;
        }
        return false;
    }

    private static int ResolveObstacleEffectiveSequence(OccupiedSpaceInput obs, PackingTruckInput truck)
    {
        if (!truck.EnforceRouteLifo)
            return obs.StopSequence ?? 0;

        if (truck.TargetRouteId.HasValue &&
            obs.RouteId == truck.TargetRouteId.Value &&
            obs.StopSequence.HasValue)
        {
            return obs.StopSequence.Value;
        }

        // Internal-only immovable sentinel for manual, other-route, or unsequenced obstacles.
        return int.MaxValue;
    }

    private static bool IsLifoAccessible(
        CandidatePoint pt,
        decimal ol,
        decimal ow,
        decimal oh,
        int candidateSequence,
        List<OccupiedEntry> occupiedEntries)
    {
        var candX0 = pt.X;
        var candX1 = pt.X + ol;
        var candY0 = pt.Y;
        var candY1 = pt.Y + oh;
        var candZ0 = pt.Z;
        var candZ1 = pt.Z + ow;

        foreach (var entry in occupiedEntries)
        {
            var other = entry.Box;
            var otherSeq = entry.EffectiveStopSequence;
            if (otherSeq == candidateSequence)
                continue;

            var otherX0 = other.PositionXMm;
            var otherX1 = other.PositionXMm + other.OrientedLengthMm;
            var otherY0 = other.PositionYMm;
            var otherY1 = other.PositionYMm + other.OrientedHeightMm;
            var otherZ0 = other.PositionZMm;
            var otherZ1 = other.PositionZMm + other.OrientedWidthMm;

            if (otherSeq > candidateSequence)
            {
                // Later-stop (or immovable) box must not block this earlier-stop candidate's +X extraction.
                if (BlocksSweptExtraction(
                        otherX0, otherX1, otherY0, otherY1, otherZ0, otherZ1,
                        candX0, candX1, candY0, candY1, candZ0, candZ1))
                {
                    return false;
                }
            }
            else
            {
                // This later-stop candidate must not block an already-placed earlier-stop box's +X extraction.
                if (BlocksSweptExtraction(
                        candX0, candX1, candY0, candY1, candZ0, candZ1,
                        otherX0, otherX1, otherY0, otherY1, otherZ0, otherZ1))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool BlocksSweptExtraction(
        decimal blockerX0, decimal blockerX1, decimal blockerY0, decimal blockerY1, decimal blockerZ0, decimal blockerZ1,
        decimal targetX0, decimal targetX1, decimal targetY0, decimal targetY1, decimal targetZ0, decimal targetZ1)
    {
        var overlapsZ = blockerZ0 < targetZ1 && targetZ0 < blockerZ1;
        if (!overlapsZ)
            return false;

        // 1. Horizontal +X swept-volume corridor block toward the rear door: (targetX1, L] x (targetY0, targetY1) x (targetZ0, targetZ1).
        var overlapsY = blockerY0 < targetY1 && targetY0 < blockerY1;
        if (blockerX1 > targetX1 && overlapsY)
            return true;

        // 2. Vertical overhead load block: a box resting above target cannot remain suspended when target is pulled out.
        var overlapsX = blockerX0 < targetX1 && targetX0 < blockerX1;
        if (blockerY0 >= targetY1 - SupportToleranceMm && overlapsX)
            return true;

        return false;
    }

    private static (bool Supported, bool HasSupportContact) EvaluateSupport(
        CandidatePoint pt,
        decimal ol,
        decimal ow,
        List<PlacedParcelResult> occupied)
    {
        if (pt.Y <= SupportToleranceMm)
            return (true, true);

        var requiredArea = ol * ow * MinSupportRatio;
        decimal supportedArea = 0m;
        var hasContact = false;

        foreach (var p in occupied)
        {
            var topY = p.PositionYMm + p.OrientedHeightMm;
            if (Math.Abs(topY - pt.Y) > SupportToleranceMm)
                continue;

            var overlapX = Math.Max(0m, Math.Min(pt.X + ol, p.PositionXMm + p.OrientedLengthMm) - Math.Max(pt.X, p.PositionXMm));
            var overlapZ = Math.Max(0m, Math.Min(pt.Z + ow, p.PositionZMm + p.OrientedWidthMm) - Math.Max(pt.Z, p.PositionZMm));
            var area = overlapX * overlapZ;

            if (area <= 0m)
                continue;

            hasContact = true;

            // Never place another parcel on top of a fragile parcel.
            if (p.Fragile)
                return (false, true);

            supportedArea += area;
        }

        return (supportedArea >= requiredArea, hasContact);
    }

    private static void AddExtremePoints(
        List<CandidatePoint> candidates,
        PlacedParcelResult placed,
        PackingTruckInput truck)
    {
        var nextX = placed.PositionXMm + placed.OrientedLengthMm;
        var nextY = placed.PositionYMm + placed.OrientedHeightMm;
        var nextZ = placed.PositionZMm + placed.OrientedWidthMm;

        if (nextX < truck.LengthMm)
        {
            candidates.Add(new CandidatePoint(nextX, placed.PositionYMm, placed.PositionZMm));
            if (placed.PositionYMm > 0m)
                candidates.Add(new CandidatePoint(nextX, 0m, placed.PositionZMm));
        }

        if (nextZ < truck.WidthMm)
        {
            candidates.Add(new CandidatePoint(placed.PositionXMm, placed.PositionYMm, nextZ));
            if (placed.PositionYMm > 0m)
                candidates.Add(new CandidatePoint(placed.PositionXMm, 0m, nextZ));
        }

        // Only generate top-surface extreme points when the parcel is non-fragile.
        if (!placed.Fragile && nextY < truck.HeightMm)
        {
            candidates.Add(new CandidatePoint(placed.PositionXMm, nextY, placed.PositionZMm));
        }
    }

    private static UnplacedParcelResult CreateUnplaced(
        PackingParcelInput parcel,
        UnplacedReason reason,
        string detail) => new()
    {
        ParcelId = parcel.ParcelId,
        TrackingNumber = parcel.TrackingNumber,
        DeliverySequence = parcel.DeliverySequence,
        Fragile = parcel.Fragile,
        LengthMm = parcel.LengthMm,
        WidthMm = parcel.WidthMm,
        HeightMm = parcel.HeightMm,
        WeightKg = parcel.WeightKg,
        Reason = reason,
        ReasonDetail = detail
    };
}
