using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// MVT タイルの線分ジオメトリをタイル範囲 <c>[0, extent]</c> で幾何学的に切り抜くヘルパー。
/// キャンバス自体をピクセル単位でクリップしないため、タイル境界ギリギリに片側タイルだけにある線のストローク幅を保持しつつ、
/// 隣接タイルがバッファ（<c>&lt; 0</c> や <c>&gt; extent</c>）に持つ同じ破線の二重描画を防ぐ。
/// 右端（<c>x == extent</c>）・下端（<c>y == extent</c>）ちょうどに沿う線分は、隣タイルの <c>0</c> 側に同じ条件の線分が
/// 存在する区間だけを隣へ譲り、片側タイルにしかない地物を消さない。
/// </summary>
internal static class TileLineClipper
{
    /// <summary>
    /// 地物の折れ線をタイル範囲 <c>[0, extent]</c> で幾何クリップし、元の始点からの距離に基づく位相を保って破線を描く。
    /// </summary>
    public static void DrawClippedDashedFeature(
        SKCanvas canvas,
        VectorTileFeature feature,
        SKPaint paint,
        float dashOn,
        float dashOff,
        float extent,
        SKRect visibleArea,
        VectorTileLayer? rightNeighborLayer = null,
        VectorTileLayer? bottomNeighborLayer = null,
        Func<VectorTileFeature, bool>? neighborInclude = null)
    {
        double period = dashOn + dashOff;
        List<(double Start, double End)>? rightCovered = null;
        List<(double Start, double End)>? bottomCovered = null;

        for (int p = 0; p < feature.GeometryParts.Count; p++)
        {
            IReadOnlyList<VectorPoint> line = feature.GeometryParts[p];
            if (line.Count < 2)
            {
                continue;
            }

            double distance = 0;
            SKPathBuilder? builder = null;
            double runStartDistance = 0;
            bool runIntersectsVisible = false;

            try
            {
                for (int k = 0; k < line.Count - 1; k++)
                {
                    VectorPoint a = line[k];
                    VectorPoint b = line[k + 1];
                    double dx = b.X - a.X;
                    double dy = b.Y - a.Y;
                    double segLen = Math.Sqrt((dx * dx) + (dy * dy));

                    if (ClipSegment(a.X, a.Y, b.X, b.Y, extent, out double t0, out double t1))
                    {
                        float sx = (float)(a.X + (t0 * dx));
                        float sy = (float)(a.Y + (t0 * dy));
                        float ex = (float)(a.X + (t1 * dx));
                        float ey = (float)(a.Y + (t1 * dy));

                        bool onRightEdge = sx == extent && ex == extent && rightNeighborLayer is not null;
                        bool onBottomEdge = sy == extent && ey == extent && bottomNeighborLayer is not null;
                        if (onRightEdge || onBottomEdge)
                        {
                            // 右端・下端ちょうどに沿う線分は、隣タイルの 0 側に重複する区間だけを除いて描く
                            if (builder is not null)
                            {
                                FlushRun(canvas, builder, paint, dashOn, dashOff, period, runStartDistance, runIntersectsVisible);
                                builder.Dispose();
                                builder = null;
                                runIntersectsVisible = false;
                            }

                            List<(double Start, double End)> covered;
                            if (onRightEdge)
                            {
                                rightCovered ??= CollectZeroEdgeIntervals(rightNeighborLayer!, verticalZeroEdge: true, neighborInclude);
                                covered = rightCovered;
                            }
                            else
                            {
                                bottomCovered ??= CollectZeroEdgeIntervals(bottomNeighborLayer!, verticalZeroEdge: false, neighborInclude);
                                covered = bottomCovered;
                            }

                            DrawEdgeSegmentExcludingCovered(
                                canvas, paint, dashOn, dashOff, period, extent, visibleArea,
                                sx, sy, ex, ey, distance + (t0 * segLen), onRightEdge, covered);
                            distance += segLen;
                            continue;
                        }

                        // t0 > 0 はタイル外から入った新区間なので、前の区間を確定してから開始する
                        if (builder is not null && t0 > 0)
                        {
                            FlushRun(canvas, builder, paint, dashOn, dashOff, period, runStartDistance, runIntersectsVisible);
                            builder.Dispose();
                            builder = null;
                            runIntersectsVisible = false;
                        }

                        if (builder is null)
                        {
                            builder = new SKPathBuilder();
                            builder.MoveTo(sx, sy);
                            runStartDistance = distance + (t0 * segLen);
                            runIntersectsVisible = false;
                        }

                        builder.LineTo(ex, ey);
                        if (!runIntersectsVisible
                            && Math.Max(sx, ex) >= visibleArea.Left && Math.Min(sx, ex) <= visibleArea.Right
                            && Math.Max(sy, ey) >= visibleArea.Top && Math.Min(sy, ey) <= visibleArea.Bottom)
                        {
                            runIntersectsVisible = true;
                        }

                        // t1 < 1 はタイル外へ出た終端なので、この区間を確定する
                        if (t1 < 1)
                        {
                            FlushRun(canvas, builder, paint, dashOn, dashOff, period, runStartDistance, runIntersectsVisible);
                            builder.Dispose();
                            builder = null;
                            runIntersectsVisible = false;
                        }
                    }
                    else if (builder is not null)
                    {
                        FlushRun(canvas, builder, paint, dashOn, dashOff, period, runStartDistance, runIntersectsVisible);
                        builder.Dispose();
                        builder = null;
                        runIntersectsVisible = false;
                    }

                    distance += segLen;
                }

                if (builder is not null)
                {
                    FlushRun(canvas, builder, paint, dashOn, dashOff, period, runStartDistance, runIntersectsVisible);
                    builder.Dispose();
                    builder = null;
                }
            }
            finally
            {
                builder?.Dispose();
            }
        }
    }

    private static void DrawEdgeSegmentExcludingCovered(
        SKCanvas canvas,
        SKPaint paint,
        float dashOn,
        float dashOff,
        double period,
        float extent,
        SKRect visibleArea,
        float sx,
        float sy,
        float ex,
        float ey,
        double segStartDistance,
        bool onRightEdge,
        List<(double Start, double End)> coveredNormalized)
    {
        double aCoord = (onRightEdge ? sy : sx) / extent;
        double bCoord = (onRightEdge ? ey : ex) / extent;
        double minCoord = Math.Min(aCoord, bCoord);
        double maxCoord = Math.Max(aCoord, bCoord);
        if (maxCoord <= minCoord)
        {
            return;
        }

        // [minCoord, maxCoord] から隣タイルに存在する区間群（coveredNormalized）を引いた残りだけを描く
        double cursor = minCoord;
        var remaining = new List<(double Start, double End)>();
        for (int i = 0; i < coveredNormalized.Count; i++)
        {
            (double cs, double ce) = coveredNormalized[i];
            if (ce <= cursor)
            {
                continue;
            }

            if (cs >= maxCoord)
            {
                break;
            }

            if (cs > cursor)
            {
                remaining.Add((cursor, cs));
            }

            cursor = Math.Max(cursor, ce);
            if (cursor >= maxCoord)
            {
                break;
            }
        }

        if (cursor < maxCoord)
        {
            remaining.Add((cursor, maxCoord));
        }

        bool reversed = bCoord < aCoord;
        for (int i = 0; i < remaining.Count; i++)
        {
            (double rs, double re) = remaining[i];
            double p0 = reversed ? re : rs;
            double p1 = reversed ? rs : re;
            float x0 = onRightEdge ? extent : (float)(p0 * extent);
            float y0 = onRightEdge ? (float)(p0 * extent) : extent;
            float x1 = onRightEdge ? extent : (float)(p1 * extent);
            float y1 = onRightEdge ? (float)(p1 * extent) : extent;

            bool intersects = Math.Max(x0, x1) >= visibleArea.Left && Math.Min(x0, x1) <= visibleArea.Right
                && Math.Max(y0, y1) >= visibleArea.Top && Math.Min(y0, y1) <= visibleArea.Bottom;
            if (!intersects)
            {
                continue;
            }

            double offset = Math.Abs(p0 - aCoord) * extent;
            using var subBuilder = new SKPathBuilder();
            subBuilder.MoveTo(x0, y0);
            subBuilder.LineTo(x1, y1);
            FlushRun(canvas, subBuilder, paint, dashOn, dashOff, period, segStartDistance + offset, runIntersectsVisible: true);
        }
    }

    private static List<(double Start, double End)> CollectZeroEdgeIntervals(
        VectorTileLayer neighborLayer,
        bool verticalZeroEdge,
        Func<VectorTileFeature, bool>? include)
    {
        float nExtent = neighborLayer.Extent;
        var raw = new List<(double Start, double End)>();
        for (int i = 0; i < neighborLayer.Features.Count; i++)
        {
            VectorTileFeature feature = neighborLayer.Features[i];
            if (feature.GeometryType != VectorGeometryType.LineString || (include is not null && !include(feature)))
            {
                continue;
            }

            for (int p = 0; p < feature.GeometryParts.Count; p++)
            {
                IReadOnlyList<VectorPoint> line = feature.GeometryParts[p];
                for (int k = 0; k < line.Count - 1; k++)
                {
                    VectorPoint a = line[k];
                    VectorPoint b = line[k + 1];
                    if (verticalZeroEdge)
                    {
                        if (a.X == 0f && b.X == 0f)
                        {
                            double lo = Math.Clamp(Math.Min(a.Y, b.Y) / nExtent, 0.0, 1.0);
                            double hi = Math.Clamp(Math.Max(a.Y, b.Y) / nExtent, 0.0, 1.0);
                            if (hi > lo)
                            {
                                raw.Add((lo, hi));
                            }
                        }
                    }
                    else if (a.Y == 0f && b.Y == 0f)
                    {
                        double lo = Math.Clamp(Math.Min(a.X, b.X) / nExtent, 0.0, 1.0);
                        double hi = Math.Clamp(Math.Max(a.X, b.X) / nExtent, 0.0, 1.0);
                        if (hi > lo)
                        {
                            raw.Add((lo, hi));
                        }
                    }
                }
            }
        }

        if (raw.Count <= 1)
        {
            return raw;
        }

        raw.Sort((x, y) => x.Start.CompareTo(y.Start));
        var merged = new List<(double Start, double End)> { raw[0] };
        for (int i = 1; i < raw.Count; i++)
        {
            (double ms, double me) = merged[^1];
            (double cs, double ce) = raw[i];
            if (cs <= me)
            {
                merged[^1] = (ms, Math.Max(me, ce));
            }
            else
            {
                merged.Add((cs, ce));
            }
        }

        return merged;
    }

    private static void FlushRun(
        SKCanvas canvas,
        SKPathBuilder builder,
        SKPaint paint,
        float dashOn,
        float dashOff,
        double period,
        double runStartDistance,
        bool runIntersectsVisible)
    {
        if (!runIntersectsVisible)
        {
            return;
        }

        using SKPath path = builder.Detach();
        CameraFront front = CameraFront.Of(canvas);
        if (!front.Contains(path.Bounds))
        {
            front.DrawDashedLine(canvas, path.Points, paint, dashOn, dashOff, runStartDistance);
        }
        else if (runStartDistance > 0 && period > 0)
        {
            using SKPathEffect effect = SKPathEffect.CreateDash([dashOn, dashOff], (float)(runStartDistance % period));
            using SKPaint runPaint = paint.Clone();
            runPaint.PathEffect = effect;
            canvas.DrawPath(path, runPaint);
        }
        else
        {
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>
    /// Liang-Barsky 法で線分を <c>[0, extent] × [0, extent]</c> へクリップする。
    /// </summary>
    internal static bool ClipSegment(float ax, float ay, float bx, float by, float extent, out double t0, out double t1)
    {
        t0 = 0.0;
        t1 = 1.0;

        double dx = bx - ax;
        double dy = by - ay;

        return ClipEdge(-dx, ax, ref t0, ref t1)
            && ClipEdge(dx, extent - ax, ref t0, ref t1)
            && ClipEdge(-dy, ay, ref t0, ref t1)
            && ClipEdge(dy, extent - ay, ref t0, ref t1)
            && t0 < t1;
    }

    private static bool ClipEdge(double p, double q, ref double t0, ref double t1)
    {
        if (p == 0.0)
        {
            return q >= 0.0;
        }

        double r = q / p;
        if (p < 0.0)
        {
            if (r > t1)
            {
                return false;
            }

            if (r > t0)
            {
                t0 = r;
            }
        }
        else
        {
            if (r < t0)
            {
                return false;
            }

            if (r < t1)
            {
                t1 = r;
            }
        }

        return true;
    }
}
