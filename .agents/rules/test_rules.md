---
description: 本プロジェクトにおける単体テストコード作成ルール（5テストプロジェクト1対1対称配置、名前空間規則、sut命名、テストメソッド命名規則、日本語XMLコメント付与、モック・フェイク同期方針・WPFアニメーション/非同期待機パターン・フレーク対策方針）
---

# テストコード作成ルール

本プロジェクトにおいてテストコード（プロダクションと 1 対 1 対称の 5 テストプロジェクト）を記述・追加・保守する際は、以下のルールを厳守すること。

---

## 1. テストプロジェクトの構造と名前空間（プロダクションとの 1 対 1 対称配置）

### 1.1 プロジェクト・ディレクトリ配置の原則
テストコードは、プロダクションの 5 プロジェクトと **1 対 1 で対称なテストプロジェクト** に配置し、各プロジェクト内のディレクトリ構造もプロダクション側と完全に対称とします。

| テストプロジェクト | 対象本番プロジェクト | TFM / WPF | 並列実行 |
| :--- | :--- | :--- | :--- |
| `AudioEffector.Domain.Tests` | `AudioEffector.Domain` | `net10.0` / なし | 有効（xUnit 既定） |
| `AudioEffector.Application.Tests` | `AudioEffector.Application` | `net10.0` / なし | 有効（xUnit 既定） |
| `AudioEffector.Infrastructure.Tests` | `AudioEffector.Infrastructure` | `net10.0-windows` / なし | 有効（xUnit 既定） |
| `AudioEffector.McpServer.Tests` | `AudioEffector.McpServer` | `net10.0-windows` / なし | 有効（xUnit 既定） |
| `AudioEffector.Tests` | `AudioEffector` (Presentation / 起動) | `net10.0-windows` / **WPF** | 無効（STA 競合防止） |

- **共通テスト設定**: xUnit / Moq / coverlet / `Microsoft.NET.Test.Sdk` / `<Using Include="Xunit" />` / 共通 `NoWarn` / 対称 `<InternalsVisibleTo Include="$(MSBuildProjectName).Tests" />` はソリューションルートの `Directory.Build.props` で一元管理されます。各テストプロジェクトの `.csproj` には固有設定と参照先プロジェクトのみを記述します。
- **層境界の厳守**: 各テストプロジェクトは対応する本番プロジェクトおよびその下位層のみを参照し、上位層や WPF への越境参照を行わないこと。
- **ファイル命名規則**: `テスト対象クラス名Tests.cs`

#### 例:
| プロダクションコードのパス | テストコードのパス |
| :--- | :--- |
| `AudioEffector.Domain\Entities\Track.cs` | `AudioEffector.Domain.Tests\Entities\TrackTests.cs` |
| `AudioEffector.Domain\Services\SequentialPlaybackStrategy.cs` | `AudioEffector.Domain.Tests\Services\SequentialPlaybackStrategyTests.cs` |
| `AudioEffector.Application\ApplicationServices\PlaylistApplicationService.cs` | `AudioEffector.Application.Tests\ApplicationServices\PlaylistApplicationServiceTests.cs` |
| `AudioEffector.Infrastructure\Audio\AudioService.cs` | `AudioEffector.Infrastructure.Tests\Audio\AudioServiceTests.cs` |
| `AudioEffector.McpServer\Tools\LibraryTools.cs` | `AudioEffector.McpServer.Tests\Tools\LibraryToolsTests.cs` |
| `AudioEffector\Presentation\ViewModels\PlaylistViewModel.cs` | `AudioEffector.Tests\Presentation\ViewModels\PlaylistViewModelTests.cs` |
| `AudioEffector\Presentation\Converters\EnumToBoolConverter.cs` | `AudioEffector.Tests\Presentation\Converters\EnumToBoolConverterTests.cs` |
| `AudioEffector\Presentation\Controls\SpectrumBarItem.cs` | `AudioEffector.Tests\Presentation\Controls\SpectrumBarItemTests.cs` |
| `AudioEffector\Presentation\Themes\DarkTheme.xaml` | `AudioEffector.Tests\Presentation\Themes\ThemeResourceTests.cs` |

### 1.2 名前空間（Namespace）の命名規則
テストクラスの名前空間は、**`<テストプロジェクト名>` の配下とし、以降は対応する本番プロジェクト内のディレクトリ階層と同一** とします。

```csharp
// AudioEffector.Domain.Tests\Services\SequentialPlaybackStrategyTests.cs の場合
namespace AudioEffector.Domain.Tests.Services;

public sealed class SequentialPlaybackStrategyTests
{
    // ...
}

// AudioEffector.Tests\Presentation\ViewModels\PlaylistViewModelTests.cs の場合
namespace AudioEffector.Tests.Presentation.ViewModels;
```

---

## 2. テストフレームワークと基本方針

1. **フレームワーク**: **xUnit**（.NET 10）を採用します。
   - 単体ケース: `[Fact]`
   - パラメータ化ケース: `[Theory]` + `[InlineData]` または `[MemberData]`
2. **AAA (Arrange - Act - Assert) パターンの必須適用**:
   - 各テストメソッド内は、準備（Arrange）、実行（Act）、検証（Assert）の3ブロックに構造化します。
   - **それぞれの処理の区切りに、`// Arrange`, `// Act`, `// Assert` のようにコメントを必ず記載してください。**
     - ※各フェーズの詳しい処理内容は必要に応じて記載（必須ではありません）。
     - 例:
       ```csharp
       // Arrange
       var sut = new Track
       {
           SampleRate = 44100,
           BitsPerSample = 16
       };

       // Act
       sut.IsHiRes = sut.SampleRate > 48000 || sut.BitsPerSample > 16;

       // Assert
       Assert.False(sut.IsHiRes);
       ```
3. **独立性と再現性**:
   - テストケース間で状態を共有せず、単体で独立して実行・検証可能であること。
   - 実行順序に依存しない設計とします。

---

## 3. テスト対象のインスタンス名 (`sut`)
テスト対象となるインスタンス（System Under Test）の変数名は、統一して **`sut`** とすること。

```csharp
// Arrange
var sut = new Track
{
    SampleRate = 44100,
    BitsPerSample = 16
};

// Act
sut.IsHiRes = sut.SampleRate > 48000 || sut.BitsPerSample > 16;

// Assert
Assert.False(sut.IsHiRes);
```

---

## 4. テストメソッドの命名規則
テストメソッドの名称は、以下のフォーマットに従って日本語で記述すること。

**`テスト対象の処理_テスト事前条件_期待される結果`**

### 例:
- `QualityLabel_サンプリングレートが48000超の場合_HiResを返す`
- `QualityLabel_拡張子がmp3の場合_Losslessとならないこと`
- `SelectPlaylistAsync_古い読み込みが後から完了する_最新プレイリストの楽曲を維持する`
- `Convert_一致するEnum値_Trueを返す`
- `PropertyChanged_Value変更時_通知が発火し値が更新されること`

---

## 5. 日本語XMLコメントの付与
各テストメソッドには、必ず**日本語のXMLコメント**（`<summary>`タグ）を付与し、そのテストで「何を検証するのか」を明確に記述すること。

```csharp
/// <summary>
/// サンプリングレートとビット深度の組み合わせにより、ハイレゾ音源として正しく判定されるかを検証します。
/// </summary>
[Theory]
[InlineData(96000, 24, true)]
public void IsHiRes判定_サンプリングレートとビット深度の組み合わせ_期待されるHiRes判定結果を返す(int sampleRate, int bitsPerSample, bool expectedIsHiRes)
{
    // ...
}
```

---

## 6. モック・スタブ・フェイク作成方針

1. **インターフェース依存**:
   - 上位層（Application層・Presentation層）のテストでは、依存するリポジトリや外部エンジンなどのインターフェース（例: `ITrackRepository`, `IEventBus`）に対してテスト用のフェイク/スタブクラスを作成して注入します。
   - 外部モックライブラリ（Moq等）に過度に依存せず、インメモリ実装（例: `InMemoryEventBus`, `DelayedTrackRepository`）を活用して軽量・高速かつ型安全なテストを維持します。
2. **具象I/Oの分離と実環境 `%APPDATA%` 設定依存の禁止（必須厳守）**:
   - ファイルI/O、NAudio等の音声デバイス操作、TagLibSharpによるファイルパースなどの具象クラスは単体テストで直接触れず、インターフェースを介して差し替えます。
   - **実環境 `%APPDATA%\AudioEffector\settings.json` への依存禁止**: 非 DI コンストラクタ等で実環境の `%APPDATA%\AudioEffector\settings.json` を直接読み込むクラスをテスト対象にする場合は、必ず `ISettingsService` モック（または分離された一時ディレクトリ）を注入するコンストラクタを使用し、開発者のローカル環境設定値に依存させないこと。
3. **UI / WPFスレッドの取り扱いとリソース解放・デッドロック防止（必須厳守）**:
   - **プロダクションコード変更の禁止**:
     テストを通しやすくする（テストの都合に合わせる）目的で、本体（プロダクションコード）を安易に変更してはなりません。テスト側でリソース管理・後始末を徹底してください。
   - **STAスレッド用 `Application` の終了モード設定・Dispatcher シャットダウン・`DispatcherFrame` 待機（共通ヘルパー利用必須）**:
     - 新規の WPF ビュー／ウィンドウ／コントロールテストでは、`RunInStaThread` や `DispatcherFrame` 待機を各テストクラスへ独自コピペせず、共通ヘルパー **`AudioEffector.Tests\Presentation\Helpers\WpfStaTestHelper.cs`** を使用すること。
       - `WpfStaTestHelper.RunInStaThread(Action)`: STA スレッド生成、`DispatcherSynchronizationContext` 設定、`System.Windows.Application` 初期化（`ShutdownMode.OnExplicitShutdown` — 既定の `OnLastWindowClose` のままだと 1 つ目のテスト用ホスト `Window` を `Close()` したタイミングで `Application` が自動終了し、同一スレッド内や後続テストの描画失敗、および `dotnet test --filter` 単独実行時の `pack://application:,,,/...` `UriFormatException` の原因となる）、`finally` 句での `Dispatcher.CurrentDispatcher.InvokeShutdown()`、および `ExceptionDispatchInfo` によるスタックトレース保持再送出を一括提供する。
       - `WpfStaTestHelper.WaitForTaskWithDispatcherPump(Task, TimeSpan, string?)` / `WpfStaTestHelper.WaitUntilWithDispatcherPump(Func<bool>, TimeSpan, string?)` / `WpfStaTestHelper.FlushDispatcher(DispatcherPriority)`: コンストラクタ等で非同期初期化（`InitialLoadTask` 等）を開始する ViewModel の完了待機、条件成立ポーリング待機、および現在 STA `Dispatcher` キューの優先度別消化を `DispatcherFrame` でデッドロックさせずに安全に実行する。
       - `WpfStaTestHelper.InvokeCommandAndFlush(ICommand?, object?, DispatcherPriority)` / `WpfStaTestHelper.InvokeControlCommandAndFlush(ButtonBase, DispatcherPriority, bool)` / `WpfStaTestHelper.InvokeMenuItemCommandAndFlush(MenuItem, DispatcherPriority, bool)`: WPF の `ButtonBase` / `ToggleButton` / `MenuItem` に対する STA テストでは、オフスクリーン環境で `RaiseEvent(ClickEvent)` のみではコマンドが発火しない・ディスパッチ反映前にアサートしてしまう手戻りを防ぐため、これらの共通ヘルパーを活用して `CanExecute` 確認付きコマンド実行と `Dispatcher` 消化（必要に応じて `WaitForTaskWithDispatcherPump` / `WaitUntilWithDispatcherPump` 併用）を行ってからアサートすること。`ToggleButton` / `MenuItem` のチェック状態切替は、コマンド側で ViewModel プロパティをトグルする場合の二重反転を避けるため既定値 `toggleCheckedState: false` とし、UI 側トグルを先行させたい場合のみ `true` を明示する。
       - `WpfStaTestHelper.CreateThemeDictionary(string)` / `WpfStaTestHelper.EnsureAppConverterResources()`: `DarkTheme.xaml` / `LightTheme.xaml` の `ResourceDictionary` 読み込みと、`App.xaml` 由来コンバーター（`BoolToVis` / `InvertBool` / `NullToVis` 等）のスコープ付き登録・破棄時自動復元を提供する。
     - **参照実装**: `AudioEffector.Tests\Presentation\Helpers\WpfStaTestHelper.cs`（利用例: `DeviceManagerDialogTests.cs`, `DeviceSyncViewTests.cs`, `TransferConfirmationDialogTests.cs`, `LyricsViewTests.cs`）。
   - **仮想化 `ListBox`（`VirtualizingStackPanel` + `ScrollViewer.CanContentScroll="True"`）の実レンダリング検証パターン**:
     - UI 仮想化を用いる `ListBox` ビューでは、単なる `BindingErrorTraceListener` によるバインディングエラー 0 件検証や添付プロパティ値の確認にとどまらず、実サイズレイアウト（オフスクリーンホスト `Window` での `Show()` および `UpdateLayout()`）上で以下を検証すること。
       - 内部 `ScrollViewer.ViewportHeight` が `ItemsPresenter.Margin` 等のレイアウト設定により圧縮・潰れていないこと（`ListBox.ActualHeight` と概ね一致すること）。
       - 複数行データに対する自動スクロール実行後に、アクティブ行コンテナが `ItemContainerGenerator.ContainerFromIndex(...)` で `null` にならず取得でき、`TransformToAncestor(scrollViewer)` による描画座標がビューポート内に収まっていること（中央スクロール仕様の場合はビューポート中央付近に収まっていること）。
     - **参照実装**: `AudioEffector.Tests\Presentation\Views\LyricsViewTests.cs` の `LyricsView_通常およびコンパクトモードで30行同期歌詞表示時_ViewportHeightが潰れずアクティブ行が中央付近に収まること`。
   - **コマンド活性（`Button.IsEnabled`）の実 WPF 反映検証パターン**:
     - `CommandManager.RequerySuggested` 委譲型のコマンド（`RelayCommand` 等）をバインドする UI 要素は、ViewModel 単体の `CanExecute(...)` 呼び出し検証だけでは `CommandManager.InvalidateRequerySuggested()`（または明示的 `CanExecuteChanged` 発火）の漏れによるボタン非活性固着を検知できない。
     - 実 WPF ホスト `Window` 上にビューを展開した状態で状態遷移（手動スクロール一時停止、イベント購読の接続／解除、ローディング遷移等）を起こし、追加のユーザー入力なしで `UpdateLayout()` 直後に `Button.IsEnabled` が期待通り `true` / `false` へ遷移することを検証すること。
     - **参照実装**: `AudioEffector.Tests\Presentation\Views\LyricsViewTests.cs` の `LyricsView_手動スクロール一時停止およびLRC生成フック接続直後_対応ボタンのIsEnabledが即時Trueになること`。
   - **実ホスト `Window` STA テストにおける `IUiDispatcher` スタブ方針**:
     - **アンチパターン**: 実 WPF `Window` / `UserControl` を描画しつつ `async Task` 非同期コマンドを検証するテストで、スレッド判定なしに直接 `action()` を呼ぶ `ImmediateDispatcherStub` を注入すること。`ConfigureAwait(false)` や `TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)` 後のワーカースレッド継続から `RaiseCanExecuteChanged()`（`ButtonBase.UpdateCanExecute()`）や `PropertyChanged` が実 WPF コントロールへ直接到達し、`Dispatcher.VerifyAccess()` のスレッド所有権違反による `InvalidOperationException` を引き起こす。
     - **推奨パターン**: STA スレッドの `Dispatcher.CurrentDispatcher` をラップし、`dispatcher.CheckAccess()` が `true` なら即時実行、`false` なら `dispatcher.Invoke(action)` / `dispatcher.BeginInvoke(action)` へマーシャリングするスタブ（例: `DispatcherUiDispatcherStub`）を使用すること。あわせて非同期 STA テストでは `DispatcherSynchronizationContext` と `DispatcherFrame` を用いたメッセージポンプ（`RunInStaThreadAsync`）と組み合わせ、`finally` で `dispatcher.InvokeShutdown()` を確実に実行すること。
     - **参照実装**: `AudioEffector.Tests\Presentation\Views\LrcGeneratorViewTests.cs` の `DispatcherUiDispatcherStub` および `RunInStaThreadAsync`。
   - **WPF 暗黙 `Dispatcher` 競合ガード（非スレッドプールかつ STA スレッド限定取得）**:
     - **背景・罠**: スレッドプール（MTA）上で `BitmapImage` 等の `DispatcherObject` を生成するテスト（例: `AlbumArtLoaderTests`）と共存する環境では、WPF が当該スレッドプールスレッドへ暗黙的かつ非ポンプの `Dispatcher` を紐づける。別テストの `async Task` 継続が同スレッドで実行された際に `Dispatcher.FromThread(Thread.CurrentThread)` 単体や他テストの `Application.Current?.Dispatcher` を参照すると、その非ポンプ `Dispatcher` を拾ってしまい、`BeginInvoke` コアレッシング予約が未実行のまま放置されるテスト間競合が発生する。
     - **必須指針**: UI コアレッシング等で現在スレッドの `Dispatcher` を取得する場合は、必ず **非スレッドプールかつ STA スレッド限定ガード** を設け、該当しない場合（または `HasShutdownStarted || HasShutdownFinished` 時）は同期フォールバックすること。
       ```csharp
       Dispatcher? dispatcher = !Thread.CurrentThread.IsThreadPoolThread
           && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA
           ? Dispatcher.FromThread(Thread.CurrentThread)
           : null;
       ```
     - **参照実装**: `AudioEffector\Presentation\ViewModels\DeviceBrowserViewModel.cs` の `ScheduleSelectionSummaryUpdate()`。
   - **`BindsTwoWayByDefault` コントロール（`ProgressBar.Value` 等）の XAML バインディング検証補足**:
     - `ProgressBar.Value`（`RangeBase.Value`）など WPF 既定メタデータで `BindsTwoWayByDefault = true` となる依存関係プロパティへ ViewModel 側の `private set` / getter 専用の読み取り専用プロパティ（例: `ModelDownloadProgress`, `Progress`）をバインドする場合は、XAML 側で `Mode=OneWay` を明示すること（省略すると実 WPF インスタンス化時に `InvalidOperationException` が発生する）。
     - ViewModel 単体テストのみではこの実行時例外を検知できないため、実 WPF ホスト `Window` 描画テスト（`BindingErrorTraceListener` 併用）で例外・バインディングエラー 0 件を検証すること。
   - **破壊的アクション・警告／注意テキストの実 WPF 文言検証パターン**:
     - データ削除・全リセット・上書き・利用ガイドライン警告等の破壊的または重要確認を伴う UI 操作では、仕様書と実 XAML／確認ダイアログの文言乖離（特に削除非対象や復元不可の案内漏れ）を防ぐため、以下の三点突合（仕様書・実 XAML／確認ダイアログ・自動テスト）を徹底すること。
     - **XAML 識別子（`x:Name`）付与と実 WPF 文言アサート**: 重要な注意書き `TextBlock` には検証用の `x:Name`（例: `ResetListeningStatsNoteTextBlock`）を付与し、STA 実 WPF 描画テスト（`FindName`＋`BindingErrorTraceListener`）で仕様書に定められた必須キーワード（削除対象・削除非対象・復元不可など）が表示されていることをアサートすること。
     - **確認ダイアログ本文の ViewModel テスト検証**: 確認ダイアログを呼び出すコマンド（例: `ResetListeningStatsCommand`）の単体テストでは、確認プロンプト差し替えデリゲートを通じて渡されるタイトル・メッセージ本文に必須案内文言が含まれること、および既定ボタン安全性（キャンセル時にデータが保持されること）を検証すること。
     - **参照実装**: `AudioEffector\Presentation\Views\SettingsDialog.xaml`（`ResetListeningStatsNoteTextBlock`）、`AudioEffector.Tests\Presentation\Views\SettingsDialogTests.cs`、`AudioEffector.Tests\Presentation\ViewModels\SettingsViewModelTests.cs`。
   - **WPF アニメーション（`AnimationClock` / `Storyboard`）の一時停止・状態反映検証**:
     - **アンチパターン**: `Thread.Sleep` のみや固定間隔ポーリングで「プロパティ値が複数回変化しなかったこと」をもって一時停止完了・静止とみなす手法。並列テスト実行時などの CPU 高負荷下では WPF `TimeManager` ティックが遅延し、`AnimationClock.Controller.Pause()` 適用前の同一フレーム値を複数回読み取って誤判定（フレーク）します。
     - **推奨パターン**: `CompositionTarget.Rendering` イベントを購読して WPF レンダリングフレーム（`TimeManager` ティック）を確実に跨ぐ待機ヘルパーを用います。
       - 必ず `try / finally` で `CompositionTarget.Rendering -= OnRendering;` による購読解除を行うこと。
       - 待機ヘルパーはタイムアウト成否を `bool` で返し、呼び出し側で `Assert.True(...)` により戻り値を検証してサイレント通過を防ぐこと。
       - **参照実装**: `AudioEffector.Tests\Presentation\Views\MiniPlayerWindowTests.cs` の `WaitForRenderFrames(int frameCount, int timeoutMs = 3000)`。
       ```csharp
       private static bool WaitForRenderFrames(int frameCount, int timeoutMs = 3000)
       {
           int observedFrames = 0;
           void OnRendering(object? sender, EventArgs e) => observedFrames++;

           CompositionTarget.Rendering += OnRendering;
           try
           {
               WaitUntil(() => observedFrames >= frameCount, timeoutMs);
               return observedFrames >= frameCount;
           }
           finally
           {
               CompositionTarget.Rendering -= OnRendering;
           }
       }
       ```
     - **Verifier 保護・プロダクションコード非改変との整合**: テスト検証のためだけにプロダクションコードへ安易にテスト専用状態やフックを追加せず、まず `CompositionTarget.Rendering` 等の WPF 標準イベントによるテスト側同期手段を検討すること（[loop_engineering_rules.md](loop_engineering_rules.md) 準拠）。
4. **バックグラウンドタスクと競合し得るインメモリフェイク／スタブの同期方針**:
   - バックグラウンドタスク（`Task.Run` 等）とテストスレッドの双方から同時にアクセスされ得るインメモリフェイク／スタブ（例: `FakeMtpDeviceClient`）では、以下の同期方針を徹底すること。
   - **内部コレクションの排他保護とスナップショット返却**:
     - 内部状態やコレクション（`HashSet` / `List` / `Dictionary` 等）の読み書きは専用のロックオブジェクト（例: `private readonly object _sync = new();`）を用いた `lock` で保護すること。
     - 検証用プロパティ（例: `EnumeratedDirectories`）では内部コレクションの参照を直接返さず、ロック内で `.ToArray()` 等のスナップショット配列を複製して返却すること。
   - **コールバックフックのロック外呼び出し（デッドロック防止）**:
     - テスト側で待機・例外注入・観測のために設定するコールバックフック（例: `OnGetFiles` / `OnUploadFile`）は `lock` ブロックの外で呼び出し、テスト側同期プリミティブの待機やフェイクへの再入に伴うデッドロックを回避すること。
   - **同期コールバック内での待機手段**:
     - 同期コールバック内の待機では `Task.Wait()` や `GetAwaiter().GetResult()`（`xUnit1031` 警告およびスレッドプール枯渇の要因）を避け、`ManualResetEventSlim` 等にタイムアウトを指定して待機すること（例: `allowScanToComplete.Wait(TimeSpan.FromSeconds(5))`、`using` で確実に破棄すること）。
   - **参照実装**: `AudioEffector.Tests\Presentation\ViewModels\DeviceBrowserViewModelTests.cs` の `FakeMtpDeviceClient` および `TransferSelectedAsync_書き込み可能なMTP機器のルートおよびサブフォルダ転送時_再走査完了後に通知され再読込後も非活性を維持すること`。
5. **`MainViewModel` 結合テストにおける DI 経路・非 DI フォールバック経路同時検証と実環境非汚染ガード**:
   - `MainViewModel` へ新規サービス／リポジトリ／子 ViewModel を追加・結合する場合は、以下の 2 経路同時検証および実環境隔離ガードを徹底すること。
   - **2 経路同時検証の原則**:
     - **DI フル登録経路（本番起動相当）**: DI コンテナへ対象サービス・リポジトリ・子 ViewModel をすべて登録した構成で、共有インスタンス経由のイベント連動（更新・リセット・破棄）が成立することを検証する。
     - **非 DI フォールバック生成経路**: 対象サービス・リポジトリ・子 ViewModel を意図的に未登録にした構成で、`MainViewModel` コンストラクタ内のフォールバック生成順序ズレによるリポジトリ二重生成やイベント購読漏れが起きていないことを回帰テストで検証する。
   - **実環境データディレクトリ非汚染ガード**:
     - 非 DI 経路を無防備に `new MainViewModel()` で検証すると、実環境の `%APPDATA%\AudioEffector` 配下ファイルを読み書き・汚染するリスクがある。
     - フォールバック経路のテストでは、`App.ServiceProvider` へ一時ディレクトリを指す `IDataDirectoryProvider`（`new DataDirectoryProvider(tempDir)`）および最低限の基盤スタブ（`IUiDispatcher` / `ISettingsService` / `IAudioService` 等）のみを登録し、`try / finally` で `App.ServiceProvider` の復元と一時ディレクトリの削除を必ず実施すること。
   - **参照実装**: `AudioEffector.Tests\Presentation\ViewModels\MainViewModelTests.cs` の `StatsReset同期_DI構成でResetAllStats実行時_最近再生した曲および左右統計ビューが即座に空状態へ同期されること` および `StatsReset同期_フォールバック生成経路でResetAllStats実行時_共有インスタンス経由で3画面すべてが空状態へ同期されること`。
6. **ファイル I/O・機器転送（順転送／逆転送／無線転送）系テストの必須境界パターン**:
   - ファイルコピー・ダウンロード・デバイス転送（MTP / FileSystem / ネットワーク転送等）を扱うテストでは、正常系に加えて以下の境界ケースを必ず網羅すること。
   - **ファイル名サニタイズとパス逸脱防御**:
     - コロン `:` を含む外部デバイス由来のファイル名（例: `Re:Zero.mp3`）が `Path.GetFileName` 単独使用によって無言切り捨てされず、末尾セパレータ基準で抽出・置換されること。
     - Windows 禁止文字（`Path.GetInvalidFileNameChars()`＋`:`）の置換、相対セグメント（`.` / `..`）および空ファイル名の拒否を検証すること。
     - 保存先ディレクトリ配下判定（`IsPathWithinDirectory` 等）において、兄弟プレフィックスディレクトリ（例: `C:\Dest` に対する `C:\Dest2\file.mp3`）や末尾区切り文字の有無で誤判定しないことを検証すること。
   - **既存ファイル保護と途中キャンセル時不完全ファイル削除**:
     - 保存先に既存同名ファイルが存在する場合に `false`（またはスキップ）を返し、既存ファイルの内容が `FileMode.Create` による 0 バイト切り詰め上書きや `finally` クリーンアップで誤削除されず完全保護されることを検証すること（`File.Exists` 事前チェック＋`FileMode.CreateNew`＋`destCreated` フラグの動作保証）。
     - コピー・ダウンロードの途中キャンセル／例外発生時に、今回新規作成した不完全ファイルのみが確実に削除されて残留しないことを検証すること。
   - **双方向転送のルート切断検知とキャンセル抑止・完了追跡**:
     - 順転送での保存先ルート消失、および逆転送での転送元ルート（`_basePath` / `RootPath`）不在・MTP 切断発生時に、残曲を個別エラー計上し続けず回復不能エラー（`WasAbortedByFatalError = true` 等）で安全中断され、不完全ファイルが残留しないことを検証すること。
     - ダイアログ閉鎖を伴うキャンセル（抑止フラグ有効時）に結果通知やライブラリ再反映が抑止され、進行中の非同期タスク（`ActiveImportTask` 等）の完了を追跡して後続のデバイス再走査・容量取得と直列化できることを検証すること。
   - **参照実装**:
     - `AudioEffector.Infrastructure.Tests\DataTransfer\MtpDataTransferAdapterTests.cs`（`DownloadTrackFromDeviceAsync_保存先に既存ファイル存在時_falseを返し既存ファイルが保護されること`、`DownloadTrackFromDeviceAsync_途中キャンセル時_falseを返し不完全ファイルが削除されること`、`TransferCompanionFileAsync_正常系と不正ファイル名および不在ファイル_安全に転送または拒否されること`）
     - `AudioEffector.Tests\Presentation\ViewModels\DeviceManagerViewModelTests.cs`（`ResolveImportFileName_各種ファイル名と境界入力_適切にサニタイズまたは拒否されること`、`IsPathWithinDirectory_兄弟プレフィックスや末尾区切りを含む境界値_正しく判定されること`、`ImportTracksToPcAsync_MTP切断発生時_回復不能エラーで安全中断され不完全ファイルが残らないこと`、`ImportTracksToPcAsync_FileSystem転送元ルート不在時_回復不能エラーで安全中断されること`、`CancelImport_抑止フラグ有効時_結果通知とライブラリ再反映が抑止されActiveImportTaskで完了追跡できること`）
7. **`ISampleProvider` 実装クラスにおける NAudio `WaveBuffer` 互換テスト（必須）**:
   - NAudio の `SampleToWaveProvider` 等は `WaveOutEvent` / `WasapiOut` の実出力経路において、`byte[]` を `WaveBuffer` 経由で `float[]` として `ISampleProvider.Read(float[] buffer, int offset, int count)` へ渡す。通常の `new float[]` のみを渡す単体テストでは、`Array.Copy` / `Array.Clear` / `Span` 実体型依存操作による実行時 `ArrayTypeMismatchException` を検知できない。
   - **必須指針**: `ISampleProvider` 実装クラスを新規追加または `Read` ロジックを改修する単体テストでは、通常の `new float[]` を用いるテストに加えて、**NAudio の `new WaveBuffer(new byte[sampleCount * sizeof(float)]).FloatBuffer` を渡して呼び出す互換テストを 1 ケース以上必ず含めること**（無音ゼロ埋めやオフセット書き込み経路を持つ場合はそれらもあわせて検証する）。
   - **実装パターン**:
     ```csharp
     // Arrange
     const int sampleCount = 1024;
     var byteBacking = new byte[sampleCount * sizeof(float)];
     var waveBuffer = new WaveBuffer(byteBacking);

     // Act
     int read = sut.Read(waveBuffer.FloatBuffer, 0, sampleCount);

     // Assert
     Assert.Equal(sampleCount, read);
     ```
   - **参照実装**: `AudioEffector.Infrastructure.Tests\Audio\BufferedAsyncSampleProviderTests.cs` の `Read_NAudioのWaveBuffer経由で呼び出した場合_例外なくサンプルが読み出せること`。

---

## 7. 非同期処理テストの書き方

1. **戻り値**: 非同期処理をテストするメソッドは、必ず **`async Task`** とします（`async void` は禁止）。
2. **競合・遅延の検証**:
   - レースコンディションや最新状態の整合性を検証する際は、`TaskCompletionSource` などを利用して非同期完了タイミングを制御したスタブを用います。
3. **バックグラウンド起動する IPC サーバ・非同期サービスの起動／停止遷移検証**:
   - **アンチパターン**: `Task.Run` 等でバックグラウンド待受を開始するサーバ（例: `AppIpcServer.Start()`）の起動直後や、`Dispose()` 直後の OS リソース（Named Pipe ハンドル等）解放待ちに対して、短い固定タイムアウト（例: 150ms）でプローブを待機なしに 1 回だけ呼び出すこと。並列テスト実行時などの高 CPU 負荷下では、スレッドプール遅延・初回 JSON シリアライズ遅延・OS ハンドル解放遅延により間欠的に失敗（フレーク）します。
   - **推奨パターン**:
     - 1 回あたりのプローブタイムアウトは実運用相当（例: `NamedPipeIpcReadinessProbe.DefaultConnectTimeout` 相当の `300ms`）とします。
     - 起動中（`true`）および停止後（`false`）への状態遷移は、上限時間付き・短間隔ポーリング（例: 上限 3 秒・25ms 間隔）で期待状態になるまで待機します。通常時は初回一致で即座に返却されるため、テスト総実行時間を悪化させません。
     - **参照実装**: `AudioEffector.McpServer.Tests\Gateways\NamedPipeIpcReadinessProbeTests.cs` の `WaitForReadinessAsync(NamedPipeIpcReadinessProbe probe, bool expected, TimeSpan timeout)`。
     ```csharp
     private static async Task<bool> WaitForReadinessAsync(
         NamedPipeIpcReadinessProbe probe,
         bool expected,
         TimeSpan timeout)
     {
         var sw = Stopwatch.StartNew();
         bool lastResult;
         do
         {
             lastResult = await probe.IsReadyAsync();
             if (lastResult == expected)
             {
                 return lastResult;
             }

             if (sw.Elapsed >= timeout)
             {
                 break;
             }

             await Task.Delay(PollInterval);
         }
         while (sw.Elapsed < timeout);

         return lastResult;
     }
     ```
4. **プロパティ設定・初期化に伴う fire-and-forget 非同期処理を持つ ViewModel のテスト**:
   - **アンチパターン**: プロパティセッター（例: `sut.SelectedDevice = device;`）やコンストラクタ内で `CheckDeviceAlbums()` 等の fire-and-forget 非同期処理を起動する ViewModel に対し、同期 `void` テストのまま直後に状態変更やアサートを行うこと。WPF の `Application.Current` / Dispatcher が存在しない単体テスト環境では、スレッドプール上の継続処理とテストスレッドが競合し、一括更新抑制フラグ（例: `_suppressSelectionSummaryUpdates`）やコレクション操作とレースして並列テスト実行時などに間欠失敗（フレーク）します。
   - **推奨パターン**:
     - テストメソッドを `async Task` とし、初期化トリガー直後に該当する非同期処理の完了タスク（例: `await sut.CheckDeviceAlbumsAsync();` や `await sut.RefreshSelectedDeviceStorageAsync();`）を明示的に待機してから Act / Assert へ進むこと。
     - **参照実装**: `AudioEffector.Tests\Presentation\ViewModels\DeviceBrowserViewModelTests.cs` の `UpdateSelectionSummary_選択状態変更時_合計サイズと空き容量判定がリアルタイム更新されること`。
     ```csharp
     sut.SelectedDevice = device;
     await sut.CheckDeviceAlbumsAsync();
     await sut.RefreshSelectedDeviceStorageAsync();
     ```
5. **共有非同期初期化タスクのキャンセル非巻き添え回帰テスト**:
   - 複数経路から合流される共有初回ロードタスク（例: `LibraryViewModel.InitializeFavoritesAsync(CancellationToken)`、`PlaylistViewModel.EnsurePlaylistsLoadedAsync(CancellationToken)`）を実装・改修する際は、`TaskCompletionSource` 等で非同期ロードを待機状態に保持したうえで、**先行呼び出し元の `CancellationToken` をキャンセルした直後に後続呼び出し元が同じ共有ロードへ合流して正常完了できること**（先行呼び出し元のみ `OperationCanceledException` で抜けること）を検証する回帰テストを必ず追加すること。
   - あわせて、遅延ロード進行中に同期フォールバックや先行書き込み（新規作成・状態更新等）が割り込んだ場合でも、後から完了した非同期ロード結果で最新状態が上書き消失しないこと（`volatile` フラグ＋`onlyIfNotLoaded` ガード）を検証すること。
   - **参照実装**:
     - `AudioEffector.Tests\Presentation\ViewModels\LibraryViewModelTests.cs`（`InitializeFavoritesAsync_先行呼び出し元キャンセル直後に後続呼び出し時_巻き添え中断されず正常読込されること`）
     - `AudioEffector.Tests\Presentation\ViewModels\PlaylistViewModelTests.cs`（`EnsurePlaylistsLoadedAsync_先行呼び出し元がキャンセルされた場合_合流した後続呼び出し元は巻き添えにならず完了すること`、`EnsurePlaylistsLoadedAsync_非同期読込中に新規作成が割り込んだ場合_古い非同期結果で上書き消失せず両方保持すること`）
6. **フレーク修正時の Verifier 保護と再現確認（必須厳守）**:
   - フレーク解消を目的とした **テストケースの削除、`Skip` 属性の付与、アサーション条件の弱体化・コメントアウトは一切禁止** します（[loop_engineering_rules.md](loop_engineering_rules.md) の Verifier 保護に準拠）。
   - 修正後は、対象テストの **単独連続実行** および **`.\tools\verify_loop.ps1 -Full` によるソリューション全体の並列実行** の両方で安定合格することを確認してください。
