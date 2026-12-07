using PhotoMapStudio.Tiles.Vector;

namespace PhotoMapStudio.Rendering;

/// <summary>
/// OpenMapTiles の注記（地名・道路名・水域名・山名・施設名）に使う言語。地物のどの名前の属性を、どの順で使うかを決める。
/// </summary>
/// <remarks>
/// どの言語でも、指定した名前が無い地物は現地の名前（<c>name</c>）を描く。
/// <c>name_en</c> は使わない。英語名が無い地物では現地の名前がそのまま入っているため、ローマ字表記（<c>name:latin</c>）より先に
/// 選ぶと、ローマ字表記がある地物でも現地の文字になる。
/// </remarks>
public sealed class OpenMapTilesLabelLanguage
{
    private readonly string[] nameKeys;

    private OpenMapTilesLabelLanguage(string styleIdSuffix, string[] nameKeys)
    {
        this.StyleIdSuffix = styleIdSuffix;
        this.nameKeys = nameKeys;
    }

    /// <summary>日本語（<c>name:ja</c> → <c>name</c>）。言語を指定しないスタイルは、これになる。</summary>
    public static OpenMapTilesLabelLanguage Japanese { get; } = new(string.Empty, ["name:ja", "name"]);

    /// <summary>英語（<c>name:en</c> → ローマ字表記の <c>name:latin</c> → <c>name</c>）。</summary>
    public static OpenMapTilesLabelLanguage English { get; } = new("-en", ["name:en", "name:latin", "name"]);

    /// <summary>スタイルの識別子に付ける接尾辞。日本語は、言語を指定できるようになる前と同じ識別子にする。</summary>
    internal string StyleIdSuffix { get; }

    /// <summary>地物の注記に描く名前。どの属性も無ければ <see langword="null"/>。</summary>
    internal string? GetName(VectorTileFeature feature)
    {
        foreach (string key in this.nameKeys)
        {
            if (feature.GetString(key) is { } name)
            {
                return name;
            }
        }

        return null;
    }
}
