using MrpBom.Core.Domain;

namespace MrpBom.Core.Traceability;

public enum AllocationStrategy
{
    Fefo = 0,
    Fifo = 1
}

public sealed record LotAllocationLine(
    string LotNumber,
    string Sku,
    string WarehouseCode,
    decimal AllocatedQuantity,
    DateOnly ReceivedDate,
    DateOnly? ExpiryDate);

public sealed record LotConsumptionEdge(
    string InputLotNumber,
    string InputSku,
    string OutputLotNumber,
    string OutputSku,
    string WorkOrderNo,
    decimal Quantity);

public sealed record CustomerShipmentEdge(
    string FinishedLotNumber,
    string SalesOrderNo,
    string CustomerName,
    decimal Quantity);

public sealed record RecallReport(
    string OriginLotNumber,
    IReadOnlyList<string> AffectedWorkOrders,
    IReadOnlyList<string> AffectedLotNumbers,
    IReadOnlyList<CustomerShipmentEdge> AffectedShipments);

public sealed record GenealogyReport(
    string TargetLotNumber,
    IReadOnlyList<string> SourceWorkOrders,
    IReadOnlyList<string> SourceLotNumbers);

public sealed class InsufficientLotStockException : InvalidOperationException
{
    public string Sku { get; }
    public decimal Requested { get; }
    public decimal Available { get; }

    public InsufficientLotStockException(string sku, decimal requested, decimal available)
        : base($"'{sku}' için kullanılabilir lot stoğu yetersiz. İstenen: {requested}, Kullanılabilir: {available}")
    {
        Sku = sku;
        Requested = requested;
        Available = available;
    }
}

public static class LotAllocator
{
    public static IReadOnlyList<LotAllocationLine> Allocate(
        string sku,
        decimal quantityRequired,
        IEnumerable<StockLot> lots,
        AllocationStrategy strategy,
        DateOnly asOfDate)
    {
        if (quantityRequired <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityRequired), "Tahsis miktarı pozitif olmalıdır.");
        }

        IOrderedEnumerable<StockLot> candidates = strategy == AllocationStrategy.Fefo
            ? lots
                .Where(l => string.Equals(l.Sku, sku, StringComparison.OrdinalIgnoreCase)
                            && l.AvailableQuantity > 0m
                            && (l.ExpiryDate is null || l.ExpiryDate.Value >= asOfDate))
                .OrderBy(l => l.ExpiryDate ?? DateOnly.MaxValue)
                .ThenBy(l => l.ReceivedDate)
                .ThenBy(l => l.LotNumber, StringComparer.OrdinalIgnoreCase)
            : lots
                .Where(l => string.Equals(l.Sku, sku, StringComparison.OrdinalIgnoreCase)
                            && l.AvailableQuantity > 0m
                            && (l.ExpiryDate is null || l.ExpiryDate.Value >= asOfDate))
                .OrderBy(l => l.ReceivedDate)
                .ThenBy(l => l.ExpiryDate ?? DateOnly.MaxValue)
                .ThenBy(l => l.LotNumber, StringComparer.OrdinalIgnoreCase);

        var candidateList = candidates.ToList();
        decimal totalUsable = candidateList.Sum(l => l.AvailableQuantity);
        if (totalUsable < quantityRequired)
        {
            throw new InsufficientLotStockException(sku, quantityRequired, totalUsable);
        }

        var allocations = new List<LotAllocationLine>();
        decimal remaining = quantityRequired;

        foreach (StockLot lot in candidateList)
        {
            if (remaining <= 0m)
            {
                break;
            }

            decimal take = Math.Min(remaining, lot.AvailableQuantity);
            allocations.Add(new LotAllocationLine(
                lot.LotNumber,
                lot.Sku,
                lot.WarehouseCode,
                take,
                lot.ReceivedDate,
                lot.ExpiryDate));
            remaining -= take;
        }

        return allocations;
    }
}

public sealed class LotTraceabilityGraph
{
    private readonly List<LotConsumptionEdge> _consumptions = [];
    private readonly List<CustomerShipmentEdge> _shipments = [];

    public void AddConsumption(LotConsumptionEdge edge)
    {
        if (edge.Quantity <= 0m)
        {
            throw new ArgumentException("Tüketim miktarı pozitif olmalıdır.");
        }
        _consumptions.Add(edge);
    }

    public void AddShipment(CustomerShipmentEdge shipment)
    {
        if (shipment.Quantity <= 0m)
        {
            throw new ArgumentException("Sevk miktarı pozitif olmalıdır.");
        }
        _shipments.Add(shipment);
    }

    /// <summary>
    /// Hatalı bir hammadde/bileşen lotundan etkilenen tüm iş emirlerini, mamul lotlarını ve müşteri sevkiyatlarını bulur.
    /// </summary>
    public RecallReport TraceForwardRecall(string originLotNumber)
    {
        var visitedLots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { originLotNumber };
        var affectedWorkOrders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(originLotNumber);

        while (queue.Count > 0)
        {
            string currentLot = queue.Dequeue();
            foreach (LotConsumptionEdge edge in _consumptions.Where(c => string.Equals(c.InputLotNumber, currentLot, StringComparison.OrdinalIgnoreCase)))
            {
                affectedWorkOrders.Add(edge.WorkOrderNo);
                if (visitedLots.Add(edge.OutputLotNumber))
                {
                    queue.Enqueue(edge.OutputLotNumber);
                }
            }
        }

        var affectedShipments = _shipments
            .Where(s => visitedLots.Contains(s.FinishedLotNumber))
            .OrderBy(s => s.SalesOrderNo, StringComparer.OrdinalIgnoreCase)
            .ToList();

        visitedLots.Remove(originLotNumber);

        return new RecallReport(
            originLotNumber,
            affectedWorkOrders.OrderBy(w => w, StringComparer.OrdinalIgnoreCase).ToList(),
            visitedLots.OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList(),
            affectedShipments);
    }

    /// <summary>
    /// Bir mamul lotunun üretildiği iş emirlerini ve tüketilen alt hammadde lotlarını geriye doğru izler.
    /// </summary>
    public GenealogyReport TraceBackwardGenealogy(string finishedLotNumber)
    {
        var visitedLots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { finishedLotNumber };
        var sourceWorkOrders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(finishedLotNumber);

        while (queue.Count > 0)
        {
            string currentLot = queue.Dequeue();
            foreach (LotConsumptionEdge edge in _consumptions.Where(c => string.Equals(c.OutputLotNumber, currentLot, StringComparison.OrdinalIgnoreCase)))
            {
                sourceWorkOrders.Add(edge.WorkOrderNo);
                if (visitedLots.Add(edge.InputLotNumber))
                {
                    queue.Enqueue(edge.InputLotNumber);
                }
            }
        }

        visitedLots.Remove(finishedLotNumber);

        return new GenealogyReport(
            finishedLotNumber,
            sourceWorkOrders.OrderBy(w => w, StringComparer.OrdinalIgnoreCase).ToList(),
            visitedLots.OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList());
    }
}
