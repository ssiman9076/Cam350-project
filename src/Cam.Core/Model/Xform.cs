namespace Cam.Core.Model;

[Flags]
public enum Mirror : byte
{
    None = 0,
    X = 1,
    Y = 2,
    XY = X | Y,
}

/// <summary>
/// 애퍼처 변환(%LM, %LR, %LS). 적용 순서: 뒤집기 → 배율 → 회전(반시계, 도).
/// 회전·배율은 파일에 적힌 10진 값을 그대로 보관해 다시 쓸 때 바뀌지 않는다.
/// </summary>
public readonly record struct Xform(Mirror Mirror, decimal Rotation, decimal Scale)
{
    public static readonly Xform Identity = new(Mirror.None, 0m, 1m);

    public bool IsIdentity => Mirror == Mirror.None && Rotation == 0m && Scale == 1m;
}

/// <summary>변환 값을 번호로 모아 둔다. 0번 = 변환 없음.</summary>
public sealed class XformTable
{
    private readonly List<Xform> _items = [Xform.Identity];
    private readonly Dictionary<Xform, int> _index = new() { [Xform.Identity] = 0 };

    public int Count => _items.Count;

    public Xform this[int id] => _items[id];

    public int Intern(Xform x)
    {
        if (_index.TryGetValue(x, out int id))
        {
            return id;
        }
        id = _items.Count;
        _items.Add(x);
        _index[x] = id;
        return id;
    }
}
