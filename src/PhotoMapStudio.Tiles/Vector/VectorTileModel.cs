namespace PhotoMapStudio.Tiles.Vector;

/// <summary>
/// ベクタータイルのジオメトリ種別。
/// </summary>
public enum VectorGeometryType
{
    /// <summary>不明。</summary>
    Unknown = 0,

    /// <summary>点。</summary>
    Point = 1,

    /// <summary>線（折れ線）。</summary>
    LineString = 2,

    /// <summary>面（ポリゴン）。</summary>
    Polygon = 3,
}

/// <summary>
/// タイルローカル座標系における 2D 整数座標。
/// </summary>
/// <param name="X">タイル左上を原点とする X 座標。</param>
/// <param name="Y">タイル左上を原点とする Y 座標。</param>
public readonly record struct VectorPoint(int X, int Y);

/// <summary>
/// ベクタータイル内の単一地物（フィーチャー）。
/// </summary>
public sealed class VectorTileFeature
{
    /// <summary>地物の一意の ID（省略時は 0）。</summary>
    public ulong Id { get; init; }

    /// <summary>ジオメトリ種別。</summary>
    public VectorGeometryType GeometryType { get; init; }

    /// <summary>属性タグの辞書。</summary>
    public IReadOnlyDictionary<string, object> Properties { get; init; } = new Dictionary<string, object>(StringComparer.Ordinal);

    /// <summary>
    /// ジオメトリを構成するパスまたは点群のリスト。
    /// Point の場合は各要素が 1 点のリスト、LineString の場合は各要素が連続線のリスト、
    /// Polygon の場合は外輪および内輪（穴）のリングリスト。
    /// </summary>
    public IReadOnlyList<IReadOnlyList<VectorPoint>> GeometryParts { get; init; } = [];

    /// <summary>
    /// 文字列属性を取得する。存在しない場合は <see langword="null"/>。
    /// </summary>
    /// <param name="key">プロパティ名。</param>
    /// <returns>文字列値または <see langword="null"/>。</returns>
    public string? GetString(string key)
    {
        return this.Properties.TryGetValue(key, out object? val) ? val?.ToString() : null;
    }

    /// <summary>
    /// 整数属性を取得する。存在しないまたは変換できない場合は <see langword="null"/>。
    /// </summary>
    /// <param name="key">プロパティ名。</param>
    /// <returns>64-bit 整数値または <see langword="null"/>。</returns>
    public long? GetInt64(string key)
    {
        if (!this.Properties.TryGetValue(key, out object? val) || val is null)
        {
            return null;
        }

        if (val is long l)
        {
            return l;
        }

        if (val is int i)
        {
            return i;
        }

        if (val is ulong ul && ul <= long.MaxValue)
        {
            return (long)ul;
        }

        return long.TryParse(val.ToString(), out long parsed) ? parsed : null;
    }
}

/// <summary>
/// ベクタータイル内の単一レイヤー（例: "transportation", "water" 等）。
/// </summary>
public sealed class VectorTileLayer
{
    private readonly Lazy<IReadOnlyList<VectorTileFeature>>? deferredFeatures;
    private readonly IReadOnlyList<VectorTileFeature> features = [];
    private long deferredDecodeBytes;

    /// <summary>地物を指定して作るレイヤーを初期化する。</summary>
    public VectorTileLayer()
    {
    }

    /// <summary>地物を、最初に使われたときに読むレイヤーを初期化する。</summary>
    /// <param name="decodeFeatures">地物を読む処理。複数スレッドから同時に使われても 1 回だけ呼ぶ。</param>
    internal VectorTileLayer(Func<IReadOnlyList<VectorTileFeature>> decodeFeatures)
    {
        this.deferredFeatures = new Lazy<IReadOnlyList<VectorTileFeature>>(() =>
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            IReadOnlyList<VectorTileFeature> decoded = decodeFeatures();
            Volatile.Write(ref this.deferredDecodeBytes, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            return decoded;
        });
    }

    /// <summary>レイヤー名。</summary>
    public required string Name { get; init; }

    /// <summary>タイルローカル座標の最大解像度（既定 4096）。</summary>
    public uint Extent { get; init; } = 4096;

    /// <summary>レイヤーの MVT バージョン（通常 2）。</summary>
    public uint Version { get; init; } = 2;

    /// <summary>
    /// レイヤーに含まれる地物一覧。<see cref="VectorTileDecoder"/> が作るレイヤーでは、最初に使われたときに読む。
    /// 複数スレッドから同時に使ってよい。
    /// </summary>
    public IReadOnlyList<VectorTileFeature> Features
    {
        get => this.deferredFeatures?.Value ?? this.features;
        init
        {
            this.features = value;
            this.deferredFeatures = null;
        }
    }

    /// <summary>あとから地物を読んだときのメモリ割り当て量（バイト）。まだ読んでいなければ 0。</summary>
    internal long DeferredDecodeBytes => Volatile.Read(ref this.deferredDecodeBytes);
}

/// <summary>
/// デコード済みのベクタータイルデータ全体。
/// </summary>
public sealed class VectorTile
{
    /// <summary>タイルに含まれる全レイヤー。</summary>
    public IReadOnlyList<VectorTileLayer> Layers { get; init; } = [];

    /// <summary>
    /// デコードのあとで、使われたレイヤーの地物を読んだときのメモリ割り当て量の合計（バイト）。
    /// レイヤーが使われるたびに増えるため、保持量を見積もる側（キャッシュなど）は、都度読み直す。
    /// </summary>
    public long DeferredDecodeBytes
    {
        get
        {
            long total = 0;
            for (int i = 0; i < this.Layers.Count; i++)
            {
                total += this.Layers[i].DeferredDecodeBytes;
            }

            return total;
        }
    }

    /// <summary>
    /// 指定された名前のレイヤーを検索して取得する。
    /// </summary>
    /// <param name="name">レイヤー名。</param>
    /// <returns>該当するレイヤー、見つからない場合は <see langword="null"/>。</returns>
    public VectorTileLayer? GetLayer(string name)
    {
        for (int i = 0; i < this.Layers.Count; i++)
        {
            if (string.Equals(this.Layers[i].Name, name, StringComparison.Ordinal))
            {
                return this.Layers[i];
            }
        }

        return null;
    }
}
