using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// MVT タイルの線分ジオメトリをタイル範囲 <c>[0, extent]</c> で幾何学的に切り抜くヘルパー。
/// キャンバス自体をピクセル単位でクリップしないため、タイル境界ギリギリに片側タイルだけにある線のストローク幅を保持しつつ、
/// 隣接タイルがバッファ（<c>&lt; 0</c> や <c>&gt; extent</c>）に持つ同じ破線の二重描画を防ぐ。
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
        SKRect visibleArea)
    {
        double period = dashOn + dashOff;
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
        if (runStartDistance > 0 && period > 0)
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
    /// 右端（<c>x == extent</c>）または下端（<c>y == extent</c>）ちょうどに沿う線分は、隣タイルの <c>0</c> 側へ譲るため除外する。
    /// </summary>
    internal static bool ClipSegment(float ax, float ay, float bx, float by, float extent, out double t0, out double t1)
    {
        t0 = 0.0;
        t1 = 1.0;

        if ((ax == extent && bx == extent) || (ay == extent && by == extent))
        {
            return false;
        }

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
