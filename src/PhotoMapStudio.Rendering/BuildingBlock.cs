using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>画像に置いた 1 棟の建物。底面は <see cref="ViewSpace"/> の座標、高さは論理ピクセル。</summary>
internal sealed class BuildingBlock
{
    private BuildingBlock(SKPoint[][] rings, bool[][] cut, SKPoint[] hull, double bottom, double top, SKRect bounds)
    {
        this.Rings = rings;
        this.Cut = cut;
        this.Hull = hull;
        this.Bottom = bottom;
        this.Top = top;
        this.Bounds = bounds;
        this.Ground = new SKRect(hull.Min(static p => p.X), hull.Min(static p => p.Y), hull.Max(static p => p.X), hull.Max(static p => p.Y));
    }

    /// <summary><see cref="BuildingFootprint.Rings"/>。</summary>
    public SKPoint[][] Rings { get; }

    /// <summary><see cref="BuildingFootprint.Cut"/>。</summary>
    public bool[][] Cut { get; }

    /// <summary><see cref="BuildingFootprint.Hull"/>。</summary>
    public SKPoint[] Hull { get; }

    /// <summary>下端の高さ。</summary>
    public double Bottom { get; }

    /// <summary>上端の高さ。</summary>
    public double Top { get; }

    /// <summary>画像の中で占める範囲（画像の外は含まない）。</summary>
    public SKRect Bounds { get; }

    /// <summary>底面の外接矩形。</summary>
    public SKRect Ground { get; }

    /// <summary>底面の、最も手前の位置。</summary>
    public float Nearest => this.Ground.Bottom;

    /// <summary>建物を画像に置く。画像に写らなければ <see langword="null"/>。</summary>
    public static BuildingBlock? TryCreate(BuildingFootprint footprint, float scale, float dx, float dy, ViewSpace space, double pixelsPerMeter, SKRect viewport)
    {
        SKPoint Place(VectorPoint point) => space.FromGround(dx + ((double)point.X * scale), dy + ((double)point.Y * scale));

        double bottom = footprint.Bottom * pixelsPerMeter;
        double top = footprint.Top * pixelsPerMeter;
        SKPoint[] hull = Array.ConvertAll(footprint.Hull, Place);
        SKRect bounds = FindBounds(hull, bottom, top, space, viewport);
        if (!bounds.IntersectsWith(viewport))
        {
            return null;
        }

        bounds.Intersect(viewport);
        return new BuildingBlock(Array.ConvertAll(footprint.Rings, ring => Array.ConvertAll(ring, Place)), footprint.Cut, hull, bottom, top, bounds);
    }

    // 凸の底面を持つ柱なので、頂点の範囲が全体の範囲になる
    private static SKRect FindBounds(SKPoint[] hull, double bottom, double top, ViewSpace space, SKRect viewport)
    {
        var bounds = new SKRect(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        bool behind = false;
        bool front = false;
        foreach (SKPoint point in hull)
        {
            foreach (double z in (ReadOnlySpan<double>)[bottom, top])
            {
                if (space.Depth(point.Y, z) < PerspectiveSegment.MinDepth)
                {
                    behind = true;
                    continue;
                }

                front = true;
                SKPoint projected = space.Project(point, z);
                bounds = new SKRect(
                    Math.Min(bounds.Left, projected.X), Math.Min(bounds.Top, projected.Y),
                    Math.Max(bounds.Right, projected.X), Math.Max(bounds.Bottom, projected.Y));
            }
        }

        // カメラの後ろへ回る部分があると、頂点からは範囲が決まらない。画像の全体にかかるものとして扱う
        return behind && front ? viewport : bounds;
    }
}
