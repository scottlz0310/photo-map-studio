using System.Collections.Concurrent;

using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering.Tests.TestSupport;

/// <summary>中心から見て東西南北に印の面を描き、北の印の位置を注記として記録するスタイル。中心のタイルだけを使う。</summary>
internal sealed class CompassStyle : IVectorMapStyle
{
    // 中心から見て北・東・南・西にある印の色
    public static readonly SKColor North = new(200, 0, 0);
    public static readonly SKColor East = new(0, 200, 0);
    public static readonly SKColor South = new(0, 0, 200);
    public static readonly SKColor West = new(200, 200, 0);

    // タイルの中央から 60 論理ピクセル（ズーム 14 では、タイルの 1 画素が 1/16 論理ピクセル）
    private const float Center = 2048;
    private const float Distance = 60 * 16;
    private const float HalfSize = 12 * 16;

    public ConcurrentBag<(SKPoint Anchor, SKMatrix CanvasMatrix, SKRect Viewport)> LabelCalls { get; } = [];

    public string StyleId => "compass";

    public SKColor BackgroundColor => SKColors.White;

    public void RenderPolygons(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
    {
        DrawMark(canvas, 0, -Distance, North);
        DrawMark(canvas, Distance, 0, East);
        DrawMark(canvas, 0, Distance, South);
        DrawMark(canvas, -Distance, 0, West);
    }

    public void RenderLines(SKCanvas canvas, VectorTile tile, float tileScale, int zoom, CancellationToken cancellationToken)
    {
    }

    public void RenderLabels(SKCanvas canvas, VectorTile tile, SKMatrix tileToCanvasMatrix, int zoom, LabelCollisionGrid collisionGrid, SKRect viewport, CancellationToken cancellationToken)
    {
        SKPoint center = tileToCanvasMatrix.MapPoint(new SKPoint(Center, Center));
        if (SKPoint.Distance(center, new SKPoint(viewport.MidX, viewport.MidY)) < 1f)
        {
            this.LabelCalls.Add((tileToCanvasMatrix.MapPoint(new SKPoint(Center, Center - Distance)), canvas.TotalMatrix, viewport));
        }
    }

    private static void DrawMark(SKCanvas canvas, float x, float y, SKColor color)
    {
        using var paint = new SKPaint { Color = color };
        canvas.DrawRect(new SKRect(Center + x - HalfSize, Center + y - HalfSize, Center + x + HalfSize, Center + y + HalfSize), paint);
    }
}
