using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests;

/// <summary>
/// 奥から塗り重ねる順番。座標は画像の中心が原点で、X は右、Y は手前。画像は 400×400、傾きは 45 度、1 m は 1 ピクセル。
/// </summary>
public class BuildingOrderTests
{
    private const int Size = 400;

    private static readonly ViewSpace Space = new ViewCamera(0, 45, Size, Size).CreateSpace(Size, Size);

    [Fact]
    public void 手前の建物を後に描く()
    {
        BuildingBlock near = Block(10, 0, (-50, 50, 50, 100));
        BuildingBlock far = Block(10, 0, (-50, -50, 50, 0));

        AssertOrder([far, near], near, far);
    }

    [Fact]
    public void 細長い建物より画像の中央に近い隣の建物を後に描く()
    {
        // 左の細長い建物のほうが手前まで続くが、中央寄りの建物が、その壁を隠す
        BuildingBlock wall = Block(30, 0, (-120, -150, -100, 150));
        BuildingBlock inner = Block(30, 0, (-90, -20, -60, 20));

        AssertOrder([wall, inner], inner, wall);
    }

    [Fact]
    public void 斜めの線で分かれる建物は線のカメラの側を後に描く()
    {
        // 外接矩形は重なるが、斜めの線で分かれる
        BuildingBlock far = Block(10, 0, [(-50, -50), (50, -50), (-50, 50)]);
        BuildingBlock near = Block(10, 0, [(60, -40), (60, 60), (-40, 60)]);

        Assert.Equal(1, BuildingOrder.Compare(near, far, Space.CameraY));
        Assert.Equal(-1, BuildingOrder.Compare(far, near, Space.CameraY));
    }

    [Fact]
    public void カメラを挟む建物は互いに隠さない()
    {
        BuildingBlock left = Block(10, 0, (-50, 0, -10, 50));
        BuildingBlock right = Block(10, 0, (10, 0, 50, 50));

        Assert.Equal(0, BuildingOrder.Compare(left, right, Space.CameraY));
        Assert.Equal(0, BuildingOrder.Compare(right, left, Space.CameraY));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(19)] // つなぎ目が少し食い込む
    public void 低層部の上の高層部は奥に寄っていても後に描く(double bottom)
    {
        BuildingBlock podium = Block(20, 0, (-50, -50, 50, 50));
        BuildingBlock tower = Block(80, bottom, (-40, -40, 40, 0));

        AssertOrder([podium, tower], tower, podium);
    }

    [Fact]
    public void 先に置く建物のさらに奥の建物も先に置く()
    {
        // 高層部は低層部の後、低層部はその外側の建物の後。手前の点の順では、高層部 → 外側の建物 → 低層部になる
        BuildingBlock tower = Block(80, 20, (-40, -40, 40, 0));
        BuildingBlock podium = Block(20, 0, (-50, -50, 50, 50));
        BuildingBlock outer = Block(20, 0, (51, -50, 100, 20));

        AssertOrder([outer, podium, tower], tower, outer, podium);
    }

    [Fact]
    public void 底面が一部だけ重なる建物は高いほうを後に描く()
    {
        BuildingBlock platform = Block(2, 0, (-50, -50, 50, 50));
        BuildingBlock building = Block(30, 0, (20, -80, 80, 20));

        AssertOrder([platform, building], building, platform);
    }

    [Fact]
    public void へこみに入る建物の前後は決めない()
    {
        BuildingBlock frame = Block(10, 0, [(-50, -50), (50, -50), (50, 50), (30, 50), (30, -30), (-30, -30), (-30, 50), (-50, 50)]);
        BuildingBlock inner = Block(20, 0, (-10, 0, 10, 60));

        Assert.Equal(0, BuildingOrder.Compare(frame, inner, Space.CameraY));
    }

    [Fact]
    public void 互いに隠し合う輪があってもすべてを一度ずつ並べる()
    {
        // 高さの順（a → b → c）と、積み重なりの順（c → a）が矛盾する組
        BuildingBlock[] blocks =
        [
            Block(30, 25, (-50, -50, 50, 50)),
            Block(40, 0, (-20, -60, 60, 40)),
            Block(50, 0, (-60, -20, 40, 60)),
            Block(26, 0, (-30, -30, 30, 30)),
        ];

        List<BuildingBlock> sorted = BuildingOrder.Sort(blocks, Space.CameraY, CancellationToken.None);

        Assert.Equal(blocks.Length, sorted.Count);
        Assert.Equal(blocks.ToHashSet(), sorted.ToHashSet());
    }

    [Fact]
    public void 離れた格子に続く重なりも調べる()
    {
        // 重なる範囲が複数の格子にまたがる、多数の建物
        BuildingBlock[] rows = [.. Enumerable.Range(0, 20).Select(i => Block(60, 0, (-180, -190 + (i * 18), 180, -180 + (i * 18))))];

        Assert.Equal(rows, BuildingOrder.Sort([.. rows.Reverse()], Space.CameraY, CancellationToken.None));
    }

    [Fact]
    public void キャンセルされたら並べない()
        => Assert.Throws<OperationCanceledException>(() => BuildingOrder.Sort([Block(10, 0, (0, 0, 10, 10))], Space.CameraY, new CancellationToken(canceled: true)));

    [Theory]
    [InlineData(-400, 0)] // 左の外（外側へ倒れて写る）
    [InlineData(0, -600)] // 奥
    [InlineData(0, 250)] // 手前の、上部が画像に届かない低い建物
    [InlineData(0, 2000)] // カメラの後ろ
    public void 画像に写らない建物は除く(int x, int y)
        => Assert.Null(TryCreateBlock(10, 0, [(x - 20, y - 20), (x + 20, y - 20), (x + 20, y + 20), (x - 20, y + 20)]));

    private static void AssertOrder(BuildingBlock[] expected, params BuildingBlock[] blocks)
        => Assert.Equal(expected, BuildingOrder.Sort(blocks, Space.CameraY, CancellationToken.None));

    private static BuildingBlock Block(double top, double bottom, (int Left, int Top, int Right, int Bottom) box)
        => Block(top, bottom, [(box.Left, box.Top), (box.Right, box.Top), (box.Right, box.Bottom), (box.Left, box.Bottom)]);

    private static BuildingBlock Block(double top, double bottom, (int X, int Y)[] ring)
    {
        BuildingBlock? block = TryCreateBlock(top, bottom, ring);
        Assert.NotNull(block);
        return block;
    }

    private static BuildingBlock? TryCreateBlock(double top, double bottom, (int X, int Y)[] ring)
    {
        VectorTileFeature feature = new()
        {
            GeometryType = VectorGeometryType.Polygon,
            Properties = new Dictionary<string, object> { ["render_height"] = top, ["render_min_height"] = bottom },
            GeometryParts = [[.. ring.Select(static p => new VectorPoint(p.X + (Size / 2), p.Y + (Size / 2)))]],
        };
        BuildingFootprint footprint = Assert.Single(BuildingFootprints.For(new VectorTileLayer { Name = "building", Features = [feature] }));
        return BuildingBlock.TryCreate(footprint, 1f, 0f, 0f, Space, 1.0, new SKRect(0, 0, Size, Size));
    }
}
