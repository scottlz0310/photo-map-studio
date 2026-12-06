using PhotoMapStudio.Rendering.Tests.TestSupport;
using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// <see cref="OpenMapTilesStyle"/> で隣り合う MVT タイルがバッファに同じ道路・破線を持つときの境界描画を検証する。
/// </summary>
public sealed class OpenMapTilesTileBoundaryTests
{
    private static readonly SKColor BackgroundColor = new(0xEB, 0xE8, 0xE1);
    private static readonly SKColor PrimaryFillColor = new(0xFF, 0xE2, 0x7A);

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, true)]
    public async Task 片方のタイルにだけある境界沿いの舗装路でも線幅が欠けない(int bandCount, bool parallelLabels)
    {
        // 取得 z14・表示 z16（scaleRatio = 4、1 タイル = 1024px、4 MVT 単位 = 1px）。
        // 左タイルの右端から 4 MVT 単位内側（画面で 1px 内側）に縦の primary を置き、右タイルには別の道路だけを入れる。
        const int TileZoom = 14;
        const int TileX = 100;
        const int TileY = 100;
        const int Width = 64;
        const int Height = 64;
        byte[] left = MvtTestTile.CreateTransportation(("primary", [(4092, 0), (4092, 4096)]));
        byte[] right = MvtTestTile.CreateTransportation(("minor", [(2048, 0), (2048, 4096)]));
        using var style = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(TileZoom, (_, x, y) => x == TileX && y == TileY ? left : x == TileX + 1 && y == TileY ? right : null),
            style);
        double n = Math.Pow(2, TileZoom);
        double longitude = ((TileX + 1.0) / n * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * (TileY + 0.5) / n)))) * 180.0 / Math.PI;
        var request = new VectorViewRequest(latitude, longitude, 16, Width, Height)
        {
            BandCount = bandCount,
            ParallelLabels = parallelLabels,
        };

        using VectorViewResult result = await renderer.RenderViewAsync(request);
        using SKBitmap bitmap = SKBitmap.FromImage(result.Image);

        int boundaryX = Width / 2;
        int y = Height / 2;
        int paintedWidth = Enumerable.Range(0, Width).Count(x => bitmap.GetPixel(x, y) != BackgroundColor);
        int rightSidePainted = Enumerable.Range(boundaryX, 4).Count(x => bitmap.GetPixel(x, y) != BackgroundColor);

        // クリップありでは右側 4px が欠けて幅 6px になる。全幅（芯線＋縁 10px 相当）と境界右側 4px が保持されること
        Assert.InRange(paintedWidth, 10, 14);
        Assert.Equal(4, rightSidePainted);
        Assert.Equal(PrimaryFillColor, bitmap.GetPixel(boundaryX - 1, y));
        Assert.Equal(PrimaryFillColor, bitmap.GetPixel(boundaryX, y));
        Assert.Equal(PrimaryFillColor, bitmap.GetPixel(boundaryX + 1, y));
    }

    [Theory]
    [InlineData("path", 1, false)]
    [InlineData("path", 4, true)]
    [InlineData("track", 1, false)]
    [InlineData("track", 4, true)]
    public async Task 片方のタイルにだけある境界沿いの破線でも線幅が欠けない(string roadClass, int bandCount, bool parallelLabels)
    {
        // 取得 z14・表示 z15（scaleRatio = 2、1 タイル = 512px）、奇数幅 129×64 px でタイル境界を中央に置く。
        // 左タイルの右端から 1 MVT 単位内側（x = 4095）に縦の path / track を置き、右タイルには別の道路だけを入れる。
        const int TileZoom = 14;
        const int TileX = 100;
        const int TileY = 100;
        const int Width = 129;
        const int Height = 64;
        byte[] left = MvtTestTile.CreateTransportation((roadClass, [(4095, 0), (4095, 4096)]));
        byte[] right = MvtTestTile.CreateTransportation(("minor", [(2048, 0), (2048, 4096)]));
        double n = Math.Pow(2, TileZoom);
        double longitude = ((TileX + 1.0) / n * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * (TileY + 0.5) / n)))) * 180.0 / Math.PI;
        var request = new VectorViewRequest(latitude, longitude, 15, Width, Height)
        {
            BandCount = bandCount,
            ParallelLabels = parallelLabels,
        };

        using var style = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(TileZoom, (_, x, y) => x == TileX && y == TileY ? left : x == TileX + 1 && y == TileY ? right : null),
            style);
        using VectorViewResult result = await renderer.RenderViewAsync(request);
        using SKBitmap bitmap = SKBitmap.FromImage(result.Image);

        // 境界付近（中央 ±4px）で背景色と異なる画素を持つ列数と青チャンネル差の合計を調べる
        int center = Width / 2;
        int paintedColumns = 0;
        int blueDiffSum = 0;
        for (int x = center - 4; x <= center + 4; x++)
        {
            bool colPainted = false;
            for (int y = 0; y < Height; y++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                if (pixel != BackgroundColor)
                {
                    colPainted = true;
                    blueDiffSum += Math.Abs(pixel.Blue - BackgroundColor.Blue);
                }
            }

            if (colPainted)
            {
                paintedColumns++;
            }
        }

        // キャンバスをタイル境界でクリップすると path は 1 列（青差 ~504）、track は 1 列に欠ける。
        // ジオメトリクリップなら線幅は保持され、path は 2 列以上（青差 > 2000）、track は 3 列以上になる。
        if (roadClass == "path")
        {
            Assert.InRange(paintedColumns, 2, 4);
            Assert.True(blueDiffSum > 2000, $"blueDiffSum={blueDiffSum}");
        }
        else
        {
            Assert.InRange(paintedColumns, 3, 5);
        }
    }

    [Theory]
    [InlineData("path", false, 1, false)]
    [InlineData("path", false, 4, true)]
    [InlineData("track", false, 1, false)]
    [InlineData("track", false, 4, true)]
    [InlineData("path", true, 1, false)]
    [InlineData("track", true, 4, true)]
    public async Task 片方のタイルにだけある境界上ちょうどの破線が消えない(string roadClass, bool horizontalBoundary, int bandCount, bool parallelLabels)
    {
        // 左（または上）タイルの右端・下端ちょうど（4096）に破線があり、右（または下）タイルには別の道路だけがある
        const int TileZoom = 14;
        const int TileX = 100;
        const int TileY = 100;
        int width = horizontalBoundary ? 64 : 129;
        int height = horizontalBoundary ? 129 : 64;
        byte[] first = MvtTestTile.CreateTransportation((roadClass,
            horizontalBoundary ? [(0, 4096), (4096, 4096)] : [(4096, 0), (4096, 4096)]));
        byte[] second = MvtTestTile.CreateTransportation(("minor",
            horizontalBoundary ? [(0, 2048), (4096, 2048)] : [(2048, 0), (2048, 4096)]));
        int nextX = horizontalBoundary ? TileX : TileX + 1;
        int nextY = horizontalBoundary ? TileY + 1 : TileY;
        double n = Math.Pow(2, TileZoom);
        double centreX = TileX + (horizontalBoundary ? 0.5 : 1.0);
        double centreY = TileY + (horizontalBoundary ? 1.0 : 0.5);
        double longitude = (centreX / n * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * centreY / n)))) * 180.0 / Math.PI;
        var request = new VectorViewRequest(latitude, longitude, 15, width, height)
        {
            BandCount = bandCount,
            ParallelLabels = parallelLabels,
        };

        using var style = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(TileZoom, (_, x, y) => x == TileX && y == TileY ? first : x == nextX && y == nextY ? second : null),
            style);
        using VectorViewResult result = await renderer.RenderViewAsync(request);
        using SKBitmap bitmap = SKBitmap.FromImage(result.Image);

        int center = (horizontalBoundary ? height : width) / 2;
        int paintedPixels = 0;
        for (int cross = center - 3; cross <= center + 3; cross++)
        {
            for (int along = 0; along < 64; along++)
            {
                SKColor pixel = horizontalBoundary ? bitmap.GetPixel(along, cross) : bitmap.GetPixel(cross, along);
                if (pixel != BackgroundColor)
                {
                    paintedPixels++;
                }
            }
        }

        // 修正前は 0 画素に消えていた。長さ 64px の破線（線 4・間 3 で約 37px 以上）が描かれること
        Assert.True(paintedPixels >= 30, $"paintedPixels={paintedPixels}");
    }

    [Theory]
    [InlineData("path", false, 1, false)]
    [InlineData("track", false, 4, true)]
    [InlineData("path", true, 1, false)]
    [InlineData("track", true, 4, true)]
    public async Task 両方のタイルの境界上ちょうどに同じ破線があっても二重描画で隙間が埋まらない(string roadClass, bool horizontalBoundary, int bandCount, bool parallelLabels)
    {
        // 左（または上）タイルの 4096 と、右（または下）タイルの 0 の両方に同じ破線がある（位相がずれるよう始点を変える）
        const int TileZoom = 14;
        const int TileX = 100;
        const int TileY = 100;
        int width = horizontalBoundary ? 128 : 64;
        int height = horizontalBoundary ? 64 : 128;
        byte[] first = MvtTestTile.CreateTransportation((roadClass,
            horizontalBoundary ? [(0, 4096), (4096, 4096)] : [(4096, 0), (4096, 4096)]));
        byte[] second = MvtTestTile.CreateTransportation((roadClass,
            horizontalBoundary ? [(24, 0), (4096, 0)] : [(0, 24), (0, 4096)]));
        int nextX = horizontalBoundary ? TileX : TileX + 1;
        int nextY = horizontalBoundary ? TileY + 1 : TileY;
        double n = Math.Pow(2, TileZoom);
        double centreX = TileX + (horizontalBoundary ? 0.5 : 1.0);
        double centreY = TileY + (horizontalBoundary ? 1.0 : 0.5);
        double longitude = (centreX / n * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * centreY / n)))) * 180.0 / Math.PI;
        var request = new VectorViewRequest(latitude, longitude, 16, width, height)
        {
            BandCount = bandCount,
            ParallelLabels = parallelLabels,
        };

        using var style = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(TileZoom, (_, x, y) => x == TileX && y == TileY ? first : x == nextX && y == nextY ? second : null),
            style);
        using VectorViewResult result = await renderer.RenderViewAsync(request);
        using SKBitmap bitmap = SKBitmap.FromImage(result.Image);

        int center = (horizontalBoundary ? height : width) / 2;
        int length = horizontalBoundary ? width : height;
        int longestRun = 0;
        int run = 0;
        int gaps = 0;
        for (int along = 0; along < length; along++)
        {
            SKColor pixel = horizontalBoundary ? bitmap.GetPixel(along, center) : bitmap.GetPixel(center, along);
            bool isBackground = pixel == BackgroundColor;
            run = isBackground ? 0 : run + 1;
            gaps += isBackground ? 1 : 0;
            longestRun = Math.Max(longestRun, run);
        }

        Assert.InRange(longestRun, 1, 13);
        Assert.InRange(gaps, length / 5, length / 2);
    }

    [Theory]
    [InlineData("track", 1, false)]
    [InlineData("track", 4, true)]
    [InlineData("path", 1, false)]
    [InlineData("path", 4, true)]
    public async Task 隣り合うタイルが重ねて持つ破線でも隙間が残る(string roadClass, int bandCount, bool parallelLabels)
    {
        using SKBitmap bitmap = await RenderAcrossTileBoundaryAsync(roadClass, bandCount, parallelLabels);

        int longestRun = 0;
        int run = 0;
        int gaps = 0;
        for (int x = 0; x < bitmap.Width; x++)
        {
            bool isBackground = bitmap.GetPixel(x, bitmap.Height / 2) == BackgroundColor;
            run = isBackground ? 0 : run + 1;
            gaps += isBackground ? 1 : 0;
            longestRun = Math.Max(longestRun, run);
        }

        // track は線 6・間 3、path は線 4・間 3。境界で位相が切り替わっても線は 2 本分程度まで
        Assert.InRange(longestRun, 1, 13);
        Assert.InRange(gaps, bitmap.Width / 5, bitmap.Width / 2);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, true)]
    public async Task 隣り合うタイルが重ねて持つ舗装路でも芯線に継ぎ目が出ない(int bandCount, bool parallelLabels)
    {
        using SKBitmap bitmap = await RenderAcrossTileBoundaryAsync("primary", bandCount, parallelLabels);

        Assert.All(
            Enumerable.Range(0, bitmap.Width),
            x => Assert.Equal(PrimaryFillColor, bitmap.GetPixel(x, bitmap.Height / 2)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 連続ズームと小数の画素密度でもタイルの境界で芯線が途切れない(bool horizontalBoundary)
    {
        var failures = new List<string>();
        foreach (double ratio in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
        {
            for (int step = 0; step <= 40; step++)
            {
                double zoom = 16 + (step * 0.05);
                foreach (int length in new[] { 256, 257 })
                {
                    using SKBitmap bitmap = await RenderAcrossTileBoundaryAsync(
                        "primary", 1, false, zoom, ratio, length, 68, horizontalBoundary).ConfigureAwait(true);
                    int gaps = Enumerable.Range(0, length).Count(i =>
                        !IsPrimaryFill(horizontalBoundary ? bitmap.GetPixel(34, i) : bitmap.GetPixel(i, 34)));
                    if (gaps > 0)
                    {
                        failures.Add($"zoom={zoom:F2} ratio={ratio} length={length}: {gaps}px");
                    }
                }
            }
        }

        Assert.Empty(failures);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, true)]
    public async Task 半画素の境界でも芯線が連続し破線の隙間が残る(int bandCount, bool parallelLabels)
    {
        using SKBitmap road = await RenderAcrossTileBoundaryAsync("primary", bandCount, parallelLabels, 16.35, 1.5, 257, 68).ConfigureAwait(true);
        using SKBitmap track = await RenderAcrossTileBoundaryAsync("track", bandCount, parallelLabels, 16.35, 1.5, 257, 68).ConfigureAwait(true);
        using SKBitmap path = await RenderAcrossTileBoundaryAsync("path", bandCount, parallelLabels, 16.35, 1.5, 257, 68).ConfigureAwait(true);

        Assert.All(Enumerable.Range(0, road.Width), x => Assert.True(IsPrimaryFill(road.GetPixel(x, 34)), $"x={x}: {road.GetPixel(x, 34)}"));
        Assert.InRange(Enumerable.Range(0, track.Width).Count(x => track.GetPixel(x, 34) == BackgroundColor), track.Width / 5, track.Width / 2);
        Assert.InRange(Enumerable.Range(0, path.Width).Count(x => path.GetPixel(x, 34) == BackgroundColor), path.Width / 5, path.Width / 2);
    }

    private static async Task<SKBitmap> RenderAcrossTileBoundaryAsync(string roadClass, int bandCount, bool parallelLabels,
        double zoom = 16, double pixelRatio = 1, int length = 256, int breadth = 64, bool horizontalBoundary = false)
    {
        const int TileZoom = 14;
        const int TileX = 100;
        const int TileY = 100;
        (int X, int Y) Point(int along) => horizontalBoundary ? (2048, along) : (along, 2048);
        byte[] first = MvtTestTile.CreateTransportation((roadClass, [Point(0), Point(4176)]));
        byte[] second = MvtTestTile.CreateTransportation((roadClass, [Point(-80), Point(4096)]));
        int nextX = horizontalBoundary ? TileX : TileX + 1;
        int nextY = horizontalBoundary ? TileY + 1 : TileY;
        using var style = new OpenMapTilesStyle();
        var renderer = new VectorMapRenderer(
            new MockVectorTileSource(TileZoom, (_, x, y) => x == TileX && y == TileY ? first : x == nextX && y == nextY ? second : null),
            style);
        double n = Math.Pow(2, TileZoom);
        double centreX = TileX + (horizontalBoundary ? 0.5 : 1);
        double centreY = TileY + (horizontalBoundary ? 1 : 0.5);
        double longitude = (centreX / n * 360.0) - 180.0;
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * centreY / n)))) * 180.0 / Math.PI;
        var request = new VectorViewRequest(latitude, longitude, zoom, horizontalBoundary ? breadth : length, horizontalBoundary ? length : breadth)
        {
            BandCount = bandCount,
            ParallelLabels = parallelLabels,
            PixelRatio = pixelRatio,
        };

        using VectorViewResult result = await renderer.RenderViewAsync(request).ConfigureAwait(false);
        return SKBitmap.FromImage(result.Image);
    }

    // 同じ芯線色同士の丸い線端が重なる位置で、Skia の 8bit アンチエイリアス丸めにより各チャンネル ±1 ずれ得るため許容する
    private static bool IsPrimaryFill(SKColor actual)
        => actual.Alpha == PrimaryFillColor.Alpha
            && Math.Abs(actual.Red - PrimaryFillColor.Red) <= 1
            && Math.Abs(actual.Green - PrimaryFillColor.Green) <= 1
            && Math.Abs(actual.Blue - PrimaryFillColor.Blue) <= 1;
}
