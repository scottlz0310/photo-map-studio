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

    [Fact]
    public void ClipsLinesToTileはtrueを返す()
    {
        using var style = new OpenMapTilesStyle();

        Assert.True(style.ClipsLinesToTile);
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
                        (horizontalBoundary ? bitmap.GetPixel(34, i) : bitmap.GetPixel(i, 34)) != PrimaryFillColor);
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

        Assert.All(Enumerable.Range(0, road.Width), x => Assert.Equal(PrimaryFillColor, road.GetPixel(x, 34)));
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
}
