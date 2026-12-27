using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 傾けた描画先（<see cref="VectorViewRequest.Pitch"/>）で、線と面からカメラの後ろへ回る部分を、Skia に渡す前に切り落とす。
/// </summary>
/// <remarks>
/// Skia にもカメラの後ろを除く処理があるが、複数の輪郭を持つパス（複数の折れ線・穴のある面・破線）に、後ろへ出ていく輪郭と
/// 後ろから入ってくる輪郭が混ざると、両者がつながり、関係のない広い範囲が塗られる。切り落とした端は画像の外の遠くへ写るので、見える部分は変わらない。
/// </remarks>
internal readonly struct CameraFront
{
    private readonly SKMatrix matrix;

    private CameraFront(SKMatrix matrix) => this.matrix = matrix;

    /// <summary>描画先のいまの行列（タイル座標から画像への変換）で見た、カメラの前。</summary>
    public static CameraFront Of(SKCanvas canvas) => new(canvas.TotalMatrix);

    /// <summary>位置がカメラの前にあるか。</summary>
    public bool Contains(SKPoint point) => this.Depth(point) >= PerspectiveSegment.MinDepth;

    /// <summary>矩形の全体がカメラの前にあるか。傾けていなければ、いつも前にある。</summary>
    public bool Contains(SKRect area)
        => this.IsFlat
            || (this.Contains(new SKPoint(area.Left, area.Top)) && this.Contains(new SKPoint(area.Right, area.Top))
                && this.Contains(new SKPoint(area.Left, area.Bottom)) && this.Contains(new SKPoint(area.Right, area.Bottom)));

    /// <summary>折れ線の、カメラの前の部分をパスに足す。</summary>
    public void AddLine(SKPathBuilder builder, IReadOnlyList<VectorPoint> line)
    {
        if (this.ContainsAll(line))
        {
            builder.MoveTo(line[0].X, line[0].Y);
            for (int i = 1; i < line.Count; i++)
            {
                builder.LineTo(line[i].X, line[i].Y);
            }

            return;
        }

        foreach ((List<SKPoint> points, _) in this.Split(ToPoints(line)))
        {
            AddPolyline(builder, points);
        }
    }

    /// <summary>面の輪の、カメラの前の部分をパスに足す。</summary>
    public void AddRing(SKPathBuilder builder, IReadOnlyList<VectorPoint> ring)
    {
        if (this.ContainsAll(ring))
        {
            builder.MoveTo(ring[0].X, ring[0].Y);
            for (int i = 1; i < ring.Count; i++)
            {
                builder.LineTo(ring[i].X, ring[i].Y);
            }

            builder.Close();
            return;
        }

        var front = new List<SKPoint>(ring.Count);
        SKPoint previous = ToPoint(ring[^1]);
        for (int i = 0; i < ring.Count; i++)
        {
            SKPoint current = ToPoint(ring[i]);
            if (this.Contains(previous) != this.Contains(current))
            {
                front.Add(this.Cross(previous, current).Point);
            }

            if (this.Contains(current))
            {
                front.Add(current);
            }

            previous = current;
        }

        if (front.Count >= 3)
        {
            AddPolyline(builder, front);
            builder.Close();
        }
    }

    /// <summary>
    /// ひと続きの折れ線を破線で描く。カメラの前の部分だけを描き、破線の位相は元の線の始点からの距離に合わせる。
    /// </summary>
    /// <param name="canvas">描画先。</param>
    /// <param name="points">折れ線の頂点。</param>
    /// <param name="paint">線のペイント。破線の指定は、位相を合わせたものに置き換える。</param>
    /// <param name="dashOn">破線の、線の長さ。</param>
    /// <param name="dashOff">破線の、間の長さ。</param>
    /// <param name="startDistance">元の線の始点から、この折れ線の始点までの距離。</param>
    public void DrawDashedLine(SKCanvas canvas, IReadOnlyList<SKPoint> points, SKPaint paint, float dashOn, float dashOff, double startDistance)
    {
        foreach ((List<SKPoint> run, double distance) in this.Split(points))
        {
            using var builder = new SKPathBuilder();
            AddPolyline(builder, run);
            using SKPath path = builder.Detach();
            using SKPathEffect effect = SKPathEffect.CreateDash([dashOn, dashOff], (float)((startDistance + distance) % (dashOn + dashOff)));
            using SKPaint runPaint = paint.Clone();
            runPaint.PathEffect = effect;
            canvas.DrawPath(path, runPaint);
        }
    }

    /// <summary>頂点の全部がカメラの前にあるか。傾けていなければ、いつも前にある。</summary>
    public bool ContainsAll(IReadOnlyList<VectorPoint> points)
    {
        if (this.IsFlat)
        {
            return true;
        }

        for (int i = 0; i < points.Count; i++)
        {
            if (!this.Contains(ToPoint(points[i])))
            {
                return false;
            }
        }

        return true;
    }

    public static SKPoint[] ToPoints(IReadOnlyList<VectorPoint> line)
    {
        var points = new SKPoint[line.Count];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = ToPoint(line[i]);
        }

        return points;
    }

    private bool IsFlat => this.matrix.Persp0 == 0f && this.matrix.Persp1 == 0f;

    // カメラの前にある区間と、折れ線の始点から区間の始点までの距離
    private List<(List<SKPoint> Points, double Distance)> Split(IReadOnlyList<SKPoint> line)
    {
        var runs = new List<(List<SKPoint> Points, double Distance)>();
        List<SKPoint>? run = null;
        double distance = 0;
        for (int i = 1; i < line.Count; i++)
        {
            SKPoint a = line[i - 1];
            SKPoint b = line[i];
            double length = SKPoint.Distance(a, b);
            bool startsInFront = this.Contains(a);
            bool endsInFront = this.Contains(b);
            if (startsInFront || endsInFront)
            {
                if (run is null)
                {
                    (SKPoint point, double t) = startsInFront ? (a, 0) : this.Cross(a, b);
                    run = [point];
                    runs.Add((run, distance + (t * length)));
                }

                run.Add(endsInFront ? b : this.Cross(a, b).Point);
            }

            if (!endsInFront)
            {
                run = null;
            }

            distance += length;
        }

        return runs;
    }

    private (SKPoint Point, double T) Cross(SKPoint a, SKPoint b)
    {
        double from = this.Depth(a);
        double to = this.Depth(b);
        double t = (from - PerspectiveSegment.MinDepth) / (from - to);
        return (new SKPoint((float)(a.X + ((b.X - a.X) * t)), (float)(a.Y + ((b.Y - a.Y) * t))), t);
    }

    private float Depth(SKPoint point) => PerspectiveSegment.Depth(this.matrix, point);

    private static void AddPolyline(SKPathBuilder builder, List<SKPoint> points)
    {
        builder.MoveTo(points[0]);
        for (int i = 1; i < points.Count; i++)
        {
            builder.LineTo(points[i]);
        }
    }

    private static SKPoint ToPoint(VectorPoint point) => new(point.X, point.Y);
}
