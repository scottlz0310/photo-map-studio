using SkiaSharp;

namespace PhotoMapStudio.Rendering;

/// <summary>建物を立体で描けるスタイル向けの内部契約（<see cref="VectorViewRequest.ExtrudeBuildings"/>）。</summary>
internal interface IBuildingStyle
{
    /// <summary>建物のレイヤーの名前。地物は <c>render_height</c>・<c>render_min_height</c>（m）・<c>hide_3d</c> を持つ。</summary>
    string BuildingLayerName { get; }

    /// <summary>このズームで、建物を立体で描くか。</summary>
    bool ExtrudesBuildings(int zoom);

    /// <summary>立体の建物の配色。</summary>
    BuildingColors BuildingColors { get; }
}

/// <summary>立体の建物の配色。壁は、向きに応じて <paramref name="ShadedWall"/> と <paramref name="LitWall"/> の間の色にする。</summary>
internal readonly record struct BuildingColors(SKColor Roof, SKColor LitWall, SKColor ShadedWall, SKColor Outline);
