using PhotoMapStudio.Tiles.Vector;

using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>タイル座標の線分を、遠近のある行列（<see cref="VectorViewRequest.Pitch"/>）でも正しく画面へ変換する。</summary>
internal static class PerspectiveSegment
{
    // 奥行きの下限。0 以下はカメラの後ろで、そのまま割ると反対側へ反転して写る。
    // 画像に写る点の奥行きは、傾きの上限でも 0.3 以上ある（Skia が行列の合成で全体を半分にすることを含む）ので、見える部分は切らない
    internal const float MinDepth = 0.05f;

    /// <summary>
    /// 線分を画面の座標へ変換する。カメラの後ろへ回る部分は、変換する前に切り落とす。全体が後ろにあれば <see langword="false"/>。
    /// 切り落とした端は画像の外の遠くへ写るので、続けて画像の範囲で切り抜けば、見える部分だけが残る。
    /// </summary>
    public static bool TryMap(SKMatrix matrix, VectorPoint a, VectorPoint b, out SKPoint from, out SKPoint to)
    {
        var start = new SKPoint(a.X, a.Y);
        var end = new SKPoint(b.X, b.Y);
        if (matrix.Persp0 != 0f || matrix.Persp1 != 0f)
        {
            float startDepth = Depth(matrix, start);
            float endDepth = Depth(matrix, end);
            if (startDepth < MinDepth && endDepth < MinDepth)
            {
                from = default;
                to = default;
                return false;
            }

            if (startDepth < MinDepth)
            {
                start = Lerp(end, start, (endDepth - MinDepth) / (endDepth - startDepth));
            }
            else if (endDepth < MinDepth)
            {
                end = Lerp(start, end, (startDepth - MinDepth) / (startDepth - endDepth));
            }
        }

        from = matrix.MapPoint(start);
        to = matrix.MapPoint(end);
        return true;
    }

    internal static float Depth(SKMatrix matrix, SKPoint point)
        => (matrix.Persp0 * point.X) + (matrix.Persp1 * point.Y) + matrix.Persp2;

    private static SKPoint Lerp(SKPoint a, SKPoint b, float t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));
}
