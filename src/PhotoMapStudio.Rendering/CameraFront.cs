using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 傾けた描画先（<see cref="VectorViewRequest.Pitch"/>）で、線と面からカメラの後ろへ回る部分を、Skia に渡す前に切り落とす。
/// </summary>
/// <remarks>
/// Skia にもカメラの後ろを除く処理があるが、複数の輪郭を持つパス（複数の折れ線・穴のある面・破線）に、後ろへ出ていく輪郭と
/// 後ろから入ってくる輪郭が混ざると、両者がつながり、関係のない広い範囲が塗られる。切り落とした端は画像の外の遠くへ写るので、見える部分は変わらない。
/// 1 本ずつ描く破線は、Skia に任せても正しく写る。
/// </remarks>
internal readonly struct CameraFront
{
    private readonly SKMatrix matrix;

    private CameraFront(SKMatrix matrix) => this.matrix = matrix;

    /// <summary>描画先のいまの行列（タイル座標から画像への変換）で見た、カメラの前。</summary>
    public static CameraFront Of(SKCanvas canvas) => new(canvas.TotalMatrix);

    /// <summary>位置がカメラの前にあるか。</summary>
    public bool Contains(SKPoint point) => this.Depth(point) >= PerspectiveSegment.MinDepth;

    /// <summary>折れ線の、カメラの前の部分をパスに足す。</summary>
    public void AddLine(SKPathBuilder builder, IReadOnlyList<VectorPoint> line)
    {
        if (this.ContainsAll(line))
        {
            AddWholeLine(builder, line);
            return;
        }

        foreach (List<SKPoint> points in this.Split(line))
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
                front.Add(this.Cross(previous, current));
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

    /// <summary>折れ線の全体を、切り落とさずにパスに足す。</summary>
    public static void AddWholeLine(SKPathBuilder builder, IReadOnlyList<VectorPoint> line)
    {
        builder.MoveTo(line[0].X, line[0].Y);
        for (int i = 1; i < line.Count; i++)
        {
            builder.LineTo(line[i].X, line[i].Y);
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

    private bool IsFlat => this.matrix.Persp0 == 0f && this.matrix.Persp1 == 0f;

    // 折れ線のうち、カメラの前にある区間
    private List<List<SKPoint>> Split(IReadOnlyList<VectorPoint> line)
    {
        var runs = new List<List<SKPoint>>();
        List<SKPoint>? run = null;
        for (int i = 1; i < line.Count; i++)
        {
            SKPoint a = ToPoint(line[i - 1]);
            SKPoint b = ToPoint(line[i]);
            bool startsInFront = this.Contains(a);
            bool endsInFront = this.Contains(b);
            if (startsInFront || endsInFront)
            {
                if (run is null)
                {
                    run = [startsInFront ? a : this.Cross(a, b)];
                    runs.Add(run);
                }

                run.Add(endsInFront ? b : this.Cross(a, b));
            }

            if (!endsInFront)
            {
                run = null;
            }
        }

        return runs;
    }

    private SKPoint Cross(SKPoint a, SKPoint b)
    {
        double from = this.Depth(a);
        double to = this.Depth(b);
        double t = (from - PerspectiveSegment.MinDepth) / (from - to);
        return new SKPoint((float)(a.X + ((b.X - a.X) * t)), (float)(a.Y + ((b.Y - a.Y) * t)));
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
