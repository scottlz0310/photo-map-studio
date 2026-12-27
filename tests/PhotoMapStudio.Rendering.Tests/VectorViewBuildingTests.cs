using System.Collections.Concurrent;

using PhotoMapStudio.Rendering.Tests.TestSupport;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary><see cref="VectorViewRequest.ExtrudeBuildings"/> で、建物が高さのある立体として正しい位置に描かれること。</summary>
public class VectorViewBuildingTests
{
    private const int TileZoom = 14;
    private const int TileX = 14370;
    private const int TileY = 6488;
    private const int Width = 400;
    private const int Height = 300;

    private static readonly SKColor Roof = new(0xE8, 0xE2, 0xD8);
    private static readonly SKColor Background = new(0xEB, 0xE8, 0xE1);
    private static readonly SKColor Water = new(0xA0, 0xC8, 0xF0);

    // タイルの中央（画像の中心）に建つ、1 辺 100 論理ピクセル（ズーム 17 で 200 タイル座標）・高さ 60 m の建物
    private static readonly byte[] CenterBuilding = MvtTestTile.CreateBuildings((0, 60, Box(1948, 1948, 2148, 2148)));

    [Theory]
    [InlineData(45.0, 0.0, 1.0, 1, false)]
    [InlineData(45.0, 30.0, 1.0, 3, true)]
    [InlineData(30.0, 200.0, 1.5, 1, false)]
    [InlineData(60.0, -75.0, 1.5, 4, true)]
    public async Task 屋根は高さの分だけ上に写り壁がその下をふさぐ(double pitch, double bearing, double ratio, int bands, bool parallelLabels)
    {
        using SKBitmap image = await RenderAsync(CenterBuilding, pitch, bearing, ratio, bands, parallelLabels);

        double height = 60 * PixelsPerMeter(17);
        (double roofX, double roofY) = Project(0, 0, height, pitch, bearing);
        Assert.Equal(Roof, Pixel(image, roofX, roofY, ratio));

        // 屋根の手前の縁より少し下は、壁
        double front = Enumerable.Range(0, 4).Select(i => Project(i is 0 or 3 ? -50 : 50, i < 2 ? -50 : 50, height, pitch, bearing).Y).Max();
        SKColor wall = Pixel(image, WallX(pitch, bearing, height), front + 4, ratio);
        Assert.NotEqual(Roof, wall);
        Assert.NotEqual(Background, wall);
        Assert.True(wall.Red < Roof.Red, $"{wall}");
    }

    [Theory]
    [InlineData(0.0, 17.0, true)] // 真上
    [InlineData(45.0, 16.99, true)] // 低いズーム
    [InlineData(45.0, 17.0, false)] // 指定しない
    public async Task 対象でなければ建物を立体にしない要求と同じ画素になる(double pitch, double zoom, bool extrude)
    {
        using SKBitmap expected = await RenderAsync(CenterBuilding, pitch, zoom: zoom, extrude: false);
        using SKBitmap actual = await RenderAsync(CenterBuilding, pitch, zoom: zoom, extrude: extrude);

        Assert.Equal(expected.Bytes, actual.Bytes);
    }

    [Fact]
    public async Task 画素密度を上げても論理ズームで判定する()
    {
        // 物理ズームは 17.5 だが、論理ズームは 16.5
        using SKBitmap expected = await RenderAsync(CenterBuilding, 45, ratio: 2, zoom: 16.5, extrude: false);
        using SKBitmap actual = await RenderAsync(CenterBuilding, 45, ratio: 2, zoom: 16.5);

        Assert.Equal(expected.Bytes, actual.Bytes);
    }

    [Fact]
    public async Task 対応しないスタイルでは何も変わらない()
    {
        using SKBitmap expected = await RenderAsync(MvtTestTile.CreateWater(3000), 45, style: new CompassStyle(), extrude: false);
        using SKBitmap actual = await RenderAsync(MvtTestTile.CreateWater(3000), 45, style: new CompassStyle());

        Assert.Equal(expected.Bytes, actual.Bytes);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(5, true)]
    public async Task 建物は面と線を隠す(int bands, bool parallelLabels)
    {
        byte[] tile = MvtTestTile.Combine(MvtTestTile.CreateWater(), MvtTestTile.CreateTransportation(("motorway", [(0, 2048), (4096, 2048)])), CenterBuilding);
        using SKBitmap image = await RenderAsync(tile, 45, bands: bands, parallelLabels: parallelLabels);

        double height = 60 * PixelsPerMeter(17);
        (double x, double y) = Project(0, 0, height, 45, 0);
        Assert.Equal(Roof, Pixel(image, x, y));
        Assert.Equal(Water, Pixel(image, 20, 280));
    }

    [Theory]
    [InlineData(2048u)]
    [InlineData(8192u)]
    public async Task 先頭のレイヤーと建物のレイヤーの座標の細かさが違っても同じ位置に写る(uint extent)
    {
        int Scale(int value) => (int)(value * extent / 4096);
        byte[] scaled = MvtTestTile.CreateBuildings(extent, (0, 60, Box(Scale(1948), Scale(1948), Scale(2148), Scale(2148))));
        using SKBitmap expected = await RenderAsync(MvtTestTile.Combine(MvtTestTile.CreateWater(), CenterBuilding), 45, 30);
        using SKBitmap actual = await RenderAsync(MvtTestTile.Combine(MvtTestTile.CreateWater(), scaled), 45, 30);

        (double x, double y) = Project(0, 0, 60 * PixelsPerMeter(17), 45, 30);
        Assert.Equal(Roof, Pixel(actual, x, y));
        Assert.Equal(expected.Pixels.Count(static p => p == Roof), actual.Pixels.Count(static p => p == Roof), 20.0);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(20.0)]
    [InlineData(-90.0)]
    public async Task タイルをまたぐ建物に境目の壁は出ない(double bearing)
    {
        // 左右のタイルが、境界の外側 64 まで建物の続きを持ち、そこで切られている。中心はタイルの境界
        byte[] left = MvtTestTile.CreateBuildings((0, 60, Box(3996, 1948, 4160, 2148)));
        byte[] right = MvtTestTile.CreateBuildings((0, 60, Box(-64, 1948, 100, 2148)));
        using SKBitmap split = await RenderAsync((x, _) => x < TileX ? left : right, 45, bearing, tileX: TileX);
        using SKBitmap whole = await RenderAsync(CenterBuilding, 45, bearing);

        // タイルの境界に重なる屋根と、手前の壁のアンチエイリアスだけがわずかに違う
        int different = split.Pixels.Zip(whole.Pixels).Count(static p => Math.Abs(p.First.Red - p.Second.Red) > 12);
        Assert.True(different <= 20, $"{different} 画素が違う");
    }

    [Fact]
    public async Task タイルの切り口は隣のタイルに続きがなくても壁にしない()
    {
        // 上のタイルが境界の外側 64 まで持つ建物。下のタイルには水だけがあり、手前を向く切り口は、壁なら水の上に出る
        byte[] top = MvtTestTile.Combine(MvtTestTile.CreateWater(), MvtTestTile.CreateBuildings((0, 60, Box(1948, 3996, 2148, 4160))));
        using SKBitmap image = await RenderAsync((_, y) => y < TileY ? top : MvtTestTile.CreateWater(), 45, tileY: TileY);

        (double x, double y) = Project(0, 32, 30 * PixelsPerMeter(17), 45, 0);
        Assert.Equal(Water, Pixel(image, x, y));
    }

    [Theory]
    [InlineData(19.0, 0.0)]
    [InlineData(20.0, 30.0)]
    [InlineData(20.0, 180.0)]
    public async Task カメラの後ろへ続く低い建物は反転して奥に写らない(double zoom, double bearing)
    {
        double scale = 256 * Math.Pow(2, zoom - TileZoom) / 4096;
        (double sin, double cos) = Math.SinCos(bearing * Math.PI / 180);
        (int, int) Point(double right, double toward) => ((int)(2048 + (((right * cos) - (toward * sin)) / scale)), (int)(2048 + (((right * sin) + (toward * cos)) / scale)));
        byte[] tile = MvtTestTile.Combine(
            MvtTestTile.CreateWater(),
            MvtTestTile.CreateBuildings((0, 10, [Point(-2000, 40), Point(-60, 40), Point(-60, 2000), Point(-2000, 2000)])));

        using SKBitmap image = await RenderAsync(tile, 45, bearing, zoom: zoom);

        for (int x = 0; x < Width; x += 10)
        {
            Assert.Equal(Water, Pixel(image, x, 5));
        }

        Assert.Equal(Roof, Pixel(image, 20, Height - 20));
    }

    [Fact]
    public async Task 画像の下の外の高い建物が写りそのタイルも取得する()
    {
        // 画像の下端のすぐ外（下のタイル）に建つ 200 m の建物。地面だけなら、下のタイルは画像に入らない
        byte[] tall = MvtTestTile.CreateBuildings((0, 200, Box(0, 4, 4096, 60)));
        double below = Height / 2.0 / ((Math.Cos(Math.PI / 4) + (Math.Sin(Math.PI / 4) / 3)) * 2048);
        double tileY = TileY + 1 - below - 0.002;
        var fetched = new ConcurrentBag<int>();
        byte[] Fetch(int x, int y)
        {
            fetched.Add(y);
            return y > TileY ? tall : MvtTestTile.CreateWater();
        }

        using SKBitmap flat = await RenderAsync(Fetch, 45, extrude: false, tileY: tileY);
        Assert.DoesNotContain(TileY + 1, fetched);
        Assert.Equal(Water, Pixel(flat, Width / 2, Height - 10));

        using SKBitmap image = await RenderAsync(Fetch, 45, tileY: tileY);
        Assert.Contains(TileY + 1, fetched);
        Assert.NotEqual(Water, Pixel(image, Width / 2, Height - 10));
    }

    [Theory]
    [InlineData(19.0, 0.0)]
    [InlineData(20.0, 30.0)]
    [InlineData(21.0, 180.0)]
    public async Task カメラより高い建物が後ろへ続いても奥の地面を塗らない(double zoom, double bearing)
    {
        // 中心から手前へ、カメラの後ろまで続く、左半分の高い建物
        double scale = 256 * Math.Pow(2, zoom - TileZoom) / 4096;
        (double sin, double cos) = Math.SinCos(bearing * Math.PI / 180);
        (int, int) Point(double right, double toward) => ((int)(2048 + (((right * cos) - (toward * sin)) / scale)), (int)(2048 + (((right * sin) + (toward * cos)) / scale)));
        byte[] tile = MvtTestTile.Combine(
            MvtTestTile.CreateWater(),
            MvtTestTile.CreateBuildings((0, 300, [Point(-2000, 40), Point(-60, 40), Point(-60, 2000), Point(-2000, 2000)])));

        using SKBitmap image = await RenderAsync(tile, 45, bearing, zoom: zoom);

        Assert.Equal(Water, Pixel(image, Width - 20, 20));
        Assert.Equal(Water, Pixel(image, Width - 20, Height - 20));
        Assert.NotEqual(Water, Pixel(image, 20, Height - 20));
    }

    [Fact]
    public async Task 帯に分けて描いても建物の位置は変わらない()
    {
        using SKBitmap expected = await RenderAsync(CenterBuilding, 45, 30);
        using SKBitmap actual = await RenderAsync(CenterBuilding, 45, 30, bands: 7);

        Assert.True(expected.Pixels.Zip(actual.Pixels).All(static p => Math.Abs(p.First.Red - p.Second.Red) <= 20));
    }

    [Theory]
    [InlineData(45.0, 0.0, 100.0)]
    [InlineData(45.0, 40.0, 250.0)]
    [InlineData(60.0, 200.0, 150.0)]
    [InlineData(45.0, 90.0, 5000.0)] // カメラより高い
    [InlineData(10.0, 30.0, 100.0)] // 傾きが小さく、手前の建物も外側へ倒れる
    public void 建物の届く範囲は画像に写る高さのある点の真下をすべて含む(double pitch, double bearing, double reach)
    {
        var camera = new ViewCamera(bearing, pitch, Width, Height, reach);
        ViewSpace space = camera.CreateSpace(Width, Height);
        for (double z = 0; z <= Math.Min(reach, Height * 1.5 * Math.Cos(pitch * Math.PI / 180) * 0.95); z += 10)
        {
            for (int x = -1000; x <= 1400; x += 23)
            {
                for (int y = -1000; y <= 1300; y += 23)
                {
                    SKPoint point = space.FromGround(x, y);
                    if (space.Depth(point.Y, z) <= 0)
                    {
                        continue;
                    }

                    SKPoint projected = space.Project(point, z);
                    if (projected.X > 1 && projected.X < Width - 1 && projected.Y > 1 && projected.Y < Height - 1)
                    {
                        Assert.True(camera.Intersects(x - 0.1, y - 0.1, x + 0.1, y + 0.1), $"({x}, {y}, {z})");
                    }
                }
            }
        }
    }

    [Fact]
    public void 高さのある点の写し方は地面では面と線の行列と同じになる()
    {
        var camera = new ViewCamera(35, 50, Width, Height);
        ViewSpace space = camera.CreateSpace(Width, Height);
        SKMatrix matrix = camera.CreateMatrix(Width, Height);
        foreach ((float x, float y) in new[] { (0f, 0f), (200f, 150f), (390f, 20f), (-100f, 250f) })
        {
            SKPoint expected = matrix.MapPoint(x, y);
            SKPoint actual = space.Project(space.FromGround(x, y), 0);
            Assert.Equal(expected.X, actual.X, 0.01);
            Assert.Equal(expected.Y, actual.Y, 0.01);

            (double directionX, double directionY) = space.ToGroundDirection(space.FromGround(x, y).X, space.FromGround(x, y).Y);
            Assert.Equal(x - (Width / 2), directionX, 0.01);
            Assert.Equal(y - (Height / 2), directionY, 0.01);
        }
    }

    private static (int X, int Y)[] Box(int left, int top, int right, int bottom) => [(left, top), (right, top), (right, bottom), (left, bottom)];

    // 建物の手前の縁のうち、最も下に写る頂点から、少し内側に寄った位置
    private static double WallX(double pitch, double bearing, double height)
        => new[] { (-50.0, -50.0), (50, -50), (50, 50), (-50, 50) }.Select(p => Project(p.Item1, p.Item2, height, pitch, bearing)).MaxBy(static p => p.Y).X is var corner && corner < Width / 2.0 ? corner + 8 : corner - 8;

    private static SKColor Pixel(SKBitmap image, double x, double y, double ratio = 1) => image.GetPixel((int)(x * ratio), (int)(y * ratio));

    private static double Latitude(double tileY) => Math.Atan(Math.Sinh(Math.PI * (1 - (2 * tileY / (1 << TileZoom))))) * 180.0 / Math.PI;

    private static double PixelsPerMeter(double zoom)
        => 256 * Math.Pow(2, zoom) / (40075016.686 * Math.Cos(Latitude(TileY + 0.5) * Math.PI / 180.0));

    /// <summary>地上の点（中心からの東・南の距離と高さ）が写る位置を、製品のコードとは別に、カメラの向きとの内積から求める。</summary>
    private static (double X, double Y) Project(double east, double south, double up, double pitch, double bearing)
    {
        (double bearingSin, double bearingCos) = Math.SinCos(bearing * Math.PI / 180.0);
        (double pitchSin, double pitchCos) = Math.SinCos(pitch * Math.PI / 180.0);
        double right = (east * bearingCos) + (south * bearingSin);
        double toward = (south * bearingCos) - (east * bearingSin);
        double distance = Height * 1.5;

        // カメラから点へのベクトルを、視線（手前から奥・下向き）と、画像の下の向きに分ける
        double fromY = toward - (distance * pitchSin);
        double fromZ = up - (distance * pitchCos);
        double depth = -(fromY * pitchSin) - (fromZ * pitchCos);
        double down = (fromY * pitchCos) - (fromZ * pitchSin);
        return ((Width / 2.0) + (right * distance / depth), (Height / 2.0) + (down * distance / depth));
    }

    private static Task<SKBitmap> RenderAsync(
        byte[] tile, double pitch, double bearing = 0, double ratio = 1, int bands = 1, bool parallelLabels = false, double zoom = 17, bool extrude = true, IVectorMapStyle? style = null)
        => RenderAsync((_, _) => tile, pitch, bearing, ratio, bands, parallelLabels, zoom, extrude, style: style);

    private static async Task<SKBitmap> RenderAsync(
        Func<int, int, byte[]> fetch, double pitch, double bearing = 0, double ratio = 1, int bands = 1, bool parallelLabels = false, double zoom = 17, bool extrude = true,
        double tileX = TileX + 0.5, double tileY = TileY + 0.5, IVectorMapStyle? style = null)
    {
        using var defaultStyle = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(new MockVectorTileSource(TileZoom, (_, x, y) => fetch(x, y)), style ?? defaultStyle);
        var request = new VectorViewRequest(
            Latitude(tileY), (tileX / (1 << TileZoom) * 360.0) - 180.0, zoom + Math.Log2(ratio), (int)(Width * ratio), (int)(Height * ratio))
        {
            PixelRatio = ratio,
            Bearing = bearing,
            Pitch = pitch,
            BandCount = bands,
            ParallelLabels = parallelLabels,
            ExtrudeBuildings = extrude,
        };
        using VectorViewResult result = await renderer.RenderViewAsync(request).ConfigureAwait(false);
        return SKBitmap.FromImage(result.Image);
    }
}
