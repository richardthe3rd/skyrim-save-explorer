using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace EssExplorer.Core.Tests;

/// <summary>
/// Builds small synthetic .ess files (the layout in SaveFileReader / UESP "Save File Format"), so
/// tests exercise the File Location Table checks, the plugin-size check, global data tables,
/// change form headers and the trailing arrays without a real save. Port of tests/essbuild.py.
/// </summary>
internal static class EssBuild
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("TESV_SAVEGAME");

    public static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    public static byte[] U8(int v) => [(byte)v];

    public static byte[] U16(int v)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v);
        return b;
    }

    public static byte[] I16(int v)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(b, (short)v);
        return b;
    }

    public static byte[] U32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        return b;
    }

    public static byte[] I32(int v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(b, v);
        return b;
    }

    public static byte[] U64(ulong v)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(b, v);
        return b;
    }

    public static byte[] F32(float v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(b, v);
        return b;
    }

    public static byte[] F32s(params float[] v) => Cat([.. v.Select(F32)]);

    public static byte[] Zeros(int n) => new byte[n];

    public static byte[] Repeat(byte[] b, int n) => Cat([.. Enumerable.Repeat(b, n)]);

    public static byte[] WString(string s)
    {
        var b = Encoding.Latin1.GetBytes(s);
        return Cat(U16(b.Length), b);
    }

    public static byte[] VsVal(int n)
    {
        if (n < 0x40)
        {
            return [(byte)(n << 2)];
        }

        if (n < 0x4000)
        {
            return U16((n << 2) | 1);
        }

        return U32((uint)((n << 2) | 2))[..3];
    }

    public static byte[] RefId(int kind, int value)
    {
        var raw = (kind << 22) | value;
        return [(byte)((raw >> 16) & 0xFF), (byte)((raw >> 8) & 0xFF), (byte)(raw & 0xFF)];
    }

    /// <summary>RefID of a Skyrim.esm form (type 1: the value is the form ID).</summary>
    public static byte[] R(int value) => RefId(1, value);

    public static byte[] Zlib(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal))
        {
            z.Write(data);
        }

        return ms.ToArray();
    }

    public static byte[] Header(int compressionType = 0, ulong filetime = 133_000_000_000_000_000) => Cat(
        U32(12), U32(7), WString("Aldric"), U32(10), WString("Whiterun"), WString("001.02.03"), WString("BretonRace"),
        U16(0), F32(1), F32(2), U64(filetime), U32(0), U32(0), U16(compressionType));

    /// <summary>
    /// One change form record. <paramref name="compress"/> zlib-compresses the data; <paramref name="length2"/>
    /// overrides the stored inflated length; <paramref name="width"/> is the length-field width code.
    /// </summary>
    public static byte[] ChangeFormRecord(
        byte[] refId, uint flags, int typeCode, byte[] data, bool compress = false, int? length2 = null, int width = 2)
    {
        var stored = compress ? Zlib(data) : data;
        var l2 = length2 ?? (compress ? data.Length : 0);
        Func<int, byte[]> len = width switch
        {
            0 => U8,
            1 => U16,
            _ => v => U32((uint)v),
        };
        return Cat(refId, U32(flags), U8((width << 6) | typeCode), U8(74), len(stored.Length), len(l2), stored);
    }

    private static byte[] GlobalData(uint type, byte[]? data = null)
        => Cat(U32(type), U32((uint)(data?.Length ?? 0)), data ?? []);

    /// <summary>Build a whole file. <paramref name="bodyTransform"/> compresses the body.</summary>
    public static byte[] Build(
        int compressionType = 0,
        ulong filetime = 133_000_000_000_000_000,
        IReadOnlyList<byte[]>? changeForms = null,
        IReadOnlyList<uint>? formIdArray = null,
        int pluginInfoSizeDelta = 0,
        int fltDelta = 0,
        int table3Count = 6,
        Func<byte[], byte[]>? bodyTransform = null,
        int formVersion = 78)
    {
        changeForms ??= [];
        formIdArray ??= [];
        var hdr = Header(compressionType, filetime);
        var prefix = Cat(Magic, U32((uint)hdr.Length), hdr); // 0x0 screenshot
        var bodyOffset = prefix.Length;

        var plugins = Cat(U8(1), WString("Skyrim.esm"));
        if (formVersion >= 78)
        {
            plugins = Cat(plugins, U16(0));
        }

        var head = Cat(U8(formVersion), U32((uint)(plugins.Length + pluginInfoSizeDelta)), plugins);
        const int FltSize = (4 * 10) + (4 * 15);
        var table1 = Cat(
            GlobalData(0, U32(0)),
            GlobalData(1, Cat(U32(1), R(0x3C), I32(2), I32(3), R(0x3C), F32s(1, 2, 3))));
        var table2 = GlobalData(109, Cat(VsVal(0), VsVal(0)));
        var forms = Cat([.. changeForms]);
        var table3 = Cat([.. Enumerable.Range(1000, table3Count).Select(t => GlobalData((uint)t))]);
        var tail = Cat(U32((uint)formIdArray.Count), Cat([.. formIdArray.Select(U32)]), U32(0));
        var u3 = Cat(U32(1), WString("x"));
        var tail2 = Cat(U32((uint)u3.Length), u3);

        var oT1 = bodyOffset + head.Length + FltSize;
        var oT2 = oT1 + table1.Length;
        var oCf = oT2 + table2.Length;
        var oT3 = oCf + forms.Length;
        var oFa = oT3 + table3.Length;
        var oU3 = oFa + tail.Length;
        var flt = Cat(
            U32((uint)oFa), U32((uint)oU3), U32((uint)(oT1 + fltDelta)), U32((uint)oT2), U32((uint)oCf), U32((uint)oT3),
            U32(2), U32(1), U32((uint)(table3Count - 1)), U32((uint)changeForms.Count), Zeros(4 * 15));
        var body = Cat(head, flt, table1, table2, forms, table3, tail, tail2);
        if (compressionType == 0)
        {
            return Cat(prefix, body);
        }

        var packed = (bodyTransform ?? throw new ArgumentException("a compressed file needs bodyTransform"))(body);
        return Cat(prefix, U32((uint)body.Length), U32((uint)packed.Length), packed);
    }

    /// <summary>An LZ4 block holding <paramref name="data"/> as one literal-only sequence.</summary>
    public static byte[] Lz4Literals(byte[] data)
    {
        var n = data.Length;
        if (n < 15)
        {
            return Cat([(byte)(n << 4)], data);
        }

        var output = new List<byte> { 0xF0 };
        n -= 15;
        while (n >= 255)
        {
            output.Add(255);
            n -= 255;
        }

        output.Add((byte)n);
        return Cat([.. output], data);
    }

    /// <summary>An actor value list with 9-byte entries.</summary>
    public static byte[] ActorValueList9(params (int Av, float Value)[] entries)
        => Cat(U32((uint)entries.Length), Cat([.. entries.Select(e => Cat(U32((uint)e.Av), F32(e.Value), U8(0)))]));

    /// <summary>
    /// The player's undocumented ACHR tail in the INFERRED layout: process head, gap, base values +
    /// modifiers + spells, gap, perk lists, gap. Spells and perks are Skyrim.esm form IDs.
    /// </summary>
    public static byte[] PlayerTail(
        IReadOnlyList<(int Av, float Value)> @base,
        IReadOnlyList<(int Av, float[] Values)> modifiers,
        IReadOnlyList<int> spells,
        IReadOnlyList<(int Perk, int Rank)> perks,
        IReadOnlyList<int> perkList2,
        byte[]? gap = null)
    {
        gap ??= Repeat([0xEE], 5);
        var head = Cat(
            F32(12.5f), U32(0x0019300C), U8(1), Zeros(48),
            ActorValueList9((24, 100f), (25, 150f)), ActorValueList9((24, 110f)));
        var tables = Cat(
            VsVal(@base.Count), Cat([.. @base.Select(b => Cat(U32((uint)b.Av), F32(b.Value)))]),
            VsVal(modifiers.Count), Cat([.. modifiers.Select(m => Cat(I32(m.Av < 128 ? m.Av : m.Av - 256), F32s(m.Values)))]),
            U32((uint)spells.Count), Cat([.. spells.Select(R)]));
        var perkBytes = Cat(
            VsVal(perks.Count), Cat([.. perks.Select(p => Cat(R(p.Perk), U8(p.Rank)))]),
            VsVal(perkList2.Count), Cat([.. perkList2.Select(R)]));
        return Cat(head, gap, tables, gap, perkBytes, gap);
    }
}
