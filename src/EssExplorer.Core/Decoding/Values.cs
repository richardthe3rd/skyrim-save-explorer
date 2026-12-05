using System.Globalization;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// One decoded structure: UESP field names (snake_case) to values, in stored order.
/// </summary>
/// <remarks>
/// Decoded values are: <see cref="Record"/>, <see cref="List{T}"/> of values, <see cref="long"/>,
/// <see cref="ulong"/>, <see cref="double"/>, <see cref="string"/>, <see cref="bool"/>,
/// <see cref="byte"/>[] (opaque parts), <see cref="FormId"/> and null. This mirrors the Python
/// reference decoder's plain data, so the two can be compared output for output.
/// </remarks>
public sealed class Record : OrderedDictionary<string, object?>
{
    public Record() : base(StringComparer.Ordinal) { }

    /// <summary>Copy every entry of <paramref name="other"/> into this record (Python dict.update).</summary>
    public void Update(Record other)
    {
        ArgumentNullException.ThrowIfNull(other);
        foreach (var (key, value) in other)
        {
            this[key] = value;
        }
    }

    /// <summary>The value at <paramref name="key"/>, or null if absent.</summary>
    public object? Get(string key) => TryGetValue(key, out var value) ? value : null;
}

/// <summary>A resolved 32-bit form ID. Shows as 8 upper-case hex digits, as the game console does.</summary>
public readonly record struct FormId(uint Value) : IComparable<FormId>
{
    public bool IsNull => Value == 0;

    public int CompareTo(FormId other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString("X8", CultureInfo.InvariantCulture);

    public static implicit operator uint(FormId id) => id.Value;

    public static bool operator <(FormId left, FormId right) => left.Value < right.Value;

    public static bool operator >(FormId left, FormId right) => left.Value > right.Value;

    public static bool operator <=(FormId left, FormId right) => left.Value <= right.Value;

    public static bool operator >=(FormId left, FormId right) => left.Value >= right.Value;

    public uint ToUInt32() => Value;
}
