using PhotoMapStudio.Tiles.Vector;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 別の建物の中に底面が収まる建物（屋上の塔屋・高層部）を、見える高さだけにする。
/// 配信データでは、塔屋も地面からの高さで表されることがある。奥から塗り重ねる描き方では、そのままだと中に隠れるはずの壁が見える。
/// </summary>
internal static class BuildingNesting
{
    // 壁を共有する辺の、座標の丸めの許容（タイル座標）
    private const double Contact = 2.0;

    /// <summary>隠れる部分を除いた建物を返す。全体が隠れる建物は除く。</summary>
    public static List<BuildingFootprint> Trim(IReadOnlyList<BuildingFootprint> footprints)
    {
        // 低いものから見ると、低層部 → 中層部 → 高層部と順に下端が上がる
        Entry[] byTop = [.. footprints.Select(static f => new Entry(f)).OrderBy(static e => e.Footprint.Top)];
        Entry[] byLeft = [.. byTop.OrderBy(static e => e.Left)];
        var containers = new List<BuildingFootprint>[byTop.Length];
        for (int i = 0; i < byTop.Length; i++)
        {
            byTop[i].Index = i;
            containers[i] = [];
        }

        for (int i = 0; i < byLeft.Length; i++)
        {
            // 中に収まる建物の左端は、外側の建物の左端と右端の間にある
            Entry outer = byLeft[i];
            int first = i;
            while (first > 0 && byLeft[first - 1].Left >= outer.Left - Contact)
            {
                first--;
            }

            for (int j = first; j < byLeft.Length && byLeft[j].Left < outer.Right; j++)
            {
                Entry inner = byLeft[j];
                if (inner != outer && inner.IsWithin(outer) && Contains(outer.Footprint, inner.Footprint))
                {
                    // 同じ形の建物が互いに隠し合って、両方とも消えないようにする
                    bool same = inner.Footprint.Top == outer.Footprint.Top && inner.Footprint.Bottom == outer.Footprint.Bottom && Contains(inner.Footprint, outer.Footprint);
                    if (!same || outer.Index < inner.Index)
                    {
                        containers[inner.Index].Add(outer.Footprint);
                    }
                }
            }
        }

        var result = new List<BuildingFootprint>(byTop.Length);
        foreach (Entry entry in byTop)
        {
            double bottom = entry.Footprint.Bottom;
            foreach (BuildingFootprint container in containers[entry.Index].OrderBy(static c => c.Top))
            {
                if (container.Bottom <= bottom)
                {
                    bottom = Math.Max(bottom, container.Top);
                }
            }

            if (bottom < entry.Footprint.Top)
            {
                result.Add(bottom == entry.Footprint.Bottom ? entry.Footprint : entry.Footprint with { Bottom = bottom });
            }
        }

        return result;
    }

    // 頂点と辺の中点がすべて中にあるか（へこみや穴をまたぐ建物は、収まっていない）
    private static bool Contains(BuildingFootprint outer, BuildingFootprint inner)
    {
        VectorPoint[] ring = inner.Rings[0];
        for (int i = 0; i < ring.Length; i++)
        {
            VectorPoint a = ring[i];
            VectorPoint b = ring[(i + 1) % ring.Length];
            if (!IsInside(outer, a.X, a.Y) || !IsInside(outer, (a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsInside(BuildingFootprint outer, double x, double y)
    {
        bool inside = false;
        foreach (VectorPoint[] ring in outer.Rings)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                VectorPoint a = ring[i];
                VectorPoint b = ring[(i + 1) % ring.Length];
                double edgeX = b.X - a.X;
                double edgeY = b.Y - a.Y;
                double lengthSquared = (edgeX * edgeX) + (edgeY * edgeY);
                double t = lengthSquared == 0 ? 0 : Math.Clamp((((x - a.X) * edgeX) + ((y - a.Y) * edgeY)) / lengthSquared, 0, 1);
                double offsetX = x - (a.X + (edgeX * t));
                double offsetY = y - (a.Y + (edgeY * t));
                if ((offsetX * offsetX) + (offsetY * offsetY) <= Contact * Contact)
                {
                    return true;
                }

                if ((a.Y > y) != (b.Y > y) && x < (edgeX * (y - a.Y) / edgeY) + a.X)
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }

    private sealed class Entry(BuildingFootprint footprint)
    {
        private readonly int top = footprint.Hull.Min(static p => p.Y);
        private readonly int bottom = footprint.Hull.Max(static p => p.Y);

        public BuildingFootprint Footprint { get; } = footprint;

        public int Left { get; } = footprint.Hull.Min(static p => p.X);

        public int Right { get; } = footprint.Hull.Max(static p => p.X);

        public int Index { get; set; }

        public bool IsWithin(Entry outer)
            => this.Left >= outer.Left - Contact && this.Right <= outer.Right + Contact
                && this.top >= outer.top - Contact && this.bottom <= outer.bottom + Contact;
    }
}
