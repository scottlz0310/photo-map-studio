using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 1 枚の画像に写る立体の建物。奥から順に塗り重ねる順番を決め、壁と屋根を描く。
/// 作った後は変わらないので、画像を分けた帯から並行して描いてよい。
/// </summary>
internal sealed class BuildingScene
{
    // 輪郭線の太さ（論理ピクセル）
    private const float OutlineWidth = 0.6f;

    // 壁の色の段階。同じ色の壁は、まとめて塗る
    private const int WallTones = 5;

    // 地図に固定した光の向き（北西から）。回転しても、同じ壁は同じ色になる
    private static readonly (double X, double Y) Light = (-0.6, -0.8);

    private readonly ViewSpace space;
    private readonly BuildingColors colors;
    private readonly List<BuildingBlock> blocks;

    private BuildingScene(ViewSpace space, BuildingColors colors, List<BuildingBlock> blocks)
    {
        this.space = space;
        this.colors = colors;
        this.blocks = blocks;
    }

    /// <param name="tiles">建物のレイヤーと、タイル座標から北が上の画像の座標（論理ピクセル）への拡大率・位置。</param>
    /// <param name="space">画像への写し方（論理ピクセル）。</param>
    /// <param name="pixelsPerMeter">1 m の長さ（論理ピクセル）。</param>
    /// <param name="viewport">画像の範囲（論理ピクセル）。</param>
    /// <param name="colors">配色。</param>
    /// <param name="cancellationToken">キャンセルトークン。</param>
    public static BuildingScene Create(
        IEnumerable<(VectorTileLayer Layer, float Scale, float Dx, float Dy)> tiles, ViewSpace space, double pixelsPerMeter, SKRect viewport, BuildingColors colors, CancellationToken cancellationToken)
    {
        var blocks = new List<BuildingBlock>();
        foreach ((VectorTileLayer layer, float scale, float dx, float dy) in tiles)
        {
            foreach (BuildingFootprint footprint in BuildingFootprints.For(layer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (BuildingBlock.TryCreate(footprint, scale, dx, dy, space, pixelsPerMeter, viewport) is { } block)
                {
                    blocks.Add(block);
                }
            }
        }

        return new BuildingScene(space, colors, BuildingOrder.Sort(blocks, space.CameraY, cancellationToken));
    }

    /// <summary>建物を描く。キャンバスの座標は、傾ける前の論理ピクセル。</summary>
    public void Draw(SKCanvas canvas, CancellationToken cancellationToken)
    {
        SKRect clip = canvas.LocalClipBounds;
        using var fill = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
        using var outline = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = OutlineWidth, Color = this.colors.Outline, IsAntialias = true };
        foreach (BuildingBlock block in this.blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (block.Bounds.Top <= clip.Bottom && block.Bounds.Bottom >= clip.Top)
            {
                this.DrawWalls(canvas, block, fill);
                this.DrawRoof(canvas, block, fill, outline);
            }
        }
    }

    private void DrawWalls(SKCanvas canvas, BuildingBlock block, SKPaint fill)
    {
        var walls = new List<(SKPoint A, SKPoint B, int Tone)>();
        for (int r = 0; r < block.Rings.Length; r++)
        {
            SKPoint[] ring = block.Rings[r];
            for (int i = 0; i < ring.Length; i++)
            {
                SKPoint a = ring[i];
                SKPoint b = ring[(i + 1) % ring.Length];

                // 外向きの法線（外輪は時計回り、穴は逆回りなので、どちらも建物の外を向く）
                double normalX = b.Y - a.Y;
                double normalY = a.X - b.X;
                bool facesCamera = (normalX * -a.X) + (normalY * (this.space.CameraY - a.Y)) > 0;
                if (!block.Cut[r][i] && facesCamera)
                {
                    walls.Add((a, b, this.ToneOf(normalX, normalY)));
                }
            }
        }

        // へこんだ形の建物では、手前の壁が奥の壁を隠す
        walls.Sort(static (x, y) => (x.A.Y + x.B.Y).CompareTo(y.A.Y + y.B.Y));

        for (int start = 0; start < walls.Count;)
        {
            int tone = walls[start].Tone;
            using var builder = new SKPathBuilder { FillType = SKPathFillType.Winding };
            int next = start;
            for (; next < walls.Count && walls[next].Tone == tone; next++)
            {
                (SKPoint a, SKPoint b, _) = walls[next];
                this.AddFace(builder, [(a, block.Bottom), (b, block.Bottom), (b, block.Top), (a, block.Top)]);
            }

            using SKPath path = builder.Detach();
            fill.Color = this.WallColor(tone);
            canvas.DrawPath(path, fill);
            start = next;
        }
    }

    private void DrawRoof(SKCanvas canvas, BuildingBlock block, SKPaint fill, SKPaint outline)
    {
        using var roof = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
        using var edges = new SKPathBuilder();
        for (int r = 0; r < block.Rings.Length; r++)
        {
            SKPoint[] ring = block.Rings[r];
            this.AddFace(roof, [.. ring.Select(point => (point, block.Top))]);
            for (int i = 0; i < ring.Length; i++)
            {
                SKPoint a = ring[i];
                SKPoint b = ring[(i + 1) % ring.Length];
                if (!block.Cut[r][i] && this.IsInFront(a, block.Top) && this.IsInFront(b, block.Top))
                {
                    edges.MoveTo(this.space.Project(a, block.Top));
                    edges.LineTo(this.space.Project(b, block.Top));
                }
            }
        }

        using SKPath roofPath = roof.Detach();
        using SKPath edgePath = edges.Detach();
        fill.Color = this.colors.Roof;
        canvas.DrawPath(roofPath, fill);
        canvas.DrawPath(edgePath, outline);
    }

    private bool IsInFront(SKPoint point, double z) => this.space.Depth(point.Y, z) >= PerspectiveSegment.MinDepth;

    // 平らな面を、カメラの後ろへ回る部分を切り落として足す
    private void AddFace(SKPathBuilder builder, ReadOnlySpan<(SKPoint Point, double Z)> face)
    {
        bool started = false;
        void Add(SKPoint point, double z)
        {
            SKPoint projected = this.space.Project(point, z);
            if (started)
            {
                builder.LineTo(projected);
            }
            else
            {
                builder.MoveTo(projected);
                started = true;
            }
        }

        (SKPoint previous, double previousZ) = face[^1];
        double previousDepth = this.space.Depth(previous.Y, previousZ);
        foreach ((SKPoint current, double z) in face)
        {
            double depth = this.space.Depth(current.Y, z);
            if ((previousDepth >= PerspectiveSegment.MinDepth) != (depth >= PerspectiveSegment.MinDepth))
            {
                double t = (previousDepth - PerspectiveSegment.MinDepth) / (previousDepth - depth);
                Add(
                    new SKPoint((float)(previous.X + ((current.X - previous.X) * t)), (float)(previous.Y + ((current.Y - previous.Y) * t))),
                    previousZ + ((z - previousZ) * t));
            }

            if (depth >= PerspectiveSegment.MinDepth)
            {
                Add(current, z);
            }

            (previous, previousZ, previousDepth) = (current, z, depth);
        }

        if (started)
        {
            builder.Close();
        }
    }

    private int ToneOf(double normalX, double normalY)
    {
        (double x, double y) = this.space.ToGroundDirection(normalX, normalY);
        double lit = (((x * Light.X) + (y * Light.Y)) / Math.Sqrt((x * x) + (y * y))) + 1.0;
        return (int)Math.Round(lit / 2.0 * (WallTones - 1));
    }

    private SKColor WallColor(int tone)
    {
        byte Mix(byte shaded, byte lit) => (byte)(shaded + ((lit - shaded) * tone / (WallTones - 1)));
        SKColor from = this.colors.ShadedWall;
        SKColor to = this.colors.LitWall;
        return new SKColor(Mix(from.Red, to.Red), Mix(from.Green, to.Green), Mix(from.Blue, to.Blue));
    }
}
