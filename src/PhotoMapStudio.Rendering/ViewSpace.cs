using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 高さのある点を画像へ写す座標系。原点は画像の中心の地面で、X は画像の右、Y は手前（画像の下）、高さは上向き。
/// 高さが 0 の点は、<see cref="ViewCamera.CreateMatrix"/> と同じ位置に写る。
/// </summary>
internal readonly struct ViewSpace(double cos, double sin, double pitchCos, double pitchSin, double distance, double width, double height)
{
    /// <summary>カメラの真下の地面の位置（X は 0）。</summary>
    public double CameraY => distance * pitchSin;

    /// <summary>北が上の画像の座標を、この座標系へ変換する。</summary>
    public SKPoint FromGround(double x, double y)
    {
        double offsetX = x - (width / 2.0);
        double offsetY = y - (height / 2.0);
        return new SKPoint((float)((offsetX * cos) + (offsetY * sin)), (float)((offsetY * cos) - (offsetX * sin)));
    }

    /// <summary>この座標系の水平な向きを、北が上の画像での向きに戻す。</summary>
    public (double X, double Y) ToGroundDirection(double x, double y) => ((x * cos) - (y * sin), (x * sin) + (y * cos));

    /// <summary>奥行き（画像の中心の地面で 1、カメラの位置で 0）。</summary>
    public double Depth(double y, double z) => 1.0 - (((y * pitchSin) + (z * pitchCos)) / distance);

    /// <summary>画像の座標へ写す。奥行きが正の点だけに使う。</summary>
    public SKPoint Project(SKPoint point, double z)
    {
        double depth = this.Depth(point.Y, z);
        return new SKPoint(
            (float)((width / 2.0) + (point.X / depth)),
            (float)((height / 2.0) + (((point.Y * pitchCos) - (z * pitchSin)) / depth)));
    }
}
