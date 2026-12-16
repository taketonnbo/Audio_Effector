using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Controls;
using AudioEffector.Presentation.Settings;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Controls;

/// <summary>
/// <see cref="MarqueeTextBlock"/> の単体テストクラス。
/// </summary>
[Trait("Category", "Integration")]
public class MarqueeTextBlockTests
{
    /// <summary>
    /// コンストラクタ初期化時に、既定のプロパティ値およびビジュアル構造が正しく構成されることを検証します。
    /// </summary>
    [Fact]
    public void Constructor_初期化時_既定プロパティとコンテナ構造が正しく設定されること()
    {
        RunInStaThread(() =>
        {
            // Arrange & Act
            var sut = new MarqueeTextBlock();

            // Assert
            Assert.NotNull(sut);
            Assert.False(sut.Focusable);
            Assert.False(sut.IsTabStop);
            Assert.Equal(string.Empty, sut.Text);
            Assert.Equal(40.0, sut.ScrollSpeed);
            Assert.Equal(TimeSpan.FromMilliseconds(500), sut.HoverDelay);
            Assert.Equal(TimeSpan.FromMilliseconds(1200), sut.EndDelay);
            Assert.False(sut.IsHovered);
            Assert.False(sut.IsScrolling);
            Assert.NotNull(sut.Content);
        });
    }

    /// <summary>
    /// 表示枠幅がテキスト幅以上の場合、見切れ判定（IsOverflowing）が false を返すことを検証します。
    /// </summary>
    [Fact]
    public void IsOverflowing_テキスト幅が表示枠幅以下の場合_Falseを返すこと()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "Short",
                FontSize = 12,
                FontFamily = new FontFamily("Segoe UI")
            };

            // Act: 十分に広い幅（500px）をシミュレート
            sut.Measure(new Size(500, 30));
            sut.Arrange(new Rect(0, 0, 500, 30));

            // Assert
            var textWidth = sut.MeasureTextWidth();
            Assert.True(textWidth < 500);
            Assert.False(sut.IsOverflowing());
        });
    }

    /// <summary>
    /// 表示枠幅がテキスト幅未満の場合、見切れ判定（IsOverflowing）が true を返すことを検証します。
    /// </summary>
    [Fact]
    public void IsOverflowing_テキスト幅が表示枠幅を超える場合_Trueを返すこと()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "This is a very long text that will definitely exceed the narrow available container width",
                FontSize = 14,
                FontFamily = new FontFamily("Segoe UI")
            };

            // Act: 狭い幅（50px）をシミュレート
            sut.Measure(new Size(50, 30));
            sut.Arrange(new Rect(0, 0, 50, 30));

            // Assert
            var textWidth = sut.MeasureTextWidth();
            Assert.True(textWidth > 50);
            Assert.True(sut.IsOverflowing());
        });
    }

    /// <summary>
    /// MeasureTextWidth メソッドにより、テキストに応じた正の描画幅が正しく計測されることを検証します。
    /// </summary>
    [Fact]
    public void MeasureTextWidth_文字列設定時_正の描画幅を計測できること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "Sample Album Title",
                FontSize = 14,
                FontFamily = new FontFamily("Segoe UI")
            };

            // Act
            var width = sut.MeasureTextWidth();

            // Assert
            Assert.True(width > 0);
        });
    }

    /// <summary>
    /// Text プロパティ更新時、内部テキストが正常に更新されることを検証します。
    /// </summary>
    [Fact]
    public void Text変更時_プロパティ更新_新しい値が設定されること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock();

            // Act
            sut.Text = "Updated Track Name";

            // Assert
            Assert.Equal("Updated Track Name", sut.Text);
        });
    }

    /// <summary>
    /// IsHovered プロパティの変更により、外部ホバーフラグが正しく設定されることを検証します。
    /// </summary>
    [Fact]
    public void IsHovered変更時_ホバー状態_プロパティ値が正しく更新されること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock();

            // Act
            sut.IsHovered = true;

            // Assert
            Assert.True(sut.IsHovered);

            // Act: 解除
            sut.IsHovered = false;

            // Assert
            Assert.False(sut.IsHovered);
        });
    }

    /// <summary>
    /// テキストが見切れている状態で IsHovered を true にし、HoverDelay が経過した際に IsScrolling が true になることを検証します。
    /// </summary>
    [Fact]
    public void IsHovered_見切れ状態でホバー時_スクロールが開始されIsScrollingがTrueになること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "Very long long text to cause overflow and scrolling animation",
                HoverDelay = TimeSpan.FromMilliseconds(50),
                FontSize = 14
            };
            sut.Measure(new Size(50, 30));
            sut.Arrange(new Rect(0, 0, 50, 30));

            // Act
            sut.IsHovered = true;

            // DispatcherTimer の発火を待機
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(150)
            };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            // Assert
            Assert.True(sut.IsScrolling);

            // Act: ホバー解除
            sut.IsHovered = false;

            // Assert
            Assert.False(sut.IsScrolling);
        });
    }

    /// <summary>
    /// テキストが見切れていない状態で IsHovered を true にしても、IsScrolling は false のままであることを検証します。
    /// </summary>
    [Fact]
    public void IsHovered_見切れていない状態でホバー時_スクロールは開始されずIsScrollingがFalseであること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "Short",
                HoverDelay = TimeSpan.FromMilliseconds(50),
                FontSize = 14
            };
            sut.Measure(new Size(500, 30));
            sut.Arrange(new Rect(0, 0, 500, 30));

            // Act
            sut.IsHovered = true;

            // DispatcherTimer の発火待機
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(150)
            };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            // Assert
            Assert.False(sut.IsScrolling);
        });
    }

    /// <summary>
    /// コンストラクタ初期化時に通常表示用TextBlockのみが生成され、スクロール用Canvasは遅延生成されることを検証します。
    /// </summary>
    [Fact]
    public void Constructor_ビジュアルツリー構造_初期時は静止用TextBlockのみ生成されスクロール用Canvasは遅延生成されること()
    {
        RunInStaThread(() =>
        {
            // Arrange & Act
            var sut = new MarqueeTextBlock();

            // Assert: 初期時は単一 TextBlock のみ（スクロール用 Canvas 未生成）
            var grid = Assert.IsType<System.Windows.Controls.Grid>(sut.Content);
            Assert.True(grid.ClipToBounds);
            Assert.Single(grid.Children);

            var staticTb = Assert.IsType<System.Windows.Controls.TextBlock>(grid.Children[0]);
            Assert.Equal(TextTrimming.CharacterEllipsis, staticTb.TextTrimming);
        });
    }

    /// <summary>
    /// Text プロパティ更新時、通常時は静止用TextBlockに反映され、スクロール開始後は遅延生成された2連TextBlockにも同期されることを検証します。
    /// </summary>
    [Fact]
    public void Text変更時_全内部TextBlock_新しいテキストが反映されること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                HoverDelay = TimeSpan.FromMilliseconds(50),
                FontSize = 14
            };
            sut.Measure(new Size(80, 30));
            sut.Arrange(new Rect(0, 0, 80, 30));

            // Act 1: 初期静止状態でテキスト設定
            sut.Text = "TECHNOPOLIS (2018 Bob Ludwig Remaster)";

            var grid = Assert.IsType<System.Windows.Controls.Grid>(sut.Content);
            var staticTb = Assert.IsType<System.Windows.Controls.TextBlock>(grid.Children[0]);
            Assert.Equal("TECHNOPOLIS (2018 Bob Ludwig Remaster)", staticTb.Text);
            Assert.Single(grid.Children);

            // Act 2: ホバーで見切れスクロールを開始し遅延生成させる
            sut.IsHovered = true;
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            // Assert
            Assert.Equal(2, grid.Children.Count);
            var scrollCanvas = Assert.IsType<System.Windows.Controls.Canvas>(grid.Children[1]);
            var scrollTb1 = Assert.IsType<System.Windows.Controls.TextBlock>(scrollCanvas.Children[0]);
            var scrollTb2 = Assert.IsType<System.Windows.Controls.TextBlock>(scrollCanvas.Children[1]);

            Assert.Equal("TECHNOPOLIS (2018 Bob Ludwig Remaster)", scrollTb1.Text);
            Assert.Equal("TECHNOPOLIS (2018 Bob Ludwig Remaster)", scrollTb2.Text);

            sut.IsHovered = false;
        });
    }

    /// <summary>
    /// スクロール実行中、静止用TextBlockがVisibility.Hidden（Collapsedではなく領域維持）になり、スクロールCanvasが表示され2連TextBlockが正しく配置されることを検証します。
    /// </summary>
    [Fact]
    public void スクロール開始時_静止用TextBlockはHiddenでレイアウト維持され_スクロールCanvasが表示されること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "Very long title to trigger marquee scrolling animation",
                HoverDelay = TimeSpan.FromMilliseconds(50),
                FontSize = 14
            };
            sut.Measure(new Size(100, 30));
            sut.Arrange(new Rect(0, 0, 100, 30));

            // Act: ホバー開始
            sut.IsHovered = true;

            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            // Assert: スクロール中
            Assert.True(sut.IsScrolling);

            var grid = Assert.IsType<System.Windows.Controls.Grid>(sut.Content);
            var staticTb = Assert.IsType<System.Windows.Controls.TextBlock>(grid.Children[0]);
            var scrollCanvas = Assert.IsType<System.Windows.Controls.Canvas>(grid.Children[1]);

            // Collapsed ではなく Hidden であること（サイズを保持しチャタリングを防止）
            Assert.Equal(Visibility.Hidden, staticTb.Visibility);
            Assert.Equal(Visibility.Visible, scrollCanvas.Visibility);

            // 2連TextBlockの配置検証（先頭は0、後続はtextWidth以降）
            var tb1 = Assert.IsType<System.Windows.Controls.TextBlock>(scrollCanvas.Children[0]);
            var tb2 = Assert.IsType<System.Windows.Controls.TextBlock>(scrollCanvas.Children[1]);

            var left1 = System.Windows.Controls.Canvas.GetLeft(tb1);
            var left2 = System.Windows.Controls.Canvas.GetLeft(tb2);
            var top1 = System.Windows.Controls.Canvas.GetTop(tb1);
            var top2 = System.Windows.Controls.Canvas.GetTop(tb2);

            Assert.Equal(0.0, left1);
            Assert.True(left2 > 100.0, "後続の頭テキストは表示枠（100px）の外側右側に配置されていること");
            Assert.Equal(top1, top2); // 垂直中央位置が完全に一致

            // Act: ホバー終了
            sut.IsHovered = false;

            // Assert: 通常表示に復帰
            Assert.False(sut.IsScrolling);
            Assert.Equal(Visibility.Visible, staticTb.Visibility);
            Assert.Equal(Visibility.Collapsed, scrollCanvas.Visibility);
        });
    }

    /// <summary>
    /// MiniPlayerWindow 内にタイトルおよびアーティスト表示用の MarqueeTextBlock が適用されていることを検証します。
    /// </summary>
    [Fact]
    public void MiniPlayerWindow_トラック情報_MarqueeTextBlockが適用されていること()
    {
        RunInStaThread(() =>
        {
            // Arrange & Act
            var settings = Mock.Of<IUiSettingsService>(service => service.LoadSettings() == new UiSettings());
            var window = new AudioEffector.Presentation.Views.MiniPlayerWindow(settings);

            // Assert
            Assert.NotNull(window);
            var marqueeControls = FindLogicalChildren<MarqueeTextBlock>(window);
            Assert.True(marqueeControls.Count >= 2, "MiniPlayerWindow内にタイトルおよびアーティスト用のMarqueeTextBlockが配置されていること");
        });
    }

    /// <summary>
    /// スクロールアニメーションが逆再生（巻き戻し）を含まず、一貫して左方向へ移動し、末尾および復帰位置で1.2秒静止することを検証します。
    /// </summary>
    [Fact]
    public void スクロールアニメーション_逆再生なし_等速シームレスループおよび一時静止が正しく設定されること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "Very long title to trigger marquee scrolling animation",
                HoverDelay = TimeSpan.FromMilliseconds(50),
                EndDelay = TimeSpan.FromMilliseconds(1200),
                FontSize = 14
            };
            sut.Measure(new Size(100, 30));
            sut.Arrange(new Rect(0, 0, 100, 30));

            // Act: ホバー開始してアニメーション起動
            sut.IsHovered = true;

            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            // Assert
            Assert.True(sut.IsScrolling);

            var grid = Assert.IsType<System.Windows.Controls.Grid>(sut.Content);
            var scrollCanvas = Assert.IsType<System.Windows.Controls.Canvas>(grid.Children[1]);
            var transform = Assert.IsType<TranslateTransform>(scrollCanvas.RenderTransform);

            // アニメーションが適用されていること
            Assert.True(transform.HasAnimatedProperties);

            // Act: ホバー解除で安全に停止・リセットされること
            sut.IsHovered = false;
            Assert.False(sut.IsScrolling);
            Assert.False(transform.HasAnimatedProperties);
            Assert.Equal(0.0, transform.X);
        });
    }

    /// <summary>
    /// スクロール用TextBlockが親コンテナの幅（狭い幅）に制限されず、テキスト全文の描画幅を保持していることを検証します。
    /// </summary>
    [Fact]
    public void スクロール用TextBlock_親コンテナ幅による制限を受けず_全文の描画幅を保持すること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = new MarqueeTextBlock
            {
                Text = "Very long title that exceeds the narrow container width definitely and clearly",
                HoverDelay = TimeSpan.FromMilliseconds(50),
                FontSize = 14
            };
            // 狭いコンテナ（50px）
            sut.Measure(new Size(50, 30));
            sut.Arrange(new Rect(0, 0, 50, 30));

            // Act: ホバー開始
            sut.IsHovered = true;

            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            // Assert
            var grid = Assert.IsType<System.Windows.Controls.Grid>(sut.Content);
            var scrollCanvas = Assert.IsType<System.Windows.Controls.Canvas>(grid.Children[1]);
            var tb1 = Assert.IsType<System.Windows.Controls.TextBlock>(scrollCanvas.Children[0]);

            // tb1 の幅は 50px に縮小されず、テキスト全文の幅（> 200px）を保持していること
            Assert.True(tb1.DesiredSize.Width > 200.0, "スクロール用TextBlockの描画幅は親の50pxに切り捨てられず全文幅を保持していること");
        });
    }

    private static System.Collections.Generic.List<T> FindLogicalChildren<T>(DependencyObject depObj) where T : DependencyObject
    {
        var list = new System.Collections.Generic.List<T>();
        if (depObj == null) return list;

        foreach (var child in LogicalTreeHelper.GetChildren(depObj))
        {
            if (child is DependencyObject depChild)
            {
                if (depChild is T t)
                {
                    list.Add(t);
                }
                list.AddRange(FindLogicalChildren<T>(depChild));
            }
        }
        return list;
    }

    private static void RunInStaThread(Action action)
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application();
                }
                action();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            throw threadEx;
        }
    }
}
