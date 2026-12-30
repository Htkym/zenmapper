# ZenMapper — .NET 向けの C# オブジェクトマッパー

[English](README.md) · [Documentation index](llms.txt) · [マッピング規則](docs/mapping.md) · [AutoMapper からの移行](docs/migration.md) · [ZenValidation と Zendiator](docs/integrations.md) · [性能比較](#net-10-と-net-11-のオブジェクトマッパー比較)

ZenMapper は、AutoMapper と同じように `Profile` に書いた変換規則から、型付きの C# メソッドを生成します。`OrdersMaps.MapToOrderDto(order)` と直接呼び出せるので、どのプロファイルを使うかがコードから分かります。LINQ でも `orders.Select(OrdersMaps.MapToOrderDto)` と書けます。.NET 10 と .NET 11 に対応し、Native AOT でも動作します。

- **機密項目のコピーをビルド時に検出します。** 変換元のプロパティに `[MapSensitive]` を付けると、暗黙のコピーが `ZMAP0011` でエラーになります。コピーするか除外するかを明示してください。各項目の変換式は `obj/ZenMapperPlan.md` で確認できます。
- **差分更新を取り消せます。** `PatchValue<T>` は未指定と明示的な null を区別します。更新を拒否して[2項目を元に戻す処理](docs/performance.md#patch-and-rollback)の割り当ては、ウォームアップ後に **0 B** でした。
- **変換に失敗した項目が分かります。** [`TryMap`](docs/mapping.md#handle-invalid-input) はエラーのパスとコードを返します。[性能表](#net-10-と-net-11-のオブジェクトマッパー比較)には、変換成功時もエラーが1件ある場合も **0 B** だった例と、構造体を `Bitwise` で一括コピーした結果を載せています。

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

同じ型の組み合わせを複数のプロファイルで使う場合は、プロファイル名を含む静的メソッドを呼ぶか、[構成を分けます](docs/mapping.md#isolate-configurations)。0.1.0 から移行する場合は、**変換コードを生成するプロジェクトを再ビルドしてください**。型を指定する呼び出しとストリームの変換では、登録した変換先の型と一致する必要があります。

## 連携パッケージを選ぶ

`ZenMapper` は単独で使えます。必要な機能に合わせて片方だけ追加することも、両方を同じアプリで使うこともできます。

| 追加するパッケージ | 用途 |
| --- | --- |
| [ZenMapper.ZenValidation](src/ZenMapper.ZenValidation/README.md) と ZenValidation 0.3.0 | 変更した項目と関連するルールを再検証し、失敗したら値を元に戻します。 |
| [ZenMapper.Zendiator](src/ZenMapper.Zendiator/README.md) と Zendiator 2.2.0 | 応答や非同期ストリームを変換します。型付きの変換エラーや、変更に応じた通知も扱えます。 |

登録方法と併用例は[連携ガイド](docs/integrations.md)を参照してください。

## .NET 10 と .NET 11 のオブジェクトマッパー比較

[.NET 10 の結果](#net-10) · [.NET 11 の結果](#net-11) · [測定値のばらつき](docs/performance.md#how-much-do-direct-calls-vary)

ZenMapper で明細 1,000 件を新しいリストに変換した平均時間は .NET 10 で **6.93 µs**、.NET 11 で **7.32 µs** でした。どちらも結果のリストに 64,056 B を割り当てました。既存の注文 DTO を更新したときの割り当ては **0 B** でした。

注文 DTO を生成する直接呼び出しでは、初回の平均時間が比較対象で最速の ZMapper より .NET 10 で **35.4%**、.NET 11 で **37.0%** 短くなりました。定常時は両ランタイムとも最速の実装との平均時間の差が 3.4% 以内で、四分位範囲も重なるため同等と判定しました。

各セルの数値は、1 操作あたりの平均時間とマネージドメモリの割り当て量です。リストの測定値には全要素の変換を含みます。同じ条件の測定値がない箇所は「—」で示しました。空の呼び出しとの差を判別できない回があった測定値には「†」を付けています。

- Windows 11 x64、Intel Core Ultra 7 258V で、BenchmarkDotNet 0.16.0-preview.2 を使って Release ビルドを測定しました。
- 定常時は空の呼び出し分を差し引き、各実装を 30 回、直接呼び出しの M04 と M07 は 90 回測定しました。
- 複数のコンストラクターがある可変 DTO では `ConstructUsing` で引数なしのものを選びました。
- 注文 DTO の直接変換（M01 と M14）は別に測定しました。M01 は定常時の平均です。M14 は 16 個のプロセスで初回の変換を 1 回ずつ測定した平均で、プロセスの起動時間は含みません。

M08 と M09 の「＋検証」の行は ZenValidation 0.1.0 で測定しました。[連携ガイド](docs/integrations.md#validate-an-invoice)では `ZenMapper.ZenValidation` と一緒に ZenValidation 0.3.0 をインストールします。

### .NET 10

#### 注文 DTO の作成と初回の変換

| 処理 (.NET 10.0.16) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 新規 DTO | 7.48 ns / 96 B | 7.79 ns / 96 B | 7.47 ns / 96 B | 10.18 ns / 96 B | 7.82 ns / 96 B | 7.35 ns / 96 B | 8.00 ns / 96 B | 10.25 ns / 96 B | 10.16 ns / 96 B |
| M14 初回の変換 | 222.71 µs / 96 B | 350.81 µs / 96 B | 344.99 µs / 96 B | 470.73 µs / 120 B | — | 411.86 µs / 120 B | 356.90 µs / 96 B | 388.65 µs / 96 B | 360.02 µs / 96 B |

#### その他の直接呼び出し

| 処理 (.NET 10.0.16) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 構造体 | 0.019 ns† / 0 B | 0.020 ns† / 0 B | 0.009 ns† / 0 B | — | 1.88 ns / 0 B | 0.024 ns† / 0 B | 0.032 ns† / 0 B | 0.011 ns† / 0 B | 0.039 ns† / 0 B |
| M03 条件と型変換 | 14.03 ns / 96 B | 14.07 ns / 96 B | 13.99 ns / 96 B | 15.06 ns / 96 B | 14.86 ns / 96 B | 15.64 ns / 96 B | — | — | 15.18 ns / 96 B |
| M04 入れ子と平坦化 | 8.44 ns / 76 B | 9.22 ns / 76 B | 9.13 ns / 76 B | 10.03 ns / 76 B | 9.74 ns / 76 B | 9.00 ns / 76 B | — | — | 9.05 ns / 76 B |
| M05 明細 10 件 | 63.87 ns / 696 B | 70.80 ns / 696 B | 80.77 ns / 696 B | 77.28 ns / 696 B | 68.50 ns / 696 B | 74.64 ns / 696 B | — | 79.93 ns / 696 B | 78.70 ns / 696 B |
| M06 明細 1,000 件 | 6,929.72 ns / 64,056 B | 6,826.59 ns / 64,056 B | 6,901.33 ns / 64,056 B | 7,824.78 ns / 64,056 B | 7,097.71 ns / 64,056 B | 7,037.51 ns / 64,056 B | — | 7,774.59 ns / 64,056 B | 8,474.99 ns / 64,056 B |
| M06 座標 1,000 件 | 1,261.02 ns / 24,056 B | 2,287.20 ns / 24,056 B | 2,143.82 ns / 24,056 B | — | 2,222.64 ns / 24,056 B | 2,297.56 ns / 24,056 B | — | 2,311.39 ns / 24,056 B | 2,216.41 ns / 24,056 B |
| M07 上書き | 2.66 ns / 0 B | 2.99 ns / 0 B | 3.20 ns / 0 B | 2.69 ns / 0 B | 6.87 ns / 0 B | 2.58 ns / 0 B | — | 2.58 ns / 0 B | 3.11 ns / 0 B |
| M08 差分なし | 3.29 ns / 0 B | — | — | — | — | — | — | — | 2.21 ns / 0 B |
| M08 差分なし＋検証 | 3.35 ns / 0 B | — | — | — | — | — | — | — | 2.34 ns / 0 B |
| M09 2 項目の変更 | 3.94 ns / 0 B | — | — | — | — | — | — | — | 3.17 ns / 0 B |
| M09 2 項目の変更＋検証 | 15.45 ns / 0 B | — | — | — | — | — | — | — | 14.84 ns / 0 B |
| M10 既存の Span | 249.78 ns / 0 B | — | — | — | — | — | — | — | 692.89 ns / 0 B |
| M10 新規配列 | 811.68 ns / 24,024 B | 1,722.56 ns / 24,024 B | 1,708.55 ns / 24,024 B | — | 1,665.93 ns / 24,024 B | — | — | 1,709.81 ns / 24,024 B | 1,690.99 ns / 24,024 B |
| M11 派生型 | 3.06 ns / 32 B | 4.88 ns / 32 B | — | 3.64 ns / 32 B | 4.08 ns / 32 B | 3.49 ns / 32 B | — | 3.31 ns / 32 B | 3.65 ns / 32 B |
| M12 変換成功 | 9.02 ns / 0 B | — | — | — | — | — | — | 47.31 ns / 0 B | 36.39 ns / 0 B |
| M12 変換失敗 1 件 | 19.83 ns / 0 B | — | — | — | — | — | — | — | 37.49 ns / 0 B |

M02 の構造体変換にかかった時間の中央値は補正前が 0.803 ns、空の呼び出し分を引いた後が 0.024 ns でした。測定限界に近いため、速度の順位は判断できません。

#### スコープから取得した `IMapper` 経由

スコープから `IMapper` を取得した後の変換時間です。

| 処理 (.NET 10.0.16) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 新規 DTO | 8.09 ns / 96 B | 10.89 ns / 96 B | 15.00 ns / 96 B | 12.33 ns / 96 B |
| M13 / M02 構造体 | 0.701 ns / 0 B | 3.73 ns / 0 B | 9.35 ns / 0 B | 3.85 ns / 0 B |
| M03 条件と型変換 | 16.64 ns / 96 B | 19.11 ns / 96 B | 20.40 ns / 96 B | — |
| M04 入れ子と平坦化 | 9.38 ns / 76 B | 12.82 ns / 76 B | 17.15 ns / 76 B | — |
| M05 明細 10 件 | 66.88 ns / 696 B | 83.69 ns / 696 B | 89.74 ns / 696 B | 641.05 ns / 1,992 B |
| M06 明細 1,000 件 | 6,574.52 ns / 64,056 B | 7,105.78 ns / 64,056 B | 6,919.14 ns / 64,056 B | 54,139.03 ns / 195,408 B |
| M06 座標 1,000 件 | 1,325.14 ns / 24,056 B | 2,364.52 ns / 24,056 B | 2,461.00 ns / 24,056 B | 73,170.34 ns / 235,424 B |
| M07 上書き | 3.83 ns / 0 B | 5.80 ns / 0 B | 11.07 ns / 0 B | 21.27 ns / 0 B |
| M10 既存の Span | 230.61 ns / 0 B | — | — | — |
| M10 新規配列 | 818.63 ns / 24,024 B | 1,642.88 ns / 24,024 B | 1,819.70 ns / 24,024 B | — |
| M11 派生型 | 4.90 ns / 32 B | — | 19.57 ns / 32 B | — |

#### DI 経由の初回呼び出し

サービス登録、プロバイダーとスコープの作成、サービスの取得、変換、破棄までを 16 回測定しました。

| 処理 (.NET 10.0.16) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 初回の DI 解決と変換 | 16,438.88 µs / 5,064 B | 19,858.09 µs / 17,240 B | 70,365.12 µs / 271,152 B | 25,914.29 µs / 8,560 B |

### .NET 11

#### 注文 DTO の作成と初回の変換

| 処理 (.NET 11.0.0) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 新規 DTO | 7.54 ns / 96 B | 7.73 ns / 96 B | 7.30 ns / 96 B | 9.98 ns / 96 B | 7.62 ns / 96 B | 7.35 ns / 96 B | 7.97 ns / 96 B | 10.02 ns / 96 B | 9.98 ns / 96 B |
| M14 初回の変換 | 208.54 µs / 96 B | 336.59 µs / 96 B | 330.84 µs / 96 B | 440.19 µs / 120 B | — | 397.12 µs / 120 B | 346.69 µs / 96 B | 395.21 µs / 96 B | 352.97 µs / 96 B |

#### その他の直接呼び出し

| 処理 (.NET 11.0.0) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | 手書き |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 構造体 | 0.027 ns† / 0 B | 0.032 ns† / 0 B | 0.024 ns† / 0 B | — | 1.87 ns / 0 B | 0.025 ns† / 0 B | 0.015 ns† / 0 B | 0.005 ns† / 0 B | 0.024 ns† / 0 B |
| M03 条件と型変換 | 14.05 ns / 96 B | 15.13 ns / 96 B | 14.18 ns / 96 B | 14.26 ns / 96 B | 15.29 ns / 96 B | 14.83 ns / 96 B | — | — | 14.40 ns / 96 B |
| M04 入れ子と平坦化 | 8.69 ns / 76 B | 9.68 ns / 76 B | 9.11 ns / 76 B | 9.97 ns / 76 B | 9.75 ns / 76 B | 9.34 ns / 76 B | — | — | 9.47 ns / 76 B |
| M05 明細 10 件 | 64.83 ns / 696 B | 73.56 ns / 696 B | 74.08 ns / 696 B | 80.74 ns / 696 B | 75.92 ns / 696 B | 88.31 ns / 696 B | — | 77.81 ns / 696 B | 83.84 ns / 696 B |
| M06 明細 1,000 件 | 7,324.00 ns / 64,056 B | 7,634.36 ns / 64,056 B | 7,613.49 ns / 64,056 B | 8,158.74 ns / 64,056 B | 7,331.30 ns / 64,056 B | 7,488.63 ns / 64,056 B | — | 7,477.72 ns / 64,056 B | 8,034.17 ns / 64,056 B |
| M06 座標 1,000 件 | 1,214.38 ns / 24,056 B | 2,227.34 ns / 24,056 B | 2,158.47 ns / 24,056 B | — | 2,245.16 ns / 24,056 B | 2,331.19 ns / 24,056 B | — | 2,448.88 ns / 24,056 B | 2,204.01 ns / 24,056 B |
| M07 上書き | 2.53 ns / 0 B | 3.93 ns / 0 B | 2.81 ns / 0 B | 2.46 ns / 0 B | 6.74 ns / 0 B | 2.62 ns / 0 B | — | 2.53 ns / 0 B | 2.81 ns / 0 B |
| M08 差分なし | 3.06 ns / 0 B | — | — | — | — | — | — | — | 2.08 ns / 0 B |
| M08 差分なし＋検証 | 3.01 ns / 0 B | — | — | — | — | — | — | — | 2.12 ns / 0 B |
| M09 2 項目の変更 | 3.52 ns / 0 B | — | — | — | — | — | — | — | 3.12 ns / 0 B |
| M09 2 項目の変更＋検証 | 16.55 ns / 0 B | — | — | — | — | — | — | — | 15.00 ns / 0 B |
| M10 既存の Span | 252.78 ns / 0 B | — | — | — | — | — | — | — | 682.46 ns / 0 B |
| M10 新規配列 | 831.33 ns / 24,024 B | 1,736.42 ns / 24,024 B | 1,785.23 ns / 24,024 B | — | 1,860.75 ns / 24,024 B | — | — | 1,653.73 ns / 24,024 B | 1,690.70 ns / 24,024 B |
| M11 派生型 | 3.00 ns / 32 B | 4.10 ns / 32 B | — | 3.52 ns / 32 B | 3.67 ns / 32 B | 3.02 ns / 32 B | — | 3.15 ns / 32 B | 3.65 ns / 32 B |
| M12 変換成功 | 9.79 ns / 0 B | — | — | — | — | — | — | 44.22 ns / 0 B | 33.84 ns / 0 B |
| M12 変換失敗 1 件 | 18.40 ns / 0 B | — | — | — | — | — | — | — | 32.29 ns / 0 B |

M02 の構造体変換にかかった時間の中央値は補正前が 0.849 ns、空の呼び出し分を引いた後が 0.024 ns でした。測定限界に近いため、速度の順位は判断できません。

#### スコープから取得した `IMapper` 経由

スコープから `IMapper` を取得した後の変換時間です。

| 処理 (.NET 11.0.0) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 新規 DTO | 10.30 ns / 96 B | 14.58 ns / 96 B | 16.01 ns / 96 B | 11.49 ns / 96 B |
| M13 / M02 構造体 | 0.463 ns / 0 B | 3.26 ns / 0 B | 7.80 ns / 0 B | 3.64 ns / 0 B |
| M03 条件と型変換 | 14.68 ns / 96 B | 19.79 ns / 96 B | 23.21 ns / 96 B | — |
| M04 入れ子と平坦化 | 10.09 ns / 76 B | 13.31 ns / 76 B | 18.69 ns / 76 B | — |
| M05 明細 10 件 | 69.11 ns / 696 B | 108.63 ns / 696 B | 98.43 ns / 696 B | 708.03 ns / 1,992 B |
| M06 明細 1,000 件 | 7,023.89 ns / 64,056 B | 7,493.09 ns / 64,056 B | 7,222.21 ns / 64,056 B | 55,378.11 ns / 195,408 B |
| M06 座標 1,000 件 | 1,243.11 ns / 24,056 B | 2,251.60 ns / 24,056 B | 2,222.86 ns / 24,056 B | 65,774.91 ns / 235,424 B |
| M07 上書き | 3.21 ns / 0 B | 7.12 ns / 0 B | 12.06 ns / 0 B | 22.98 ns / 0 B |
| M10 既存の Span | 254.74 ns / 0 B | — | — | — |
| M10 新規配列 | 886.70 ns / 24,024 B | 1,662.80 ns / 24,024 B | 1,611.37 ns / 24,024 B | — |
| M11 派生型 | 4.57 ns / 32 B | — | 19.44 ns / 32 B | — |

#### DI 経由の初回呼び出し

サービス登録、プロバイダーとスコープの作成、サービスの取得、変換、破棄までを 16 回測定しました。

| 処理 (.NET 11.0.0) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 初回の DI 解決と変換 | 16,041.14 µs / 11,200 B | 19,692.78 µs / 17,008 B | 64,815.13 µs / 266,056 B | 24,975.98 µs / 14,688 B |

[割り当てを抑える API の選び方と比較条件](docs/performance.md) · [MIT ライセンス](LICENSE)
