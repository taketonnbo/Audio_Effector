---
description: 本プロジェクトにおけるテストコード作成ルール（5テストプロジェクト1対1対称配置、Unit/Integration Trait必須化と峻別基準、名前空間規則、sut命名、テストメソッド命名規則、日本語XMLコメント付与、モック・フェイク同期方針・WPFアニメーション/非同期待機パターン・フレーク対策方針）
---

# テストコード作成ルール

本プロジェクトにおいてテストコード（プロダクションと 1 対 1 対称の 5 テストプロジェクト）を記述・追加・保守する際は、以下のルールを厳守すること。

---

## 1. テストプロジェクトの構造と名前空間（1 対 1 対称配置）

### 1.1 プロジェクト・ディレクトリ配置の原則
テストコードは、プロダクションの 5 プロジェクトと **1 対 1 で対称なテストプロジェクト** に配置し、各プロジェクト内のディレクトリ構造もプロダクション側と完全に対称とします。

| テストプロジェクト | 対象本番プロジェクト | TFM / WPF | 並列実行 |
| :--- | :--- | :--- | :--- |
| `AudioEffector.Domain.Tests` | `AudioEffector.Domain` | `net10.0` / なし | 有効（xUnit 既定） |
| `AudioEffector.Application.Tests` | `AudioEffector.Application` | `net10.0` / なし | 有効（xUnit 既定） |
| `AudioEffector.Infrastructure.Tests` | `AudioEffector.Infrastructure` | `net10.0-windows` / なし | 有効（xUnit 既定） |
| `AudioEffector.McpServer.Tests` | `AudioEffector.McpServer` | `net10.0-windows` / なし | 有効（xUnit 既定） |
| `AudioEffector.Tests` | `AudioEffector` (Presentation / 起動) | `net10.0-windows` / **WPF** | 無効（STA 競合防止） |

- **共通テスト設定**: xUnit / Moq / coverlet / `Microsoft.NET.Test.Sdk` / `<Using Include="Xunit" />` / 共通 `NoWarn` / 対称 `<InternalsVisibleTo Include="$(MSBuildProjectName).Tests" />` は `Directory.Build.props` で一元管理。各テスト `.csproj` には固有設定と参照先のみ記述する。
- **層境界の厳守**: 各テストプロジェクトは対応する本番プロジェクトおよび下位層のみを参照し、上位層や WPF への越境参照を行わないこと。
- **ファイル命名規則**: `テスト対象クラス名Tests.cs`

| プロダクションコードの例 | テストコードの例 |
| :--- | :--- |
| `AudioEffector.Domain\Entities\Track.cs` | `AudioEffector.Domain.Tests\Entities\TrackTests.cs` |
| `AudioEffector.Application\ApplicationServices\PlaylistApplicationService.cs` | `AudioEffector.Application.Tests\ApplicationServices\PlaylistApplicationServiceTests.cs` |
| `AudioEffector.Infrastructure\Audio\AudioService.cs` | `AudioEffector.Infrastructure.Tests\Audio\AudioServiceTests.cs` |
| `AudioEffector.McpServer\Tools\LibraryTools.cs` | `AudioEffector.McpServer.Tests\Tools\LibraryToolsTests.cs` |
| `AudioEffector\Presentation\ViewModels\PlaylistViewModel.cs` | `AudioEffector.Tests\Presentation\ViewModels\PlaylistViewModelTests.cs` |

### 1.2 名前空間（Namespace）の命名規則
テストクラスの名前空間は、**`<テストプロジェクト名>` の配下に本番プロジェクト内のディレクトリ階層と同一の階層を連結**します（例: `namespace AudioEffector.Domain.Tests.Services;`、`namespace AudioEffector.Tests.Presentation.ViewModels;`）。

---

## 2. テストフレームワークと基本方針

1. **フレームワーク**: **xUnit**（.NET 10）。単体ケースは `[Fact]`、パラメータ化ケースは `[Theory]` + `[InlineData]` / `[MemberData]`。
2. **AAA (Arrange - Act - Assert) パターンの必須適用**:
   - 各テストメソッド内を準備（Arrange）・実行（Act）・検証（Assert）の 3 ブロックに分け、**`// Arrange`, `// Act`, `// Assert` コメントを必ず記載すること**（各フェーズの補足説明は任意）。
3. **独立性と再現性**: テストケース間で状態を共有せず、実行順序に依存しないこと。

### 2.1 単体テスト（`Unit`）と結合テスト（`Integration`）の峻別（`Trait` 必須化）

全 5 テストプロジェクトの **すべてのテストクラス** には、xUnit の **`[Trait("Category", "Unit")]`** または **`[Trait("Category", "Integration")]`** のいずれかを必須付与する。

- **クラス単位付与を原則** とする（1 クラス内に単体テストと結合テストが混在するやむを得ない場合のみ、クラス属性を省略して **全 `[Fact]` / `[Theory]` メソッドへ個別に** `[Trait("Category", "Unit")]` または `[Trait("Category", "Integration")]` を付与する。同一テストに対する `Category` の重複付与・`Unit`/`Integration` 以外の値指定・未付与はいずれも禁止）。
- **判定基準（古典学派 / Classical School ベース。以下の結合テスト条件に 1 つでも該当する場合は `Integration`、それ以外は `Unit` とする）**:

| 区分 | 付与属性 | 判定基準・対象範囲 | 代表例 |
| :--- | :--- | :--- | :--- |
| **単体テスト** | `[Trait("Category", "Unit")]` | **プロセス内のメモリ上だけで完結し、テスト間で共有状態を持たないテスト**。<br>単一クラスに限らず、複数の実クラス（Domain / Service / ViewModel 等）の連携や、実ファイル・実 IPC・実 UI をインメモリフェイク／スタブに差し替えた DI 組み立てテストも、プロセス外・実 UI に触れなければ `Unit` とする。 | `TrackTests`, `PlaylistApplicationServiceTests`, `LibraryViewModelTests`, `EnumToBooleanConverterTests`, インメモリフェイクを用いた複数クラス連携テスト |
| **結合テスト** | `[Trait("Category", "Integration")]` | 以下のいずれか 1 つでも伴うテスト（プロセス外依存・実 UI 境界を跨ぐもの）：<br>① **本物の DB / 実ファイル I/O**（JSON 読み書き、ファイルロック、一時ディレクトリでの永続化・保存先移行、実音声ファイル参照）<br>② **実 UI 層との接続**（WPF `Window` / `UserControl` / `Dialog` の実生成・描画、`Show()` / `UpdateLayout()`、XAML バインディング検証、STA）<br>③ **プロセス間通信 / ネットワーク / 外部ホスト**（Named Pipe IPC、Stdio / HTTP MCP サーバー起動、無線転送）<br>④ **OS デバイス / ネイティブ DLL**（NAudio 実デバイス・ネイティブ DLL ロード、実 MTP 機器） | `PlaylistPersistenceIntegrationTests`, `JsonRepositoryConcurrencyAndDiTests`, `AppIpcServerTests`, `StdioMcpIntegrationTests`, `NativeRuntimeIntegrationSmokeTests`, `MainWindowTests`, `*ViewTests`, `*DialogTests`, `BindingErrorDetectionTests` |

- **開発時の標準実装フロー（単体テスト先行 → 結合テスト追加）**:
  1. まず変更対象のロジック（ドメイン・ユースケース・ViewModel・複数実クラス連携等）について、インメモリ完結の **`[Trait("Category", "Unit")]` 単体テストを先行追加** し、正常系・境界系・異常系を高速に検証する。
  2. 実ファイル I/O・永続化・実 UI 層（WPF `Window` / `UserControl` / `Dialog`）・IPC/MCP・ネイティブ DLL 等の **プロセス外依存・実 UI 境界に触れる変更** がある場合は、続けて **`[Trait("Category", "Integration")]` の結合テストを追加・更新** する。
- **フィルタ実行・レポート出力および静的検証コマンド例**（隔離ビルド併用、`build_rules.md` 準拠。TRX レポート出力先は `.gitignore` 済みの `.agent_logs/test_results/` を標準とし、ソリューション全体の 5 プロジェクト実行時は上書き防止のため `LogFilePrefix` を使用。単一テストプロジェクト指定時は `LogFileName=unit-tests.trx` 等も可）:
  ```powershell
  # 隔離ビルド後に単体テストのみ高速実行（プロジェクト別 TRX レポート出力併用）
  dotnet test AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build" --no-build --filter "Category=Unit" --results-directory ".agent_logs\test_results" --logger "trx;LogFilePrefix=unit-tests"

  # 隔離ビルド後に結合テストのみ実行（プロジェクト別 TRX レポート出力併用）
  dotnet test AudioEffector.sln -p:UseArtifactsOutput=true -p:ArtifactsPath="$(Get-Location)\.agent_build" --no-build --filter "Category=Integration" --results-directory ".agent_logs\test_results" --logger "trx;LogFilePrefix=integration-tests"

  # Trait 付与漏れ・無効値の静的検証（差分モード / 全件モード）
  python tools/check_test_traits.py --base "<BaseBranch>" --prefer-origin-base
  python tools/check_test_traits.py --all
  ```

---

## 3. テスト対象のインスタンス名 (`sut`)

テスト対象インスタンス（System Under Test）の変数名は、統一して **`sut`** とすること。

---

## 4. テストメソッドの命名規則

テストメソッド名は、以下のフォーマットで日本語記述すること：

**`テスト対象の処理_テスト事前条件_期待される結果`**

- 例: `QualityLabel_サンプリングレートが48000超の場合_HiResを返す`、`SelectPlaylistAsync_古い読み込みが後から完了する_最新プレイリストの楽曲を維持する`、`Convert_一致するEnum値_Trueを返す`

---

## 5. 日本語 XML コメントの付与

各テストメソッドには、検証内容を明記した **日本語の XML コメント（`<summary>`）** を必ず付与すること。

```csharp
/// <summary>
/// サンプリングレートとビット深度の組み合わせにより、ハイレゾ音源として正しく判定されるかを検証します。
/// </summary>
[Theory]
[InlineData(96000, 24, true)]
public void IsHiRes判定_サンプリングレートとビット深度の組み合わせ_期待されるHiRes判定結果を返す(int sampleRate, int bitsPerSample, bool expectedIsHiRes)
{
    // Arrange
    var sut = new Track { SampleRate = sampleRate, BitsPerSample = bitsPerSample };

    // Act
    sut.IsHiRes = sut.SampleRate > 48000 || sut.BitsPerSample > 16;

    // Assert
    Assert.Equal(expectedIsHiRes, sut.IsHiRes);
}
```

---

## 6. モック・スタブ・フェイク作成と WPF / I/O テスト方針

### 6.1 テストダブル方針（古典学派）と実環境 `%APPDATA%` 設定依存の禁止（必須厳守）
- **インメモリ自前クラスは原則実物を使用**: ドメインサービス・アプリケーションサービス・値オブジェクト・インメモリイベントバス等、プロセス内で完結する自前クラスは過度にモック化せず実物を使用し、リファクタリング耐性と振る舞い検証の信頼性を高める。
- **永続化層は単体テストではインメモリフェイク**: リポジトリ等の永続化依存（`ITrackRepository` 等）は、単体テストでは軽量・型安全なインメモリフェイクへ差し替え、実ファイル I/O やロック排他は結合テスト（`Category=Integration`）で検証する。
- **外部副作用・具象 I/O はモック／スタブで検証**: ダイアログ表示・外部通知・NAudio デバイス操作・TagLibSharp パース・ファイル I/O・IPC 等のプロセス外副作用や具象 I/O はインターフェース経由でモック／スタブに差し替えて検証する。
- **実環境 `%APPDATA%\AudioEffector\settings.json` 依存禁止**: 非 DI コンストラクタ等で実環境設定を読むクラスをテストする際は、必ず `ISettingsService` モックまたは分離一時ディレクトリを注入し、ローカル環境設定値へ依存させないこと。

### 6.2 UI / WPF スレッド・リソース解放・デッドロック防止（必須厳守）
- **プロダクションコード変更の禁止**: テストを通しやすくする目的で本番コードを安易に変更せず、テスト側でリソース管理・後始末を徹底する（[loop_engineering_rules.md](loop_engineering_rules.md) 準拠）。
- **STA 共通ヘルパー `WpfStaTestHelper` の利用必須**:
  - 新規 WPF テストで `RunInStaThread` や `DispatcherFrame` 待機を独自コピペせず、[`WpfStaTestHelper.cs`](../../AudioEffector.Tests/Presentation/Helpers/WpfStaTestHelper.cs) を使用する（利用例: `DeviceManagerDialogTests.cs`, `LyricsViewTests.cs`）。
  - `RunInStaThread`: STA 生成、`Application` 初期化（`ShutdownMode.OnExplicitShutdown` — 既定 `OnLastWindowClose` による後続テスト描画失敗・`pack://` `UriFormatException` 防止）、`finally` での `Dispatcher.CurrentDispatcher.InvokeShutdown()`、スタックトレース保持再送出を一括提供。
  - `WaitForTaskWithDispatcherPump` / `WaitUntilWithDispatcherPump` / `FlushDispatcher`: `DispatcherFrame` によるデッドロック回避の非同期完了待機・条件ポーリング・優先度別キュー消化。
  - `InvokeCommandAndFlush` / `InvokeControlCommandAndFlush` / `InvokeMenuItemCommandAndFlush`: オフスクリーン環境での `CanExecute` 確認付きコマンド実行＋`Dispatcher` 消化（`ToggleButton` / `MenuItem` の二重反転防止のため既定 `toggleCheckedState: false`）。
  - `CreateThemeDictionary` / `EnsureAppConverterResources`: テーマ `ResourceDictionary` 読込と `App.xaml` 共通コンバーターのスコープ付き登録・自動復元。
- **仮想化 `ListBox` の実レンダリング検証**:
  - `VirtualizingStackPanel` + `ScrollViewer.CanContentScroll="True"` を用いるビューでは、オフスクリーンホスト `Window` の `Show()` + `UpdateLayout()` 上で、①内部 `ScrollViewer.ViewportHeight` が潰れていないこと（`ListBox.ActualHeight` と概ね一致）、②自動スクロール後にアクティブ行コンテナが非 `null` で `TransformToAncestor(scrollViewer)` の座標がビューポート内（中央仕様なら中央付近）に収まることを検証する（参照: `LyricsViewTests.cs`）。
- **コマンド活性（`Button.IsEnabled`）の実 WPF 反映検証**:
  - `CommandManager.RequerySuggested` 委譲型コマンド（`RelayCommand` 等）をバインドする UI 要素は、実ホスト `Window` 上で状態遷移後に追加のユーザー入力なしで `UpdateLayout()` 直後の `Button.IsEnabled` が期待通り遷移することを検証し、`InvalidateRequerySuggested()` 漏れによる非活性固着を防ぐ（参照: `LyricsViewTests.cs`）。
- **実ホスト `Window` STA テストの `IUiDispatcher` スタブ方針**:
  - **アンチパターン**: 実 WPF 描画＋`async Task` コマンド検証でスレッド判定なしの `ImmediateDispatcherStub` を注入すること（ワーカースレッド継続からの `RaiseCanExecuteChanged()` / `PropertyChanged` が `Dispatcher.VerifyAccess()` 違反の `InvalidOperationException` を起こす）。
  - **推奨**: `Dispatcher.CurrentDispatcher` をラップし `CheckAccess()` で即時実行／`Invoke`・`BeginInvoke` へマーシャリングするスタブと、`DispatcherSynchronizationContext` + `DispatcherFrame` ポンプ・`finally` の `InvokeShutdown()` を併用する（参照: `LrcGeneratorViewTests.cs` の `DispatcherUiDispatcherStub` / `RunInStaThreadAsync`）。
- **WPF 暗黙 `Dispatcher` 競合ガード（非スレッドプールかつ STA 限定取得）**:
  - スレッドプール（MTA）上で `BitmapImage` 等を生成するテストと共存すると非ポンプ `Dispatcher` が紐づくため、UI コアレッシング等で現在スレッドの `Dispatcher` を取得する際は必ず `!Thread.CurrentThread.IsThreadPoolThread && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA` でガードし、非該当またはシャットダウン時は同期フォールバックすること（参照: `DeviceBrowserViewModel.cs` の `ScheduleSelectionSummaryUpdate()`）。
- **`BindsTwoWayByDefault` コントロールの XAML バインディング検証**:
  - `ProgressBar.Value`（`RangeBase.Value`）等へ ViewModel の読み取り専用プロパティ（`private set` / getter 専用）をバインドする場合は XAML 側で `Mode=OneWay` を明示し、実 WPF ホスト `Window` 描画テスト（`BindingErrorTraceListener` 併用）で例外・バインディングエラー 0 件を検証する。
- **破壊的アクション・警告／注意テキストの三点突合検証**:
  - 削除・全リセット・上書き等の重要確認を伴う UI では、仕様書・実 XAML／確認ダイアログ・自動テストを三点突合する。重要注意 `TextBlock` には `x:Name` を付与して STA テストで必須キーワード（削除対象・削除非対象・復元不可等）をアサートし、確認ダイアログ呼出コマンドの単体テストではプロンプト本文とキャンセル時のデータ保持を検証する（参照: `SettingsDialog.xaml`, `SettingsDialogTests.cs`, `SettingsViewModelTests.cs`）。
- **WPF アニメーション（`AnimationClock` / `Storyboard`）の一時停止・状態反映検証**:
  - **アンチパターン**: `Thread.Sleep` や固定間隔ポーリングで「値が変わらなかったこと」をもって静止とみなす手法（高負荷時に `TimeManager` 遅延でフレークする）。
  - **推奨**: `CompositionTarget.Rendering` を購読してレンダリングフレームを確実に跨ぐ待機ヘルパーを用い、`try / finally` で購読解除・成否 `bool` を `Assert.True(...)` 検証する（参照: `MiniPlayerWindowTests.cs` の `WaitForRenderFrames`）。テスト都合で本番コードへ専用フックを安易に追加しないこと。

### 6.3 バックグラウンドタスクと競合し得るインメモリフェイク／スタブの同期方針
- バックグラウンドタスク（`Task.Run` 等）とテストスレッドが同時アクセスし得るフェイク（例: `FakeMtpDeviceClient`）では以下を徹底する（参照: `DeviceBrowserViewModelTests.cs`）：
  - 内部コレクションの読み書きを専用 `lock` オブジェクトで排他保護し、検証用プロパティはロック内で `.ToArray()` 等のスナップショットを返す。
  - テスト側コールバックフック（`OnGetFiles` 等）はデッドロック防止のため `lock` の外で呼び出す。
  - 同期コールバック内の待機は `Task.Wait()` / `GetAwaiter().GetResult()`（`xUnit1031`・スレッドプール枯渇要因）を避け、タイムアウト付き `ManualResetEventSlim` を `using` で破棄して使う。

### 6.4 `MainViewModel` 結合テストの 2 経路同時検証と実環境非汚染ガード
- `MainViewModel` へ新規サービス／リポジトリ／子 ViewModel を結合する際は、① **DI フル登録経路**（共有インスタンス経由のイベント連動成立）と ② **非 DI フォールバック経路**（生成順序ズレによる二重生成・購読漏れなし）を同時検証する（参照: `MainViewModelTests.cs`）。
- 非 DI 経路で `%APPDATA%\AudioEffector` を汚染しないよう、`App.ServiceProvider` へ一時ディレクトリ指しの `IDataDirectoryProvider` と最低限の基盤スタブ（`IUiDispatcher` / `ISettingsService` / `IAudioService` 等）を登録し、`try / finally` で `App.ServiceProvider` 復元と一時ディレクトリ削除を必ず実施する。

### 6.5 ファイル I/O・機器転送（順転送／逆転送／無線転送）系テストの必須境界パターン
- 正常系に加え、以下の境界ケースを必ず網羅する（参照: `MtpDataTransferAdapterTests.cs`, `DeviceManagerViewModelTests.cs`）：
  - **ファイル名サニタイズとパス逸脱防御**: コロン `:` 含む外部ファイル名（`Re:Zero.mp3` 等）の末尾セパレータ基準抽出、禁止文字置換、`.` / `..`・空名拒否、`IsPathWithinDirectory` の兄弟プレフィックス（`C:\Dest` 対 `C:\Dest2\file.mp3`）と末尾区切り境界。
  - **既存ファイル保護と途中キャンセル時削除**: 同名既存ファイル時に `false`/スキップを返し上書き・誤削除しないこと（`FileMode.CreateNew`＋`destCreated` フラグ）、および途中キャンセル・例外時に新規不完全ファイルのみ削除されること。
  - **ルート切断検知とキャンセル抑止・完了追跡**: 順転送の保存先消失・逆転送の転送元ルート不在／MTP 切断時に回復不能エラー（`WasAbortedByFatalError = true` 等）で安全中断し不完全ファイルを残さないこと、およびダイアログ閉鎖キャンセル時の結果通知抑止と進行中タスク（`ActiveImportTask` 等）の完了追跡。

### 6.6 `ISampleProvider` の NAudio `WaveBuffer` 互換テスト（必須）
- NAudio 実出力経路は `byte[]` を `WaveBuffer` 経由で `float[]` として `ISampleProvider.Read` へ渡すため、通常の `new float[]` テストのみでは `Array.Copy` / `Array.Clear` / `Span` による実行時 `ArrayTypeMismatchException` を検知できない。
- **必須**: `ISampleProvider` 実装の新規追加・`Read` 改修時は、`new WaveBuffer(new byte[sampleCount * sizeof(float)]).FloatBuffer` を渡す互換テスト（無音ゼロ埋め・オフセット書き込み経路を含む）を 1 ケース以上必ず含めること（参照: `BufferedAsyncSampleProviderTests.cs`）。

---

## 7. 非同期処理テストと並列フレーク防止方針

1. **戻り値**: 非同期テストは必ず **`async Task`**（`async void` 禁止）。
2. **競合・遅延の検証**: レースコンディションや最新状態整合は `TaskCompletionSource` 等で完了タイミングを制御したスタブで検証する。
3. **バックグラウンド起動する IPC サーバ・非同期サービスの起動／停止遷移検証**:
   - **アンチパターン**: `Task.Run` 等での起動直後や `Dispose()` 直後の OS リソース（Named Pipe 等）解放待ちに対し、短い固定タイムアウト（例: 150ms）で待機なし 1 回プローブすること（高負荷時にフレークする）。
   - **推奨**: 1 回あたり実運用相当タイムアウト（例: `300ms`）＋上限時間付き短間隔ポーリング（例: 上限 3 秒・25ms 間隔）で期待状態まで待機する（参照: `NamedPipeIpcReadinessProbeTests.cs` の `WaitForReadinessAsync`）。
4. **fire-and-forget 非同期初期化を持つ ViewModel のテスト**:
   - **アンチパターン**: プロパティセッターやコンストラクタで fire-and-forget 非同期処理を起動する ViewModel に対し、同期 `void` テストのまま直後に状態変更やアサートを行うこと（スレッドプール継続とレースしてフレークする）。
   - **推奨**: テストを `async Task` とし、初期化トリガー直後に該当完了タスク（例: `await sut.CheckDeviceAlbumsAsync();`）を明示待機してから Act / Assert へ進む（参照: `DeviceBrowserViewModelTests.cs`）。
5. **共有非同期初期化タスクのキャンセル非巻き添え回帰テスト**:
   - 複数経路から合流される共有初回ロード（`InitializeFavoritesAsync` / `EnsurePlaylistsLoadedAsync` 等）では、`TaskCompletionSource` で待機中に先行 `CancellationToken` をキャンセルしても後続合流元が正常完了すること（先行のみ `OperationCanceledException`）、および読込中の割り込み書き込みが古い非同期結果で上書き消失しないこと（`volatile`＋`onlyIfNotLoaded` ガード）を検証する（参照: `LibraryViewModelTests.cs`, `PlaylistViewModelTests.cs`）。
6. **フレーク修正時の Verifier 保護と再現確認（必須厳守）**:
   - フレーク解消を目的とした **テストケース削除、`Skip` 属性付与、アサーション弱体化・コメントアウトは一切禁止**（[loop_engineering_rules.md](loop_engineering_rules.md) の Verifier 保護に準拠）。
   - 修正後は対象テストの **単独連続実行** と **`.\tools\verify_loop.ps1 -Full` によるソリューション全体並列実行** の両方で安定合格を確認すること。
