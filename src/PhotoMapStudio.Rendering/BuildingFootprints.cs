using System.Runtime.CompilerServices;

using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>1 棟の建物（または、その一部）の底面と高さ。座標はタイル座標、高さは m。</summary>
/// <param name="Rings">外輪（先頭）と穴。外輪は時計回り（Y は下向き）、穴は逆回り。</param>
/// <param name="Cut">
/// 輪の辺ごとに、タイルの範囲で切られてできた辺か。隣のタイルに続きがあり、壁ではない。
/// </param>
/// <param name="Hull">外輪の凸包（外輪と同じ回り）。</param>
/// <param name="Bottom">下端の高さ。高層部だけの地物では 0 より大きい。</param>
/// <param name="Top">上端の高さ。</param>
internal sealed record BuildingFootprint(VectorPoint[][] Rings, bool[][] Cut, VectorPoint[] Hull, double Bottom, double Top);

/// <summary>
/// 建物のレイヤーを 1 棟ずつに分けたもの。配信データは、高さなどの属性が同じ建物を 1 つの地物にまとめている。
/// タイルのデコード済みモデルと同じ寿命で、1 回だけ計算して共有する。
/// </summary>
internal static class BuildingFootprints
{
    /// <summary>高さの属性がない建物の高さ（m）。OpenMapTiles の既定値と同じ。</summary>
    internal const double DefaultHeight = 5.0;

    private static readonly ConditionalWeakTable<VectorTileLayer, IReadOnlyList<BuildingFootprint>> Cache = new();

    /// <summary>レイヤーの建物を取得する（初回だけ計算する）。複数スレッドから同時に呼んでよい。</summary>
    public static IReadOnlyList<BuildingFootprint> For(VectorTileLayer layer) => Cache.GetValue(layer, static l => Create(l));

    private static List<BuildingFootprint> Create(VectorTileLayer layer)
    {
        var footprints = new List<BuildingFootprint>();
        foreach (VectorTileFeature feature in layer.Features)
        {
            // hide_3d は、別の地物（建物の部分）で立体を表す建物の外形
            if (feature.GeometryType != VectorGeometryType.Polygon || (feature.Properties.TryGetValue("hide_3d", out object? hide) && hide is true))
            {
                continue;
            }

            double top = GetMeters(feature, "render_height") ?? DefaultHeight;
            double bottom = Math.Max(0, GetMeters(feature, "render_min_height") ?? 0);
            if (!(top > bottom))
            {
                continue;
            }

            var rings = new List<VectorPoint[]>();
            foreach (IReadOnlyList<VectorPoint> part in feature.GeometryParts)
            {
                long area = part.Count < 3 ? 0 : SignedArea(part);
                if (area == 0)
                {
                    continue;
                }

                // 外輪が現れるたびに、次の建物になる
                if (area > 0 && rings.Count > 0)
                {
                    footprints.Add(CreateFootprint(rings, layer.Extent, bottom, top));
                    rings.Clear();
                }

                // 外輪のない穴は、描くものがない
                if (area > 0 || rings.Count > 0)
                {
                    rings.Add([.. part]);
                }
            }

            if (rings.Count > 0)
            {
                footprints.Add(CreateFootprint(rings, layer.Extent, bottom, top));
            }
        }

        return BuildingNesting.Trim(footprints);
    }

    private static BuildingFootprint CreateFootprint(List<VectorPoint[]> rings, uint extent, double bottom, double top)
        => new([.. rings], [.. rings.Select(ring => FindCuts(ring, extent))], ConvexHull(rings[0]), bottom, top);

    // タイルは、境界の外側の決まった幅まで地物を持ち、そこで切られている。切り口は、タイルの範囲の外にある、軸に平行な辺になる。
    // 本物の壁が当てはまっても、隣のタイルが範囲の中に同じ壁を持つ
    private static bool[] FindCuts(VectorPoint[] ring, uint extent)
    {
        bool Outside(int value) => value < 0 || value > extent;
        var cuts = new bool[ring.Length];
        for (int i = 0; i < ring.Length; i++)
        {
            VectorPoint a = ring[i];
            VectorPoint b = ring[(i + 1) % ring.Length];
            cuts[i] = (a.X == b.X && Outside(a.X)) || (a.Y == b.Y && Outside(a.Y));
        }

        return cuts;
    }

    private static double? GetMeters(VectorTileFeature feature, string key)
        => feature.Properties.TryGetValue(key, out object? value)
            ? value switch
            {
                long l => l,
                ulong u => u,
                double d when double.IsFinite(d) => d,
                float f when float.IsFinite(f) => f,
                _ => null,
            }
            : null;

    private static long SignedArea(IReadOnlyList<VectorPoint> ring)
    {
        long area = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            VectorPoint a = ring[i];
            VectorPoint b = ring[(i + 1) % ring.Count];
            area += ((long)a.X * b.Y) - ((long)b.X * a.Y);
        }

        return area;
    }

    // Andrew の monotone chain。Y が下向きの座標で時計回りになる
    private static VectorPoint[] ConvexHull(VectorPoint[] points)
    {
        VectorPoint[] sorted = [.. points.Distinct().OrderBy(static p => p.X).ThenBy(static p => p.Y)];
        var hull = new List<VectorPoint>(sorted.Length + 1);

        void AddChain(IEnumerable<VectorPoint> chain)
        {
            int start = hull.Count;
            foreach (VectorPoint point in chain)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], point) <= 0)
                {
                    hull.RemoveAt(hull.Count - 1);
                }

                hull.Add(point);
            }

            // 終点は、次の鎖の始点と同じ
            hull.RemoveAt(hull.Count - 1);
        }

        AddChain(sorted);
        AddChain(sorted.Reverse());
        return [.. hull];
    }

    private static long Cross(VectorPoint o, VectorPoint a, VectorPoint b)
        => ((long)(a.X - o.X) * (b.Y - o.Y)) - ((long)(a.Y - o.Y) * (b.X - o.X));
}
