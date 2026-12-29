using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace AudioEffector.Presentation.Collections;

/// <summary>
/// 大量要素の追加・全置換・一括操作時に <see cref="ObservableCollection{T}.CollectionChanged"/> 通知を抑止し、
/// 完了時に単一の <see cref="NotifyCollectionChangedAction.Reset"/> 通知およびプロパティ変更通知
/// （<c>Count</c> / <c>Item[]</c>）を発火する一括更新対応コレクションです。
/// </summary>
/// <typeparam name="T">要素の型</typeparam>
public class BulkObservableCollection<T> : ObservableCollection<T>
{
    private const string IndexerName = "Item[]";

    private int _deferDepth;
    private bool _hasPendingChanges;

    /// <summary>
    /// 空の <see cref="BulkObservableCollection{T}"/> を初期化します。
    /// </summary>
    public BulkObservableCollection()
    {
    }

    /// <summary>
    /// 指定されたコレクションから要素をコピーして <see cref="BulkObservableCollection{T}"/> を初期化します。
    /// </summary>
    /// <param name="collection">初期要素のシーケンス</param>
    public BulkObservableCollection(IEnumerable<T> collection)
        : base(collection)
    {
    }

    /// <summary>
    /// 指定されたリストから要素をコピーして <see cref="BulkObservableCollection{T}"/> を初期化します。
    /// </summary>
    /// <param name="list">初期要素のリスト</param>
    public BulkObservableCollection(List<T> list)
        : base(list)
    {
    }

    /// <summary>
    /// コレクションの全要素を指定されたシーケンスで一括置換し、変更がある場合のみ単一の
    /// <see cref="NotifyCollectionChangedAction.Reset"/> 通知を発火します。
    /// 置換前・置換後ともに空の場合は通知を発火しません。
    /// </summary>
    /// <param name="items">置換後の要素シーケンス</param>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();

        // 自分自身を渡された場合に Items.Clear() で反復元が消失しないよう退避する
        var source = ReferenceEquals(items, this) ? new List<T>(this) : items;
        int previousCount = Items.Count;

        _deferDepth++;
        try
        {
            Items.Clear();
            if (previousCount > 0)
            {
                _hasPendingChanges = true;
            }

            foreach (var item in source)
            {
                Items.Add(item);
                _hasPendingChanges = true;
            }
        }
        finally
        {
            EndDefer();
        }
    }

    /// <summary>
    /// 指定されたシーケンスの要素を末尾へ一括追加し、1 件以上追加された場合のみ単一の
    /// <see cref="NotifyCollectionChangedAction.Reset"/> 通知を発火します。
    /// </summary>
    /// <param name="items">追加する要素シーケンス</param>
    public void AddRange(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        CheckReentrancy();

        var source = ReferenceEquals(items, this) ? new List<T>(this) : items;

        _deferDepth++;
        try
        {
            foreach (var item in source)
            {
                Items.Add(item);
                _hasPendingChanges = true;
            }
        }
        finally
        {
            EndDefer();
        }
    }

    /// <summary>
    /// 現在のコレクションと目標スナップショットを比較し、単一要素の追加・削除・移動・シフト（先頭／任意1件削除＋末尾1件補充）を
    /// <see cref="NotifyCollectionChangedAction.Add"/> / <see cref="NotifyCollectionChangedAction.Remove"/> /
    /// <see cref="NotifyCollectionChangedAction.Move"/> の差分通知として反映します。
    /// 単一差分パターンに該当しない全体変更（新規リスト切替・シャッフル・複数件一括変更・全クリア等）は
    /// <see cref="ReplaceAll"/>（単一 <see cref="NotifyCollectionChangedAction.Reset"/> 通知）へ安全にフォールバックします。
    /// 完全一致する場合は通知を発火せず無操作とします。
    /// </summary>
    /// <param name="next">反映目標のスナップショット</param>
    /// <param name="equals">要素の等価判定関数（省略時は <see cref="EqualityComparer{T}.Default"/>）</param>
    public void SyncIncrementally(IReadOnlyList<T> next, Func<T, T, bool>? equals = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        CheckReentrancy();

        if (ReferenceEquals(next, this))
        {
            return;
        }

        equals ??= EqualityComparer<T>.Default.Equals;
        int currentCount = Count;
        int nextCount = next.Count;

        // 0. 共通接頭辞の長さを算出（完全一致チェックを兼ねる）
        int minCount = Math.Min(currentCount, nextCount);
        int prefix = 0;
        while (prefix < minCount && equals(this[prefix], next[prefix]))
        {
            prefix++;
        }

        if (currentCount == nextCount && prefix == currentCount)
        {
            return;
        }

        // 1. 単一要素の追加（先頭・任意位置・末尾）
        if (nextCount == currentCount + 1)
        {
            bool suffixMatches = true;
            for (int i = prefix; i < currentCount; i++)
            {
                if (!equals(this[i], next[i + 1]))
                {
                    suffixMatches = false;
                    break;
                }
            }

            if (suffixMatches)
            {
                Insert(prefix, next[prefix]);
                return;
            }
        }

        // 2. 単一要素の削除（補充なし）
        if (currentCount == nextCount + 1)
        {
            bool suffixMatches = true;
            for (int i = prefix; i < nextCount; i++)
            {
                if (!equals(this[i + 1], next[i]))
                {
                    suffixMatches = false;
                    break;
                }
            }

            if (suffixMatches)
            {
                RemoveAt(prefix);
                return;
            }
        }

        // 3. 同件数（2件以上）: 単一要素移動（Move）を優先判定し、次に1件削除＋末尾1件補充（シフト含む）を判定
        if (currentCount == nextCount && currentCount >= 2)
        {
            int lastDiff = currentCount - 1;
            while (lastDiff > prefix && equals(this[lastDiff], next[lastDiff]))
            {
                lastDiff--;
            }

            if (prefix < lastDiff)
            {
                // 3a. 前方→後方への単一要素移動: this[prefix] が next[lastDiff] へ移動
                if (equals(this[prefix], next[lastDiff]))
                {
                    bool shiftedLeft = true;
                    for (int i = prefix; i < lastDiff; i++)
                    {
                        if (!equals(this[i + 1], next[i]))
                        {
                            shiftedLeft = false;
                            break;
                        }
                    }

                    if (shiftedLeft)
                    {
                        Move(prefix, lastDiff);
                        return;
                    }
                }

                // 3b. 後方→前方への単一要素移動: this[lastDiff] が next[prefix] へ移動
                if (equals(this[lastDiff], next[prefix]))
                {
                    bool shiftedRight = true;
                    for (int i = prefix; i < lastDiff; i++)
                    {
                        if (!equals(this[i], next[i + 1]))
                        {
                            shiftedRight = false;
                            break;
                        }
                    }

                    if (shiftedRight)
                    {
                        Move(lastDiff, prefix);
                        return;
                    }
                }
            }

            // 3c. 先頭または任意1件削除＋末尾1件補充（スライディングウィンドウのシフトパターン含む）
            bool shiftedWithTailRefill = true;
            for (int i = prefix; i < currentCount - 1; i++)
            {
                if (!equals(this[i + 1], next[i]))
                {
                    shiftedWithTailRefill = false;
                    break;
                }
            }

            if (shiftedWithTailRefill)
            {
                RemoveAt(prefix);
                Add(next[nextCount - 1]);
                return;
            }
        }

        // 4. 全体変更・複数件変更・全クリア等は単一 Reset へフォールバック
        ReplaceAll(next);
    }

    /// <summary>
    /// 返却されたスコープが破棄されるまで変更通知を抑止し、期間中に変更が発生していた場合のみ
    /// 最外スコープ終了時に単一の <see cref="NotifyCollectionChangedAction.Reset"/> 通知を発火します。
    /// ネスト呼び出しに対応します。
    /// </summary>
    /// <returns>通知抑止スコープ</returns>
    public IDisposable DeferNotifications()
    {
        CheckReentrancy();
        _deferDepth++;
        return new NotificationDeferScope(this);
    }

    /// <inheritdoc />
    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (_deferDepth > 0)
        {
            _hasPendingChanges = true;
            return;
        }

        base.OnCollectionChanged(e);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (_deferDepth > 0)
        {
            _hasPendingChanges = true;
            return;
        }

        base.OnPropertyChanged(e);
    }

    private void EndDefer()
    {
        _deferDepth--;
        if (_deferDepth == 0 && _hasPendingChanges)
        {
            _hasPendingChanges = false;
            RaiseResetNotifications();
        }
    }

    private void RaiseResetNotifications()
    {
        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        base.OnPropertyChanged(new PropertyChangedEventArgs(IndexerName));
        base.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    private sealed class NotificationDeferScope : IDisposable
    {
        private BulkObservableCollection<T>? _owner;

        public NotificationDeferScope(BulkObservableCollection<T> owner)
        {
            _owner = owner;
        }

        public void Dispose()
        {
            var owner = _owner;
            if (owner == null)
            {
                return;
            }

            _owner = null;
            owner.EndDefer();
        }
    }
}
