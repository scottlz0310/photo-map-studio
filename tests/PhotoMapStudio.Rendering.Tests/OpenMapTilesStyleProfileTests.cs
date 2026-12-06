using PhotoMapStudio.Rendering;
using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// <see cref="OpenMapTilesStyleProfile"/>。既定は従来の見た目と同じで、道路名優先は注記の出るズームだけを変える。
/// </summary>
public sealed class OpenMapTilesStyleProfileTests
{
    private const int TileExtent = 4096;
    private const int BitmapSize = 256;

    [Fact]
    public void 既定のプロファイルは従来の識別子で何も変えない()
    {
        OpenMapTilesStyleProfile profile = OpenMapTilesStyleProfile.Default;

        Assert.Equal("openmaptiles", profile.StyleId);
        Assert.Equal(0, profile.RoadNameZoomShift);
        Assert.Null(profile.ThinnedPoiMinZoom);
        using var style = new OpenMapTilesStyle();
        Assert.Equal("openmaptiles", style.StyleId);
    }

    [Fact]
    public void 道路名優先のプロファイルは別の識別子を持つ()
    {
        OpenMapTilesStyleProfile profile = OpenMapTilesStyleProfile.RoadNamePriority;

        Assert.Equal("openmaptiles-road-name-priority", profile.StyleId);
        Assert.Equal(1, profile.RoadNameZoomShift);
        Assert.Equal(17, profile.ThinnedPoiMinZoom);
        using var style = new OpenMapTilesStyle(profile);
        Assert.Equal("openmaptiles-road-name-priority", style.StyleId);
    }

    [Fact]
    public void プロファイルがnullなら例外を投げる()
        => Assert.Throws<ArgumentNullException>(() => new OpenMapTilesStyle(null!));

    [Theory]
    // 既定（シフトなし）の従来の規則
    [InlineData("motorway", 11, 0, false)]
    [InlineData("motorway", 12, 0, true)]
    [InlineData("secondary", 12, 0, false)]
    [InlineData("secondary", 13, 0, true)]
    [InlineData("tertiary", 13, 0, false)]
    [InlineData("tertiary", 14, 0, true)]
    [InlineData("residential", 14, 0, false)]
    [InlineData("residential", 15, 0, true)]
    // 1 ズーム早める: secondary 以下だけが 1 ズーム低い所から出る
    [InlineData("secondary", 12, 1, true)]
    [InlineData("secondary", 11, 1, false)]
    [InlineData("tertiary", 13, 1, true)]
    [InlineData("tertiary", 12, 1, false)]
    [InlineData("minor", 14, 1, true)]
    [InlineData("service", 14, 1, true)]
    [InlineData("unclassified", 13, 1, false)]
    // 幹線・小道・林道・ロープウェイは変えない
    [InlineData("trunk", 11, 1, false)]
    [InlineData("primary", 11, 1, false)]
    [InlineData("path", 16, 1, false)]
    [InlineData("living_street", 16, 1, false)]
    [InlineData("track", 13, 1, false)]
    [InlineData("aerialway", 13, 1, false)]
    public void 道路名を出すズームはシフトで細い道路だけが早まる(string roadClass, int zoom, int shift, bool visible)
        => Assert.Equal(visible, OpenMapTilesRoadSymbols.GetNameRank(roadClass, zoom, shift) >= 0);

    [Theory]
    [InlineData("secondary", 5, 3)]
    [InlineData("tertiary", 5, 2)]
    [InlineData("minor", 5, 1)]
    public void シフトしても道路名の優先順位は変わらない(string roadClass, int shift, int expectedRank)
        => Assert.Equal(expectedRank, OpenMapTilesRoadSymbols.GetNameRank(roadClass, zoom: 30, shift));

    [Theory]
    [InlineData("tertiary", 13)]
    [InlineData("secondary", 12)]
    [InlineData("residential", 14)]
    public void 道路名優先では既定で出ない低いズームの道路名が描かれる(string roadClass, int zoom)
    {
        using SKBitmap profileBitmap = RenderRoadName(OpenMapTilesStyleProfile.RoadNamePriority, roadClass, zoom);
        using SKBitmap defaultBitmap = RenderRoadName(OpenMapTilesStyleProfile.Default, roadClass, zoom);

        Assert.True(CountDark(profileBitmap) >= 8, "道路名優先では、1 ズーム低い所から道路名が描かれる必要があります。");
        Assert.Equal(0, CountDark(defaultBitmap));
    }

    [Theory]
    [InlineData("tertiary", 14)]
    [InlineData("minor", 15)]
    [InlineData("primary", 12)]
    public void 既定と道路名優先は出ていたズームの道路名を同じに描く(string roadClass, int zoom)
    {
        using SKBitmap profileBitmap = RenderRoadName(OpenMapTilesStyleProfile.RoadNamePriority, roadClass, zoom);
        using SKBitmap defaultBitmap = RenderRoadName(OpenMapTilesStyleProfile.Default, roadClass, zoom);

        Assert.True(CountDark(defaultBitmap) >= 8);
        Assert.Equal(CountDark(defaultBitmap), CountDark(profileBitmap));
    }

    [Theory]
    // 間引く分類（飲食・買い物・宿泊・文化・公園・その他）は、道路名優先では 17 から
    [InlineData("restaurant", "Food")]
    [InlineData("shop", "Shop")]
    [InlineData("lodging", "Lodging")]
    [InlineData("museum", "Culture")]
    [InlineData("park", "Recreation")]
    [InlineData("bank", "Other")]
    public void 道路名優先では間引く施設を高いズームまで描かない(string poiClass, string categoryName)
    {
        SKColor color = OpenMapTilesPoiSymbols.GetColor(Enum.Parse<PoiCategory>(categoryName));

        using SKBitmap thinned = RenderPoi(OpenMapTilesStyleProfile.RoadNamePriority, poiClass, zoom: 16);
        using SKBitmap shown = RenderPoi(OpenMapTilesStyleProfile.RoadNamePriority, poiClass, zoom: 17);
        using SKBitmap defaultAt16 = RenderPoi(OpenMapTilesStyleProfile.Default, poiClass, zoom: 16);

        Assert.Equal(0, CountColor(thinned, color));
        Assert.True(CountColor(shown, color) > 0, "ズーム 17 では描かれる必要があります。");
        Assert.True(CountColor(defaultAt16, color) > 0, "既定はズーム 16 でも描く（従来どおり）。");
    }

    [Theory]
    [InlineData("railway", "Transport")]
    [InlineData("hospital", "Medical")]
    [InlineData("school", "Education")]
    [InlineData("parking", "Parking")]
    public void 道路名優先でも交通と医療と教育と駐車場は間引かない(string poiClass, string categoryName)
    {
        SKColor color = OpenMapTilesPoiSymbols.GetColor(Enum.Parse<PoiCategory>(categoryName));

        using SKBitmap bitmap = RenderPoi(OpenMapTilesStyleProfile.RoadNamePriority, poiClass, zoom: 16);

        Assert.True(CountColor(bitmap, color) > 0, "間引かない分類は、ズーム 16 でも描かれる必要があります。");
    }

    private static SKBitmap RenderRoadName(OpenMapTilesStyleProfile profile, string roadClass, int zoom)
    {
        using var style = new OpenMapTilesStyle(profile);
        var feature = new VectorTileFeature
        {
            GeometryType = VectorGeometryType.LineString,
            Properties = new Dictionary<string, object> { ["class"] = roadClass, ["name"] = "桜田通り" },
            GeometryParts = [[new VectorPoint(0, 2048), new VectorPoint(TileExtent, 2048)]],
        };
        var tile = new VectorTile { Layers = [new VectorTileLayer { Name = "transportation_name", Extent = TileExtent, Features = [feature] }] };

        SKBitmap bitmap = NewBitmap(out SKCanvas canvas);
        using (canvas)
        {
            var matrix = SKMatrix.CreateScale((float)BitmapSize / TileExtent, (float)BitmapSize / TileExtent);
            var viewport = new SKRect(0, 0, BitmapSize, BitmapSize);
            var grid = new LabelCollisionGrid();
            style.RenderLineLabels(canvas, tile, matrix, zoom, grid, viewport, CancellationToken.None);
            style.RenderLowPriorityLabels(canvas, tile, matrix, zoom, grid, viewport, CancellationToken.None);
        }

        return bitmap;
    }

    private static SKBitmap RenderPoi(OpenMapTilesStyleProfile profile, string poiClass, int zoom)
    {
        using var style = new OpenMapTilesStyle(profile);
        var feature = new VectorTileFeature
        {
            GeometryType = VectorGeometryType.Point,
            Properties = new Dictionary<string, object> { ["class"] = poiClass, ["name"] = "施設", ["rank"] = 1L },
            GeometryParts = [[new VectorPoint(TileExtent / 2, TileExtent / 2)]],
        };
        var tile = new VectorTile { Layers = [new VectorTileLayer { Name = "poi", Extent = TileExtent, Features = [feature] }] };

        SKBitmap bitmap = NewBitmap(out SKCanvas canvas);
        using (canvas)
        {
            var matrix = SKMatrix.CreateScale((float)BitmapSize / TileExtent, (float)BitmapSize / TileExtent);
            style.RenderLabels(canvas, tile, matrix, zoom, new LabelCollisionGrid(), new SKRect(0, 0, BitmapSize, BitmapSize), CancellationToken.None);
        }

        return bitmap;
    }

    private static SKBitmap NewBitmap(out SKCanvas canvas)
    {
        var bitmap = new SKBitmap(BitmapSize, BitmapSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        return bitmap;
    }

    private static int CountDark(SKBitmap bitmap)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor c = bitmap.GetPixel(x, y);
                if (c.Red < 160 && c.Green < 160 && c.Blue < 160)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static int CountColor(SKBitmap bitmap, SKColor color)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y) == color)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
