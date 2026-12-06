using System;
using System.Collections.Generic;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 一意の識別子（<typeparamref name="TId"/>）によって同一性を定義するすべてのドメインエンティティの抽象基底クラス
/// </summary>
/// <typeparam name="TId">エンティティ識別子の型（強型付け ID または不変な値オブジェクト）</typeparam>
public abstract class Entity<TId> : IEquatable<Entity<TId>>
    where TId : notnull
{
    /// <summary>
    /// エンティティを一意に識別するID
    /// </summary>
    public TId Id { get; }

    /// <summary>
    /// 指定された識別子でエンティティを初期化します
    /// </summary>
    /// <param name="id">エンティティ識別子</param>
    protected Entity(TId id)
    {
        ArgumentNullException.ThrowIfNull(id);
        Id = id;
    }

    /// <summary>
    /// 指定されたエンティティと同一であるかを判定します（実型の一致および <see cref="Id"/> の等価性で判定）
    /// </summary>
    /// <param name="other">比較対象のエンティティ</param>
    /// <returns>同一のエンティティである場合は true、それ以外は false</returns>
    public bool Equals(Entity<TId>? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (GetType() != other.GetType())
        {
            return false;
        }

        return EqualityComparer<TId>.Default.Equals(Id, other.Id);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Entity<TId>);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(GetType(), Id);

    /// <summary>
    /// 2つのエンティティが同一であるかを判定します
    /// </summary>
    /// <param name="left">左辺のエンティティ</param>
    /// <param name="right">右辺のエンティティ</param>
    /// <returns>同一の場合は true、それ以外は false</returns>
    public static bool operator ==(Entity<TId>? left, Entity<TId>? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return left.Equals(right);
    }

    /// <summary>
    /// 2つのエンティティが異なるかを判定します
    /// </summary>
    /// <param name="left">左辺のエンティティ</param>
    /// <param name="right">右辺のエンティティ</param>
    /// <returns>異なる場合は true、それ以外は false</returns>
    public static bool operator !=(Entity<TId>? left, Entity<TId>? right) => !(left == right);
}
