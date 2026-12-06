namespace PhotoMapStudio.Rendering;

/// <summary>
/// <see cref="OpenMapTilesStyle"/> の注記の出し分け（道路名を出すズームと、施設名の密度）。
/// 面・線の見た目や配色は変えない。<see cref="Default"/> は、プロファイルを導入する前の見た目と同じ。
/// </summary>
/// <remarks>
/// 注記を置く順序（経路番号の盾 → 道路名 → 地名・施設名）は、どのプロファイルでも変わらない。
/// 変わるのは、道路名と施設名が現れるズームだけである。
/// </remarks>
public sealed class OpenMapTilesStyleProfile
{
    private OpenMapTilesStyleProfile(string styleId, int roadNameZoomShift, int? thinnedPoiMinZoom)
    {
        this.StyleId = styleId;
        this.RoadNameZoomShift = roadNameZoomShift;
        this.ThinnedPoiMinZoom = thinnedPoiMinZoom;
    }

    /// <summary>従来の見た目。道路名・施設名を出すズームは変えない。</summary>
    public static OpenMapTilesStyleProfile Default { get; } = new("openmaptiles", roadNameZoomShift: 0, thinnedPoiMinZoom: null);

    /// <summary>
    /// 道路名を優先する見た目。幹線より細い道路（<c>secondary</c> 以下）の名前を 1 ズーム低い所から出し、
    /// 飲食・買い物などの施設名を高いズームまで出さない（交通・駐車場・医療・教育は変えない）。
    /// </summary>
    public static OpenMapTilesStyleProfile RoadNamePriority { get; } = new("openmaptiles-road-name-priority", roadNameZoomShift: 1, thinnedPoiMinZoom: 17);

    /// <summary>スタイルの識別子。<see cref="IVectorMapStyle.StyleId"/> に使う。</summary>
    public string StyleId { get; }

    /// <summary>
    /// 幹線より細い道路（<c>secondary</c>・<c>tertiary</c>・<c>minor</c> 系）の名前を、何ズーム低い所から出すか。
    /// 幹線（<c>motorway</c>・<c>trunk</c>・<c>primary</c>）と、小道・林道・ロープウェイは変えない。
    /// </summary>
    public int RoadNameZoomShift { get; }

    /// <summary>
    /// 間引く施設名（飲食・買い物・宿泊・文化・公園運動・その他）を出す最小のズーム。
    /// <see langword="null"/> は間引かない（従来どおり、施設名の層が現れるズームから出す）。
    /// </summary>
    public int? ThinnedPoiMinZoom { get; }
}
