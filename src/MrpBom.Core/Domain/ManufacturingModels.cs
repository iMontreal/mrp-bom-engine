namespace MrpBom.Core.Domain;

public enum ItemType
{
    FinishedGood = 0,
    SubAssembly = 1,
    RawMaterial = 2
}

public sealed record ItemMaster(
    string Sku,
    string Name,
    ItemType Type,
    string Unit,
    decimal SafetyStock = 0m,
    decimal MinimumOrderQty = 0m,
    decimal OrderMultiple = 1m,
    int LeadTimeDays = 0);

/// <summary>
/// Ürün ağacı bileşen bağı. Fire oranı yüzdesel ek sarfiyat olarak uygulanır:
/// EtkinBileşenMiktarı = QuantityPerParent * (1 + ScrapRatePercent / 100).
/// </summary>
public sealed record BomEdge(
    string ParentSku,
    string ChildSku,
    decimal QuantityPerParent,
    decimal ScrapRatePercent = 0m)
{
    public decimal EffectiveQuantityPerParent =>
        QuantityPerParent * (1m + ScrapRatePercent / 100m);
}

public sealed record StockLot(
    string LotNumber,
    string Sku,
    string WarehouseCode,
    decimal AvailableQuantity,
    DateOnly ReceivedDate,
    DateOnly? ExpiryDate = null);

public sealed record ScheduledReceipt(
    string ReferenceNo,
    string Sku,
    decimal Quantity,
    DateOnly ExpectedDate);

public sealed record MasterDemand(
    string OrderNo,
    string Sku,
    decimal Quantity,
    DateOnly DueDate);

public sealed class CircularBomException : InvalidOperationException
{
    public IReadOnlyList<string> CyclePath { get; }

    public CircularBomException(IReadOnlyList<string> cyclePath)
        : base($"Ürün ağacında döngüsel bağımlılık tespit edildi: {string.Join(" -> ", cyclePath)}")
    {
        CyclePath = cyclePath;
    }
}
