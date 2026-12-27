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
        { "overlay", "transportation", "primary", false },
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
        using var overlay = new OpenMapTilesRoadOverlayStyle();
        IVectorMapStyle style = styleName switch { "osm" => osm, "gsi" => gsi, _ => overlay };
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

    [Theory]
    [InlineData("osm", "transportation", "path", null, 7)]
    [InlineData("osm", "transportation", "track", null, 9)]
    [InlineData("osm", "transportation", "rail", null, 12)]
    [InlineData("osm", "boundary", null, null, 11)]
    [InlineData("gsi", "AdmBdry", null, null, 9)]
    [InlineData("overlay", "transportation", "path", null, 9)]
    [InlineData("overlay", "transportation", "track", null, 9)]
    [InlineData("overlay", "transportation", "primary", "tunnel", 9)]
    public void カメラの後ろから続く破線は周期の整数倍だけ短い線と同じに描く(string styleName, string layer, string? featureClass, string? brunnel, int period)
    {
        using var osm = new OpenMapTilesStyle();
        using var gsi = new GsiVectorStyle();
        using var overlay = new OpenMapTilesRoadOverlayStyle();
        IVectorMapStyle style = styleName switch { "osm" => osm, "gsi" => gsi, _ => overlay };

        // 画面の中心から手前へ伸びる線。奥行きが 0 になるのは約 850 先なので、長い線だけがカメラの後ろから始まる
        const int Behind = 1800;
        int front = Behind - (1010 / period * period);
        SKColor[] Draw(int length) => Paint(style, layer, featureClass, polygon: false, bearing: 0,
            [[[new VectorPoint(2048, 2048 + length), new VectorPoint(2048, 2048)]]], brunnel);

        SKColor[] expected = Draw(front);
        SKColor[] actual = Draw(Behind);

        // 線と間の両方が写っていること
        IEnumerable<SKColor> center = Enumerable.Range(Height / 2, Height / 2).Select(y => expected[(y * Width) + (Width / 2)]);
        Assert.True(center.Distinct().Count() > 1);
        Assert.InRange(expected.Zip(actual).Count(static p => Difference(p.First, p.Second) > 32), 0, 10);
    }

    private static int Difference(SKColor a, SKColor b)
        => Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));

    private static SKColor[] Paint(
        IVectorMapStyle style, string layer, string? featureClass, bool polygon, double bearing, IReadOnlyList<IReadOnlyList<VectorPoint>>[] features,
        string? brunnel = null)
    {
        var properties = new Dictionary<string, object> { ["admin_level"] = 2L };
        if (featureClass is not null)
        {
            properties["class"] = featureClass;
        }

        if (brunnel is not null)
        {
            properties["brunnel"] = brunnel;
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
