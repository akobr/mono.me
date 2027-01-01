using System.Collections;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json.Serialization;
using Orleans;

namespace _42.Crumble.Runtime.TickerQ.UnitTests;

/// <summary>The values that the tests carry.</summary>
public partial class CrumbValuesTests
{
    private interface INamed
    {
        string Name { get; }
    }

    private struct Point
    {
        public int X;
        public int Y;
    }

    private record UrgentOrder(string Number, int Quantity, string Reason) : Order(Number, Quantity);

    private record Basket(Order First, IReadOnlyList<Order> Others);

    private record Series(IEnumerable<int> Numbers);

    private record Anything(object? Value);

    private sealed class Named : INamed
    {
        public string Name { get; init; } = string.Empty;

        public int Number { get; init; }
    }

    /// <summary>A class as Orleans carries it: with members that JSON leaves out or does not set.</summary>
    private class Account
    {
        [Id(0)]
        private readonly string _secret;

        [Id(1)]
        private int _visits;

        public Account()
            : this("none")
        {
        }

        public Account(string secret)
        {
            _secret = secret;
        }

        [Id(2)]
        [JsonIgnore]
        public string? Hidden { get; set; }

        [JsonIgnore]
        public string? LeftOut { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Level { get; set; } = 1;

        public string? Changed { get; private set; }

        public List<string> Roles { get; } = [];

        public int Length => _secret.Length;

        [JsonIgnore]
        public Account Self => this;

        public void Visit(string changed)
        {
            _visits++;
            Changed = changed;
        }

        public string Describe() => $"{_secret} {_visits} {Hidden} {Level} {Changed} {string.Join("+", Roles)}";
    }

    /// <summary>It keeps a value that only its constructor can set, under another name.</summary>
    private sealed class Closed
    {
        private readonly int _value;

        private Closed(int value) => _value = value;

        public int Value => _value;

        public static Closed Of(int value) => new(value);
    }

    /// <summary>JSON has the double of the value, and reads it back as the value.</summary>
    private sealed class Doubled
    {
        private int _value;

        public int Value
        {
            get => _value * 2;
            set => _value = value;
        }
    }

    private sealed class OrderList : List<Order>
    {
        public string? Customer { get; set; }
    }

    private sealed class PlainOrderList : List<Order>;

    private sealed class Article
    {
        public ICollection<string> Tags { get; set; } = [];
    }

    private sealed class Note
    {
        public StringBuilder? Text { get; set; }
    }

    /// <summary>It needs no public constructor, when it says which one JSON can use.</summary>
    private sealed class Counter
    {
        [Id(0)]
        private int _value;

        [JsonConstructor]
        private Counter()
        {
        }

        public static Counter StartAt(int value) => new() { _value = value };

        public int Next() => ++_value;
    }

    /// <summary>A collection that does not derive from one, with nothing but its items.</summary>
    /// <summary>A part of all items, and how many there are.</summary>
    private sealed class Page(int count) : IEnumerable<int>
    {
        public int Count { get; } = count;

        public IEnumerator<int> GetEnumerator() => Enumerable.Range(0, 3).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>It is no dictionary, so its keys are not the ones of its items.</summary>
    private sealed class Chart(params string[] keys) : IReadOnlyList<int>
    {
        public string[] Keys { get; } = keys;

        public int Count => 3;

        public int this[int index] => index;

        public IEnumerator<int> GetEnumerator() => Enumerable.Range(0, Count).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The indexer of a list has the name of this property.</summary>
    private sealed class Movements(string item) : IReadOnlyList<int>
    {
        public string Item { get; } = item;

        public int Count => 3;

        int IReadOnlyList<int>.this[int index] => index;

        public IEnumerator<int> GetEnumerator() => Enumerable.Range(0, Count).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class QueryList : List<int>, IQueryable<int>
    {
        public int Total { get; set; }

        Type IQueryable.ElementType => typeof(int);

        Expression IQueryable.Expression => Expression.Constant(this);

        IQueryProvider IQueryable.Provider => throw new NotSupportedException();
    }

    private sealed class Query(int[] items) : IQueryable<int>
    {
        public Type ElementType { get; } = typeof(int);

        public Expression Expression { get; } = Expression.Constant(items);

        public IQueryProvider Provider { get; } = items.AsQueryable().Provider;

        public IEnumerator<int> GetEnumerator() => items.AsEnumerable().GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>It counts its items by itself.</summary>
    private sealed class Counted : ICollection<int>
    {
        private readonly HashSet<int> _numbers = [];

        public int Count { get; private set; }

        public bool IsReadOnly { get; }

        public void Add(int item) => Count += _numbers.Add(item) ? 1 : 0;

        public void Clear() => throw new NotSupportedException();

        public bool Contains(int item) => _numbers.Contains(item);

        public void CopyTo(int[] array, int arrayIndex) => _numbers.CopyTo(array, arrayIndex);

        public bool Remove(int item) => throw new NotSupportedException();

        public IEnumerator<int> GetEnumerator() => _numbers.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Lockable : Numbers
    {
        public new bool IsReadOnly { get; set; }
    }

    private class Numbers : ICollection<int>
    {
        [Id(0)]
        private readonly List<int> _numbers = [];

        public int Count => _numbers.Count;

        public bool IsReadOnly => false;

        public void Add(int item) => _numbers.Add(item);

        public void Clear() => _numbers.Clear();

        public bool Contains(int item) => _numbers.Contains(item);

        public void CopyTo(int[] array, int arrayIndex) => _numbers.CopyTo(array, arrayIndex);

        public bool Remove(int item) => _numbers.Remove(item);

        public IEnumerator<int> GetEnumerator() => _numbers.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Team : Numbers
    {
        public string? Name { get; set; }
    }

    private sealed class ClosedTeam(string name) : Numbers
    {
        public ClosedTeam()
            : this("none")
        {
        }

        public string Name { get; private set; } = name;
    }

    private sealed class ReadOnlyTeam(string name) : Numbers
    {
        public ReadOnlyTeam()
            : this("none")
        {
        }

        public string Name { get; } = name;
    }

    private sealed class MottoTeam(string motto) : Numbers
    {
#pragma warning disable SA1401 // a public field is what the test is about
        public readonly string Motto = motto;
#pragma warning restore SA1401

        public MottoTeam()
            : this("none")
        {
        }
    }

    private sealed class Truck : Numbers
    {
        public int Capacity { get; set; }
    }

    /// <summary>It says more about its items, as the lists of Protocol Buffers do.</summary>
    private sealed class Buffer : Numbers
    {
        public int Capacity
        {
            get => Count;
            set => ArgumentOutOfRangeException.ThrowIfNegative(value);
        }

        public bool IsEmpty => Count == 0;
    }

    private sealed class NamedNumbers : Numbers
    {
        [Id(1)]
        private readonly string _name = "a";

        public override string ToString() => _name;
    }

    private sealed class Node
    {
        public Node? Next { get; set; }
    }
}
