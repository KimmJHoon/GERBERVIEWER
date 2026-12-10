using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc;

/// <summary>
/// Finds the real board outline inside an outline / drill-drawing layer.
/// Such a layer usually also holds a hole table, dimensions and a title
/// block, so its overall extent is not the board size. The board outline is
/// taken to be the smallest chain of connected lines and arcs that surrounds
/// the drilled holes of the board.
/// </summary>
public static class BoardOutlineFinder
{
    /// <summary>Holes this size or larger may sit on panel rails, outside the board.</summary>
    private const float ToolingHoleMinDiameter = 2.5f;

    public static SKRect? Find(GerberLayer? outlineLayer, GerberLayer? drillLayer)
    {
        if (outlineLayer == null) return null;

        var chains = BuildChains(outlineLayer.Primitives);
        if (chains.Count == 0) return null;

        var holes = HoleArea(drillLayer);

        Chain? best = null;
        foreach (var chain in chains)
        {
            if (chain.SegmentCount < 3) continue;
            if (chain.Bounds.Width <= 0 || chain.Bounds.Height <= 0) continue;

            if (holes.HasValue)
            {
                var h = holes.Value;
                const float slack = 0.05f;
                if (chain.Bounds.Left > h.Left + slack || chain.Bounds.Right < h.Right - slack ||
                    chain.Bounds.Top > h.Top + slack || chain.Bounds.Bottom < h.Bottom - slack)
                    continue;

                // Smallest chain around the holes; a closed one wins over an open one.
                if (best == null || (chain.IsClosed && !best.IsClosed) ||
                    (chain.IsClosed == best.IsClosed && chain.Area < best.Area))
                    best = chain;
            }
            else
            {
                // No drill data: the largest closed chain is the best guess.
                if (!chain.IsClosed) continue;
                if (best == null || chain.Area > best.Area)
                    best = chain;
            }
        }

        return best?.Bounds;
    }

    /// <summary>Area covered by the small (via and component) holes.</summary>
    private static SKRect? HoleArea(GerberLayer? drillLayer)
    {
        if (drillLayer == null) return null;

        var holes = drillLayer.Primitives.OfType<DrillHolePrimitive>()
            .Where(h => h.Diameter < ToolingHoleMinDiameter)
            .ToList();
        if (holes.Count < 2) return null;

        return new SKRect(
            holes.Min(h => h.Center.X), holes.Min(h => h.Center.Y),
            holes.Max(h => h.Center.X), holes.Max(h => h.Center.Y));
    }

    private sealed class Chain
    {
        public SKRect Bounds;
        public int SegmentCount;
        public bool IsClosed;
        public float Area => Bounds.Width * Bounds.Height;
    }

    /// <summary>
    /// Group lines and arcs that share end points into chains.
    /// </summary>
    private static List<Chain> BuildChains(List<GerberPrimitive> primitives)
    {
        var nodeIds = new Dictionary<(long, long), int>();
        var parent = new List<int>();
        var degree = new List<int>();
        var segments = new List<(int A, int B, SKRect Bounds)>();

        int NodeOf(SKPoint p)
        {
            var key = ((long)Math.Round(p.X * 1000.0), (long)Math.Round(p.Y * 1000.0));
            if (!nodeIds.TryGetValue(key, out var id))
            {
                id = parent.Count;
                nodeIds[key] = id;
                parent.Add(id);
                degree.Add(0);
            }
            return id;
        }

        int Root(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }

        foreach (var primitive in primitives)
        {
            SKPoint start, end;
            SKRect bounds;
            switch (primitive)
            {
                case LinePrimitive line:
                    start = line.Start; end = line.End;
                    bounds = new SKRect(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                                        Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
                    break;
                case ArcPrimitive arc when !arc.IsFullCircle:
                    start = arc.Start; end = arc.End;
                    bounds = arc.GetBounds();
                    bounds.Inflate(-arc.Width / 2, -arc.Width / 2);
                    break;
                default:
                    continue;
            }
            if (start == end) continue;

            int a = NodeOf(start), b = NodeOf(end);
            degree[a]++;
            degree[b]++;
            parent[Root(a)] = Root(b);
            segments.Add((a, b, bounds));
        }

        var chains = new Dictionary<int, Chain>();
        foreach (var (a, _, bounds) in segments)
        {
            var root = Root(a);
            if (!chains.TryGetValue(root, out var chain))
            {
                chain = new Chain { Bounds = bounds, IsClosed = true };
                chains[root] = chain;
            }
            else
            {
                chain.Bounds = SKRect.Union(chain.Bounds, bounds);
            }
            chain.SegmentCount++;
        }

        // Closed: no loose ends, every point has an even number of segments.
        for (int node = 0; node < parent.Count; node++)
        {
            if (degree[node] % 2 != 0 && chains.TryGetValue(Root(node), out var chain))
                chain.IsClosed = false;
        }

        return chains.Values.ToList();
    }
}
