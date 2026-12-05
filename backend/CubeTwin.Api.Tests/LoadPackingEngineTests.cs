using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using Xunit;

namespace CubeTwin.Api.Tests;

public class LoadPackingEngineTests
{
    private readonly ExtremePointPackingService _engine = new();

    private static PackingTruckInput MakeTruck(
        decimal lengthMm = 2000m,
        decimal widthMm = 1000m,
        decimal heightMm = 1000m,
        decimal maxWeightKg = 500m) => new()
    {
        TruckId = Guid.NewGuid(),
        TruckCode = "TRK-PACK-1",
        LengthMm = lengthMm,
        WidthMm = widthMm,
        HeightMm = heightMm,
        MaxWeightCapacityKg = maxWeightKg
    };

    private static PackingParcelInput MakeParcel(
        string tracking,
        decimal l,
        decimal w,
        decimal h,
        decimal weightKg = 10m,
        int seq = 1,
        bool fragile = false) => new()
    {
        ParcelId = Guid.NewGuid(),
        TrackingNumber = tracking,
        LengthMm = l,
        WidthMm = w,
        HeightMm = h,
        WeightKg = weightKg,
        DeliverySequence = seq,
        Fragile = fragile
    };

    [Fact]
    public void SingleParcel_FitsAtOriginWithZeroRotation()
    {
        var truck = MakeTruck(2000, 1000, 1000, 100);
        var parcel = MakeParcel("P-1", 500, 400, 300, 25);

        var result = _engine.Pack(truck, [parcel]);

        var placed = Assert.Single(result.PlacedParcels);
        Assert.Empty(result.UnplacedParcels);
        Assert.Equal(0m, placed.PositionXMm);
        Assert.Equal(0m, placed.PositionYMm);
        Assert.Equal(0m, placed.PositionZMm);
        Assert.Equal(0, placed.RotationYawDeg);
        Assert.Equal(1, placed.LoadingSequence);
    }

    [Fact]
    public void MultipleParcels_FitWithoutOverlap()
    {
        var truck = MakeTruck(1000, 1000, 1000, 500);
        var parcels = new[]
        {
            MakeParcel("P-1", 500, 500, 500, 20, seq: 1),
            MakeParcel("P-2", 500, 500, 500, 20, seq: 1),
            MakeParcel("P-3", 500, 500, 500, 20, seq: 1),
            MakeParcel("P-4", 500, 500, 500, 20, seq: 1)
        };

        var result = _engine.Pack(truck, parcels);

        Assert.Equal(4, result.PlacedParcels.Count);
        Assert.Empty(result.UnplacedParcels);

        for (var i = 0; i < result.PlacedParcels.Count; i++)
        {
            for (var j = i + 1; j < result.PlacedParcels.Count; j++)
            {
                var a = result.PlacedParcels[i];
                var b = result.PlacedParcels[j];
                var separated =
                    a.PositionXMm + a.OrientedLengthMm <= b.PositionXMm ||
                    b.PositionXMm + b.OrientedLengthMm <= a.PositionXMm ||
                    a.PositionYMm + a.OrientedHeightMm <= b.PositionYMm ||
                    b.PositionYMm + b.OrientedHeightMm <= a.PositionYMm ||
                    a.PositionZMm + a.OrientedWidthMm <= b.PositionZMm ||
                    b.PositionZMm + b.OrientedWidthMm <= a.PositionZMm;
                Assert.True(separated, $"Parcels {a.TrackingNumber} and {b.TrackingNumber} overlap.");
            }
        }
    }

    [Fact]
    public void YawRotation90Deg_AllowsOtherwiseUnfitParcel()
    {
        // Truck is 800 (X) x 1200 (Z) x 500 (Y).
        // Parcel is 1100 (L) x 500 (W) x 400 (H): does NOT fit at 0 deg, MUST rotate 90 deg.
        var truck = MakeTruck(800, 1200, 500, 200);
        var parcel = MakeParcel("P-ROT", 1100, 500, 400, 15);

        var result = _engine.Pack(truck, [parcel]);

        var placed = Assert.Single(result.PlacedParcels);
        Assert.Equal(90, placed.RotationYawDeg);
        Assert.Equal(500m, placed.OrientedLengthMm);
        Assert.Equal(1100m, placed.OrientedWidthMm);
        Assert.Equal(400m, placed.OrientedHeightMm);
    }

    [Fact]
    public void ParcelExceedingTruckDimensions_RemainsUnplaced()
    {
        var truck = MakeTruck(1000, 1000, 1000, 500);
        var tooTall = MakeParcel("P-TALL", 400, 400, 1200, 10);
        var tooLong = MakeParcel("P-LONG", 1500, 1100, 300, 10);

        var result = _engine.Pack(truck, [tooTall, tooLong]);

        Assert.Empty(result.PlacedParcels);
        Assert.Equal(2, result.UnplacedParcels.Count);
        Assert.All(result.UnplacedParcels, u => Assert.Equal(UnplacedReason.ExceedsBayDimensions, u.Reason));
    }

    [Fact]
    public void MaximumPayload_IsEnforced()
    {
        var truck = MakeTruck(2000, 1000, 1000, 50);
        var heavy1 = MakeParcel("P-H1", 400, 400, 400, 35, seq: 2);
        var heavy2 = MakeParcel("P-H2", 400, 400, 400, 25, seq: 1);

        var result = _engine.Pack(truck, [heavy1, heavy2]);

        var placed = Assert.Single(result.PlacedParcels);
        Assert.Equal("P-H1", placed.TrackingNumber);

        var unplaced = Assert.Single(result.UnplacedParcels);
        Assert.Equal("P-H2", unplaced.TrackingNumber);
        Assert.Equal(UnplacedReason.ExceedsWeightCapacity, unplaced.Reason);
        Assert.Equal(35m, result.TotalLoadedWeightKg);
        Assert.Equal(15m, result.RemainingWeightCapacityKg);
    }

    [Fact]
    public void FragileParcels_AreNotUsedAsSupport()
    {
        // Truck footprint is 500x500, height 1000 -> only 1 column possible, stacking required for 2nd parcel.
        var truck = MakeTruck(500, 500, 1000, 200);
        var fragileBase = MakeParcel("P-FRAG", 500, 500, 400, 20, seq: 2, fragile: true);
        var topBox = MakeParcel("P-TOP", 500, 500, 400, 15, seq: 1, fragile: false);

        var result = _engine.Pack(truck, [fragileBase, topBox]);

        // P-TOP (non-fragile, seq 1) vs P-FRAG (fragile, seq 2):
        // seq 2 loads first onto floor; seq 1 cannot stack on fragile P-FRAG and has no floor space.
        var placed = Assert.Single(result.PlacedParcels);
        Assert.Equal("P-FRAG", placed.TrackingNumber);

        var unplaced = Assert.Single(result.UnplacedParcels);
        Assert.Equal("P-TOP", unplaced.TrackingNumber);
    }

    [Fact]
    public void Minimum70PercentSupport_IsEnforced()
    {
        // Truck is 1000 (X) x 500 (Z) x 1000 (Y).
        // Base box is 500 x 500 x 500 at (0,0,0).
        // Top box is 1000 x 500 x 400: at (0, 500, 0) it only has 50% support (< 70%) and cannot fit on floor (1000x500 at X=500 exceeds X=1000).
        var truck = MakeTruck(1000, 500, 1000, 200);
        var baseBox = MakeParcel("P-BASE", 500, 500, 500, 30, seq: 2);
        var overhangBox = MakeParcel("P-OVERHANG", 1000, 500, 400, 20, seq: 1);

        var result = _engine.Pack(truck, [baseBox, overhangBox]);

        var placed = Assert.Single(result.PlacedParcels);
        Assert.Equal("P-BASE", placed.TrackingNumber);

        var unplaced = Assert.Single(result.UnplacedParcels);
        Assert.Equal("P-OVERHANG", unplaced.TrackingNumber);
        Assert.Equal(UnplacedReason.UnsupportedPlacement, unplaced.Reason);
    }

    [Fact]
    public void DeliverySequence_LaterStopsPackedDeeperTowardCab()
    {
        var truck = MakeTruck(2000, 500, 500, 500);
        var stop1 = MakeParcel("STOP-1", 500, 500, 500, 10, seq: 1);
        var stop2 = MakeParcel("STOP-2", 500, 500, 500, 10, seq: 2);
        var stop3 = MakeParcel("STOP-3", 500, 500, 500, 10, seq: 3);

        var result = _engine.Pack(truck, [stop1, stop2, stop3]);

        Assert.Equal(3, result.PlacedParcels.Count);
        var p3 = result.PlacedParcels.Single(p => p.TrackingNumber == "STOP-3");
        var p2 = result.PlacedParcels.Single(p => p.TrackingNumber == "STOP-2");
        var p1 = result.PlacedParcels.Single(p => p.TrackingNumber == "STOP-1");

        Assert.True(p3.PositionXMm < p2.PositionXMm);
        Assert.True(p2.PositionXMm < p1.PositionXMm);
        Assert.Equal(1, p3.LoadingSequence);
        Assert.Equal(2, p2.LoadingSequence);
        Assert.Equal(3, p1.LoadingSequence);
    }

    [Fact]
    public void Coordinates_RemainWithinTruckBoundaries()
    {
        var truck = MakeTruck(1500, 800, 900, 500);
        var parcels = Enumerable.Range(1, 10)
            .Select(i => MakeParcel($"P-{i}", 400, 350, 300, 15, seq: i % 3 + 1))
            .ToArray();

        var result = _engine.Pack(truck, parcels);

        Assert.NotEmpty(result.PlacedParcels);
        foreach (var p in result.PlacedParcels)
        {
            Assert.True(p.PositionXMm >= 0m && p.PositionXMm + p.OrientedLengthMm <= truck.LengthMm);
            Assert.True(p.PositionYMm >= 0m && p.PositionYMm + p.OrientedHeightMm <= truck.HeightMm);
            Assert.True(p.PositionZMm >= 0m && p.PositionZMm + p.OrientedWidthMm <= truck.WidthMm);
        }
    }

    [Fact]
    public void VolumeAndWeightUtilization_AreCalculatedAccurately()
    {
        // Truck: 1000 x 1000 x 1000 mm = 1.0 m3, max 100 kg
        // Parcel: 500 x 500 x 1000 mm = 0.25 m3 (25%), 40 kg (40%)
        var truck = MakeTruck(1000, 1000, 1000, 100);
        var parcel = MakeParcel("P-UTIL", 500, 500, 1000, 40);

        var result = _engine.Pack(truck, [parcel]);

        Assert.Equal(1.0m, result.TruckVolumeM3);
        Assert.Equal(0.25m, result.UsedVolumeM3);
        Assert.Equal(0.75m, result.RemainingVolumeM3);
        Assert.Equal(25.00m, result.VolumeUtilizationPct);
        Assert.Equal(40m, result.TotalLoadedWeightKg);
        Assert.Equal(60m, result.RemainingWeightCapacityKg);
        Assert.Equal(40.00m, result.WeightUtilizationPct);
    }

    [Fact]
    public void Packing_IsDeterministicAcrossRepeatedRuns()
    {
        var truck = MakeTruck(2000, 1200, 1000, 500);
        var parcels = new[]
        {
            MakeParcel("A", 600, 400, 300, 20, seq: 2),
            MakeParcel("B", 500, 400, 300, 15, seq: 1),
            MakeParcel("C", 400, 300, 300, 12, seq: 2, fragile: true),
            MakeParcel("D", 700, 500, 400, 25, seq: 3)
        };

        var r1 = _engine.Pack(truck, parcels);
        var r2 = _engine.Pack(truck, parcels.Reverse());

        Assert.Equal(r1.PlacedParcels.Count, r2.PlacedParcels.Count);
        for (var i = 0; i < r1.PlacedParcels.Count; i++)
        {
            Assert.Equal(r1.PlacedParcels[i].ParcelId, r2.PlacedParcels[i].ParcelId);
            Assert.Equal(r1.PlacedParcels[i].PositionXMm, r2.PlacedParcels[i].PositionXMm);
            Assert.Equal(r1.PlacedParcels[i].PositionYMm, r2.PlacedParcels[i].PositionYMm);
            Assert.Equal(r1.PlacedParcels[i].PositionZMm, r2.PlacedParcels[i].PositionZMm);
            Assert.Equal(r1.PlacedParcels[i].RotationYawDeg, r2.PlacedParcels[i].RotationYawDeg);
            Assert.Equal(r1.PlacedParcels[i].LoadingSequence, r2.PlacedParcels[i].LoadingSequence);
        }
    }
}
