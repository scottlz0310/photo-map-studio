using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 隣り合うタイル間で線の重なり順とタイル境界クリップを分けて描画するスタイル向けの内部契約。
/// 舗装路の外枠と中塗りを全タイル横断で別パスに分けることで、片側のタイルにだけある境界沿いの道路の線幅を保ちつつ、
/// バッファ重複による芯線の継ぎ目や破線の隙間潰れを防ぐ。
/// </summary>
internal interface IMultiPassLineStyle
{
    /// <summary>パス 1: 水路・行政界・林道などの下層と、舗装路の外枠（casing）を描く。</summary>
    void RenderUnderlayAndRoadCasings(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, Action clipToTile, CancellationToken cancellationToken);

    /// <summary>パス 2: 舗装路の中塗り（fill）を描く。</summary>
    void RenderRoadFills(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken);

    /// <summary>パス 3: 小道・ロープウェイ・鉄道など舗装路の上に重なる線を描く。</summary>
    void RenderOverlayLines(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, Action clipToTile, CancellationToken cancellationToken);
}
