using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 画像の中心を軸にした地図の回転（<see cref="VectorViewRequest.Bearing"/>）。描画の行列と、必要なタイルの判定を持つ。
/// </summary>
internal readonly struct ViewRotation
{
    // 線を切り抜く範囲（IVectorMapStyle.ClipsLinesToTile）は、タイルの境界を整数の画素に丸める。
    // 丸めで境界が動く最大の幅だけタイルを広く見て、画像の端の画素を受け持つタイルを落とさない
    private const double BoundaryRounding = 0.5;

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

    /// <summary>画像が覆う地面を囲む、北が上の矩形の寸法（物理ピクセル。回転するときは、タイルの境界の丸めの分を含む）。</summary>
    public (double Width, double Height) GetCoverage(double width, double height)
        => this.IsIdentity
            ? (width, height)
            : (
                (width * Math.Abs(this.cos)) + (height * Math.Abs(this.sin)) + (2 * BoundaryRounding),
                (width * Math.Abs(this.sin)) + (height * Math.Abs(this.cos)) + (2 * BoundaryRounding));

    /// <summary>
    /// 正方形のタイルが、回転した画像の範囲と重なるか。<see cref="GetCoverage"/> の矩形には、画像に入らない四隅のタイルも含まれるため、取得の前に除く。
    /// </summary>
    /// <param name="offsetX">画像の中心から見た、タイルの中心の位置（北が上の座標）。</param>
    /// <param name="offsetY">画像の中心から見た、タイルの中心の位置（北が上の座標。南が正）。</param>
    /// <param name="tileSize">タイルの一辺（物理ピクセル。ほかの引数も同じ）。</param>
    /// <param name="width">画像の幅。</param>
    /// <param name="height">画像の高さ。</param>
    public bool Intersects(double offsetX, double offsetY, double tileSize, double width, double height)
    {
        if (this.IsIdentity)
        {
            return true;
        }

        double tileReach = ((tileSize / 2.0) + BoundaryRounding) * (Math.Abs(this.cos) + Math.Abs(this.sin));
        double x = (offsetX * this.cos) + (offsetY * this.sin);
        double y = (offsetY * this.cos) - (offsetX * this.sin);
        return Math.Abs(x) < (width / 2.0) + tileReach && Math.Abs(y) < (height / 2.0) + tileReach;
    }
}
