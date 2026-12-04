using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Neemle.ApiLite.Generator;

// An immutable array that compares by its elements. A pipeline value that leaves a read stage is compared with its
// previous value to decide whether the stages after it run again: an ImmutableArray compares by reference, so a model
// holding one would never be equal to the model read again and every later stage would rerun on every edit. The
// conversions to and from ImmutableArray keep call sites that build or read a model as they were.
[CollectionBuilder(typeof(EquatableArray), nameof(EquatableArray.Create))]
internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IReadOnlyList<T>
{
    private readonly ImmutableArray<T> _items;

    internal EquatableArray(ImmutableArray<T> items) => _items = items;

    public static EquatableArray<T> Empty { get; } = new(ImmutableArray<T>.Empty);

    public bool IsDefault => _items.IsDefault;

    public bool IsEmpty => _items.IsEmpty;

    public bool IsDefaultOrEmpty => _items.IsDefaultOrEmpty;

    public int Length => _items.IsDefault ? 0 : _items.Length;

    public int Count => Length;

    public T this[int index] => _items[index];

    public static implicit operator EquatableArray<T>(ImmutableArray<T> items) => new(items);

    public static implicit operator ImmutableArray<T>(EquatableArray<T> items) => items._items;

    public bool Equals(EquatableArray<T> other)
    {
        if (_items.IsDefault || other._items.IsDefault) return _items.IsDefault == other._items.IsDefault;
        if (_items.Length != other._items.Length) return false;
        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < _items.Length; i++)
            if (!comparer.Equals(_items[i], other._items[i])) return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        if (_items.IsDefault) return 0;
        var comparer = EqualityComparer<T>.Default;
        var hash = 17;
        foreach (var item in _items)
            hash = unchecked(hash * 31 + (item is null ? 0 : comparer.GetHashCode(item)));
        return hash;
    }

    public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

    public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);

    public IEnumerator<T> GetEnumerator() =>
        ((IEnumerable<T>)(_items.IsDefault ? ImmutableArray<T>.Empty : _items)).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

// The builder the compiler calls for a collection expression ([a, b]) that is an EquatableArray.
internal static class EquatableArray
{
    internal static EquatableArray<T> Create<T>(ReadOnlySpan<T> items) => new(ImmutableArray.Create(items));
}
