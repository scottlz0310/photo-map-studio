using PhotoMapStudio.Tiles.Vector;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>配信データの建物を 1 棟ずつに分け、見える高さだけにすること。</summary>
public class BuildingFootprintsTests
{
    [Fact]
    public void まとめられた建物を外輪ごとに分け穴は直前の外輪に付ける()
    {
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(10, 0, Box(0, 0, 100, 100), Hole(20, 20, 40, 40), Box(200, 0, 300, 100)));

        Assert.Equal([2, 1], footprints.Select(f => f.Rings.Length));
        Assert.All(footprints, f => Assert.Equal((0.0, 10.0), (f.Bottom, f.Top)));
    }

    [Fact]
    public void 外輪のない穴とつぶれた輪は除く()
        => Assert.Single(Create(Building(10, 0, Hole(20, 20, 40, 40), [new(0, 0), new(50, 0), new(100, 0)], Box(200, 0, 300, 100))));

    [Fact]
    public void 高さのない建物は既定の高さにする()
        => Assert.Equal(BuildingFootprints.DefaultHeight, Assert.Single(Create(new Dictionary<string, object>(), Box(0, 0, 100, 100))).Top);

    [Theory]
    [InlineData(12L, 12.0)]
    [InlineData(12.5, 12.5)]
    [InlineData(12.5f, 12.5)]
    [InlineData(double.NaN, BuildingFootprints.DefaultHeight)]
    [InlineData("12", BuildingFootprints.DefaultHeight)]
    public void 高さは数値だけを使う(object value, double expected)
        => Assert.Equal(expected, Assert.Single(Create(new Dictionary<string, object> { ["render_height"] = value }, Box(0, 0, 100, 100))).Top);

    [Fact]
    public void 立体にしない外形と高さのない部分と面でない地物は除く()
    {
        Assert.Empty(Create(new Dictionary<string, object> { ["hide_3d"] = true, ["render_height"] = 10L }, Box(0, 0, 100, 100)));
        Assert.Single(Create(new Dictionary<string, object> { ["hide_3d"] = false, ["render_height"] = 10L }, Box(0, 0, 100, 100)));
        Assert.Empty(Create(Building(10, 10, Box(0, 0, 100, 100))));
        Assert.Empty(Create(new VectorTileFeature { GeometryType = VectorGeometryType.LineString, GeometryParts = [Box(0, 0, 100, 100)] }));
    }

    [Theory]
    [InlineData(4000, 4160, 1)] // 右の切り口（タイルの範囲の外）
    [InlineData(-64, 100, 3)] // 左の切り口
    [InlineData(4000, 4096, -1)] // 範囲のちょうど端にある壁は、本物
    [InlineData(0, 100, -1)]
    public void タイルの範囲の外にある軸に平行な辺は切り口とする(int left, int right, int expected)
    {
        bool[] cut = Assert.Single(Assert.Single(Create(Building(10, 0, Box(left, 100, right, 200)))).Cut);

        Assert.Equal(expected, Array.IndexOf(cut, true));
        Assert.Equal(expected < 0 ? 0 : 1, cut.Count(static c => c));
    }

    [Fact]
    public void 凸包は時計回りでへこみを含まない()
    {
        BuildingFootprint footprint = Assert.Single(Create(Building(10, 0,
            new VectorPoint[] { new(0, 0), new(100, 0), new(100, 100), new(60, 100), new(60, 50), new(40, 50), new(40, 100), new(0, 100) })));

        Assert.Equal([new(0, 0), new(100, 0), new(100, 100), new(0, 100)], footprint.Hull);
    }

    [Fact]
    public void 中に収まる塔屋は外へ出る高さだけにする()
    {
        // 低層部（0〜20）・中層部（0〜60）・塔屋（0〜70）が、どれも地面からの高さで表されている
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(70, 0, Box(40, 40, 60, 60)),
            Building(20, 0, Box(0, 0, 100, 100)),
            Building(60, 0, Box(20, 20, 80, 80)));

        Assert.Equal([(0.0, 20.0), (20.0, 60.0), (60.0, 70.0)], footprints.Select(f => (f.Bottom, f.Top)));
    }

    [Fact]
    public void 全体が隠れる建物と重複は除き一方を残す()
    {
        BuildingFootprint footprint = Assert.Single(Create(
            Building(20, 0, Box(0, 0, 100, 100)),
            Building(20, 0, Box(0, 0, 100, 100)),
            Building(10, 0, Box(20, 20, 80, 80))));

        Assert.Equal((0.0, 20.0), (footprint.Bottom, footprint.Top));
        Assert.Equal(100, footprint.Rings[0].Max(static p => p.X));
    }

    [Fact]
    public void 一部だけが重なる建物と穴の中の建物と宙に浮く部分の下の建物は変えない()
    {
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(20, 0, Box(0, 0, 100, 100), Hole(20, 20, 80, 80)),
            Building(30, 0, Box(40, 40, 60, 60)),
            Building(40, 0, Box(90, 0, 200, 100)),
            Building(60, 50, Box(80, 0, 220, 100)));

        Assert.Equal([(0.0, 20.0), (0.0, 30.0), (0.0, 40.0), (50.0, 60.0)], footprints.Select(f => (f.Bottom, f.Top)));
    }

    [Fact]
    public void 中庭を覆う低い建物は元の高さで残す()
    {
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(30, 0, Box(40, 40, 360, 360), Hole(170, 170, 230, 230)),
            Building(20, 0, Box(100, 100, 300, 300)));

        Assert.Equal([(0.0, 20.0), (0.0, 30.0)], footprints.Select(f => (f.Bottom, f.Top)));
    }

    [Fact]
    public void 外形が同じで中庭だけが違う建物は中庭のないほうを残す()
    {
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(20, 0, Box(0, 0, 300, 300), Hole(100, 100, 200, 200)),
            Building(20, 0, Box(0, 0, 300, 300)));

        // 中庭のある方は、もう一方に覆われる
        Assert.Single(Assert.Single(footprints).Rings);
    }

    [Fact]
    public void 中庭の形も同じ重複は一方だけを残す()
        => Assert.Equal(2, Assert.Single(Create(
            Building(20, 0, Box(0, 0, 300, 300), Hole(100, 100, 200, 200)),
            Building(20, 0, Box(0, 0, 300, 300), Hole(100, 100, 200, 200)))).Rings.Length);

    [Fact]
    public void 中庭にちょうどはまる建物は元の高さで残す()
    {
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(30, 0, Box(0, 0, 300, 300), Hole(100, 100, 200, 200)),
            Building(20, 0, Box(100, 100, 200, 200)));

        Assert.Equal([(0.0, 20.0), (0.0, 30.0)], footprints.Select(f => (f.Bottom, f.Top)));
    }

    [Fact]
    public void 細長い中庭の一部をまたぐ建物は元の高さで残す()
    {
        // 中庭の頂点と辺の中点は、どれも中の建物の外にある
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(30, 0, Box(0, 0, 400, 1100), Hole(100, 100, 130, 1000)),
            Building(20, 0, Box(50, 150, 350, 250)));

        Assert.Equal([(0.0, 20.0), (0.0, 30.0)], footprints.Select(f => (f.Bottom, f.Top)));
    }

    [Fact]
    public void 細いへこみをまたぐ建物は元の高さで残す()
    {
        // へこみ（x が 100〜130）は、中の建物を突き抜ける。中の建物の頂点と辺の中点は、どれも外側の建物の上にある
        IReadOnlyList<BuildingFootprint> footprints = Create(
            Building(30, 0, new VectorPoint[] { new(0, 0), new(100, 0), new(100, 300), new(130, 300), new(130, 0), new(400, 0), new(400, 400), new(0, 400) }),
            Building(20, 0, Box(50, 50, 350, 250)));

        Assert.Equal([(0.0, 20.0), (0.0, 30.0)], footprints.Select(f => (f.Bottom, f.Top)));
    }

    private static VectorTileFeature Building(long top, long bottom, params VectorPoint[][] rings)
        => Feature(new Dictionary<string, object> { ["render_height"] = top, ["render_min_height"] = bottom }, rings);

    private static VectorTileFeature Feature(Dictionary<string, object> properties, params VectorPoint[][] rings)
        => new() { GeometryType = VectorGeometryType.Polygon, Properties = properties, GeometryParts = rings };

    private static IReadOnlyList<BuildingFootprint> Create(Dictionary<string, object> properties, params VectorPoint[][] rings) => Create(Feature(properties, rings));

    private static IReadOnlyList<BuildingFootprint> Create(params VectorTileFeature[] features)
        => BuildingFootprints.For(new VectorTileLayer { Name = "building", Features = features });

    private static VectorPoint[] Box(int left, int top, int right, int bottom) => [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];

    private static VectorPoint[] Hole(int left, int top, int right, int bottom) => [.. Box(left, top, right, bottom).Reverse()];
}
