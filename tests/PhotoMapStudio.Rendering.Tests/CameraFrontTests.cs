using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// 傾けた地図で、カメラの後ろへ回る線と面が、画面の関係のない所に出ないこと（<see cref="CameraFront"/>）。
/// 複数の輪郭をまとめた地物を、輪郭ごとに分けた地物と同じに描くことで確かめる。
/// </summary>
public class CameraFrontTests
{
    private const int Width = 600;
    private const int Height = 400;

    public static TheoryData<string, string, string?, bool> Layers() => new()
    {
        // 実線、破線（枕木・小道・林道・索道・境界）、面
        { "osm", "transportation", "rail", false },
        { "osm", "transportation", "primary", false },
        { "osm", "transportation", "footway", false },
        { "osm", "transportation", "track", false },
        { "osm", "transportation", "aerialway", false },
        { "osm", "boundary", null, false },
        { "osm", "waterway", "river", false },
        { "osm", "water", null, true },
        { "osm", "landcover", "wood", true },
        { "gsi", "RailCL", null, false },
        { "gsi", "AdmBdry", null, false },
        { "gsi", "WA", null, true },
    };

    [Theory]
    [MemberData(nameof(Layers))]
    public void まとめた地物は輪郭ごとに分けた地物と同じに描く(string styleName, string layer, string? featureClass, bool polygon)
    {
        using var osm = new OpenMapTilesStyle();
        using var gsi = new GsiVectorStyle();
        IVectorMapStyle style = styleName == "osm" ? osm : gsi;
        var random = new Scatter();
        int painted = 0;
        for (int i = 0; i < 12; i++)
        {
            // タイルの大きさの範囲へ散らす。画面はその中央付近だけなので、多くはカメラの後ろへ回る
            IReadOnlyList<VectorPoint>[] parts = [.. Enumerable.Range(0, 8).Select<int, IReadOnlyList<VectorPoint>>(part => polygon ? CreateRing(random, part) : CreateLine(random, part))];
            double bearing = random.NextDouble() * 360;

            SKColor[] together = Paint(style, layer, featureClass, polygon, bearing, [parts]);
            SKColor[] separate = Paint(style, layer, featureClass, polygon, bearing, [.. parts.Select(static part => new[] { part })]);

            painted += separate.Count(static pixel => pixel != SKColors.Magenta);
            int different = together.Zip(separate).Count(static p => Difference(p.First, p.Second) > 96);

            // 半透明の線が重なる所などのわずかな違いは許す
            Assert.InRange(different, 0, 100);
        }

        Assert.True(painted > 1000, $"painted={painted}");
    }

    [Fact]
    public void 破線の位相は見えない始点からの距離に合わせる()
    {
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        canvas.Concat(new ViewCamera(0, 45, Width, Height).CreateMatrix(Width, Height));
        using var paint = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 6 };

        // カメラの後ろ（手前）の y = 2000 から、画面の中央の y = 200 まで。中央の手前 100 が線、その手前 100 が間になる
        CameraFront.Of(canvas).DrawDashedLine(canvas, [new SKPoint(300, 2000), new SKPoint(300, 200)], paint, 100, 100, startDistance: 100);

        SKMatrix matrix = new ViewCamera(0, 45, Width, Height).CreateMatrix(Width, Height);
        Assert.Equal(SKColors.Black, PixelAt(new SKPoint(300, 250)));
        Assert.Equal(SKColors.White, PixelAt(new SKPoint(300, 350)));

        SKColor PixelAt(SKPoint ground)
        {
            SKPoint point = matrix.MapPoint(ground);
            return bitmap.GetPixel((int)point.X, (int)point.Y);
        }
    }

    private static int Difference(SKColor a, SKColor b)
        => Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));

    private static SKColor[] Paint(
        IVectorMapStyle style, string layer, string? featureClass, bool polygon, double bearing, IReadOnlyList<IReadOnlyList<VectorPoint>>[] features)
    {
        var properties = new Dictionary<string, object> { ["admin_level"] = 2L };
        if (featureClass is not null)
        {
            properties["class"] = featureClass;
        }

        var tile = new VectorTile
        {
            Layers =
            [
                new VectorTileLayer
                {
                    Name = layer,
                    Features = [.. features.Select(parts => new VectorTileFeature
                    {
                        GeometryType = polygon ? VectorGeometryType.Polygon : VectorGeometryType.LineString,
                        Properties = properties,
                        GeometryParts = parts,
                    })],
                },
            ],
        };
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Magenta);
        canvas.Concat(new ViewCamera(bearing, 45, Width, Height).CreateMatrix(Width, Height));
        canvas.Translate((Width / 2f) - 2048, (Height / 2f) - 2048);
        if (polygon)
        {
            style.RenderPolygons(canvas, tile, 1f, 18, CancellationToken.None);
        }
        else
        {
            style.RenderLines(canvas, tile, 1f, 18, CancellationToken.None);
        }

        return bitmap.Pixels;
    }

    // 画面の近くから外へ伸びる折れ線。1 本おきに逆向きにする。後ろへ出ていく線と、後ろから入ってくる線が混ざると、Skia は両者をつなぐ
    private static List<VectorPoint> CreateLine(Scatter random, int part)
    {
        double x = 1700 + (random.NextDouble() * 700);
        double y = 1700 + (random.NextDouble() * 700);
        double direction = random.NextDouble() * Math.Tau;
        var points = new List<VectorPoint>();
        for (int i = 0; i < 8; i++)
        {
            points.Add(new VectorPoint((int)x, (int)y));
            direction += (random.NextDouble() - 0.5) * 0.5;
            x += Math.Cos(direction) * 300;
            y += Math.Sin(direction) * 300;
        }

        if (part % 2 == 1)
        {
            points.Reverse();
        }

        return points;
    }

    // 中心の近くから外へ放射状に伸びる、互いに重ならない細長い四角形。1 つおきに、外側の頂点から始める
    private static VectorPoint[] CreateRing(Scatter random, int part)
    {
        (double sin, double cos) = Math.SinCos((part + (random.NextDouble() * 0.4)) * Math.Tau / 8);
        VectorPoint At(double along, double across)
            => new((int)(2048 + (cos * along) - (sin * across)), (int)(2048 + (sin * along) + (cos * across)));
        return part % 2 == 1
            ? [At(1900, 0), At(1900, 12), At(60, 12), At(60, 0)]
            : [At(60, 0), At(1900, 0), At(1900, 12), At(60, 12)];
    }

    /// <summary>毎回同じ並びの、散らばった 0 以上 1 未満の値。</summary>
    private sealed class Scatter
    {
        private int count;

        public double NextDouble()
        {
            double value = Math.Sin(++this.count) * 43758.5453;
            return value - Math.Floor(value);
        }
    }
}
