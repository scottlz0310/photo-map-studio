using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// 地面（北が上の画像の座標）を、画像の中心を軸に回し（<see cref="VectorViewRequest.Bearing"/>）、
/// 傾けて（<see cref="VectorViewRequest.Pitch"/>）見るカメラ。描画の行列と、必要なタイルの判定を持つ。
/// </summary>
internal sealed class ViewCamera
{
    // 画像の高さに対する、カメラから中心までの距離（縦の画角は約 36.9 度）。この距離では、傾きが約 71 度までなら地平線が画像に入らない
    private const double DistanceFactor = 1.5;

    // 辺が触れるだけの矩形を、浮動小数点の誤差で「重なる」と判定しないための幅（物理ピクセル）。画素に影響しない大きさにする
    private const double ContactTolerance = 1e-6;

    private readonly double cos;
    private readonly double sin;
    private readonly double pitchCos;
    private readonly double pitchSin;

    // 画像の四隅が当たる地面の位置（北が上の画像の座標）。左上から時計回り
    private readonly (double X, double Y)[] ground;

    /// <param name="bearing">画像の上にする方位（度。北が 0、東が 90）。有限値であること。</param>
    /// <param name="pitch">傾き（度。真上から見るときが 0）。0 以上 <see cref="VectorViewRequest.MaxPitch"/> 以下であること。</param>
    /// <param name="width">画像の幅（物理ピクセル）。</param>
    /// <param name="height">画像の高さ（物理ピクセル）。</param>
    /// <param name="reach">
    /// 画像に写る地面に、この高さ（物理ピクセル）の建物が画像の下の端から伸びて入る分の地面も含める。0 なら地面だけ。
    /// </param>
    public ViewCamera(double bearing, double pitch, double width, double height, double reach = 0)
    {
        // 360 度の倍数は、回転しない場合と画素単位で同じ画像にする
        double normalized = bearing % 360.0;
        this.IsIdentity = normalized == 0 && pitch == 0;
        (this.sin, this.cos) = Math.SinCos(normalized * Math.PI / 180.0);
        (this.pitchSin, this.pitchCos) = Math.SinCos(pitch * Math.PI / 180.0);
        this.ground = this.IsIdentity
            ? [(0, 0), (width, 0), (width, height), (0, height)]
            : [this.ToGround(0, 0, width, height), this.ToGround(width, 0, width, height), this.ToGround(width, height, width, height), this.ToGround(0, height, width, height)];

        // 傾けると、画像の下の外（手前）に建つ建物の上部が画像に入る。左右と上の外の建物は、外側へ倒れて写るので入らない。
        // 画像の下端を通る視線は、カメラの高さで 1 点に集まるので、それより低い高さまでで考える
        reach = Math.Min(reach, height * DistanceFactor * this.pitchCos * 0.95);
        double lean = reach * (this.pitchSin - (this.pitchCos / (2.0 * DistanceFactor)));
        if (lean > 0)
        {
            double nearY = ((height / 2.0) + lean) / (this.pitchCos + (this.pitchSin / (2.0 * DistanceFactor)));
            double nearX = width / 2.0 * (1.0 - (((nearY * this.pitchSin) + (reach * this.pitchCos)) / (height * DistanceFactor)));
            this.ground = [.. this.ground[..3], this.FromView(nearX, nearY, width, height), this.FromView(-nearX, nearY, width, height), this.ground[3]];
        }

        this.GroundLeft = this.ground.Min(static p => p.X);
        this.GroundTop = this.ground.Min(static p => p.Y);
        this.GroundRight = this.ground.Max(static p => p.X);
        this.GroundBottom = this.ground.Max(static p => p.Y);
    }

    /// <summary>回転も傾きもないか。</summary>
    public bool IsIdentity { get; }

    /// <summary>画像に写る地面を囲む、北が上の矩形の左端（北が上の画像の座標）。</summary>
    public double GroundLeft { get; }

    /// <summary><see cref="GroundLeft"/> と同じ矩形の上端。</summary>
    public double GroundTop { get; }

    /// <summary><see cref="GroundLeft"/> と同じ矩形の右端。</summary>
    public double GroundRight { get; }

    /// <summary><see cref="GroundLeft"/> と同じ矩形の下端。</summary>
    public double GroundBottom { get; }

    /// <summary>北が上の画像の座標から、カメラで見た画像の座標への変換。寸法の単位（物理・論理ピクセル）は、変換する座標に合わせる。</summary>
    public SKMatrix CreateMatrix(double width, double height)
    {
        if (this.IsIdentity)
        {
            return SKMatrix.Identity;
        }

        // 方位の向きを上にするので、地図は方位と逆（反時計回り）に回る。
        // 傾けると、回した後の縦の位置に応じて奥行きが変わる（手前ほど 1 より小さく、大きく写る）
        double centerX = width / 2.0;
        double centerY = height / 2.0;
        double depth = this.pitchSin / (height * DistanceFactor);
        double persp0 = depth * this.sin;
        double persp1 = -depth * this.cos;
        double persp2 = 1.0 + (depth * ((centerY * this.cos) - (centerX * this.sin)));
        return new SKMatrix(
            (float)(this.cos + (centerX * persp0)),
            (float)(this.sin + (centerX * persp1)),
            (float)((centerX * persp2) - (centerX * this.cos) - (centerY * this.sin)),
            (float)((-this.sin * this.pitchCos) + (centerY * persp0)),
            (float)((this.cos * this.pitchCos) + (centerY * persp1)),
            (float)((centerY * persp2) + (centerX * this.sin * this.pitchCos) - (centerY * this.cos * this.pitchCos)),
            (float)persp0, (float)persp1, (float)persp2);
    }

    /// <summary>
    /// 地図の上の矩形が、画像に写る地面と重なるか。矩形は、北が上の画像の座標（左上が原点の物理ピクセル）で渡す。
    /// 画像に写る地面を囲む矩形には、画像に入らないタイルも含まれるため、取得の前に除く。
    /// </summary>
    public bool Intersects(double left, double top, double right, double bottom)
    {
        if (left >= this.GroundRight - ContactTolerance || right <= this.GroundLeft + ContactTolerance
            || top >= this.GroundBottom - ContactTolerance || bottom <= this.GroundTop + ContactTolerance)
        {
            return false;
        }

        // 写る地面は凸の四角形（真上なら長方形、傾けると台形）。どれか 1 つの辺の外側に矩形の全体があれば、重ならない
        for (int i = 0; i < this.ground.Length; i++)
        {
            (double ax, double ay) = this.ground[i];
            (double bx, double by) = this.ground[(i + 1) % this.ground.Length];
            double length = Math.Sqrt(((bx - ax) * (bx - ax)) + ((by - ay) * (by - ay)));

            // 時計回り（Y は下向き）なので、内側を向く法線
            double normalX = -(by - ay) / length;
            double normalY = (bx - ax) / length;
            double nearest = (normalX * ((normalX > 0 ? right : left) - ax)) + (normalY * ((normalY > 0 ? bottom : top) - ay));
            if (nearest <= ContactTolerance)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>高さのある点の写し方。寸法の単位は、変換する座標に合わせる。</summary>
    public ViewSpace CreateSpace(double width, double height)
        => new(this.cos, this.sin, this.pitchCos, this.pitchSin, height * DistanceFactor, width, height);

    // 画像の中心を原点に、向きを合わせた地面の座標（右と手前が正）から、北が上の画像の座標へ戻す
    private (double X, double Y) FromView(double x, double y, double width, double height)
        => ((width / 2.0) + (x * this.cos) - (y * this.sin), (height / 2.0) + (x * this.sin) + (y * this.cos));

    /// <summary>画像の座標から、地面の位置（北が上の画像の座標）を求める。</summary>
    private (double X, double Y) ToGround(double x, double y, double width, double height)
    {
        double offsetX = x - (width / 2.0);
        double offsetY = y - (height / 2.0);
        double scale = 1.0 / (this.pitchCos + (offsetY * this.pitchSin / (height * DistanceFactor)));
        double groundX = offsetX * this.pitchCos * scale;
        double groundY = offsetY * scale;
        return this.FromView(groundX, groundY, width, height);
    }
}
