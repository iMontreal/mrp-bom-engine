using System.Diagnostics;
using System.Text.Json.Serialization;
using MrpBom.Core.Domain;
using MrpBom.Core.Planning;
using MrpBom.Core.Traceability;

var app = MrpStudioHost.BuildApp(args);
bool noBrowser = args.Any(a => string.Equals(a, "--no-browser", StringComparison.OrdinalIgnoreCase));

if (!noBrowser)
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        string url = app.Urls.FirstOrDefault() ?? MrpStudioHost.DefaultUrl;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Headless ortamda sessiz geç.
        }
    });
}

app.Run();

public static class MrpStudioHost
{
    public const string DefaultUrl = "http://127.0.0.1:5143";

    public static WebApplication BuildApp(string[] args, string? listenUrl = null)
    {
        var options = new WebApplicationOptions
        {
            Args = args.Where(a => !string.Equals(a, "--no-browser", StringComparison.OrdinalIgnoreCase)).ToArray(),
            ContentRootPath = AppContext.BaseDirectory
        };

        var builder = WebApplication.CreateBuilder(options);
        builder.WebHost.UseUrls(listenUrl ?? DefaultUrl);
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = null;
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        var app = builder.Build();
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

        app.MapGet("/api/defaults", () =>
        {
            var data = BuildSampleScenario();
            return Results.Ok(new
            {
                PlanningDate = "2026-12-16",
                DemandQty = 12m,
                DemandDueDate = "2026-12-30",
                PoExpectedDate = "2026-12-22",
                IncludeCycle = false,
                Items = data.Items.Values.ToList(),
                Edges = data.Edges,
                Lots = data.Lots
            });
        });

        app.MapPost("/api/plan", (PlanRequest req) =>
        {
            try
            {
                var data = BuildSampleScenario();
                DateOnly today = DateOnly.Parse(req.PlanningDate);
                DateOnly dueDate = DateOnly.Parse(req.DemandDueDate);
                DateOnly poDate = DateOnly.Parse(req.PoExpectedDate);

                List<BomEdge> edges = req.Edges is { Count: > 0 }
                    ? req.Edges.Select(e => new BomEdge(e.ParentSku, e.ChildSku, e.QuantityPerParent, e.ScrapRatePercent)).ToList()
                    : [.. data.Edges];

                if (req.IncludeCycle)
                {
                    edges.Add(new BomEdge("STL-304", "PUMP-X1", 1m, 0m));
                }

                BomExplosionResult bomExplosion = BomExploder.Explode("PUMP-X1", req.DemandQty, data.Items, edges);
                List<ScheduledReceipt> receipts = [new ScheduledReceipt("PO-2026-088", "STL-304", 25m, poDate)];
                List<MasterDemand> demands = [new MasterDemand("SIP-1042", "PUMP-X1", req.DemandQty, dueDate)];

                MrpPlanResult plan = MrpScheduler.Plan(today, data.Items, edges, data.Lots, receipts, demands);

                return Results.Ok(new
                {
                    CycleError = (string?)null,
                    CyclePath = Array.Empty<string>(),
                    Explosion = bomExplosion,
                    Plan = plan
                });
            }
            catch (CircularBomException cex)
            {
                return Results.Ok(new
                {
                    CycleError = cex.Message,
                    CyclePath = cex.CyclePath,
                    Explosion = (object?)null,
                    Plan = (object?)null
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/fefo", (FefoRequest req) =>
        {
            try
            {
                var data = BuildSampleScenario();
                DateOnly asOf = DateOnly.Parse(req.AsOfDate);
                IReadOnlyList<LotAllocationLine> allocated = LotAllocator.Allocate(
                    req.Sku,
                    req.Quantity,
                    data.Lots,
                    req.Strategy,
                    asOf);

                return Results.Ok(new { Error = (string?)null, Lines = allocated });
            }
            catch (InsufficientLotStockException lex)
            {
                return Results.Ok(new { Error = lex.Message, Lines = Array.Empty<LotAllocationLine>() });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/recall/{mode}/{lotNo}", (string mode, string lotNo) =>
        {
            LotTraceabilityGraph graph = BuildSampleTraceGraph();
            if (string.Equals(mode, "backward", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Ok(graph.TraceBackwardGenealogy(lotNo));
            }
            return Results.Ok(graph.TraceForwardRecall(lotNo));
        });

        return app;
    }

    private static (Dictionary<string, ItemMaster> Items, List<BomEdge> Edges, List<StockLot> Lots) BuildSampleScenario()
    {
        var items = new Dictionary<string, ItemMaster>(StringComparer.OrdinalIgnoreCase)
        {
            ["PUMP-X1"] = new("PUMP-X1", "Endüstriyel Su Pompası", ItemType.FinishedGood, "ADET", SafetyStock: 2m, MinimumOrderQty: 1m, OrderMultiple: 1m, LeadTimeDays: 3),
            ["IMP-100"] = new("IMP-100", "Paslanmaz Çark Alt Montaj", ItemType.SubAssembly, "ADET", SafetyStock: 5m, MinimumOrderQty: 5m, OrderMultiple: 5m, LeadTimeDays: 4),
            ["STL-304"] = new("STL-304", "AISI 304 Paslanmaz Mil", ItemType.RawMaterial, "KG", SafetyStock: 10m, MinimumOrderQty: 25m, OrderMultiple: 25m, LeadTimeDays: 7),
            ["SEAL-VT"] = new("SEAL-VT", "Viton Mekanik Keçe", ItemType.RawMaterial, "ADET", SafetyStock: 10m, MinimumOrderQty: 20m, OrderMultiple: 10m, LeadTimeDays: 5)
        };

        List<BomEdge> edges =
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
            new("LOT-SEAL-EXP", "SEAL-VT", "HAM", 40m, new DateOnly(2026, 8, 1), new DateOnly(2026, 12, 1)),
            new("LOT-SEAL-OLD", "SEAL-VT", "HAM", 15m, new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 25)),
            new("LOT-SEAL-NEW", "SEAL-VT", "HAM", 50m, new DateOnly(2026, 12, 1), new DateOnly(2027, 6, 1)),
            new("LOT-STL-01", "STL-304", "HAM", 18m, new DateOnly(2026, 11, 10))
        ];

        return (items, edges, lots);
    }

    private static LotTraceabilityGraph BuildSampleTraceGraph()
    {
        var graph = new LotTraceabilityGraph();
        graph.AddConsumption(new("RAW-L1", "STL-304", "SUB-L10", "IMP-100", "WO-100", 20m));
        graph.AddConsumption(new("SUB-L10", "IMP-100", "FG-L500", "PUMP-X1", "WO-200", 8m));
        graph.AddConsumption(new("SEAL-OK", "SEAL-VT", "FG-L500", "PUMP-X1", "WO-200", 16m));
        graph.AddConsumption(new("RAW-OTHER", "STL-304", "FG-SAFE", "PUMP-X1", "WO-201", 10m));

        graph.AddShipment(new("FG-L500", "SIP-900", "Trakya Tekstil A.Ş.", 5m));
        graph.AddShipment(new("FG-L500", "SIP-904", "Bursa Pompa Servis Ltd.", 3m));
        graph.AddShipment(new("FG-SAFE", "SIP-901", "Ege Gıda Ltd.", 4m));
        return graph;
    }

    public sealed record EdgeDto(string ParentSku, string ChildSku, decimal QuantityPerParent, decimal ScrapRatePercent);

    public sealed record PlanRequest(
        string PlanningDate,
        decimal DemandQty,
        string DemandDueDate,
        string PoExpectedDate,
        bool IncludeCycle,
        List<EdgeDto>? Edges);

    public sealed record FefoRequest(
        string Sku,
        decimal Quantity,
        AllocationStrategy Strategy,
        string AsOfDate);
}
