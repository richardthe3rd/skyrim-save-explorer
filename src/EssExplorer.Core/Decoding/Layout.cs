namespace EssExplorer.Core.Decoding;

/// <summary>
/// A small declarative layer, so that layouts read like the UESP tables they come from.
/// </summary>
/// <remarks>
/// A layout is one of: a primitive (<see cref="L.U8"/> … <see cref="L.Ref"/>);
/// <see cref="Float32sLayout"/> (UESP <c>float[n]</c>); <see cref="BytesLayout"/> (n opaque bytes);
/// <see cref="ArrayLayout"/> (count read as vsval/uint32, or fixed); <see cref="StructLayout"/>
/// (named fields, decoded to a <see cref="Record"/>); <see cref="FuncLayout"/> (anything that is
/// not a straight sequence of fields). RefID fields resolve to <see cref="FormId"/>.
/// </remarks>
public abstract class Layout
{
    /// <summary>Smallest number of bytes one value can occupy (1 for arrays and functions).</summary>
    public abstract int MinSize { get; }

    /// <summary>Decode one value of this layout.</summary>
    public abstract object? Read(Reader r, DecodeContext ctx);

    public static implicit operator Layout(Func<Reader, DecodeContext, object?> f) => FromFunc(f);

    /// <summary>A layout read by a function (the named alternative to the implicit conversion).</summary>
    public static Layout FromFunc(Func<Reader, DecodeContext, object?> f) => new FuncLayout(f);
}

public enum PrimitiveKind
{
    UInt8,
    Int8,
    UInt16,
    Int16,
    UInt32,
    Int32,
    Float32,
    VsVal,
    WString,
    RefId,
}

public sealed class PrimitiveLayout(PrimitiveKind kind) : Layout
{
    public PrimitiveKind Kind { get; } = kind;

    public override int MinSize => Kind switch
    {
        PrimitiveKind.UInt8 or PrimitiveKind.Int8 or PrimitiveKind.VsVal => 1,
        PrimitiveKind.UInt16 or PrimitiveKind.Int16 or PrimitiveKind.WString => 2,
        PrimitiveKind.RefId => 3,
        _ => 4,
    };

    public override object? Read(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(ctx);
        return Kind switch
        {
            PrimitiveKind.UInt8 => (long)r.UInt8(),
            PrimitiveKind.Int8 => (long)r.Int8(),
            PrimitiveKind.UInt16 => (long)r.UInt16(),
            PrimitiveKind.Int16 => (long)r.Int16(),
            PrimitiveKind.UInt32 => (long)r.UInt32(),
            PrimitiveKind.Int32 => (long)r.Int32(),
            PrimitiveKind.Float32 => r.Float32(),
            PrimitiveKind.VsVal => (long)r.VsVal(),
            PrimitiveKind.WString => r.WString(),
            PrimitiveKind.RefId => ctx.RefId(r),
            _ => throw new InvalidOperationException($"unknown primitive {Kind}"),
        };
    }
}

public sealed class Float32sLayout(int n) : Layout
{
    public int N { get; } = n;

    public override int MinSize => 4 * N;

    public override object? Read(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Floats(N);
    }
}

public sealed class BytesLayout(int n) : Layout
{
    public int N { get; } = n;

    public override int MinSize => N;

    public override object? Read(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Bytes(N);
    }
}

public enum CountKind
{
    Fixed,
    VsVal,
    UInt32,
}

public sealed class ArrayLayout(CountKind countKind, Layout item, int fixedCount = 0) : Layout
{
    public CountKind CountKind { get; } = countKind;

    public Layout Item { get; } = item;

    public int FixedCount { get; } = fixedCount;

    public override int MinSize => 1;

    public override object? Read(Reader r, DecodeContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        long n = CountKind switch
        {
            CountKind.VsVal => r.VsVal(),
            CountKind.UInt32 => r.UInt32(),
            _ => FixedCount,
        };
        r.Count(n, Item.MinSize, "array");
        var list = new List<object?>((int)n);
        for (var i = 0; i < n; i++)
        {
            list.Add(Item.Read(r, ctx));
        }

        return list;
    }
}

public sealed class StructLayout : Layout
{
    public StructLayout(params (string Name, Layout Type)[] fields)
    {
        Fields = fields;
    }

    public IReadOnlyList<(string Name, Layout Type)> Fields { get; }

    public override int MinSize => Fields.Sum(f => f.Type.MinSize);

    public override object? Read(Reader r, DecodeContext ctx) => ReadStruct(r, ctx);

    /// <summary>Decode the fields in order into a record keyed by field name.</summary>
    public Record ReadStruct(Reader r, DecodeContext ctx) => ReadInto(r, ctx, []);

    /// <summary>
    /// Decode the fields in order into <paramref name="target"/> (same result as
    /// <c>target.Update(ReadStruct(r, ctx))</c>, without the intermediate record).
    /// </summary>
    public Record ReadInto(Reader r, DecodeContext ctx, Record target)
    {
        ArgumentNullException.ThrowIfNull(target);
        foreach (var (name, type) in Fields)
        {
            target[name] = type.Read(r, ctx);
        }

        return target;
    }
}

public sealed class FuncLayout(Func<Reader, DecodeContext, object?> read) : Layout
{
    public override int MinSize => 1;

    public override object? Read(Reader r, DecodeContext ctx) => read(r, ctx);
}

/// <summary>
/// A change form body: (change flag, fields) rows in stored order. A row's fields are present
/// only when its flag is set (UESP's ChangeFlags tables have this shape).
/// </summary>
public sealed class FlaggedParts(params (uint Flag, StructLayout Fields)[] rows)
{
    public IReadOnlyList<(uint Flag, StructLayout Fields)> Rows { get; } = rows;

    public static FlaggedParts operator +(FlaggedParts a, FlaggedParts b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return new FlaggedParts([.. a.Rows, .. b.Rows]);
    }

    public static FlaggedParts Add(FlaggedParts a, FlaggedParts b) => a + b;

    /// <summary>Read, in order, the fields of every row whose flag is set in <paramref name="flags"/>.</summary>
    public Record Read(Reader r, uint flags, DecodeContext ctx) => ReadInto(r, flags, ctx, []);

    /// <summary>As <see cref="Read"/>, adding the fields to <paramref name="target"/>.</summary>
    public Record ReadInto(Reader r, uint flags, DecodeContext ctx, Record target)
    {
        foreach (var (flag, fields) in Rows)
        {
            if ((flags & flag) != 0)
            {
                fields.ReadInto(r, ctx, target);
            }
        }

        return target;
    }
}

/// <summary>Short names so that layout tables read like UESP's.</summary>
public static class L
{
    public static readonly PrimitiveLayout U8 = new(PrimitiveKind.UInt8);
    public static readonly PrimitiveLayout I8 = new(PrimitiveKind.Int8);
    public static readonly PrimitiveLayout U16 = new(PrimitiveKind.UInt16);
    public static readonly PrimitiveLayout I16 = new(PrimitiveKind.Int16);
    public static readonly PrimitiveLayout U32 = new(PrimitiveKind.UInt32);
    public static readonly PrimitiveLayout I32 = new(PrimitiveKind.Int32);
    public static readonly PrimitiveLayout F32 = new(PrimitiveKind.Float32);
    public static readonly PrimitiveLayout Vs = new(PrimitiveKind.VsVal);
    public static readonly PrimitiveLayout WStr = new(PrimitiveKind.WString);
    public static readonly PrimitiveLayout Ref = new(PrimitiveKind.RefId);

    public static Float32sLayout Floats(int n) => new(n);

    public static BytesLayout Bytes(int n) => new(n);

    /// <summary>UESP <c>vsval count; item[count]</c>.</summary>
    public static ArrayLayout VsArray(Layout item) => new(CountKind.VsVal, item);

    /// <summary>UESP <c>uint32 count; item[count]</c>.</summary>
    public static ArrayLayout U32Array(Layout item) => new(CountKind.UInt32, item);

    /// <summary>A fixed number of items.</summary>
    public static ArrayLayout Fixed(int n, Layout item) => new(CountKind.Fixed, item, n);

    public static StructLayout Struct(params (string Name, Layout Type)[] fields) => new(fields);

    public static FuncLayout Func(Func<Reader, DecodeContext, object?> read) => new(read);
}
