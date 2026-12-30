# ZenMapper — .NET 向けの C# オブジェクトマッパー

[English](README.md) · [Documentation index](llms.txt) · [マッピング規則](docs/mapping.md) · [AutoMapper からの移行](docs/migration.md) · [ZenValidation と Zendiator](docs/integrations.md) · [性能比較](#net-10-と-net-11-のオブジェクトマッパー比較)

ZenMapper は、AutoMapper と同じように `Profile` に書いた変換規則から、型付きの C# メソッドを生成します。`OrdersMaps.MapToOrderDto(order)` と直接呼び出せるので、どのプロファイルを使うかがコードから分かります。LINQ でも `orders.Select(OrdersMaps.MapToOrderDto)` と書けます。.NET 10 と .NET 11 に対応し、Native AOT でも動作します。

- **機密項目のコピーをビルド時に検出します。** 変換元のプロパティに `[MapSensitive]` を付けると、暗黙のコピーが `ZMAP0011` でエラーになります。コピーするか除外するかを明示してください。各項目の変換式は `obj/ZenMapperPlan.md` で確認できます。
- **差分更新を取り消せます。** `PatchValue<T>` は未指定と明示的な null を区別します。更新を拒否して[2 項目を元に戻す処理](docs/performance.md#patch-and-rollback)の割り当ては、ウォームアップ後に **0 B** でした。
- **数値の変換に失敗した項目が分かります。** [`TryMap`](docs/mapping.md#handle-invalid-input) はエラーのパスとコードを返します。[3 項目の変換に成功した例](#net-10-と-net-11-のオブジェクトマッパー比較)では、1 秒あたりの処理件数が手書きの `TryParse` の **4.1 倍**（.NET 10）、**3.4 倍**（.NET 11）でした。成功時もエラー 1 件のときも、割り当ては **0 B** でした。
- **構造体をまとめてコピーできます。** 座標を表す 2 つの `readonly record struct` で数値項目の名前、型、順序が一致する例では、[`Bitwise`](docs/performance.md#reuse-an-output-buffer) が一括コピーを生成します。ランタイムは条件に応じて SIMD を使えます。既存の `Span` に座標 1,000 件を書き込んだときの割り当ては **0 B** でした。

## NuGet からインストールする

パッケージには `net10.0` と `net11.0` の DLL がそれぞれ入っています。C# 14 以降を使い、プロファイルを定義するプロジェクトに追加します。

```sh
dotnet add package ZenMapper --version 0.2.0
```

[ZenMapper](src/ZenMapper/README.md) にはソースジェネレーター、診断、コード修正が含まれます。ドメイン層で契約型だけを使う場合は、外部依存のない [ZenMapper.Abstractions](src/ZenMapper.Abstractions/README.md) を参照できます。

## 注文を変換する

`Orders.cs` に型と変換規則をまとめます。

```csharp
using ZenMapper;

namespace Shop;

public sealed record Order(int Id, decimal Price, int Quantity, string? Coupon);

public sealed record OrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string Coupon { get; set; } = "";
}

public sealed class Orders : Profile
{
    public Orders() => CreateMap<Order, OrderDto>()
        .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Quantity))
        .ForMember(d => d.Coupon, o => o.NullSubstitute("NONE"))
        .EnableProjection();
}
```

`Shop` 名前空間に `OrdersMaps` と `AppZenMapper` が生成されます。`Program.cs` から次のように呼び出せます。

```csharp
using System.Linq;
using Shop;
using ZenMapper;

var order = new Order(7, 12.50m, 3, null);
var dto = OrdersMaps.MapToOrderDto(order);
Order[] orders = [order];
var batch = orders.Select(OrdersMaps.MapToOrderDto).ToArray();
OrdersMaps.MapIntoOrderDto(order with { Quantity = 4 }, dto);

IMapper mapper = AppZenMapper.Default;
var other = mapper.Map<Order, OrderDto>(order);
var query = mapper.ProjectTo<Order, OrderDto>(new[] { order }.AsQueryable());
```

更新後の `dto.Total` は 50、`other.Coupon` は `"NONE"` です。

DI を使う場合はプロファイルの名前空間をインポートし、`services.AddZenMapper()` を呼びます。サービスに依存しないマッパーはシングルトンです。リゾルバーを使う構成ではスコープごとにマッパーを作成し、コンストラクターにリゾルバーを渡します。

`dotnet build --no-incremental -p:ZenMapperEmitPlan=true` を実行し、`obj/ZenMapperPlan.md` を開くと、項目ごとの変換式、null の扱い、コピー方法、利用できる操作を確認できます。[機密項目の扱い](docs/mapping.md#review-what-gets-copied)も確認してください。

## 目的に応じて呼び出し方を選ぶ

| 目的 | 設定・条件 | 生成される処理 |
| --- | --- | --- |
| 新しいオブジェクトを作る | `CreateMap<S, D>()` | `MapToD`、`MapToDList`、`MapToDArray` |
| 既存オブジェクトを更新する | 書き込み可能な参照型 | `MapIntoD` が対象のプロパティを上書き |
| 用意したバッファに書き込む | 要素の変換規則 | `MapIntoSpan` が書き込み前に長さを検査 |
| 変更した項目だけを書き込む | `EnablePatch()` | `PatchD` が未指定と同値の項目を飛ばし、変更マスクを返す |
| 入力をパースする | `EnableTryMap()` | `TryMapToD` が成功値またはエラーを順に返す |
| クエリで必要な列を選ぶ | `EnableProjection()` | `ProjectTo` がキャッシュした式木を使う |

null やコンストラクターの扱い、参照の共有、ZMAP 診断の解決方法は[マッピング規則](docs/mapping.md)を参照してください。

## 対応範囲と対象外の機能

変換する型の組み合わせを `CreateMap<S, D>()` で宣言し、メンバーを型付きの式で指定します。実行時の型登録やリフレクションによる自動変換、文字列を使うメンバー指定には対応していません。参照の同一性を追跡する辞書や、呼び出しごとに任意の値を渡す辞書も持ちません。

同じアセンブリ内で複数のプロファイルが同じ型の組み合わせを定義すると、既定の構成では `ZMAP0009` になります。先に[プロファイルごとに構成を分け](docs/mapping.md#isolate-configurations)、使いたいプロファイルの静的メソッドか、対応するマッパーを呼び出してください。

0.1.0 から移行する場合は、**変換コードを生成するプロジェクトを再ビルドしてください**。型を指定する呼び出しとストリームの変換では、登録した変換先の型と一致する必要があります。

## 連携パッケージを選ぶ

`ZenMapper` は単独で使えます。必要な機能に合わせて片方だけ追加することも、両方を同じアプリで使うこともできます。

| 追加するパッケージ | 用途 |
| --- | --- |
| [ZenMapper.ZenValidation](src/ZenMapper.ZenValidation/README.md) と ZenValidation 0.3.0 | 変更した項目と関連するルールを再検証し、失敗したら値を元に戻します。 |
| [ZenMapper.Zendiator](src/ZenMapper.Zendiator/README.md) と Zendiator 2.2.0 | 応答や非同期ストリームを変換します。型付きの変換エラーや、変更に応じた通知も扱えます。 |

登録方法と併用例は[連携ガイド](docs/integrations.md)を参照してください。

## .NET 10 と .NET 11 のオブジェクトマッパー比較

[.NET 10 の結果](#net-10) · [.NET 11 の結果](#net-11) · [測定値のばらつき](docs/performance.md#how-much-do-direct-calls-vary)

明細 1,000 件を新しいリストに変換した平均時間は .NET 10 で **6.15 µs**、.NET 11 で **6.41 µs** でした。どちらもリストと変換先のオブジェクトに計 64,056 B を割り当てました。既存の注文 DTO への上書きは **0 B** でした。

注文 DTO を生成する初回の直接呼び出し（M14）は、両ランタイムとも ZenMapper が最速でした。次に速かった Mapperly と比べ、平均時間は .NET 10 で **32.8%**、.NET 11 で **36.6%** 短くなりました。[コンストラクターの自動選択と明示指定](docs/performance.md#first-call-and-constructor-selection)も比較しました。

各セルは 1 操作あたりの平均時間とマネージドメモリの割り当て量です。コレクションは全要素を含みます。同じ条件で比較できない箇所には「—」、空の呼び出しとの差を判別できない回があった箇所には「†」を付けています。

- Windows 11 x64、Intel Core Ultra 7 258V で、BenchmarkDotNet 0.16.0-preview.2 を使って Release ビルドを測定しました。
- 定常時は実装の実行順を反転した 2 巡で各 15 回測り、空の呼び出し分を差し引いた 30 回の平均を示しています。
- 複数のコンストラクターがある可変 DTO では `ConstructUsing` で引数なしのものを選びました。M14 は新しいプロセス 16 個で初回の呼び出しを 1 回ずつ測定した平均です。プロセスの起動時間は含みません。
- M08 と M09 の「＋検証」は ZenValidation 0.3.0 で測定しました。[更新を拒否して元に戻す処理](docs/performance.md#patch-and-rollback)は別に確認しています。

### .NET 10

#### 注文 DTO の作成と初回の変換

| 処理 (.NET 10.0.16) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 新規 DTO | 6.74 ns / 96 B | 7.52 ns / 96 B | 7.07 ns / 96 B | 9.58 ns / 96 B | 7.18 ns / 96 B | 7.31 ns / 96 B | 7.38 ns / 96 B | 9.41 ns / 96 B | 9.96 ns / 96 B |
| M14 初回の変換 | 210.07 µs / 96 B | 312.64 µs / 96 B | 323.24 µs / 96 B | 429.73 µs / 120 B | — | 371.80 µs / 120 B | 334.61 µs / 96 B | 357.54 µs / 96 B | 337.50 µs / 96 B |

#### その他の直接呼び出し

| 処理 (.NET 10.0.16) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 構造体 | 0.038 ns† / 0 B | 0.008 ns† / 0 B | 0.008 ns† / 0 B | — | 1.77 ns / 0 B | 0.042 ns† / 0 B | 0.036 ns† / 0 B | 0.004 ns† / 0 B | 0.013 ns† / 0 B |
| M03 条件と型変換 | 12.35 ns / 96 B | 13.44 ns / 96 B | 12.19 ns / 96 B | 13.02 ns / 96 B | 13.08 ns / 96 B | 13.78 ns / 96 B | — | — | 13.22 ns / 96 B |
| M04 入れ子と平坦化 | 9.05 ns / 76 B | 10.17 ns / 76 B | 9.99 ns / 76 B | 9.98 ns / 76 B | 8.94 ns / 76 B | 9.17 ns / 76 B | — | — | 8.51 ns / 76 B |
| M05 明細 10 件 | 57.21 ns / 696 B | 64.73 ns / 696 B | 63.37 ns / 696 B | 69.09 ns / 696 B | 67.59 ns / 696 B | 69.07 ns / 696 B | — | 68.01 ns / 696 B | 70.50 ns / 696 B |
| M06 明細 1,000 件 | 6,153.08 ns / 64,056 B | 6,323.77 ns / 64,056 B | 6,189.61 ns / 64,056 B | 6,549.21 ns / 64,056 B | 6,213.68 ns / 64,056 B | 6,146.57 ns / 64,056 B | — | 6,530.18 ns / 64,056 B | 7,203.70 ns / 64,056 B |
| M06 座標 1,000 件 | 1,158.28 ns / 24,056 B | 2,105.03 ns / 24,056 B | 2,142.30 ns / 24,056 B | — | 2,155.89 ns / 24,056 B | 2,122.09 ns / 24,056 B | — | 2,137.71 ns / 24,056 B | 2,112.28 ns / 24,056 B |
| M07 上書き | 2.31 ns / 0 B | 3.00 ns / 0 B | 2.69 ns / 0 B | 2.27 ns / 0 B | 6.42 ns / 0 B | 2.43 ns / 0 B | — | 2.56 ns / 0 B | 2.88 ns / 0 B |
| M08 差分なし | 2.07 ns / 0 B | — | — | — | — | — | — | — | 2.16 ns / 0 B |
| M08 差分なし＋検証 | 2.11 ns / 0 B | — | — | — | — | — | — | — | 2.10 ns / 0 B |
| M09 2 項目の変更 | 2.84 ns / 0 B | — | — | — | — | — | — | — | 3.06 ns / 0 B |
| M09 2 項目の変更＋検証 | 14.48 ns / 0 B | — | — | — | — | — | — | — | 14.20 ns / 0 B |
| M10 既存の Span | 219.48 ns / 0 B | — | — | — | — | — | — | — | 582.05 ns / 0 B |
| M10 新規配列 | 715.57 ns / 24,024 B | 1,528.01 ns / 24,024 B | 1,521.33 ns / 24,024 B | — | 1,512.00 ns / 24,024 B | — | — | 1,520.69 ns / 24,024 B | 1,530.34 ns / 24,024 B |
| M11 派生型 | 3.01 ns / 32 B | 3.83 ns / 32 B | — | 3.13 ns / 32 B | 3.45 ns / 32 B | 2.75 ns / 32 B | — | 2.80 ns / 32 B | 3.63 ns / 32 B |
| M12 変換成功 | 8.69 ns / 0 B | — | — | — | — | — | — | 46.54 ns / 0 B | 35.84 ns / 0 B |
| M12 変換失敗 1 件 | 22.60 ns / 0 B | — | — | — | — | — | — | — | 35.97 ns / 0 B |

M02 の構造体の変換時間の中央値は、空の呼び出し分を差し引く前が 0.747 ns、差し引いた後が 0.040 ns です。測定限界に近いため、速度の順位は付けていません。

#### スコープから取得した `IMapper` 経由

スコープから `IMapper` を取得した後の変換時間です。

| 処理 (.NET 10.0.16) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 新規 DTO | 7.42 ns / 96 B | 10.08 ns / 96 B | 14.36 ns / 96 B | 10.91 ns / 96 B |
| M13 / M02 構造体 | 0.444 ns / 0 B | 3.27 ns / 0 B | 7.68 ns / 0 B | 3.71 ns / 0 B |
| M13 / M03 条件と型変換 | 13.68 ns / 96 B | 16.65 ns / 96 B | 19.06 ns / 96 B | — |
| M13 / M04 入れ子と平坦化 | 8.53 ns / 76 B | 12.40 ns / 76 B | 17.15 ns / 76 B | — |
| M13 / M05 明細 10 件 | 62.64 ns / 696 B | 72.29 ns / 696 B | 77.08 ns / 696 B | 544.58 ns / 1,992 B |
| M13 / M06 明細 1,000 件 | 8,725.22 ns / 64,056 B | 6,743.63 ns / 64,056 B | 6,571.72 ns / 64,056 B | 49,705.96 ns / 195,408 B |
| M13 / M06 座標 1,000 件 | 1,142.85 ns / 24,056 B | 2,135.86 ns / 24,056 B | 2,159.02 ns / 24,056 B | 63,939.74 ns / 235,424 B |
| M13 / M07 上書き | 4.44 ns / 0 B | 6.43 ns / 0 B | 11.28 ns / 0 B | 21.53 ns / 0 B |
| M13 / M10 既存の Span | 295.36 ns / 0 B | — | — | — |
| M13 / M10 新規配列 | 909.27 ns / 24,024 B | 1,716.45 ns / 24,024 B | 2,135.98 ns / 24,024 B | — |
| M13 / M11 派生型 | 4.38 ns / 32 B | — | 18.65 ns / 32 B | — |

#### DI 経由の初回呼び出し

サービス登録、プロバイダーとスコープの作成、サービスの取得、変換、破棄までを 16 回測定しました。

| 処理 (.NET 10.0.16) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 初回の DI 解決と変換 | 15,048.54 µs / 5,064 B | 18,803.65 µs / 17,264 B | 62,935.94 µs / 283,532 B | 23,658.03 µs / 8,560 B |

### .NET 11

#### 注文 DTO の作成と初回の変換

| 処理 (.NET 11.0.1) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 新規 DTO | 7.10 ns / 96 B | 7.75 ns / 96 B | 9.88 ns / 96 B | 12.96 ns / 96 B | 9.08 ns / 96 B | 7.38 ns / 96 B | 7.74 ns / 96 B | 9.76 ns / 96 B | 10.08 ns / 96 B |
| M14 初回の変換 | 175.91 µs / 96 B | 277.47 µs / 96 B | 285.56 µs / 96 B | 361.84 µs / 120 B | — | 324.07 µs / 120 B | 311.69 µs / 96 B | 324.93 µs / 96 B | 296.69 µs / 96 B |

#### その他の直接呼び出し

| 処理 (.NET 11.0.1) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 構造体 | 0.039 ns† / 0 B | 0.036 ns† / 0 B | 0.023 ns† / 0 B | — | 1.93 ns / 0 B | 0.030 ns† / 0 B | 0.022 ns† / 0 B | 0.084 ns† / 0 B | 0.044 ns† / 0 B |
| M03 条件と型変換 | 15.66 ns / 96 B | 18.16 ns / 96 B | 16.47 ns / 96 B | 17.86 ns / 96 B | 18.08 ns / 96 B | 17.61 ns / 96 B | — | — | 15.77 ns / 96 B |
| M04 入れ子と平坦化 | 9.94 ns / 76 B | 11.55 ns / 76 B | 13.96 ns / 76 B | 11.92 ns / 76 B | 12.72 ns / 76 B | 12.12 ns / 76 B | — | — | 10.21 ns / 76 B |
| M05 明細 10 件 | 62.81 ns / 696 B | 72.53 ns / 696 B | 74.91 ns / 696 B | 83.77 ns / 696 B | 71.62 ns / 696 B | 75.12 ns / 696 B | — | 78.99 ns / 696 B | 78.20 ns / 696 B |
| M06 明細 1,000 件 | 6,409.17 ns / 64,056 B | 8,086.70 ns / 64,056 B | 10,022.36 ns / 64,056 B | 7,374.03 ns / 64,056 B | 6,667.39 ns / 64,056 B | 6,719.61 ns / 64,056 B | — | 7,307.58 ns / 64,056 B | 7,680.20 ns / 64,056 B |
| M06 座標 1,000 件 | 1,139.04 ns / 24,056 B | 2,031.99 ns / 24,056 B | 2,050.71 ns / 24,056 B | — | 2,062.91 ns / 24,056 B | 2,037.84 ns / 24,056 B | — | 2,027.16 ns / 24,056 B | 2,078.45 ns / 24,056 B |
| M07 上書き | 2.91 ns / 0 B | 2.82 ns / 0 B | 2.81 ns / 0 B | 2.63 ns / 0 B | 6.79 ns / 0 B | 2.33 ns / 0 B | — | 2.37 ns / 0 B | 2.82 ns / 0 B |
| M08 差分なし | 2.30 ns / 0 B | — | — | — | — | — | — | — | 2.50 ns / 0 B |
| M08 差分なし＋検証 | 2.04 ns / 0 B | — | — | — | — | — | — | — | 2.15 ns / 0 B |
| M09 2 項目の変更 | 3.75 ns / 0 B | — | — | — | — | — | — | — | 3.98 ns / 0 B |
| M09 2 項目の変更＋検証 | 14.29 ns / 0 B | — | — | — | — | — | — | — | 14.26 ns / 0 B |
| M10 既存の Span | 224.52 ns / 0 B | — | — | — | — | — | — | — | 616.15 ns / 0 B |
| M10 新規配列 | 764.46 ns / 24,024 B | 1,623.34 ns / 24,024 B | 1,629.35 ns / 24,024 B | — | 1,654.84 ns / 24,024 B | — | — | 1,638.97 ns / 24,024 B | 1,606.48 ns / 24,024 B |
| M11 派生型 | 3.61 ns / 32 B | 5.13 ns / 32 B | — | 4.19 ns / 32 B | 4.56 ns / 32 B | 3.24 ns / 32 B | — | 3.33 ns / 32 B | 4.40 ns / 32 B |
| M12 変換成功 | 11.46 ns / 0 B | — | — | — | — | — | — | 53.54 ns / 0 B | 38.66 ns / 0 B |
| M12 変換失敗 1 件 | 23.19 ns / 0 B | — | — | — | — | — | — | — | 38.11 ns / 0 B |

M02 の構造体の変換時間の中央値は、空の呼び出し分を差し引く前が 0.783 ns、差し引いた後が 0.034 ns です。測定限界に近いため、速度の順位は付けていません。

#### スコープから取得した `IMapper` 経由

スコープから `IMapper` を取得した後の変換時間です。

| 処理 (.NET 11.0.1) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 新規 DTO | 8.89 ns / 96 B | 12.72 ns / 96 B | 18.50 ns / 96 B | 13.20 ns / 96 B |
| M13 / M02 構造体 | 0.605 ns / 0 B | 4.66 ns / 0 B | 9.18 ns / 0 B | 3.87 ns / 0 B |
| M13 / M03 条件と型変換 | 16.91 ns / 96 B | 20.88 ns / 96 B | 35.35 ns / 96 B | — |
| M13 / M04 入れ子と平坦化 | 10.39 ns / 76 B | 14.72 ns / 76 B | 20.31 ns / 76 B | — |
| M13 / M05 明細 10 件 | 94.05 ns / 696 B | 108.04 ns / 696 B | 111.76 ns / 696 B | 914.12 ns / 1,992 B |
| M13 / M06 明細 1,000 件 | 9,017.30 ns / 64,056 B | 9,514.29 ns / 64,056 B | 9,549.66 ns / 64,056 B | 60,508.32 ns / 195,408 B |
| M13 / M06 座標 1,000 件 | 1,455.33 ns / 24,056 B | 2,758.24 ns / 24,056 B | 2,770.04 ns / 24,056 B | 81,652.58 ns / 235,424 B |
| M13 / M07 上書き | 4.47 ns / 0 B | 8.58 ns / 0 B | 14.97 ns / 0 B | 21.86 ns / 0 B |
| M13 / M10 既存の Span | 307.83 ns / 0 B | — | — | — |
| M13 / M10 新規配列 | 1,226.39 ns / 24,024 B | 2,325.97 ns / 24,024 B | 2,131.81 ns / 24,024 B | — |
| M13 / M11 派生型 | 5.27 ns / 32 B | — | 22.28 ns / 32 B | — |

#### DI 経由の初回呼び出し

サービス登録、プロバイダーとスコープの作成、サービスの取得、変換、破棄までを 16 回測定しました。

| 処理 (.NET 11.0.1) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 初回の DI 解決と変換 | 12,170.88 µs / 5,032 B | 15,305.32 µs / 16,696 B | 50,632.93 µs / 266,152 B | 18,423.03 µs / 8,520 B |

[割り当てを抑える API の選び方と比較条件](docs/performance.md) · [MIT ライセンス](LICENSE)
