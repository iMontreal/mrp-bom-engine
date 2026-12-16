using MrpBom.Core.Domain;
using MrpBom.Core.Traceability;

namespace MrpBom.Tests;

public class LotAndTraceabilityTests
{
    [Fact]
    public void FefoAllocator_SkipsExpiredLots_AndSplitsAcrossAvailableLots()
    {
        var today = new DateOnly(2026, 12, 16);
        var lots = new List<StockLot>
        {
            new("LOT-EXP", "SEAL-VT", "HAM", 100m, new DateOnly(2026, 9, 1), new DateOnly(2026, 12, 10)),
            new("LOT-B", "SEAL-VT", "HAM", 30m, new DateOnly(2026, 11, 1), new DateOnly(2027, 3, 1)),
            new("LOT-A", "SEAL-VT", "HAM", 12m, new DateOnly(2026, 11, 15), new DateOnly(2027, 1, 5))
        };

        IReadOnlyList<LotAllocationLine> allocated = LotAllocator.Allocate("SEAL-VT", 20m, lots, AllocationStrategy.Fefo, today);

        Assert.Equal(2, allocated.Count);
        Assert.Equal("LOT-A", allocated[0].LotNumber);
        Assert.Equal(12m, allocated[0].AllocatedQuantity);
        Assert.Equal("LOT-B", allocated[1].LotNumber);
        Assert.Equal(8m, allocated[1].AllocatedQuantity);
    }

    [Fact]
    public void FefoAllocator_ThrowsWhenUsableStockIsInsufficient()
    {
        var today = new DateOnly(2026, 12, 16);
        var lots = new List<StockLot>
        {
            new("LOT-EXP", "SEAL-VT", "HAM", 50m, new DateOnly(2026, 9, 1), new DateOnly(2026, 12, 1)),
            new("LOT-OK", "SEAL-VT", "HAM", 5m, new DateOnly(2026, 12, 1), new DateOnly(2027, 5, 1))
        };

        InsufficientLotStockException ex = Assert.Throws<InsufficientLotStockException>(
            () => LotAllocator.Allocate("SEAL-VT", 10m, lots, AllocationStrategy.Fefo, today));

        Assert.Equal(5m, ex.Available);
        Assert.Equal(10m, ex.Requested);
    }

    [Fact]
    public void TraceabilityGraph_TracesMultiLevelRecallForwardAndBackward()
    {
        var graph = new LotTraceabilityGraph();

        // Hammadde Lotu RAW-L1 -> İki farklı alt montaja gidiyor; bunlardan biri ana ürüne, oradan 2 müşteriye sevk ediliyor
        graph.AddConsumption(new("RAW-L1", "STL-304", "SUB-L10", "IMP-100", "WO-100", 20m));
        graph.AddConsumption(new("SUB-L10", "IMP-100", "FG-L500", "PUMP-X1", "WO-200", 8m));
        graph.AddConsumption(new("SEAL-OK", "SEAL-VT", "FG-L500", "PUMP-X1", "WO-200", 16m));
        graph.AddConsumption(new("RAW-OTHER", "STL-304", "FG-SAFE", "PUMP-X1", "WO-201", 10m));

        graph.AddShipment(new("FG-L500", "SIP-900", "Trakya Tekstil A.Ş.", 5m));
        graph.AddShipment(new("FG-SAFE", "SIP-901", "Ege Gıda Ltd.", 4m));

        RecallReport forward = graph.TraceForwardRecall("RAW-L1");
        Assert.Equal(["WO-100", "WO-200"], forward.AffectedWorkOrders);
        Assert.Equal(["FG-L500", "SUB-L10"], forward.AffectedLotNumbers);
        CustomerShipmentEdge shipment = Assert.Single(forward.AffectedShipments);
        Assert.Equal("SIP-900", shipment.SalesOrderNo);

        GenealogyReport backward = graph.TraceBackwardGenealogy("FG-L500");
        Assert.Equal(["WO-100", "WO-200"], backward.SourceWorkOrders);
        Assert.Equal(["RAW-L1", "SEAL-OK", "SUB-L10"], backward.SourceLotNumbers);
    }
}
