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

    // inner の底面の全体が、outer の底面に覆われるか。
    // outer の境界（外周・中庭・へこみ）が inner の内部を通らなければ、inner の内部は全体が outer の中か外にあるので、1 点で決まる
    private static bool Contains(BuildingFootprint outer, BuildingFootprint inner)
        => !Array.Exists(outer.Rings, ring => PassesThrough(ring, inner))
            && FindInteriorPoint(inner) is (double x, double y)
            && Locate(outer, x, y) != Location.Outside;

    // 辺を、建物の境界と交わる位置で区切ると、各区間は全体が建物の中か外にある。区間の中点で調べる
    private static bool PassesThrough(VectorPoint[] ring, BuildingFootprint footprint)
    {
        var cuts = new List<double>();
        for (int i = 0; i < ring.Length; i++)
        {
            VectorPoint a = ring[i];
            VectorPoint b = ring[(i + 1) % ring.Length];
            cuts.Clear();
            cuts.Add(0);
            cuts.Add(1);
            AddCrossings(footprint, a, b, cuts);
            cuts.Sort();
            for (int k = 1; k < cuts.Count; k++)
            {
                double t = (cuts[k - 1] + cuts[k]) / 2.0;
                if (Locate(footprint, a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t)) == Location.Inside)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void AddCrossings(BuildingFootprint footprint, VectorPoint a, VectorPoint b, List<double> cuts)
    {
        double edgeX = b.X - a.X;
        double edgeY = b.Y - a.Y;
        foreach (VectorPoint[] ring in footprint.Rings)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                VectorPoint p = ring[i];
                VectorPoint q = ring[(i + 1) % ring.Length];
                double wallX = q.X - p.X;
                double wallY = q.Y - p.Y;
                double cross = (edgeX * wallY) - (edgeY * wallX);
                if (cross == 0)
                {
                    continue;
                }

                double t = (((p.X - a.X) * wallY) - ((p.Y - a.Y) * wallX)) / cross;
                double u = (((p.X - a.X) * edgeY) - ((p.Y - a.Y) * edgeX)) / cross;
                if (t > 0 && t < 1 && u >= 0 && u <= 1)
                {
                    cuts.Add(t);
                }
            }
        }
    }

    // 頂点の間の高さごとに横線を引き、建物の中を通る最も長い区間の中点を返す（境界から離れた点を選ぶ）
    private static (double X, double Y)? FindInteriorPoint(BuildingFootprint footprint)
    {
        double[] levels = [.. footprint.Rings.SelectMany(static ring => ring).Select(static point => (double)point.Y).Distinct().Order()];
        (double X, double Y)? best = null;
        double longest = 0;
        var crossings = new List<double>();
        for (int k = 1; k < levels.Length; k++)
        {
            double y = (levels[k - 1] + levels[k]) / 2.0;
            crossings.Clear();
            foreach (VectorPoint[] ring in footprint.Rings)
            {
                for (int i = 0; i < ring.Length; i++)
                {
                    VectorPoint a = ring[i];
                    VectorPoint b = ring[(i + 1) % ring.Length];
                    if ((a.Y > y) != (b.Y > y))
                    {
                        crossings.Add(a.X + ((b.X - a.X) * (y - a.Y) / (b.Y - a.Y)));
                    }
                }
            }

            crossings.Sort();
            for (int i = 1; i < crossings.Count; i += 2)
            {
                double length = crossings[i] - crossings[i - 1];
                if (length > longest)
                {
                    longest = length;
                    best = ((crossings[i - 1] + crossings[i]) / 2.0, y);
                }
            }
        }

        return best;
    }

    private static Location Locate(BuildingFootprint footprint, double x, double y)
    {
        bool inside = false;
        foreach (VectorPoint[] ring in footprint.Rings)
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
                    return Location.Boundary;
                }

                if ((a.Y > y) != (b.Y > y) && x < (edgeX * (y - a.Y) / edgeY) + a.X)
                {
                    inside = !inside;
                }
            }
        }

        return inside ? Location.Inside : Location.Outside;
    }

    private enum Location
    {
        Outside,
        Boundary,
        Inside,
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
