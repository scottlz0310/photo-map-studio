using PhotoMapStudio.Rendering;
using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// <see cref="OpenMapTilesLabelLanguage"/>。名前の属性の選び方と、すべての注記がその選び方を使うこと。
/// </summary>
public sealed class OpenMapTilesLabelLanguageTests
{
    private const int TileExtent = 4096;
    private const int BitmapSize = 256;

    [Theory]
    // 引数は name・name:ja・name:en・name:latin の順
    [InlineData("東京", "東京都心", "Tokyo", "Tōkyō", "東京都心", "Tokyo")]
    [InlineData("沖里河山", null, null, "Okirikawayama", "沖里河山", "Okirikawayama")]
    [InlineData("丸山", null, null, null, "丸山", "丸山")]
    [InlineData("亚洲", "アジア", "Asia", "Asia", "アジア", "Asia")]
    [InlineData(null, null, null, null, null, null)]
    public void 言語ごとの順で名前を選ぶ(string? name, string? japanese, string? english, string? latin, string? expectedJapanese, string? expectedEnglish)
    {
        VectorTileFeature feature = Point(Names(name, japanese, english, latin));

        Assert.Equal(expectedJapanese, OpenMapTilesLabelLanguage.Japanese.GetName(feature));
        Assert.Equal(expectedEnglish, OpenMapTilesLabelLanguage.English.GetName(feature));
    }

    [Fact]
    public void 現地の名前が入る属性は英語名として使わない()
    {
        VectorTileFeature feature = Point(new() { ["name"] = "音江山", ["name_en"] = "音江山", ["name:latin"] = "Otoeyama" });

        Assert.Equal("Otoeyama", OpenMapTilesLabelLanguage.English.GetName(feature));
    }

    [Fact]
    public void 英語のスタイルは識別子の末尾にenが付き日本語は従来のまま()
    {
        using var japanese = new OpenMapTilesStyle(OpenMapTilesStyleProfile.Default, OpenMapTilesLabelLanguage.Japanese);
        using var english = new OpenMapTilesStyle(OpenMapTilesStyleProfile.Default, OpenMapTilesLabelLanguage.English);
        using var englishRoadNames = new OpenMapTilesStyle(OpenMapTilesStyleProfile.RoadNamePriority, OpenMapTilesLabelLanguage.English);
        using var overlay = new OpenMapTilesRoadOverlayStyle();
        using var englishOverlay = new OpenMapTilesRoadOverlayStyle(OpenMapTilesLabelLanguage.English);

        Assert.Equal("openmaptiles", japanese.StyleId);
        Assert.Equal("openmaptiles-en", english.StyleId);
        Assert.Equal("openmaptiles-road-name-priority-en", englishRoadNames.StyleId);
        Assert.Equal("openmaptiles-road-overlay", overlay.StyleId);
        Assert.Equal("openmaptiles-road-overlay-en", englishOverlay.StyleId);
    }

    [Fact]
    public void 言語がnullなら例外を投げる()
    {
        Assert.Throws<ArgumentNullException>(() => new OpenMapTilesStyle(OpenMapTilesStyleProfile.Default, null!));
        Assert.Throws<ArgumentNullException>(() => new OpenMapTilesRoadOverlayStyle(null!));
    }

    [Theory]
    [InlineData("transportation_name", "primary", 14, false)]
    [InlineData("transportation_name", "path", 17, false)]
    [InlineData("waterway", "river", 14, false)]
    [InlineData("water_name", "lake", 14, false)]
    [InlineData("place", "city", 10, true)]
    [InlineData("poi", "hospital", 16, true)]
    [InlineData("mountain_peak", "peak", 14, true)]
    public void すべての注記が指定した言語の名前を描く(string layer, string featureClass, int zoom, bool point)
    {
        using var japanese = new OpenMapTilesStyle();
        using var english = new OpenMapTilesStyle(OpenMapTilesStyleProfile.Default, OpenMapTilesLabelLanguage.English);

        AssertDrawsNameOfLanguage(japanese, english, layer, featureClass, zoom, point);
    }

    [Theory]
    [InlineData("primary", 14)]
    [InlineData("track", 15)]
    public void 重ね表示の道路名も指定した言語の名前を描く(string roadClass, int zoom)
    {
        using var japanese = new OpenMapTilesRoadOverlayStyle();
        using var english = new OpenMapTilesRoadOverlayStyle(OpenMapTilesLabelLanguage.English);

        AssertDrawsNameOfLanguage(japanese, english, "transportation_name", roadClass, zoom, point: false);
    }

    // 英語のスタイルの出力が、英語名だけを持つ地物の出力と一致し、日本語のスタイルは日本語名の出力と一致することを確かめる
    private static void AssertDrawsNameOfLanguage(IVectorMapStyle japanese, IVectorMapStyle english, string layer, string featureClass, int zoom, bool point)
    {
        Dictionary<string, object> both = Names("現地名", "日本語名", "English name", latin: null);

        byte[] japaneseOfBoth = RenderLabels(japanese, layer, featureClass, zoom, point, both);
        byte[] englishOfBoth = RenderLabels(english, layer, featureClass, zoom, point, both);

        Assert.Equal(RenderLabels(japanese, layer, featureClass, zoom, point, new() { ["name"] = "日本語名" }), japaneseOfBoth);
        Assert.Equal(RenderLabels(english, layer, featureClass, zoom, point, new() { ["name"] = "English name" }), englishOfBoth);
        Assert.NotEqual(japaneseOfBoth, englishOfBoth);
    }

    private static byte[] RenderLabels(IVectorMapStyle style, string layer, string featureClass, int zoom, bool point, Dictionary<string, object> names)
    {
        var properties = new Dictionary<string, object>(names) { ["class"] = featureClass, ["rank"] = 1L };
        VectorTileFeature feature = point
            ? Point(properties)
            : new VectorTileFeature
            {
                GeometryType = VectorGeometryType.LineString,
                Properties = properties,
                GeometryParts = [[new VectorPoint(0, TileExtent / 2), new VectorPoint(TileExtent, TileExtent / 2)]],
            };
        var tile = new VectorTile { Layers = [new VectorTileLayer { Name = layer, Extent = TileExtent, Features = [feature] }] };

        using var bitmap = new SKBitmap(BitmapSize, BitmapSize, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        var matrix = SKMatrix.CreateScale((float)BitmapSize / TileExtent, (float)BitmapSize / TileExtent);
        var viewport = new SKRect(0, 0, BitmapSize, BitmapSize);
        var grid = new LabelCollisionGrid();
        style.RenderLineLabels(canvas, tile, matrix, zoom, grid, viewport, CancellationToken.None);
        style.RenderLabels(canvas, tile, matrix, zoom, grid, viewport, CancellationToken.None);
        style.RenderLowPriorityLabels(canvas, tile, matrix, zoom, grid, viewport, CancellationToken.None);
        canvas.Flush();
        return bitmap.Bytes;
    }

    private static VectorTileFeature Point(Dictionary<string, object> properties) => new()
    {
        GeometryType = VectorGeometryType.Point,
        Properties = properties,
        GeometryParts = [[new VectorPoint(TileExtent / 2, TileExtent / 2)]],
    };

    private static Dictionary<string, object> Names(string? name, string? japanese, string? english, string? latin)
    {
        var properties = new Dictionary<string, object>();
        foreach ((string key, string? value) in new[] { ("name", name), ("name:ja", japanese), ("name:en", english), ("name:latin", latin) })
        {
            if (value is not null)
            {
                properties[key] = value;
            }
        }

        return properties;
    }
}
