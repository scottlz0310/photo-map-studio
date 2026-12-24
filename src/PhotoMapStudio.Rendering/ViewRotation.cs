using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 画像の中心を軸にした地図の回転（<see cref="VectorViewRequest.Bearing"/>）。描画の行列と、必要なタイルの判定を持つ。
/// </summary>
internal readonly struct ViewRotation
{
    // 辺が触れるだけの矩形を、浮動小数点の誤差で「重なる」と判定しないための幅（物理ピクセル）。画素に影響しない大きさにする
    private const double ContactTolerance = 1e-6;

    private readonly double cos;
    private readonly double sin;

    /// <param name="bearing">画像の上にする方位（度。北が 0、東が 90）。有限値であること。</param>
    public ViewRotation(double bearing)
    {
        // 360 度の倍数は、回転しない場合と画素単位で同じ画像にする
        double normalized = bearing % 360.0;
        this.IsIdentity = normalized == 0;
        (this.sin, this.cos) = Math.SinCos(normalized * Math.PI / 180.0);
    }

    /// <summary>回転しないか。</summary>
    public bool IsIdentity { get; }

    /// <summary>北が上の画像の座標から、回転した画像の座標への変換。</summary>
    public SKMatrix CreateMatrix(double width, double height)
    {
        if (this.IsIdentity)
        {
            return SKMatrix.Identity;
        }

        // 方位の向きを上にするので、地図は方位と逆（反時計回り）に回る
        double centerX = width / 2.0;
        double centerY = height / 2.0;
        return new SKMatrix(
            (float)this.cos, (float)this.sin, (float)(centerX - (centerX * this.cos) - (centerY * this.sin)),
            (float)-this.sin, (float)this.cos, (float)(centerY + (centerX * this.sin) - (centerY * this.cos)),
            0, 0, 1);
    }

    /// <summary>画像が覆う地面を囲む、北が上の矩形の寸法。</summary>
    public (double Width, double Height) GetCoverage(double width, double height)
        => this.IsIdentity
            ? (width, height)
            : ((width * Math.Abs(this.cos)) + (height * Math.Abs(this.sin)), (width * Math.Abs(this.sin)) + (height * Math.Abs(this.cos)));

    /// <summary>
    /// 地図の上の矩形が、回転した画像の範囲と重なるか。矩形は、北が上の画像の座標（左上が原点の物理ピクセル）で渡す。
    /// <see cref="GetCoverage"/> の矩形には、画像に入らない四隅のタイルも含まれるため、取得の前に除く。
    /// </summary>
    public bool Intersects(double left, double top, double right, double bottom, double width, double height)
    {
        double offsetX = ((left + right) - width) / 2.0;
        double offsetY = ((top + bottom) - height) / 2.0;
        double halfWidth = (right - left) / 2.0;
        double halfHeight = (bottom - top) / 2.0;

        // 回転した画像の座標で、矩形の中心の位置と、矩形が縦横に届く幅
        double x = (offsetX * this.cos) + (offsetY * this.sin);
        double y = (offsetY * this.cos) - (offsetX * this.sin);
        double reachX = (halfWidth * Math.Abs(this.cos)) + (halfHeight * Math.Abs(this.sin));
        double reachY = (halfWidth * Math.Abs(this.sin)) + (halfHeight * Math.Abs(this.cos));
        return Math.Abs(x) < (width / 2.0) + reachX - ContactTolerance
            && Math.Abs(y) < (height / 2.0) + reachY - ContactTolerance;
    }
}
