using System.Collections.Concurrent;

using PhotoMapStudio.Rendering.Tests.TestSupport;
using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// <see cref="VectorViewRequest.Bearing"/>（画像の上にする方位）で、地図が画像の中心を軸に回り、注記はまっすぐのままで、
/// 必要なタイルだけを取得すること。回転しないときは従来と同じ画像になること。
/// </summary>
public class VectorViewBearingTests
{
    private const int Zoom = 14;
    private const int TileX = 14370;
    private const int TileY = 6488;

    // 中心から見て北・東・南・西にある印の色
    private static readonly SKColor North = new(200, 0, 0);
    private static readonly SKColor East = new(0, 200, 0);
    private static readonly SKColor South = new(0, 0, 200);
    private static readonly SKColor West = new(200, 200, 0);

    public static TheoryData<double, double, int, bool> BearingsAndDrawModes()
    {
        var data = new TheoryData<double, double, int, bool>();
        foreach (double bearing in new[] { 30.0, 45.0, 90.0, 200.0, -30.0 })
        {
            data.Add(bearing, 1.0, 1, false);
            data.Add(bearing, 1.5, 3, false);
            data.Add(bearing, 1.0, 3, true);
        }

        return data;
    }

    [Theory]
    [InlineData(0.0, "N")]
    [InlineData(90.0, "E")]
    [InlineData(180.0, "S")]
    [InlineData(270.0, "W")]
    [InlineData(-90.0, "W")]
    [InlineData(450.0, "E")]
    public async Task 指定した方位が画像の上になる(double bearing, string expected)
    {
        using SKBitmap image = await RenderAsync(new CompassStyle(), 200, 200, bearing);

        SKColor color = expected switch { "N" => North, "E" => East, "S" => South, _ => West };
        Assert.Equal(color, image.GetPixel(100, 40));
    }

    [Theory]
    [MemberData(nameof(BearingsAndDrawModes))]
    public async Task 面と注記の位置は同じだけ回り注記の向きは変わらない(double bearing, double ratio, int bands, bool parallelLabels)
    {
        var style = new CompassStyle();
        int size = (int)(200 * ratio);
        using SKBitmap image = await RenderAsync(style, size, size, bearing, ratio, bands, parallelLabels);

        // 北の印（中心から 60 論理ピクセル）は、方位の分だけ反時計回りに回った位置にある
        double radians = bearing * Math.PI / 180.0;
        double x = 100 - (60 * Math.Sin(radians));
        double y = 100 - (60 * Math.Cos(radians));
        Assert.Equal(North, image.GetPixel((int)(x * ratio), (int)(y * ratio)));

        (SKPoint anchor, SKMatrix canvasMatrix, SKRect viewport) = Assert.Single(style.LabelCalls);
        Assert.Equal(x, anchor.X, 0.01);
        Assert.Equal(y, anchor.Y, 0.01);

        // 注記のキャンバスは回さない（回すと文字が傾く）
        Assert.Equal(0f, canvasMatrix.SkewX);
        Assert.Equal(0f, canvasMatrix.SkewY);
        Assert.Equal((float)ratio, canvasMatrix.ScaleX, 1e-5f);
        Assert.Equal(new SKRect(0, 0, 200, 200), viewport);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(360.0)]
    [InlineData(-720.0)]
    public async Task 北が上なら指定しない要求と同じ画素になる(double bearing)
    {
        byte[] tile = MvtTestTile.Combine(
            MvtTestTile.CreateWater(rightEdge: 3072),
            MvtTestTile.CreateTransportation(("primary", [(100, 3900), (3200, 600)])));
        using var style = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(new MockVectorTileSource(Zoom, (_, _, _) => tile), style);
        VectorViewRequest request = CreateRequest(301, 177) with { Zoom = 14.6 };

        using VectorViewResult expected = await renderer.RenderViewAsync(request);
        using VectorViewResult actual = await renderer.RenderViewAsync(request with { Bearing = bearing });
        using SKBitmap a = SKBitmap.FromImage(expected.Image);
        using SKBitmap b = SKBitmap.FromImage(actual.Image);

        Assert.Equal(a.Bytes, b.Bytes);
    }

    [Theory]
    [InlineData(15.0, 800, 600)]
    [InlineData(30.0, 1920, 1000)]
    [InlineData(45.0, 800, 600)]
    [InlineData(90.0, 1000, 300)]
    [InlineData(200.0, 1000, 300)]
    [InlineData(60.0, 300, 1000)]
    [InlineData(90.0, 300, 1000)]
    public async Task 回転した画像に入るタイルだけを過不足なく取得する(double bearing, int width, int height)
    {
        var fetched = new ConcurrentBag<(int X, int Y)>();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(Zoom, (_, x, y) => { fetched.Add((x, y)); return MvtTestTile.CreateWater(); }), new RecordingStyle());

        using VectorViewResult result = await renderer.RenderViewAsync(CreateRequest(width, height) with { Bearing = bearing });

        // 画像の各画素を地面へ戻して、必要なタイルを数え上げる（中心はタイルの中央）
        (double sin, double cos) = Math.SinCos(bearing * Math.PI / 180.0);
        var needed = new HashSet<(int X, int Y)>();
        for (double y = 0.5; y < height; y++)
        {
            for (double x = 0.5; x < width; x++)
            {
                double dx = x - (width / 2.0);
                double dy = y - (height / 2.0);
                needed.Add((
                    (int)Math.Floor(TileX + 0.5 + (((dx * cos) - (dy * sin)) / 256.0)),
                    (int)Math.Floor(TileY + 0.5 + (((dx * sin) + (dy * cos)) / 256.0))));
            }
        }

        Assert.Subset(fetched.ToHashSet(), needed);

        // 画素の中心に掛からない、角だけのタイルは余分に取り得る
        Assert.InRange(fetched.Count - needed.Count, 0, 2);
        Assert.Equal(fetched.Count, result.RequestedTileCount);
    }

    [Theory]
    [InlineData(30.0, 1.0, 1)]
    [InlineData(45.0, 1.0, 3)]
    [InlineData(90.0, 1.5, 1)]
    [InlineData(200.0, 1.5, 3)]
    [InlineData(37.0, 1.25, 1)]
    public async Task タイルの範囲で切り抜く線は回転しても隙間も重なりもできない(double bearing, double ratio, int bands)
    {
        // 各タイルの範囲を超えて半透明で塗るので、隙間は背景のまま、重なりは濃くなる
        using SKBitmap image = await RenderAsync(new ClippedFillStyle(), 600, 400, bearing, ratio, bands, zoom: 14.3);

        SKColor expected = image.GetPixel(300, 200);
        Assert.NotEqual(0, expected.Alpha);
        Assert.All(image.Pixels, pixel => Assert.Equal(expected, pixel));
    }

    [Theory]
    [InlineData(15.0, 1127.501, 1098.501, 256, 256, 1)]
    [InlineData(15.0, 1127.501, 1098.501, 256, 256, 3)]
    [InlineData(-15.0, 1127.499, 1098.499, 256, 256, 1)]
    public async Task タイルの境界を丸めて切り抜いても画像の端の画素は欠けない(double bearing, double centerX, double centerY, int width, int height, int bands)
    {
        // 切り抜きの範囲は整数の画素に丸めるので、丸める前は画像の外にあるタイルが、端の画素を受け持つことがある
        using SKBitmap image = await RenderClippedFillAsync(bearing, centerX, centerY, width, height, bands);

        AssertFilled(image, $"bearing={bearing} center=({centerX}, {centerY})");
    }

    [Theory]
    [InlineData(90.0, 1152.0, 1152.0, false, false)] // 画像がタイル 1 枚とちょうど重なる
    [InlineData(90.0, 1152.0, 1152.0, true, false)]
    [InlineData(180.0, 1152.0, 1152.0, false, false)]
    [InlineData(180.0, 1152.0, 1152.0, true, false)]
    [InlineData(15.0, 1127.501, 1098.501, false, false)] // 丸めた切り抜きの範囲だけが、画像の右端に掛かる
    [InlineData(15.0, 1127.501, 1098.501, true, true)]
    public async Task 丸めた範囲だけが画像に入る隣のタイルは線を切り抜くスタイルのときだけ取得する(
        double bearing, double centerX, double centerY, bool clipsLines, bool fetchesRightNeighbor)
    {
        var fetched = new ConcurrentBag<(int X, int Y)>();
        IVectorMapStyle style = clipsLines ? new ClippedFillStyle() : new RecordingStyle();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(Zoom, (_, x, y) => { fetched.Add((x, y)); return MvtTestTile.CreateWater(); }), style);

        using VectorViewResult result = await renderer.RenderViewAsync(CreateLowZoomRequest(centerX, centerY, 256, 256) with { Bearing = bearing });

        Assert.Contains((4, 4), fetched);
        Assert.Equal(fetchesRightNeighbor, fetched.Contains((5, 4)));
        if (bearing % 90 == 0)
        {
            Assert.Single(fetched);
        }
    }

    [Fact]
    public async Task タイルの境界に対する中心の位置と方位によらず画像の端の画素は欠けない()
    {
        // 無理数の倍数の小数部で、条件を偏りなく散らす（毎回同じ条件になる）
        for (int i = 1; i <= 400; i++)
        {
            double bearing = Fraction(i * Math.Sqrt(2)) * 360;
            double centerX = 1024 + (Fraction(i * Math.Sqrt(3)) * 256);
            double centerY = 1024 + (Fraction(i * Math.Sqrt(5)) * 256);
            int width = 40 + (int)(Fraction(i * Math.Sqrt(7)) * 260);
            int height = 40 + (int)(Fraction(i * Math.Sqrt(11)) * 260);

            using SKBitmap image = await RenderClippedFillAsync(bearing, centerX, centerY, width, height, bands: 1);

            AssertFilled(image, $"bearing={bearing} center=({centerX}, {centerY}) size={width}x{height}");
        }

        static double Fraction(double value) => value - Math.Floor(value);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task 有限でない方位は引数の例外にする(double bearing)
        => await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RenderAsync(new CompassStyle(), 100, 100, bearing));

    private static async Task<SKBitmap> RenderAsync(
        IVectorMapStyle style, int width, int height, double bearing, double ratio = 1.0, int bands = 1, bool parallelLabels = false, double zoom = Zoom)
    {
        var renderer = new VectorMapRenderer(new MockVectorTileSource(Zoom, (_, _, _) => MvtTestTile.CreateWater()), style);
        VectorViewRequest request = CreateRequest(width, height) with
        {
            Zoom = zoom + Math.Log2(ratio),
            PixelRatio = ratio,
            Bearing = bearing,
            BandCount = bands,
            ParallelLabels = parallelLabels,
        };
        using VectorViewResult result = await renderer.RenderViewAsync(request).ConfigureAwait(false);
        return SKBitmap.FromImage(result.Image);
    }

    private static async Task<SKBitmap> RenderClippedFillAsync(double bearing, double centerX, double centerY, int width, int height, int bands)
    {
        var renderer = new VectorMapRenderer(new MockVectorTileSource(Zoom, (_, _, _) => MvtTestTile.CreateWater()), new ClippedFillStyle());

        using VectorViewResult result = await renderer.RenderViewAsync(
            CreateLowZoomRequest(centerX, centerY, width, height) with { Bearing = bearing, BandCount = bands }).ConfigureAwait(false);
        return SKBitmap.FromImage(result.Image);
    }

    /// <summary>ズーム 3 の世界ピクセル座標で中心を指定した要求。</summary>
    private static VectorViewRequest CreateLowZoomRequest(double centerX, double centerY, int width, int height)
    {
        const int LowZoom = 3;
        const double WorldSize = 256 << LowZoom;
        double longitude = (centerX / WorldSize * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * centerY / WorldSize)))) * 180.0 / Math.PI;
        return new VectorViewRequest(latitude, longitude, LowZoom, width, height);
    }

    private static void AssertFilled(SKBitmap image, string condition)
    {
        SKColor expected = image.GetPixel(image.Width / 2, image.Height / 2);
        int different = image.Pixels.Count(pixel => pixel != expected);
        Assert.True(expected.Alpha != 0 && different == 0, $"{condition}: {different} 画素が欠けるか重なっている");
    }

    /// <summary>タイル（<see cref="TileX"/>, <see cref="TileY"/>）の中央を中心にした要求。</summary>
    private static VectorViewRequest CreateRequest(int width, int height)
    {
        double n = 1 << Zoom;
        double longitude = ((TileX + 0.5) / n * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * (TileY + 0.5) / n)))) * 180.0 / Math.PI;
        return new VectorViewRequest(latitude, longitude, Zoom, width, height);
    }

    /// <summary>中心から見て東西南北に印の面を描き、北の印の位置を注記として記録するスタイル。中心のタイルだけを使う。</summary>
    private sealed class CompassStyle : IVectorMapStyle
    {
        // タイルの中央から 60 論理ピクセル（ズーム 14 では、タイルの 1 画素が 1/16 論理ピクセル）
        private const float Center = 2048;
        private const float Distance = 60 * 16;
        private const float HalfSize = 12 * 16;

        public ConcurrentBag<(SKPoint Anchor, SKMatrix CanvasMatrix, SKRect Viewport)> LabelCalls { get; } = [];

        public string StyleId => "compass";

        public SKColor BackgroundColor => SKColors.White;

        public void RenderPolygons(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
        {
            DrawMark(canvas, 0, -Distance, North);
            DrawMark(canvas, Distance, 0, East);
            DrawMark(canvas, 0, Distance, South);
            DrawMark(canvas, -Distance, 0, West);
        }

        public void RenderLines(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
        {
        }

        public void RenderLabels(SKCanvas canvas, VectorTile tile, SKMatrix tileToCanvasMatrix, int zoom, LabelCollisionGrid collisionGrid, SKRect viewport, CancellationToken cancellationToken)
        {
            SKPoint center = tileToCanvasMatrix.MapPoint(new SKPoint(Center, Center));
            if (SKPoint.Distance(center, new SKPoint(viewport.MidX, viewport.MidY)) < 1f)
            {
                this.LabelCalls.Add((tileToCanvasMatrix.MapPoint(new SKPoint(Center, Center - Distance)), canvas.TotalMatrix, viewport));
            }
        }

        private static void DrawMark(SKCanvas canvas, float x, float y, SKColor color)
        {
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(new SKRect(Center + x - HalfSize, Center + y - HalfSize, Center + x + HalfSize, Center + y + HalfSize), paint);
        }
    }

    /// <summary>線の描画で、タイルの範囲より広く半透明で塗るスタイル。</summary>
    private sealed class ClippedFillStyle : IVectorMapStyle
    {
        public string StyleId => "clipped-fill";

        public SKColor BackgroundColor => SKColors.Transparent;

        public bool ClipsLinesToTile => true;

        public void RenderPolygons(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
        {
        }

        public void RenderLines(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
        {
            using var paint = new SKPaint { Color = new SKColor(255, 0, 0, 128) };
            canvas.DrawRect(new SKRect(-1000, -1000, 5096, 5096), paint);
        }

        public void RenderLabels(SKCanvas canvas, VectorTile tile, SKMatrix tileToCanvasMatrix, int zoom, LabelCollisionGrid collisionGrid, SKRect viewport, CancellationToken cancellationToken)
        {
        }
    }
}
