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
            foreach (var item in source)
            {
                Items.Add(item);
            }

            if (previousCount > 0 || Items.Count > 0)
            {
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
        int addedCount = 0;

        _deferDepth++;
        try
        {
            foreach (var item in source)
            {
                Items.Add(item);
                addedCount++;
            }

            if (addedCount > 0)
            {
                _hasPendingChanges = true;
            }
        }
        finally
        {
            EndDefer();
        }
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
