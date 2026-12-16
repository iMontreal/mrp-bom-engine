using MrpBom.Core.Domain;

namespace MrpBom.Core.Planning;

public enum PlannedOrderType
{
    ProductionOrder = 0,
    PurchaseRequisition = 1
}

public sealed record PlannedOrder(
    string Sku,
    PlannedOrderType OrderType,
    decimal PlannedQuantity,
    decimal NetRequiredQuantity,
    DateOnly ReleaseDate,
    DateOnly DueDate,
    bool IsPastDue,
    IReadOnlyList<string> DemandSources);

public sealed record MrpPlanResult(
    DateOnly PlanningDate,
    IReadOnlyList<PlannedOrder> PlannedOrders,
    IReadOnlyDictionary<string, decimal> ProjectedEndingOnHand);

public static class MrpScheduler
{
    public static MrpPlanResult Plan(
        DateOnly planningDate,
        IReadOnlyDictionary<string, ItemMaster> items,
        IReadOnlyList<BomEdge> edges,
        IReadOnlyList<StockLot> stockLots,
        IReadOnlyList<ScheduledReceipt> scheduledReceipts,
        IReadOnlyList<MasterDemand> masterDemands)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(stockLots);
        ArgumentNullException.ThrowIfNull(scheduledReceipts);
        ArgumentNullException.ThrowIfNull(masterDemands);

        IReadOnlyList<string> topo = BomExploder.ValidateAndSortTopological(items, edges);
        ILookup<string, BomEdge> childrenByParent = edges.ToLookup(e => e.ParentSku, StringComparer.OrdinalIgnoreCase);

        var initialUsableStock = stockLots
            .Where(l => l.AvailableQuantity > 0m && (l.ExpiryDate is null || l.ExpiryDate.Value >= planningDate))
            .GroupBy(l => l.Sku, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.AvailableQuantity), StringComparer.OrdinalIgnoreCase);

        var receiptsBySku = scheduledReceipts
            .Where(r => r.Quantity > 0m)
            .GroupBy(r => r.Sku, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(r => r.ExpectedDate).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var pendingDemands = new Dictionary<string, List<(DateOnly DueDate, decimal Quantity, string Source)>>(StringComparer.OrdinalIgnoreCase);
        foreach (MasterDemand d in masterDemands)
        {
            if (d.Quantity <= 0m)
            {
                throw new ArgumentException($"Talep miktarı pozitif olmalıdır: {d.OrderNo}");
            }
            if (!items.ContainsKey(d.Sku))
            {
                throw new KeyNotFoundException($"Talep kalemi stok kartında bulunamadı: {d.Sku}");
            }

            if (!pendingDemands.TryGetValue(d.Sku, out var list))
            {
                list = [];
                pendingDemands[d.Sku] = list;
            }
            list.Add((d.DueDate, d.Quantity, d.OrderNo));
        }

        var plannedOrders = new List<PlannedOrder>();
        var endingOnHand = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        foreach (string sku in topo)
        {
            ItemMaster item = items[sku];
            decimal runningAvailable = initialUsableStock.GetValueOrDefault(sku, 0m);
            List<ScheduledReceipt> skuReceipts = receiptsBySku.GetValueOrDefault(sku) ?? [];
            int receiptIdx = 0;

            List<(DateOnly DueDate, decimal Quantity, string Source)> rawDemands =
                pendingDemands.GetValueOrDefault(sku) ?? [];

            var bucketedDemands = rawDemands
                .GroupBy(d => d.DueDate)
                .OrderBy(g => g.Key)
                .Select(g => (
                    DueDate: g.Key,
                    GrossQty: g.Sum(x => x.Quantity),
                    Sources: g.Select(x => x.Source).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
                .ToList();

            if (bucketedDemands.Count == 0 && item.SafetyStock > 0m)
            {
                decimal totalPotential = runningAvailable + skuReceipts.Sum(r => r.Quantity);
                if (totalPotential < item.SafetyStock)
                {
                    decimal net = item.SafetyStock - totalPotential;
                    decimal plannedQty = ApplyLotSizing(net, item.MinimumOrderQty, item.OrderMultiple);
                    DateOnly release = planningDate.AddDays(-item.LeadTimeDays);
                    plannedOrders.Add(new PlannedOrder(
                        sku,
                        item.Type == ItemType.RawMaterial ? PlannedOrderType.PurchaseRequisition : PlannedOrderType.ProductionOrder,
                        plannedQty,
                        net,
                        release,
                        planningDate,
                        release < planningDate,
                        ["EMNIYET_STOKU"]));
                    totalPotential += plannedQty;
                    PropagateToChildren(sku, plannedQty, release, childrenByParent, pendingDemands);
                }

                endingOnHand[sku] = totalPotential;
                continue;
            }

            foreach (var bucket in bucketedDemands)
            {
                while (receiptIdx < skuReceipts.Count && skuReceipts[receiptIdx].ExpectedDate <= bucket.DueDate)
                {
                    runningAvailable += skuReceipts[receiptIdx].Quantity;
                    receiptIdx++;
                }

                decimal usableAboveSafety = runningAvailable - item.SafetyStock;
                if (usableAboveSafety >= bucket.GrossQty)
                {
                    runningAvailable -= bucket.GrossQty;
                    continue;
                }

                decimal netReq = bucket.GrossQty - usableAboveSafety;
                decimal plannedQty = ApplyLotSizing(netReq, item.MinimumOrderQty, item.OrderMultiple);
                runningAvailable = runningAvailable + plannedQty - bucket.GrossQty;

                DateOnly releaseDate = bucket.DueDate.AddDays(-item.LeadTimeDays);
                PlannedOrderType orderType = item.Type == ItemType.RawMaterial
                    ? PlannedOrderType.PurchaseRequisition
                    : PlannedOrderType.ProductionOrder;

                plannedOrders.Add(new PlannedOrder(
                    sku,
                    orderType,
                    plannedQty,
                    netReq,
                    releaseDate,
                    bucket.DueDate,
                    releaseDate < planningDate,
                    bucket.Sources));

                PropagateToChildren(sku, plannedQty, releaseDate, childrenByParent, pendingDemands);
            }

            while (receiptIdx < skuReceipts.Count)
            {
                runningAvailable += skuReceipts[receiptIdx].Quantity;
                receiptIdx++;
            }

            endingOnHand[sku] = runningAvailable;
        }

        return new MrpPlanResult(
            planningDate,
            plannedOrders.OrderBy(p => p.ReleaseDate).ThenBy(p => p.Sku, StringComparer.OrdinalIgnoreCase).ToList(),
            endingOnHand);
    }

    private static void PropagateToChildren(
        string parentSku,
        decimal plannedParentQty,
        DateOnly childDueDate,
        ILookup<string, BomEdge> childrenByParent,
        Dictionary<string, List<(DateOnly DueDate, decimal Quantity, string Source)>> pendingDemands)
    {
        foreach (BomEdge edge in childrenByParent[parentSku])
        {
            decimal childGross = plannedParentQty * edge.EffectiveQuantityPerParent;
            if (childGross <= 0m)
            {
                continue;
            }

            if (!pendingDemands.TryGetValue(edge.ChildSku, out var list))
            {
                list = [];
                pendingDemands[edge.ChildSku] = list;
            }
            list.Add((childDueDate, childGross, $"BOM:{parentSku}"));
        }
    }

    public static decimal ApplyLotSizing(decimal netRequired, decimal minOrderQty, decimal orderMultiple)
    {
        if (netRequired <= 0m)
        {
            return 0m;
        }

        decimal qty = Math.Max(netRequired, minOrderQty);
        if (orderMultiple > 0m)
        {
            decimal multiples = Math.Ceiling(qty / orderMultiple);
            qty = multiples * orderMultiple;
        }
        return qty;
    }
}
