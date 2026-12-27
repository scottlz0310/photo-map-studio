# PhotoMapStudio.Rendering

ベクタータイル（MVT）を [SkiaSharp](https://github.com/mono/SkiaSharp) で **1 枚の画像として描く** .NET ライブラリです。WinUI・Windows App SDK には依存しません。

[PhotoMapStudio](https://github.com/scottlz0310/photo-map-studio)（撮影地点の地図画像を生成するアプリ）の描画層を切り出したもので、他のアプリ（PhotoGeoExplorer など）からも使えます。タイルの取得・デコードは [`PhotoMapStudio.Tiles`](https://www.nuget.org/packages/PhotoMapStudio.Tiles/) が担います。

- 対象: .NET 10
- 依存: `PhotoMapStudio.Tiles`、`SkiaSharp`（4.157.0）

## できること

- **表示範囲全体を 1 枚の画像として描く**（256px のタイルに分割しないので、注記がタイルの境界で切れません）
- **連続ズーム**: `Zoom` は `double`。取得するタイルのズームは整数、表示倍率は連続値です
- **物理ピクセルの画像寸法と画素密度**: 画像の寸法とズームは物理ピクセルで指定し、表示の画素密度（DPI）は `PixelRatio` で伝えます。文字・線幅などが、画素密度によらず画面上（論理ピクセル）で同じ大きさになります
- **地図の回転**: `Bearing` で、画像の上にする方位（度。北が 0、東が 90）を指定できます。地名と記号はまっすぐのまま、道路名は道路に沿って描きます
- **地図の傾き**: `Pitch` で、地図を見下ろす傾き（度。真上が 0、最大 60）を指定できます。遠くほど小さく写り、地名と記号はまっすぐ、同じ大きさのまま描きます
- **建物の立体表示**: `ExtrudeBuildings` で、傾けた地図（ズーム 17 以上）の建物を、高さのある立体として描けます（`OpenMapTilesStyle`。既定は無効）
- **キャンセル**: 取得と描画の途中（スタイルの中を含む）で確認し、キャンセルされたら `OperationCanceledException` で終わります（画像を返しません）
- **欠落タイルの判別**: オフライン・配信範囲外のタイルを、結果の集計（`UnavailableTileCount`・`AbsentTileCount`・`IsComplete`）で判別できます。失敗を黙って隠しません
- **画像の所有権**: 描画のたびに新しい画像を返します。`VectorViewResult` が所有し、`TakeImage()` で引き取れます
- **事前デコード**: 描画せずに、中心を囲む 2×2 枚のタイルを取得・デコードしてデコード済みキャッシュへ入れます（`IVectorMapPrefetcher.PrefetchAsync`。次の描画でデコードのコストを払わずに済みます）
- **高速化**: 表示範囲外の地物を描かない最適化（常に有効）、帯の並列描画・注記の並列（`BandCount`・`ParallelLabels`。既定は無効）、デコード済みタイルのキャッシュ（`DecodedTileCache`）
- **スタイル**: OpenMapTiles スキーマ（`OpenMapTilesStyle`）と国土地理院の最適化ベクトル（`GsiVectorStyle`）。`IVectorMapStyle` で差し替えられます
- **注記の言語**: `OpenMapTilesStyle(profile, language)` と `OpenMapTilesRoadOverlayStyle(language)` で、`OpenMapTilesLabelLanguage.Japanese`（既定。`name:ja` → `name`）か `English`（`name:en` → ローマ字表記の `name:latin` → `name`）を指定します。指定した名前がデータに無い地物は、現地の名前になります。`GsiVectorStyle` は日本語のみです
- **道路だけの重ね表示**: `OpenMapTilesRoadOverlayStyle` は、背景を透明にして、道路の芯線・道路名（白フチ）・経路番号の盾だけを描きます。航空写真などの上へ、同じ中心・ズーム・寸法・画素密度で描いた画像を重ねて使います。トンネルの道路は破線にし、歩道・階段・通路・ホームは描きません。隣り合うタイルがバッファに持つ同じ道路を二重に描かないように、線はタイルの範囲で切り抜きます（`IVectorMapStyle.ClipsLinesToTile`。自作の重ね表示のスタイルでも使えます）。出典（OpenFreeMap / OpenMapTiles / OpenStreetMap）の表示は、重ねる側の画像の出典と併せて必要です

## 使い方

```csharp
using PhotoMapStudio.Rendering;
using PhotoMapStudio.Tiles;
using PhotoMapStudio.Tiles.Vector;
using SkiaSharp;

using var http = new HttpClient();

// 配信元へは、自分のアプリの名称と連絡先で表明する（PhotoMapStudio.Tiles の README を参照）
http.DefaultRequestHeaders.UserAgent.ParseAdd("MyApp/1.0 (+https://example.com/myapp)");

using var cache = new FileSystemTileCache(Path.Combine(Path.GetTempPath(), "MyApp", "tiles"));
using var openFreeMap = new OpenFreeMapTileSource(http, urlTemplateStore: cache);
IVectorTileSource source = new CachedVectorTileSource(openFreeMap, cache);

using var style = new OpenMapTilesStyle();
var renderer = new VectorMapRenderer(source, style, new DecodedTileCache(128L * 1024 * 1024));

// 中心の緯度経度・連続ズーム・物理ピクセルの寸法で描く
var request = new VectorViewRequest(CenterLatitude: 35.681, CenterLongitude: 139.767, Zoom: 15.4, PixelWidth: 1366, PixelHeight: 1220)
{
    AllowIncompleteMaps = true,   // 一時的な通信失敗のタイルを欠落として許し、結果で判別する
    BandCount = Math.Clamp(Environment.ProcessorCount, 1, 8),
    ParallelLabels = true,
    PixelRatio = 1.0,             // 表示の画素密度（150% DPI なら 1.5）。Zoom と寸法は物理ピクセルのまま渡す
};

using VectorViewResult result = await renderer.RenderViewAsync(request, CancellationToken.None);
if (!result.IsComplete)
{
    Console.WriteLine($"{result.MissingTileCount} 枚のタイルが欠けています");
}

SKImage image = result.Image;           // この結果が所有する。引き取るときは result.TakeImage()
```

- ズームは、256px のタイルを物理ピクセルで数えた連続値です。画素密度の高い表示（例: 200% DPI）では、表示の物理ピクセルに合わせた寸法とズームを渡し、画素密度を `PixelRatio`（200% なら 2.0）で伝えてください。伝えないと、文字・線幅などが物理ピクセルで固定のため、画素密度が高いほど画面上では小さくなります。`PixelRatio` は 1.0 が既定で、そのときの出力は従来と同じです。指定できるのは `VectorViewRequest.MinPixelRatio`（1/16）以上 `MaxPixelRatio`（16）以下で、範囲外は `ArgumentOutOfRangeException` になります
- `Bearing` を指定すると、地図は画像の中心を軸に回ります。90 なら東が上です。360 度の範囲の外の値は同じ向きとして扱い、有限でない値は `ArgumentOutOfRangeException` になります。90 度の倍数以外では、取得するタイルが増え、描画も遅くなります。画像に重ねるピンや出典は、呼び出し側が同じ方位で位置を求めてください
- `Pitch` を指定すると、`Bearing` で回した地図を、画像の上の向きへ傾けます。画像の中心の位置と縮尺は変わりません。カメラは画像の中心から、画像の高さの 1.5 倍の距離にあります。指定できるのは 0 以上 `VectorViewRequest.MaxPitch`（60）以下で、範囲外は `ArgumentOutOfRangeException` になります。遠くまで写るので、傾きが大きいほど取得するタイルが増え、描画も遅くなります
- `ExtrudeBuildings` は、`Pitch` が 0 より大きく、論理ズーム（`PixelRatio` を除いたズーム）が 17 以上で、スタイルが `OpenMapTilesStyle` のときだけ効きます。それ以外では、指定しても画像は変わりません。建物は道路や線路の上、地名・施設名・記号の下に描きます。高さは配信データの値で、値のない建物は 5 m です。画像の下の外に建つ高い建物の上部も写るため、取得するタイルがわずかに増えることがあります
- 自作の `IVectorMapStyle` で `Pitch` を使うときは、`tileToCanvasMatrix` に遠近が入ります。変換の前に奥行き（`Persp0 * x + Persp1 * y + Persp2`）を求め、点は奥行きが 0 以下なら描かず、線は奥行きが正の範囲へ切り抜いてください。カメラの後ろ（負）の点は反転した位置へ、奥行きがちょうど 0 の点は画像の左上 `(0, 0)` へ変換されるため、変換した後の位置だけでは見分けられません
- `BandCount` の最良値はコア数に近く、コア数より多いと遅くなり得ます。並列にすると、線や注記の縁の半透明画素が、並列にしない場合と最大 20 程度（/255）ずれ得ます（見た目は同じ）
- 描画の途中でキャンセルされたとき、画像は返りません。`OperationCanceledException` になります

### 事前デコード

```csharp
// 同じレンダラー（DecodedTileCache を指定したもの）で、操作が止まったあとの地点を先に読んでおく
IVectorMapPrefetcher prefetcher = renderer;
await prefetcher.PrefetchAsync(new VectorPrefetchRequest(CenterLatitude: 35.681, CenterLongitude: 139.767, Zoom: 15.4), CancellationToken.None);
```

- 取得ズーム（連続ズームの切り捨て。取得元の最大ズームで頭打ち）で、中心を囲む 2×2 枚を取得・デコードします。範囲外（南北の外）は飛ばし、経度は折り返します。配信範囲外のタイルは入れるものがないので飛ばします
- **`DecodedTileCache` を指定していないレンダラーでは、効果がないため `InvalidOperationException` になります**
- 取得・デコードの失敗は握りつぶさず、`TileFetchException` で返します（最適化なので無視するかは呼び出し側が決めます）
- キャンセルされたら `OperationCanceledException` で終わります。キャッシュへは、デコードが済んだタイルだけを 1 枚ずつ入れます
- 描画と同時に呼んでも壊れません。同じタイルを同時に取得・デコードする場合は、二重にデコードすることがあります（結果は同じ）
- いつ・どこへ事前デコードするかは、呼び出し側が決めます。`IVectorMapRenderer` は変えていないので、利用側の既存の実装は壊れません

## フォント

日本語の注記には、システムの書体（Yu Gothic UI・Meiryo・Hiragino Sans・Noto Sans CJK JP・MS Gothic の順。無ければ日本語の文字を描ける書体）を使います。書体は同梱しません。選択は `VectorMapFontHelper` が行い、同じ書体を出典などの描画にも使えます。

## SkiaSharp のバージョン

このパッケージは SkiaSharp 4.157.0 に依存します。利用側のアプリは、Skia 系のパッケージ（`SkiaSharp.Views.WinUI`・`SkiaSharp.HarfBuzz`・`SkiaSharp.NativeAssets.*` など）を**同じ版で明示**してください。別のライブラリが古い SkiaSharp を引くと、版の不一致で実行時に失敗することがあります。

## ライセンスと出典

MIT License。地図データの出典・利用条件は、各配信元（OpenFreeMap / OpenStreetMap、国土地理院など）の規約に従ってください。表示するときは、出典の表示が必要です。

## 公開手順

[docs/development/releasing-rendering.md](https://github.com/scottlz0310/photo-map-studio/blob/main/docs/development/releasing-rendering.md)
