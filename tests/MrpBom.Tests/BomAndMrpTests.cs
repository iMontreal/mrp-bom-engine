using MrpBom.Core.Domain;
using MrpBom.Core.Planning;

namespace MrpBom.Tests;

public class BomAndMrpTests
{
    private static Dictionary<string, ItemMaster> BuildSampleItems() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["PUMP-X1"] = new("PUMP-X1", "Pompa", ItemType.FinishedGood, "ADET", SafetyStock: 2m, MinimumOrderQty: 1m, OrderMultiple: 1m, LeadTimeDays: 3),
        ["IMP-100"] = new("IMP-100", "Çark", ItemType.SubAssembly, "ADET", SafetyStock: 5m, MinimumOrderQty: 5m, OrderMultiple: 5m, LeadTimeDays: 4),
        ["STL-304"] = new("STL-304", "Paslanmaz Mil", ItemType.RawMaterial, "KG", SafetyStock: 10m, MinimumOrderQty: 25m, OrderMultiple: 25m, LeadTimeDays: 7),
        ["SEAL-VT"] = new("SEAL-VT", "Mekanik Keçe", ItemType.RawMaterial, "ADET", SafetyStock: 10m, MinimumOrderQty: 20m, OrderMultiple: 10m, LeadTimeDays: 5)
    };

    private static List<BomEdge> BuildDiamondBom() =>
    [
        new("PUMP-X1", "IMP-100", 1m, ScrapRatePercent: 0m),
        new("PUMP-X1", "SEAL-VT", 2m, ScrapRatePercent: 5m),
        new("IMP-100", "STL-304", 2.5m, ScrapRatePercent: 10m),
        new("IMP-100", "SEAL-VT", 1m, ScrapRatePercent: 0m)
    ];

    [Fact]
    public void BomExploder_DetectsCycle_AndReturnsExactCyclePath()
    {
        var items = BuildSampleItems();
        var cyclicBom = new List<BomEdge>
        {
            new("PUMP-X1", "IMP-100", 1m),
            new("IMP-100", "STL-304", 2m),
            new("STL-304", "PUMP-X1", 1m)
        };

        CircularBomException ex = Assert.Throws<CircularBomException>(
            () => BomExploder.ValidateAndSortTopological(items, cyclicBom));

        Assert.Equal("IMP-100", ex.CyclePath[0]);
        Assert.Equal("IMP-100", ex.CyclePath[^1]);
        Assert.Contains("STL-304", ex.CyclePath);
        Assert.Contains("PUMP-X1", ex.CyclePath);
    }

    [Fact]
    public void BomExploder_AggregatesDiamondRequirements_WithScrapFactor()
    {
        var items = BuildSampleItems();
        var bom = BuildDiamondBom();

        BomExplosionResult explosion = BomExploder.Explode("PUMP-X1", 10m, items, bom);

        // SEAL-VT: 10 * (2 * 1.05) = 21 doğrudan + 10 * 1 = 10 alt montajdan = 31
        Assert.Equal(31.0m, explosion.TotalRequiredBySku["SEAL-VT"]);
        // STL-304: 10 * (2.5 * 1.10) = 27.5 KG
        Assert.Equal(27.5m, explosion.TotalRequiredBySku["STL-304"]);
    }

    [Fact]
    public void MrpScheduler_RespectsSafetyStock_ScheduledReceiptDate_AndLeadTime()
    {
        var items = BuildSampleItems();
        var bom = BuildDiamondBom();
        var today = new DateOnly(2026, 12, 16);

        var lots = new List<StockLot>
        {
            new("L1", "PUMP-X1", "MAMUL", 4m, new DateOnly(2026, 12, 1)),
            new("L2", "IMP-100", "YARI", 6m, new DateOnly(2026, 12, 1)),
            new("L3", "STL-304", "HAM", 18m, new DateOnly(2026, 12, 1)),
            new("L4", "SEAL-VT", "HAM", 60m, new DateOnly(2026, 12, 1))
        };

        // 22 Aralık'ta gelecek 25 KG mil, 23 Aralık'taki 27.5 KG çark üretim talebini karşılar (18 + 25 - 10 = 33 >= 27.5)
        var onTimeReceipts = new List<ScheduledReceipt>
        {
            new("PO-88", "STL-304", 25m, new DateOnly(2026, 12, 22))
        };

        var demands = new List<MasterDemand>
        {
            new("SIP-1", "PUMP-X1", 12m, new DateOnly(2026, 12, 30))
        };

        MrpPlanResult planOnTime = MrpScheduler.Plan(today, items, bom, lots, onTimeReceipts, demands);

        PlannedOrder pumpOrder = Assert.Single(planOnTime.PlannedOrders, o => o.Sku == "PUMP-X1");
        Assert.Equal(10m, pumpOrder.PlannedQuantity);
        Assert.Equal(new DateOnly(2026, 12, 27), pumpOrder.ReleaseDate);

        PlannedOrder impOrder = Assert.Single(planOnTime.PlannedOrders, o => o.Sku == "IMP-100");
        Assert.Equal(10m, impOrder.PlannedQuantity);
        Assert.Equal(new DateOnly(2026, 12, 23), impOrder.ReleaseDate);

        Assert.DoesNotContain(planOnTime.PlannedOrders, o => o.Sku == "STL-304");

        // Tedarik 24 Aralık'a kayarsa 23 Aralık ihtiyacı açıkta kalır ve satınalma emri üretir
        var lateReceipts = new List<ScheduledReceipt>
        {
            new("PO-88", "STL-304", 25m, new DateOnly(2026, 12, 24))
        };

        MrpPlanResult planLate = MrpScheduler.Plan(today, items, bom, lots, lateReceipts, demands);
        PlannedOrder steelOrder = Assert.Single(planLate.PlannedOrders, o => o.Sku == "STL-304");
        Assert.Equal(PlannedOrderType.PurchaseRequisition, steelOrder.OrderType);
        Assert.Equal(25m, steelOrder.PlannedQuantity); // MOQ=25
        Assert.Equal(new DateOnly(2026, 12, 16), steelOrder.ReleaseDate);
    }
}
