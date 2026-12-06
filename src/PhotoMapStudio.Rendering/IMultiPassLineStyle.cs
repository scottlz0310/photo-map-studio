using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 描画対象タイルの右隣（<c>tx + 1</c>）と下隣（<c>ty + 1</c>）の読み込み済みタイル。
/// 右端・下端ちょうどに沿う破線が隣タイルの <c>0</c> 側にも存在するかを判定するために使う。
/// </summary>
internal readonly record struct TileNeighbors(VectorTile? Right, VectorTile? Bottom);

/// <summary>
/// 隣り合うタイル間で線の重なり順を分けて描画するスタイル向けの内部契約。
/// 舗装路の外枠と中塗りを全タイル横断で別パスに分け、破線・点線はスタイル側でタイル範囲のジオメトリクリップを行うことで、
/// 片側のタイルにだけある境界沿いの道路・破線の線幅を保ちつつ、バッファ重複による芯線の継ぎ目や破線の隙間潰れを防ぐ。
/// </summary>
internal interface IMultiPassLineStyle
{
    /// <summary>パス 1: 水路・行政界・林道などの下層と、舗装路の外枠（casing）を描く。</summary>
    void RenderUnderlayAndRoadCasings(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, TileNeighbors neighbors, CancellationToken cancellationToken);

    /// <summary>パス 2: 舗装路の中塗り（fill）を描く。</summary>
    void RenderRoadFills(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken);

    /// <summary>パス 3: 小道・ロープウェイ・鉄道など舗装路の上に重なる線を描く。</summary>
    void RenderOverlayLines(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, TileNeighbors neighbors, CancellationToken cancellationToken);
}
