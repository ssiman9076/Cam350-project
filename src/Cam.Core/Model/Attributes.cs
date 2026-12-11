using System.Collections.Immutable;
using System.Text;

namespace Cam.Core.Model;

/// <summary>
/// 거버 X2 속성 한 묶음(이름 → 값 목록). 변경 불가, 이름순 정렬, 값으로 비교한다.
/// 예: .AperFunction = [SMDPad, CuDef], .N = [GND].
/// </summary>
public sealed class AttributeSet : IEquatable<AttributeSet>
{
    public static readonly AttributeSet Empty = new(ImmutableSortedDictionary<string, ImmutableArray<string>>.Empty.WithComparers(StringComparer.Ordinal));

    private readonly int _hash;

    public AttributeSet(ImmutableSortedDictionary<string, ImmutableArray<string>> items)
    {
        Items = items;
        var h = new HashCode();
        foreach (KeyValuePair<string, ImmutableArray<string>> kv in items)
        {
            h.Add(kv.Key, StringComparer.Ordinal);
            foreach (string v in kv.Value)
            {
                h.Add(v, StringComparer.Ordinal);
            }
        }
        _hash = h.ToHashCode();
    }

    public ImmutableSortedDictionary<string, ImmutableArray<string>> Items { get; }

    public int Count => Items.Count;

    public AttributeSet With(string name, ImmutableArray<string> values) => new(Items.SetItem(name, values));

    public AttributeSet Without(string name) => new(Items.Remove(name));

    public bool Equals(AttributeSet? other)
    {
        if (other is null)
        {
            return false;
        }
        if (ReferenceEquals(this, other))
        {
            return true;
        }
        if (other._hash != _hash || other.Items.Count != Items.Count)
        {
            return false;
        }
        foreach (KeyValuePair<string, ImmutableArray<string>> kv in Items)
        {
            if (!other.Items.TryGetValue(kv.Key, out ImmutableArray<string> v) || !v.SequenceEqual(kv.Value, StringComparer.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as AttributeSet);

    public override int GetHashCode() => _hash;

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (KeyValuePair<string, ImmutableArray<string>> kv in Items)
        {
            sb.Append(kv.Key);
            foreach (string v in kv.Value)
            {
                sb.Append(',').Append(v);
            }
            sb.Append(' ');
        }
        return sb.ToString().TrimEnd();
    }
}

/// <summary>속성 묶음을 번호로 모아 둔다. 0번 = 속성 없음.</summary>
public sealed class AttributeTable
{
    private readonly List<AttributeSet> _items = [AttributeSet.Empty];
    private readonly Dictionary<AttributeSet, int> _index = new() { [AttributeSet.Empty] = 0 };

    public int Count => _items.Count;

    public AttributeSet this[int id] => _items[id];

    public int Intern(AttributeSet set)
    {
        if (_index.TryGetValue(set, out int id))
        {
            return id;
        }
        id = _items.Count;
        _items.Add(set);
        _index[set] = id;
        return id;
    }
}
