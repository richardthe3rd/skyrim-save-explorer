using System.Buffers.Binary;
using System.Globalization;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// Bounds-checked little-endian cursor over <c>Data[Pos..End]</c>.
/// </summary>
/// <remarks>
/// Type names follow UESP "Skyrim Mod:File Format Conventions": uint8, uint16, uint32, int32,
/// float32, wstring, vsval, plus the save-specific 3-byte RefID. Every read checks bounds;
/// running off the end throws <see cref="DecodeException"/> with the offset, so a wrong layout
/// fails loudly instead of yielding garbage. <see cref="Base"/> is added to offsets in error
/// messages (e.g. the file offset of a decompressed body); <see cref="Context"/> names what is
/// being read.
/// </remarks>
public sealed class Reader
{
    public Reader(byte[] data, int pos = 0, int? end = null, long @base = 0, string context = "")
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        Pos = pos;
        End = end ?? data.Length;
        Base = @base;
        Context = context;
    }

    public byte[] Data { get; }

    public int Pos { get; set; }

    public int End { get; }

    public long Base { get; }

    public string Context { get; }

    /// <summary>Bytes left before <see cref="End"/>.</summary>
    public int Remaining => End - Pos;

    /// <summary>True once every byte up to <see cref="End"/> has been read.</summary>
    public bool AtEnd => Pos >= End;

    /// <summary>Build (not throw) a DecodeException that names the context and current offset.</summary>
    public DecodeException Fail(string message)
    {
        var where = Context.Length > 0 ? $" in {Context}" : "";
        return new DecodeException(
            string.Create(CultureInfo.InvariantCulture, $"{message}{where} at offset 0x{Base + Pos:X}"));
    }

    private void Need(long n)
    {
        if (n < 0 || Pos + n > End)
        {
            throw Fail(string.Create(CultureInfo.InvariantCulture, $"need {n} bytes, {Remaining} left"));
        }
    }

    /// <summary>Throw if any bytes are left unread (layout incomplete or wrong).</summary>
    public void ExpectEnd()
    {
        if (Pos != End)
        {
            throw Fail(string.Create(CultureInfo.InvariantCulture, $"{Remaining} unread bytes"));
        }
    }

    /// <summary>Return a reader over the next <paramref name="length"/> bytes and advance past them.</summary>
    public Reader Sub(long length, string context)
    {
        Need(length);
        var r = new Reader(Data, Pos, Pos + (int)length, Base, context);
        Pos += (int)length;
        return r;
    }

    /// <summary>Return an independent reader at the same position (for trial decoding).</summary>
    public Reader Fork() => new(Data, Pos, End, Base, Context);

    private ReadOnlySpan<byte> Take(int n)
    {
        Need(n);
        var span = Data.AsSpan(Pos, n);
        Pos += n;
        return span;
    }

    public byte UInt8() => Take(1)[0];

    public sbyte Int8() => unchecked((sbyte)Take(1)[0]);

    public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public ulong UInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    /// <summary>Read an IEEE 754 single-precision float, widened to double.</summary>
    public double Float32() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

    /// <summary>Read <paramref name="n"/> consecutive float32 values (UESP <c>float[n]</c>).</summary>
    public List<object?> Floats(long n)
    {
        Need(4 * n);
        var values = new List<object?>((int)n);
        for (var i = 0; i < n; i++)
        {
            values.Add(Float32());
        }

        return values;
    }

    /// <summary>Read <paramref name="n"/> raw bytes.</summary>
    public byte[] Bytes(long n)
    {
        Need(n);
        return Take((int)n).ToArray();
    }

    /// <summary>Read a uint16 length, then that many Windows-1252 bytes (not zero-terminated).</summary>
    public string WString()
    {
        var n = UInt16();
        return Cp1252.Decode(Take(n));
    }

    /// <summary>
    /// Read a variable-sized value. The low 2 bits of the first byte give the width
    /// (0 = 1 byte, 1 = 2 bytes, 2 = 3 bytes); the value is the whole little-endian number
    /// shifted right by 2. UESP calls width code 2 "uint32", but the stored value is 3 bytes.
    /// </summary>
    public int VsVal()
    {
        int b0 = UInt8();
        switch (b0 & 0b11)
        {
            case 0:
                return b0 >> 2;
            case 1:
                return (b0 | (UInt8() << 8)) >> 2;
            case 2:
                int b1 = UInt8();
                return (b0 | (b1 << 8) | (UInt8() << 16)) >> 2;
            default:
                throw Fail("vsval with width code 3");
        }
    }

    /// <summary>
    /// As <see cref="VsVal"/>, but returns false (with <see cref="Pos"/> unspecified) instead of
    /// throwing when the bytes run out or the width code is 3. For trial decoding, which tries
    /// thousands of positions and would otherwise spend most of its time building exceptions.
    /// </summary>
    public bool TryVsVal(out int value)
    {
        value = 0;
        if (Pos >= End)
        {
            return false;
        }

        int b0 = Data[Pos];
        var width = (b0 & 0b11) + 1;
        if (width == 4 || Pos + width > End)
        {
            return false;
        }

        value = width switch
        {
            1 => b0 >> 2,
            2 => (b0 | (Data[Pos + 1] << 8)) >> 2,
            _ => (b0 | (Data[Pos + 1] << 8) | (Data[Pos + 2] << 16)) >> 2,
        };
        Pos += width;
        return true;
    }

    /// <summary>Read a RefID as its raw 24-bit big-endian value (byte0 holds the type bits).</summary>
    public int RefIdRaw()
    {
        var s = Take(3);
        return (s[0] << 16) | (s[1] << 8) | s[2];
    }

    /// <summary>
    /// Check that <paramref name="value"/> items of at least <paramref name="itemSize"/> bytes fit in
    /// what is left, and return it. Catches misaligned reads early, and stops a corrupt count from
    /// driving a long loop of reads that are bound to fail.
    /// </summary>
    public long Count(long value, int itemSize, string what)
    {
        if (value * itemSize > Remaining)
        {
            throw Fail(string.Create(
                CultureInfo.InvariantCulture, $"{what} count {value} cannot fit in {Remaining} bytes"));
        }

        return value;
    }
}
