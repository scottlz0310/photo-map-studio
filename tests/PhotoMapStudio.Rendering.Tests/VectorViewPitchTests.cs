using System.Collections.Concurrent;

using PhotoMapStudio.Rendering.Tests.TestSupport;
using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// <see cref="VectorViewRequest.Pitch"/>（傾き）で、地面が遠近つきで写り、注記はまっすぐのままで、必要なタイルだけを取得すること。
/// カメラの後ろへ回る線が、反転して画面に出ないこと。傾けないときは従来と同じ画像になること。
/// </summary>
public class VectorViewPitchTests
{
    private const int Zoom = 14;
    private const int TileX = 14370;
    private const int TileY = 6488;

    public static TheoryData<double, double, double, int, bool> CamerasAndDrawModes()
    {
        var data = new TheoryData<double, double, double, int, bool>();
        foreach ((double pitch, double bearing) in new[] { (30.0, 0.0), (45.0, 0.0), (45.0, 30.0), (45.0, 200.0), (60.0, -90.0) })
        {
            data.Add(pitch, bearing, 1.0, 1, false);
            data.Add(pitch, bearing, 1.5, 3, false);
            data.Add(pitch, bearing, 1.0, 3, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CamerasAndDrawModes))]
    public async Task 面と注記の位置は同じ遠近で写り注記の向きと大きさは変わらない(double pitch, double bearing, double ratio, int bands, bool parallelLabels)
    {
        var style = new CompassStyle();
        int size = (int)(200 * ratio);
        using SKBitmap image = await RenderAsync(style, size, size, pitch, bearing, ratio, bands, parallelLabels);

        // 北の印（中心から 60 論理ピクセル）の位置。カメラは中心から 300 論理ピクセル（画像の高さの 1.5 倍）離れている
        (double x, double y) = Project(0, -60, pitch, bearing, 200, 200);
        Assert.Equal(CompassStyle.North, image.GetPixel((int)(x * ratio), (int)(y * ratio)));

        (SKPoint anchor, SKMatrix canvasMatrix, SKRect viewport) = Assert.Single(style.LabelCalls);
        Assert.Equal(x, anchor.X, 0.01);
        Assert.Equal(y, anchor.Y, 0.01);

        // 注記のキャンバスには、傾きも回転も掛けない
        Assert.Equal(SKMatrix.CreateScale((float)ratio, (float)ratio), canvasMatrix);
        Assert.Equal(new SKRect(0, 0, 200, 200), viewport);
    }

    [Fact]
    public async Task 傾けないなら指定しない要求と同じ画素になる()
    {
        byte[] tile = MvtTestTile.Combine(
            MvtTestTile.CreateWater(rightEdge: 3072),
            MvtTestTile.CreateTransportation(("primary", [(100, 3900), (3200, 600)])));
        using var style = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(new MockVectorTileSource(Zoom, (_, _, _) => tile), style);
        VectorViewRequest request = CreateRequest(301, 177) with { Zoom = 14.6 };

        using VectorViewResult expected = await renderer.RenderViewAsync(request);
        using VectorViewResult actual = await renderer.RenderViewAsync(request with { Pitch = 0 });
        using SKBitmap a = SKBitmap.FromImage(expected.Image);
        using SKBitmap b = SKBitmap.FromImage(actual.Image);

        Assert.Equal(a.Bytes, b.Bytes);
    }

    [Theory]
    [InlineData(30.0, 0.0, 1920, 1000)]
    [InlineData(45.0, 0.0, 800, 600)]
    [InlineData(45.0, 30.0, 1920, 1000)]
    [InlineData(45.0, 200.0, 300, 1000)]
    [InlineData(60.0, 45.0, 800, 600)]
    public async Task 写る地面のタイルだけを過不足なく取得する(double pitch, double bearing, int width, int height)
    {
        var fetched = new ConcurrentBag<(int X, int Y)>();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(Zoom, (_, x, y) => { fetched.Add((x, y)); return MvtTestTile.CreateWater(); }), new RecordingStyle());

        using VectorViewResult result = await renderer.RenderViewAsync(CreateRequest(width, height) with { Pitch = pitch, Bearing = bearing });

        // 地面を細かく分けて画面へ写し、画像に入る点のタイルを数え上げる（中心はタイルの中央）
        const double Step = 4;
        double reach = (width + height) * 3;
        var needed = new HashSet<(int X, int Y)>();
        for (double groundY = -reach; groundY < reach; groundY += Step)
        {
            for (double groundX = -reach; groundX < reach; groundX += Step)
            {
                (double x, double y) = Project(groundX, groundY, pitch, bearing, width, height);
                if (x > 0 && x < width && y > 0 && y < height)
                {
                    needed.Add(((int)Math.Floor(TileX + 0.5 + (groundX / 256.0)), (int)Math.Floor(TileY + 0.5 + (groundY / 256.0))));
                }
            }
        }

        Assert.Subset(fetched.ToHashSet(), needed);

        // 角だけが掛かるタイルは、上の間隔では数え漏らし得る
        Assert.InRange(fetched.Count - needed.Count, 0, 3);
        Assert.Equal(fetched.Count, result.RequestedTileCount);
    }

    [Theory]
    [InlineData(45.0, 0.0, 14.3, 1.0, 1)]
    [InlineData(45.0, 30.0, 14.3, 1.5, 3)]
    [InlineData(60.0, 200.0, 14.3, 1.0, 3)]
    [InlineData(45.0, 0.0, 17.6, 1.0, 1)] // 拡大したタイルが、カメラの後ろまで続く
    [InlineData(45.0, 77.0, 19.2, 1.0, 3)]
    [InlineData(60.0, 30.0, 20.0, 1.5, 1)]
    public async Task タイルの範囲で切り抜く線は傾けても隙間も重なりもできない(double pitch, double bearing, double zoom, double ratio, int bands)
    {
        using SKBitmap image = await RenderAsync(new ClippedFillStyle(), 600, 400, pitch, bearing, ratio, bands, zoom: zoom);

        AssertFilled(image, $"pitch={pitch} bearing={bearing} zoom={zoom}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task 中心の位置と方位と傾きによらず画像に隙間も重なりもできない(int group)
    {
        // 無理数の倍数の小数部で、条件を偏りなく散らす（毎回同じ条件になる）
        for (int i = 1 + (group * 100); i <= (group + 1) * 100; i++)
        {
            double pitch = Fraction(i * Math.Sqrt(13)) * VectorViewRequest.MaxPitch;
            double bearing = Fraction(i * Math.Sqrt(2)) * 360;
            double zoom = 14 + (Fraction(i * Math.Sqrt(17)) * 6);
            int width = 40 + (int)(Fraction(i * Math.Sqrt(7)) * 260);
            int height = 40 + (int)(Fraction(i * Math.Sqrt(11)) * 260);
            double tileX = TileX + Fraction(i * Math.Sqrt(3));
            double tileY = TileY + Fraction(i * Math.Sqrt(5));

            using SKBitmap image = await RenderAsync(new ClippedFillStyle(), width, height, pitch, bearing, zoom: zoom, tileX: tileX, tileY: tileY);

            AssertFilled(image, $"i={i} pitch={pitch} bearing={bearing} zoom={zoom} size={width}x{height}");
        }

        static double Fraction(double value) => value - Math.Floor(value);
    }

    [Theory]
    [InlineData(30.0, 0.0)]
    [InlineData(45.0, 0.0)]
    [InlineData(45.0, 130.0)]
    [InlineData(60.0, 0.0)]
    public void カメラの後ろの点は画像の外の上側へ写るので点の注記は画像に出ない(double pitch, double bearing)
    {
        const float Size = 300;
        SKMatrix matrix = new ViewCamera(bearing, pitch, Size, Size).CreateMatrix(Size, Size);
        int behind = 0;
        for (float y = -20000; y <= 20000; y += 97)
        {
            for (float x = -20000; x <= 20000; x += 97)
            {
                if ((matrix.Persp0 * x) + (matrix.Persp1 * y) + matrix.Persp2 < 0)
                {
                    behind++;
                    Assert.True(matrix.MapPoint(x, y).Y < 0, $"({x}, {y})");
                }
            }
        }

        Assert.True(behind > 0);
    }

    [Fact]
    public void カメラの後ろへ続く道路の名前は見えている側に描く()
    {
        // 画像の中央から手前（下）へ、カメラの後ろまで続く道路。端をそのまま変換すると、反転して上へ続く道路になる
        using var bitmap = new SKBitmap(300, 300);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using SKTypeface face = SKTypeface.FromFamilyName("Yu Gothic UI");
        using var font = new SKFont(face, 12f);
        using var fill = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var halo = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.StrokeAndFill, StrokeWidth = 2.5f };
        SKMatrix matrix = new ViewCamera(0, 45, 300, 300).CreateMatrix(300, 300);

        bool drawn = PathLabelRenderer.Render(
            canvas, CreateRoad((150, 150), (150, 5000)), matrix, "北２丁目通り", font, fill, halo, new LabelCollisionGrid(), new SKRect(0, 0, 300, 300), "road");

        Assert.True(drawn);
        Assert.All(DarkRows(bitmap), y => Assert.InRange(y, 150, 299));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void カメラの後ろへ続く道路の盾は見えている区間の中央に置く(bool reversed)
    {
        using var bitmap = new SKBitmap(300, 300);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var font = new SKFont(SKTypeface.Default, 9f);
        VectorTileFeature road = reversed ? CreateRoad((150, 5000), (150, 150)) : CreateRoad((150, 150), (150, 5000));
        var tile = new VectorTile { Layers = [new VectorTileLayer { Name = "transportation_name", Features = [road] }] };
        SKMatrix matrix = new ViewCamera(0, 45, 300, 300).CreateMatrix(300, 300);

        OpenMapTilesRoadSymbols.RenderShields(canvas, tile, matrix, 14, new LabelCollisionGrid(), new SKRect(0, 0, 300, 300), font, CancellationToken.None);

        // 見えている区間は、画像の中央から下端まで
        List<int> rows = DarkRows(bitmap);
        Assert.NotEmpty(rows);
        Assert.InRange((rows.Min() + rows.Max()) / 2.0, 215, 230);
    }

    [Fact]
    public void 全体がカメラの後ろにある線分は変換しない()
    {
        SKMatrix matrix = new ViewCamera(0, 45, 300, 300).CreateMatrix(300, 300);

        Assert.False(PerspectiveSegment.TryMap(matrix, new VectorPoint(0, 2000), new VectorPoint(300, 3000), out _, out _));
        Assert.True(PerspectiveSegment.TryMap(SKMatrix.Identity, new VectorPoint(0, 2000), new VectorPoint(300, 3000), out SKPoint from, out SKPoint to));
        Assert.Equal(new SKPoint(0, 2000), from);
        Assert.Equal(new SKPoint(300, 3000), to);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(60.1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task 範囲の外の傾きは引数の例外にする(double pitch)
        => await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RenderAsync(new CompassStyle(), 100, 100, pitch));

    /// <summary>
    /// 地面の位置（中心からの東・南の距離）が写る画像の位置を、製品のコードとは別に、3 次元の座標から求める。カメラの後ろは画像の外にする。
    /// </summary>
    private static (double X, double Y) Project(double east, double south, double pitch, double bearing, double width, double height)
    {
        (double bearingSin, double bearingCos) = Math.SinCos(bearing * Math.PI / 180.0);
        (double pitchSin, double pitchCos) = Math.SinCos(pitch * Math.PI / 180.0);
        double right = (east * bearingCos) + (south * bearingSin);
        double toward = (south * bearingCos) - (east * bearingSin);
        double distance = height * 1.5;
        double depth = distance - (toward * pitchSin);
        return depth <= 0
            ? (double.NaN, double.NaN)
            : ((width / 2.0) + (right * distance / depth), (height / 2.0) + (toward * pitchCos * distance / depth));
    }

    private static async Task<SKBitmap> RenderAsync(
        IVectorMapStyle style, int width, int height, double pitch, double bearing = 0, double ratio = 1.0, int bands = 1, bool parallelLabels = false,
        double zoom = Zoom, double tileX = TileX + 0.5, double tileY = TileY + 0.5)
    {
        var renderer = new VectorMapRenderer(new MockVectorTileSource(Zoom, (_, _, _) => MvtTestTile.CreateWater()), style);
        VectorViewRequest request = CreateRequest(width, height, tileX, tileY) with
        {
            Zoom = zoom + Math.Log2(ratio),
            PixelRatio = ratio,
            Bearing = bearing,
            Pitch = pitch,
            BandCount = bands,
            ParallelLabels = parallelLabels,
        };
        using VectorViewResult result = await renderer.RenderViewAsync(request).ConfigureAwait(false);
        return SKBitmap.FromImage(result.Image);
    }

    /// <summary>タイルの座標（小数）を中心にした要求。既定はタイル（<see cref="TileX"/>, <see cref="TileY"/>）の中央。</summary>
    private static VectorViewRequest CreateRequest(int width, int height, double tileX = TileX + 0.5, double tileY = TileY + 0.5)
    {
        double n = 1 << Zoom;
        double longitude = (tileX / n * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * tileY / n)))) * 180.0 / Math.PI;
        return new VectorViewRequest(latitude, longitude, Zoom, width, height);
    }

    private static VectorTileFeature CreateRoad(params (int X, int Y)[] points)
        => new()
        {
            GeometryType = VectorGeometryType.LineString,
            Properties = new Dictionary<string, object> { ["class"] = "trunk", ["route_1_network"] = "JP:national", ["route_1_ref"] = "1" },
            GeometryParts = [[.. points.Select(static p => new VectorPoint(p.X, p.Y))]],
        };

    private static List<int> DarkRows(SKBitmap bitmap)
        => [.. Enumerable.Range(0, bitmap.Height).Where(y => Enumerable.Range(0, bitmap.Width).Any(x => bitmap.GetPixel(x, y).Red < 150))];

    private static void AssertFilled(SKBitmap image, string condition)
    {
        SKColor expected = image.GetPixel(image.Width / 2, image.Height / 2);
        int different = image.Pixels.Count(pixel => pixel != expected);
        Assert.True(expected.Alpha != 0 && different == 0, $"{condition}: {different} 画素が欠けるか重なっている");
    }
}
