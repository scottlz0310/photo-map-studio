using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests.TestSupport;

/// <summary>線の描画で、タイルの範囲より広く半透明で塗るスタイル。</summary>
internal sealed class ClippedFillStyle : IVectorMapStyle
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
