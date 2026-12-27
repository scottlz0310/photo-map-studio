using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 建物を塗り重ねる順番。画像の中で重なる建物の組ごとに前後を決め、隠される建物を先に描く。
/// 手前の点の順に並べるだけでは、低層部の屋根が高層部の壁を消したり、細長い建物が隣の建物を消したりする。
/// </summary>
internal static class BuildingOrder
{
    // 隣り合う建物の底面が、座標の丸めで重なる分の許容（論理ピクセル）
    private const double Contact = 1.0;

    // 上下に積み重なる部分とみなす、高さの重なりの割合（低いほうの厚みに対する）
    private const double StackedOverlap = 0.25;

    // 重なる組を探す格子の 1 辺（論理ピクセル）
    private const float CellSize = 64f;

    /// <summary>奥から順に並べる。</summary>
    public static List<BuildingBlock> Sort(IReadOnlyList<BuildingBlock> blocks, double cameraY, CancellationToken cancellationToken)
    {
        // 前後の決まらない建物どうしは、手前の点の順にする
        BuildingBlock[] sorted = [.. blocks.OrderBy(static b => b.Nearest)];
        List<int>[] behind = FindBehind(sorted, cameraY, cancellationToken);

        // 隠される建物を先に置く（深さ優先のトポロジカルソート）。互いに隠し合う輪は、手前の点の順で断ち切る
        var result = new List<BuildingBlock>(sorted.Length);
        var visited = new bool[sorted.Length];
        var stack = new Stack<(int Block, int Next)>();
        for (int i = 0; i < sorted.Length; i++)
        {
            if (visited[i])
            {
                continue;
            }

            visited[i] = true;
            stack.Push((i, 0));
            while (stack.TryPop(out (int Block, int Next) frame))
            {
                if (frame.Next == behind[frame.Block].Count)
                {
                    result.Add(sorted[frame.Block]);
                    continue;
                }

                stack.Push((frame.Block, frame.Next + 1));
                int child = behind[frame.Block][frame.Next];
                if (!visited[child])
                {
                    visited[child] = true;
                    stack.Push((child, 0));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 2 棟の前後。正なら <paramref name="a"/> が手前（後に描く）、負なら <paramref name="b"/> が手前、0 は互いに隠さないか、決められない。
    /// </summary>
    internal static int Compare(BuildingBlock a, BuildingBlock b, double cameraY)
    {
        // 底面の間を通る線があれば、カメラと同じ側の建物が手前にある。多くの組は、外接矩形だけで決まる
        if (a.Ground.Bottom <= b.Ground.Top || b.Ground.Bottom <= a.Ground.Top)
        {
            return a.Ground.Bottom <= b.Ground.Top ? Side(a.Ground.Bottom, b.Ground.Top, cameraY) : -Side(b.Ground.Bottom, a.Ground.Top, cameraY);
        }

        if (a.Ground.Right <= b.Ground.Left || b.Ground.Right <= a.Ground.Left)
        {
            return a.Ground.Right <= b.Ground.Left ? Side(a.Ground.Right, b.Ground.Left, 0) : -Side(b.Ground.Right, a.Ground.Left, 0);
        }

        (double gap, double aMax, double bMin, double camera) = Separate(a.Hull, b.Hull, cameraY);
        (double reverseGap, double bMax, double aMin, double reverseCamera) = Separate(b.Hull, a.Hull, cameraY);
        if (Math.Max(gap, reverseGap) >= -Contact)
        {
            return gap >= reverseGap ? Side(aMax, bMin, camera) : -Side(bMax, aMin, reverseCamera);
        }

        // 積み重なる部分（高層部は低層部の上）。配信データでは、つなぎ目の高さが少し食い込むことがある
        double overlap = Math.Min(a.Top, b.Top) - Math.Max(a.Bottom, b.Bottom);
        if (overlap <= Math.Min(a.Top - a.Bottom, b.Top - b.Bottom) * StackedOverlap)
        {
            return a.Bottom + a.Top > b.Bottom + b.Top ? 1 : -1;
        }

        // 底面が実際に重なるなら、高いほうが相手の上に出る。凸包だけが重なる（へこみに入る）なら、前後を決められない
        return a.Top != b.Top && (Overlaps(a, b) || Overlaps(b, a)) ? a.Top.CompareTo(b.Top) : 0;
    }

    // カメラが線のどちら側にあるか。間にあれば、どちらも相手を隠さない
    private static int Side(double nearMax, double farMin, double camera)
    {
        double middle = (nearMax + farMin) / 2.0;
        double half = Math.Max(0, (farMin - nearMax) / 2.0);
        return camera <= middle - half ? 1 : camera >= middle + half ? -1 : 0;
    }

    // from の辺に平行な線のうち、2 つの凸な底面を最も広く離すもの。負の幅は重なり
    private static (double Gap, double FromMax, double OtherMin, double Camera) Separate(SKPoint[] from, SKPoint[] other, double cameraY)
    {
        (double Gap, double FromMax, double OtherMin, double Camera) best = (double.NegativeInfinity, 0, 0, 0);
        for (int i = 0; i < from.Length; i++)
        {
            SKPoint p = from[i];
            SKPoint q = from[(i + 1) % from.Length];
            double normalX = q.Y - p.Y;
            double normalY = p.X - q.X;
            double length = Math.Sqrt((normalX * normalX) + (normalY * normalY));
            if (length < 1e-6)
            {
                continue;
            }

            normalX /= length;
            normalY /= length;
            double max = (p.X * normalX) + (p.Y * normalY);
            double min = double.PositiveInfinity;
            foreach (SKPoint point in other)
            {
                min = Math.Min(min, (point.X * normalX) + (point.Y * normalY));
            }

            if (min - max > best.Gap)
            {
                best = (min - max, max, min, cameraY * normalY);
            }
        }

        return best;
    }

    // a の頂点が b の底面の中にあるか。壁を共有する建物の、座標の丸めで入る頂点は数えない
    private static bool Overlaps(BuildingBlock a, BuildingBlock b)
        => Array.Exists(a.Rings[0], point => Contains(b.Rings[0], point) && DistanceToEdge(b.Rings[0], point) > Contact);

    private static double DistanceToEdge(SKPoint[] ring, SKPoint point)
    {
        double nearest = double.PositiveInfinity;
        for (int i = 0; i < ring.Length; i++)
        {
            SKPoint a = ring[i];
            SKPoint edge = ring[(i + 1) % ring.Length] - a;
            SKPoint offset = point - a;
            float lengthSquared = edge.LengthSquared;
            float t = lengthSquared == 0 ? 0 : Math.Clamp(((offset.X * edge.X) + (offset.Y * edge.Y)) / lengthSquared, 0f, 1f);
            nearest = Math.Min(nearest, SKPoint.Distance(offset, new SKPoint(edge.X * t, edge.Y * t)));
        }

        return nearest;
    }

    private static bool Contains(SKPoint[] ring, SKPoint point)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            if ((ring[i].Y > point.Y) != (ring[j].Y > point.Y)
                && point.X < ((ring[j].X - ring[i].X) * (point.Y - ring[i].Y) / (ring[j].Y - ring[i].Y)) + ring[i].X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    // 建物ごとの、それより先に描く建物
    private static List<int>[] FindBehind(BuildingBlock[] blocks, double cameraY, CancellationToken cancellationToken)
    {
        var behind = new List<int>[blocks.Length];
        var cells = new Dictionary<(int X, int Y), List<int>>();
        var compared = new int[blocks.Length];
        Array.Fill(compared, -1);
        for (int i = 0; i < blocks.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            behind[i] = [];
            SKRect bounds = blocks[i].Bounds;
            for (int y = (int)MathF.Floor(bounds.Top / CellSize); y <= (int)MathF.Floor(bounds.Bottom / CellSize); y++)
            {
                for (int x = (int)MathF.Floor(bounds.Left / CellSize); x <= (int)MathF.Floor(bounds.Right / CellSize); x++)
                {
                    if (!cells.TryGetValue((x, y), out List<int>? cell))
                    {
                        cells[(x, y)] = cell = [];
                    }

                    foreach (int j in cell)
                    {
                        if (compared[j] == i || !bounds.IntersectsWith(blocks[j].Bounds))
                        {
                            continue;
                        }

                        compared[j] = i;
                        int order = Compare(blocks[i], blocks[j], cameraY);
                        if (order > 0)
                        {
                            behind[i].Add(j);
                        }
                        else if (order < 0)
                        {
                            behind[j].Add(i);
                        }
                    }

                    cell.Add(i);
                }
            }
        }

        return behind;
    }
}
