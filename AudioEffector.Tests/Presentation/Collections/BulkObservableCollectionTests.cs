using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using AudioEffector.Presentation.Collections;

namespace AudioEffector.Tests.Presentation.Collections;

/// <summary>
/// <see cref="BulkObservableCollection{T}"/> の一括更新・通知抑止および <see cref="NotifyCollectionChangedAction.Reset"/> 通知を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public sealed class BulkObservableCollectionTests
{
    /// <summary>
    /// ReplaceAll で複数要素を置換した場合、CollectionChanged が Reset 1 回のみ発火し、Count と Item[] プロパティ通知も行われることを検証します。
    /// </summary>
    [Fact]
    public void ReplaceAll_複数要素で置換時_Reset通知が1回のみ発火しCountとItemインデクサも通知されること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2 };
        var actions = new List<NotifyCollectionChangedAction>();
        var propertyNames = new List<string?>();
        sut.CollectionChanged += (_, e) => actions.Add(e.Action);
        ((INotifyPropertyChanged)sut).PropertyChanged += (_, e) => propertyNames.Add(e.PropertyName);

        // Act
        sut.ReplaceAll([10, 20, 30, 40]);

        // Assert
        Assert.Equal([10, 20, 30, 40], sut);
        Assert.Single(actions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, actions[0]);
        Assert.Contains(nameof(BulkObservableCollection<int>.Count), propertyNames);
        Assert.Contains("Item[]", propertyNames);
    }

    /// <summary>
    /// 空のコレクションを空のシーケンスで ReplaceAll した場合、不要な CollectionChanged / PropertyChanged 通知が発火しないことを検証します。
    /// </summary>
    [Fact]
    public void ReplaceAll_空コレクションを空シーケンスで置換時_不要な通知が発火しないこと()
    {
        // Arrange
        var sut = new BulkObservableCollection<string>();
        int collectionChangedCount = 0;
        int propertyChangedCount = 0;
        sut.CollectionChanged += (_, _) => collectionChangedCount++;
        ((INotifyPropertyChanged)sut).PropertyChanged += (_, _) => propertyChangedCount++;

        // Act
        sut.ReplaceAll(Array.Empty<string>());

        // Assert
        Assert.Empty(sut);
        Assert.Equal(0, collectionChangedCount);
        Assert.Equal(0, propertyChangedCount);
    }

    /// <summary>
    /// ReplaceAll にコレクション自身を渡した場合でも要素が消失せず維持されることを検証します。
    /// </summary>
    [Fact]
    public void ReplaceAll_自身を引数に指定時_要素を失わず正常に維持されること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2, 3 };
        var actions = new List<NotifyCollectionChangedAction>();
        sut.CollectionChanged += (_, e) => actions.Add(e.Action);

        // Act
        sut.ReplaceAll(sut);

        // Assert
        Assert.Equal([1, 2, 3], sut);
        Assert.Single(actions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, actions[0]);
    }

    /// <summary>
    /// AddRange で複数要素を追加した場合、要素数に関わらず Reset 通知が 1 回のみ発火することを検証します。
    /// </summary>
    [Fact]
    public void AddRange_複数要素を一括追加時_Reset通知が1回のみ発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1 };
        var actions = new List<NotifyCollectionChangedAction>();
        var propertyNames = new List<string?>();
        sut.CollectionChanged += (_, e) => actions.Add(e.Action);
        ((INotifyPropertyChanged)sut).PropertyChanged += (_, e) => propertyNames.Add(e.PropertyName);

        // Act
        sut.AddRange([2, 3, 4, 5]);

        // Assert
        Assert.Equal([1, 2, 3, 4, 5], sut);
        Assert.Single(actions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, actions[0]);
        Assert.Contains(nameof(BulkObservableCollection<int>.Count), propertyNames);
        Assert.Contains("Item[]", propertyNames);
    }

    /// <summary>
    /// AddRange に空シーケンスを渡した場合、通知が発火しないことを検証します。
    /// </summary>
    [Fact]
    public void AddRange_空シーケンスを追加時_通知が発火しないこと()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1 };
        int collectionChangedCount = 0;
        sut.CollectionChanged += (_, _) => collectionChangedCount++;

        // Act
        sut.AddRange(Array.Empty<int>());

        // Assert
        Assert.Equal([1], sut);
        Assert.Equal(0, collectionChangedCount);
    }

    /// <summary>
    /// DeferNotifications をネストして複数操作（削除・追加・AddRange）を行った場合、最外スコープ終了時に Reset 通知が 1 回のみ発火することを検証します。
    /// </summary>
    [Fact]
    public void DeferNotifications_ネストされたスコープ内で複数操作時_最外スコープ終了時にReset通知が1回のみ発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2, 3 };
        var actions = new List<NotifyCollectionChangedAction>();
        sut.CollectionChanged += (_, e) => actions.Add(e.Action);

        // Act
        using (var outer = sut.DeferNotifications())
        {
            sut.Remove(2);
            using (var inner = sut.DeferNotifications())
            {
                sut.Add(4);
                sut.AddRange([5, 6]);
                inner.Dispose(); // 二重 Dispose の冪等性も併せて確認
            }

            Assert.Empty(actions);
            outer.Dispose();
        }

        // Assert
        Assert.Equal([1, 3, 4, 5, 6], sut);
        Assert.Single(actions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, actions[0]);
    }

    /// <summary>
    /// DeferNotifications スコープ内で変更が発生しなかった場合、スコープ終了時に通知が発火しないことを検証します。
    /// </summary>
    [Fact]
    public void DeferNotifications_スコープ内で変更なしの場合_終了時に通知が発火しないこと()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2 };
        int collectionChangedCount = 0;
        sut.CollectionChanged += (_, _) => collectionChangedCount++;

        // Act
        using (sut.DeferNotifications())
        {
            // 変更なし
        }

        // Assert
        Assert.Equal(0, collectionChangedCount);
    }

    /// <summary>
    /// ReplaceAll で遅延シーケンスの列挙途中に例外が発生した場合でも、すでに適用されたクリア・追加変更に対する Reset 通知が発火することを検証します。
    /// </summary>
    [Fact]
    public void ReplaceAll_列挙途中に例外が発生した場合_変更済み要素に対するReset通知が発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2 };
        var actions = new List<NotifyCollectionChangedAction>();
        sut.CollectionChanged += (_, e) => actions.Add(e.Action);

        static IEnumerable<int> ThrowingSequence()
        {
            yield return 10;
            throw new InvalidOperationException("列挙途中エラー");
        }

        // Act
        Assert.Throws<InvalidOperationException>(() => sut.ReplaceAll(ThrowingSequence()));

        // Assert
        Assert.Equal([10], sut);
        Assert.Single(actions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, actions[0]);
    }

    /// <summary>
    /// AddRange で遅延シーケンスの列挙途中に例外が発生した場合でも、途中まで追加された要素に対する Reset 通知が発火することを検証します。
    /// </summary>
    [Fact]
    public void AddRange_列挙途中に例外が発生した場合_追加済み要素に対するReset通知が発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1 };
        var actions = new List<NotifyCollectionChangedAction>();
        sut.CollectionChanged += (_, e) => actions.Add(e.Action);

        static IEnumerable<int> ThrowingSequence()
        {
            yield return 2;
            yield return 3;
            throw new InvalidOperationException("列挙途中エラー");
        }

        // Act
        Assert.Throws<InvalidOperationException>(() => sut.AddRange(ThrowingSequence()));

        // Assert
        Assert.Equal([1, 2, 3], sut);
        Assert.Single(actions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, actions[0]);
    }

    /// <summary>
    /// SyncIncrementally で先頭1件消費＋末尾1件補充（シフトパターン）を反映した場合、
    /// Reset ではなく Remove(0) と Add(末尾) の差分通知のみ発火することを検証します。
    /// </summary>
    [Fact]
    public void SyncIncrementally_先頭1件消費かつ末尾1件補充時_ResetではなくRemoveとAddが発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2, 3, 4 };
        var events = new List<NotifyCollectionChangedEventArgs>();
        sut.CollectionChanged += (_, e) => events.Add(e);

        // Act
        sut.SyncIncrementally([2, 3, 4, 5]);

        // Assert
        Assert.Equal([2, 3, 4, 5], sut);
        Assert.Equal(2, events.Count);
        Assert.Equal(NotifyCollectionChangedAction.Remove, events[0].Action);
        Assert.Equal(0, events[0].OldStartingIndex);
        Assert.Equal(NotifyCollectionChangedAction.Add, events[1].Action);
        Assert.Equal(3, events[1].NewStartingIndex);
    }

    /// <summary>
    /// SyncIncrementally で任意位置の1件削除＋末尾1件補充を反映した場合、
    /// Reset ではなく Remove(削除位置) と Add(末尾) の差分通知が発火することを検証します。
    /// </summary>
    [Fact]
    public void SyncIncrementally_任意1件削除かつ末尾1件補充時_ResetではなくRemoveとAddが発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2, 3, 4 };
        var events = new List<NotifyCollectionChangedEventArgs>();
        sut.CollectionChanged += (_, e) => events.Add(e);

        // Act
        sut.SyncIncrementally([1, 2, 4, 5]);

        // Assert
        Assert.Equal([1, 2, 4, 5], sut);
        Assert.Equal(2, events.Count);
        Assert.Equal(NotifyCollectionChangedAction.Remove, events[0].Action);
        Assert.Equal(2, events[0].OldStartingIndex);
        Assert.Equal(NotifyCollectionChangedAction.Add, events[1].Action);
        Assert.Equal(3, events[1].NewStartingIndex);
    }

    /// <summary>
    /// SyncIncrementally で単一要素の前方→後方移動（末尾含む）および後方→前方移動を反映した場合、
    /// Reset ではなく単一の Move 通知が発火することを検証します。
    /// </summary>
    [Fact]
    public void SyncIncrementally_単一要素の前後移動時_ResetではなくMoveが発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2, 3, 4 };
        var events = new List<NotifyCollectionChangedEventArgs>();
        sut.CollectionChanged += (_, e) => events.Add(e);

        // Act 1: 前方→末尾 (index 1 -> 3)
        sut.SyncIncrementally([1, 3, 4, 2]);

        // Assert 1
        Assert.Equal([1, 3, 4, 2], sut);
        Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Move, events[0].Action);
        Assert.Equal(1, events[0].OldStartingIndex);
        Assert.Equal(3, events[0].NewStartingIndex);

        // Act 2: 後方→前方 (index 3 -> 0)
        events.Clear();
        sut.SyncIncrementally([2, 1, 3, 4]);

        // Assert 2
        Assert.Equal([2, 1, 3, 4], sut);
        Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Move, events[0].Action);
        Assert.Equal(3, events[0].OldStartingIndex);
        Assert.Equal(0, events[0].NewStartingIndex);
    }

    /// <summary>
    /// SyncIncrementally で単一追加・単一削除・完全一致・全体変更（シャッフル／全クリア）を行った場合、
    /// それぞれ Add / Remove / 通知0回 / 単一 Reset フォールバックとなることを検証します。
    /// </summary>
    [Fact]
    public void SyncIncrementally_単一追加削除と完全一致と全体変更時_期待通りの差分またはReset通知が発火すること()
    {
        // Arrange
        var sut = new BulkObservableCollection<int> { 1, 2, 3 };
        var actions = new List<NotifyCollectionChangedAction>();
        sut.CollectionChanged += (_, e) => actions.Add(e.Action);

        // Act & Assert 1: 完全一致は通知 0 回
        sut.SyncIncrementally([1, 2, 3]);
        Assert.Empty(actions);

        // Act & Assert 2: 先頭へ単一追加
        sut.SyncIncrementally([99, 1, 2, 3]);
        Assert.Equal([99, 1, 2, 3], sut);
        Assert.Equal([NotifyCollectionChangedAction.Add], actions);

        // Act & Assert 3: 中央の単一削除
        actions.Clear();
        sut.SyncIncrementally([99, 1, 3]);
        Assert.Equal([99, 1, 3], sut);
        Assert.Equal([NotifyCollectionChangedAction.Remove], actions);

        // Act & Assert 4: 全体変更（別リスト切替・Reset フォールバック）
        actions.Clear();
        sut.SyncIncrementally([10, 20, 30]);
        Assert.Equal([10, 20, 30], sut);
        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);

        // Act & Assert 5: 全クリア（Reset フォールバック）
        actions.Clear();
        sut.SyncIncrementally(Array.Empty<int>());
        Assert.Empty(sut);
        Assert.Equal([NotifyCollectionChangedAction.Reset], actions);
    }
}
