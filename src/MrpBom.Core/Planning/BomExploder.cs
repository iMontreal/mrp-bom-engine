using MrpBom.Core.Domain;

namespace MrpBom.Core.Planning;

public sealed record BomLineRequirement(
    int Level,
    string ParentSku,
    string ChildSku,
    decimal NetRequiredQuantity,
    decimal EffectiveRequiredQuantity);

public sealed record BomExplosionResult(
    string RootSku,
    decimal RootQuantity,
    IReadOnlyList<BomLineRequirement> Steps,
    IReadOnlyDictionary<string, decimal> TotalRequiredBySku,
    IReadOnlyList<string> TopologicalOrder);

public static class BomExploder
{
    /// <summary>
    /// Ürün ağacının çevrimsiz (DAG) olduğunu doğrular ve üstten alta topolojik sıra döndürür.
    /// </summary>
    public static IReadOnlyList<string> ValidateAndSortTopological(
        IReadOnlyDictionary<string, ItemMaster> items,
        IReadOnlyList<BomEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(edges);

        var adjacency = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (string sku in items.Keys)
        {
            adjacency[sku] = [];
            inDegree[sku] = 0;
        }

        foreach (BomEdge edge in edges)
        {
            if (edge.QuantityPerParent <= 0m)
            {
                throw new ArgumentException($"Bileşen miktarı pozitif olmalıdır: {edge.ParentSku} -> {edge.ChildSku}");
            }
            if (edge.ScrapRatePercent < 0m || edge.ScrapRatePercent >= 100m)
            {
                throw new ArgumentException($"Fire oranı [0, 100) aralığında olmalıdır: {edge.ParentSku} -> {edge.ChildSku}");
            }
            if (!items.ContainsKey(edge.ParentSku))
            {
                throw new KeyNotFoundException($"Üst stok kartı bulunamadı: {edge.ParentSku}");
            }
            if (!items.ContainsKey(edge.ChildSku))
            {
                throw new KeyNotFoundException($"Alt stok kartı bulunamadı: {edge.ChildSku}");
            }

            adjacency[edge.ParentSku].Add(edge.ChildSku);
            inDegree[edge.ChildSku] = inDegree[edge.ChildSku] + 1;
        }

        // Üç renkli DFS ile döngü tespiti (varsa tam döngü yolunu döndürür)
        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 0=unvisited, 1=visiting, 2=done
        var stack = new List<string>();
        foreach (string sku in items.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            if (state.GetValueOrDefault(sku) == 0)
            {
                DetectCycleDfs(sku, adjacency, state, stack);
            }
        }

        // Kahn algoritması ile parent -> child topolojik sıra
        var queue = new Queue<string>(inDegree.Where(kv => kv.Value == 0).Select(kv => kv.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
        var topo = new List<string>(items.Count);

        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            topo.Add(current);
            foreach (string child in adjacency[current])
            {
                inDegree[child]--;
                if (inDegree[child] == 0)
                {
                    queue.Enqueue(child);
                }
            }
        }

        return topo;
    }

    public static BomExplosionResult Explode(
        string rootSku,
        decimal rootQuantity,
        IReadOnlyDictionary<string, ItemMaster> items,
        IReadOnlyList<BomEdge> edges)
    {
        if (rootQuantity <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(rootQuantity), "Üretim miktarı pozitif olmalıdır.");
        }
        if (!items.ContainsKey(rootSku))
        {
            throw new KeyNotFoundException($"Ana ürün bulunamadı: {rootSku}");
        }

        IReadOnlyList<string> topo = ValidateAndSortTopological(items, edges);
        ILookup<string, BomEdge> byParent = edges.ToLookup(e => e.ParentSku, StringComparer.OrdinalIgnoreCase);

        var steps = new List<BomLineRequirement>();
        var totals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        void Traverse(string parentSku, decimal parentQty, int level)
        {
            foreach (BomEdge edge in byParent[parentSku])
            {
                decimal netChild = parentQty * edge.QuantityPerParent;
                decimal effectiveChild = parentQty * edge.EffectiveQuantityPerParent;

                steps.Add(new BomLineRequirement(level, parentSku, edge.ChildSku, netChild, effectiveChild));
                totals[edge.ChildSku] = totals.GetValueOrDefault(edge.ChildSku) + effectiveChild;

                if (byParent.Contains(edge.ChildSku))
                {
                    Traverse(edge.ChildSku, effectiveChild, level + 1);
                }
            }
        }

        Traverse(rootSku, rootQuantity, 1);

        return new BomExplosionResult(rootSku, rootQuantity, steps, totals, topo);
    }

    private static void DetectCycleDfs(
        string node,
        Dictionary<string, List<string>> adjacency,
        Dictionary<string, int> state,
        List<string> stack)
    {
        state[node] = 1;
        stack.Add(node);

        foreach (string next in adjacency[node])
        {
            int nextState = state.GetValueOrDefault(next);
            if (nextState == 1)
            {
                int startIdx = stack.FindIndex(s => string.Equals(s, next, StringComparison.OrdinalIgnoreCase));
                var cycle = stack.Skip(startIdx).Append(next).ToList();
                throw new CircularBomException(cycle);
            }
            if (nextState == 0)
            {
                DetectCycleDfs(next, adjacency, state, stack);
            }
        }

        stack.RemoveAt(stack.Count - 1);
        state[node] = 2;
    }
}
