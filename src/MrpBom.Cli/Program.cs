using MrpBom.Core.Domain;
using MrpBom.Core.Planning;
using MrpBom.Core.Traceability;

var today = new DateOnly(2026, 12, 16);

var items = new Dictionary<string, ItemMaster>(StringComparer.OrdinalIgnoreCase)
{
    ["PUMP-X1"] = new("PUMP-X1", "Endüstriyel Su Pompası", ItemType.FinishedGood, "ADET", SafetyStock: 2m, MinimumOrderQty: 1m, OrderMultiple: 1m, LeadTimeDays: 3),
    ["IMP-100"] = new("IMP-100", "Paslanmaz Çark Alt Montaj", ItemType.SubAssembly, "ADET", SafetyStock: 5m, MinimumOrderQty: 5m, OrderMultiple: 5m, LeadTimeDays: 4),
    ["STL-304"] = new("STL-304", "AISI 304 Paslanmaz Mil", ItemType.RawMaterial, "KG", SafetyStock: 10m, MinimumOrderQty: 25m, OrderMultiple: 25m, LeadTimeDays: 7),
    ["SEAL-VT"] = new("SEAL-VT", "Viton Mekanik Keçe", ItemType.RawMaterial, "ADET", SafetyStock: 10m, MinimumOrderQty: 20m, OrderMultiple: 10m, LeadTimeDays: 5)
};

List<BomEdge> bom =
[
    new("PUMP-X1", "IMP-100", 1m, ScrapRatePercent: 0m),
    new("PUMP-X1", "SEAL-VT", 2m, ScrapRatePercent: 5m),
    new("IMP-100", "STL-304", 2.5m, ScrapRatePercent: 10m),
    new("IMP-100", "SEAL-VT", 1m, ScrapRatePercent: 0m)
];

List<StockLot> lots =
[
    new("LOT-PUMP-01", "PUMP-X1", "MAMUL", 4m, new DateOnly(2026, 11, 20)),
    new("LOT-IMP-01", "IMP-100", "YARI", 6m, new DateOnly(2026, 11, 25)),
    new("LOT-SEAL-OLD", "SEAL-VT", "HAM", 15m, new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 25)),
    new("LOT-SEAL-NEW", "SEAL-VT", "HAM", 50m, new DateOnly(2026, 12, 1), new DateOnly(2027, 6, 1)),
    new("LOT-STL-01", "STL-304", "HAM", 18m, new DateOnly(2026, 11, 10))
];

List<ScheduledReceipt> receipts =
[
    new("PO-2026-088", "STL-304", 25m, new DateOnly(2026, 12, 22))
];

List<MasterDemand> demands =
[
    new("SIP-1042", "PUMP-X1", 12m, new DateOnly(2026, 12, 30))
];

MrpPlanResult plan = MrpScheduler.Plan(today, items, bom, lots, receipts, demands);

Console.WriteLine($"MRP Plan Tarihi: {plan.PlanningDate:yyyy-MM-dd}");
Console.WriteLine("Planlanan Emirler:");
foreach (PlannedOrder order in plan.PlannedOrders)
{
    string flag = order.IsPastDue ? " [GECIKMELI]" : string.Empty;
    Console.WriteLine($"- {order.OrderType,-19} | {order.Sku,-8} | Miktar: {order.PlannedQuantity,6:0.##} (Net: {order.NetRequiredQuantity,6:0.##}) | Başlat: {order.ReleaseDate:yyyy-MM-dd} -> Termin: {order.DueDate:yyyy-MM-dd}{flag}");
}

IReadOnlyList<LotAllocationLine> fefo = LotAllocator.Allocate("SEAL-VT", 20m, lots, AllocationStrategy.Fefo, today);
Console.WriteLine("\nFEFO Keçe Tahsisi (20 ADET):");
foreach (LotAllocationLine a in fefo)
{
    Console.WriteLine($"- Lot: {a.LotNumber}, Miktar: {a.AllocatedQuantity:0.##}, SKT: {a.ExpiryDate:yyyy-MM-dd}");
}
