using System.Runtime.CompilerServices;

namespace Cam.Core.Model;

/// <summary>
/// 값 형식 전용 증가 배열. 열 단위 저장의 기본 블록이다.
/// List&lt;T&gt;와 달리 내부 배열을 Span으로 바로 내줘서 대량 처리·병렬 처리·GPU 전송에 복사가 없다.
/// </summary>
public sealed class Column<T> where T : unmanaged
{
    private T[] _items;

    public Column(int capacity = 16) => _items = new T[Math.Max(4, capacity)];

    public int Count { get; private set; }

    public ref T this[int index]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if ((uint)index >= (uint)Count)
            {
                ThrowIndex(index);
            }
            return ref _items[index];
        }
    }

    public Span<T> AsSpan() => _items.AsSpan(0, Count);

    public ReadOnlySpan<T> AsReadOnlySpan() => _items.AsSpan(0, Count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(T value)
    {
        if (Count == _items.Length)
        {
            Grow();
        }
        _items[Count++] = value;
    }

    public void Clear() => Count = 0;

    public void EnsureCapacity(int capacity)
    {
        if (capacity > _items.Length)
        {
            Array.Resize(ref _items, capacity);
        }
    }

    public void TrimExcess() => Array.Resize(ref _items, Math.Max(4, Count));

    private void Grow() => Array.Resize(ref _items, _items.Length * 2);

    private void ThrowIndex(int index) => throw new ArgumentOutOfRangeException(nameof(index), $"{index} / {Count}");
}
