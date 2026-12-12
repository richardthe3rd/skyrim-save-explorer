using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace EssExplorer.Core.Decoding;

/// <summary>UESP Save_File_Format#Header (SE layout).</summary>
public sealed record Header(
    uint Version,
    uint SaveNumber,
    string PlayerName,
    uint PlayerLevel,
    string PlayerLocation,
    string GameDate,
    string PlayerRaceEditorId,
    ushort PlayerSex,
    double PlayerCurExp,
    double PlayerLvlUpExp,
    ulong Filetime,
    uint ShotWidth,
    uint ShotHeight,
    ushort CompressionType)
{
    private static readonly DateTime FileTimeEpoch = new(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The time played (<see cref="GameDate"/>); null when it is not in the "hhh.mm.ss" form.</summary>
    public TimeSpan? Played => PlayTime.Parse(GameDate);

    /// <summary>
    /// Size of the RGBA screenshot (4 * width * height), computed without overflow; a corrupt
    /// header that asks for more than a long can hold gives <see cref="long.MaxValue"/>, which no
    /// read can satisfy.
    /// </summary>
    public long ScreenshotByteCount
    {
        get
        {
            var n = (UInt128)ShotWidth * ShotHeight * 4;
            return n > long.MaxValue ? long.MaxValue : (long)n;
        }
    }

    /// <summary>
    /// <see cref="Filetime"/> (100 ns ticks since 1601-01-01 UTC) as a UTC time, truncated to
    /// microseconds as the reference decoder does. Throws DecodeException past year 9999 (a
    /// method, not a property, because a corrupt header makes it throw).
    /// </summary>
    public DateTime SavedAt() => TryGetSavedAt(out var utc)
        ? utc
        : throw new DecodeException(string.Create(
            CultureInfo.InvariantCulture, $"header filetime {Filetime} is out of range"));

    /// <summary>As <see cref="SavedAt"/>, but false instead of throwing for an out-of-range time.</summary>
    public bool TryGetSavedAt(out DateTime utc)
    {
        var ticks = Filetime / 10 * 10;
        if (ticks > (ulong)(DateTime.MaxValue.Ticks - FileTimeEpoch.Ticks))
        {
            utc = default;
            return false;
        }

        utc = FileTimeEpoch.AddTicks((long)ticks);
        return true;
    }
}

/// <summary>UESP Save_File_Format#File_Location_Table. Offsets count as if the file were uncompressed.</summary>
public sealed record FileLocationTable(
    uint FormIdArrayCountOffset,
    uint UnknownTable3Offset,
    uint GlobalDataTable1Offset,
    uint GlobalDataTable2Offset,
    uint ChangeFormsOffset,
    uint GlobalDataTable3Offset,
    uint GlobalDataTable1Count,
    uint GlobalDataTable2Count,
    uint GlobalDataTable3Count,
    uint ChangeFormCount);

/// <summary>UESP Save_File_Format#Global_Data: type uint32, length uint32, data uint8[length].</summary>
public sealed record GlobalDataEntry(uint Type, byte[] Data);

/// <summary>UESP Save_File_Format#Change_Form (header plus data, inflated if it was compressed).</summary>
public sealed record ChangeForm(
    uint FormId,
    int RefId,
    uint ChangeFlags,
    int TypeCode,
    byte Version,
    byte[] Data,
    bool Compressed)
{
    public string Type => Decoding.ChangeFlags.ChangeFormTypes[TypeCode];
}

/// <summary>A decoded file structure. Change-form and global-data bodies are still bytes.</summary>
public sealed class SaveFile
{
    private Dictionary<uint, List<ChangeForm>>? byFormId;

    internal SaveFile(
        Header header,
        byte[] screenshotRgba,
        byte formVersion,
        IReadOnlyList<string> plugins,
        IReadOnlyList<string> lightPlugins,
        FileLocationTable fileLocationTable,
        IReadOnlyDictionary<uint, GlobalDataEntry> globalData,
        IReadOnlyList<ChangeForm> changeForms,
        IReadOnlyList<uint> formIdArray,
        IReadOnlyList<uint> visitedWorldspaceArray,
        IReadOnlyList<string> unknown3Table,
        RefIdResolver resolver)
    {
        Header = header;
        ScreenshotRgba = screenshotRgba;
        FormVersion = formVersion;
        Plugins = plugins;
        LightPlugins = lightPlugins;
        FileLocationTable = fileLocationTable;
        GlobalData = globalData;
        ChangeForms = changeForms;
        FormIdArray = formIdArray;
        VisitedWorldspaceArray = visitedWorldspaceArray;
        Unknown3Table = unknown3Table;
        Resolver = resolver;
    }

    public Header Header { get; }

    public IReadOnlyList<byte> ScreenshotRgba { get; }

    public byte FormVersion { get; }

    public IReadOnlyList<string> Plugins { get; }

    public IReadOnlyList<string> LightPlugins { get; }

    public FileLocationTable FileLocationTable { get; }

    /// <summary>Global data tables 1-3, keyed by type.</summary>
    public IReadOnlyDictionary<uint, GlobalDataEntry> GlobalData { get; }

    public IReadOnlyList<ChangeForm> ChangeForms { get; }

    public IReadOnlyList<uint> FormIdArray { get; }

    public IReadOnlyList<uint> VisitedWorldspaceArray { get; }

    public IReadOnlyList<string> Unknown3Table { get; }

    public RefIdResolver Resolver { get; }

    /// <summary>The change form for <paramref name="formId"/> (and <paramref name="typeCode"/>, if given), or null.</summary>
    public ChangeForm? ChangeForm(uint formId, int? typeCode = null)
    {
        if (byFormId is null)
        {
            byFormId = [];
            foreach (var cf in ChangeForms)
            {
                if (!byFormId.TryGetValue(cf.FormId, out var list))
                {
                    byFormId[cf.FormId] = list = [];
                }

                list.Add(cf);
            }
        }

        if (byFormId.TryGetValue(formId, out var forms))
        {
            foreach (var cf in forms)
            {
                if (typeCode is null || cf.TypeCode == typeCode)
                {
                    return cf;
                }
            }
        }

        return null;
    }
}

/// <summary>
/// Reads the top-level structure of a Skyrim SE/AE .ess file (UESP "Skyrim Mod:Save File Format").
/// </summary>
/// <remarks>
/// <code>
/// magic "TESV_SAVEGAME"; headerSize uint32; header; screenshotData uint8[4*w*h] (SE: RGBA);
/// uncompressedLen, compressedLen uint32 (only if compressionType != 0); then, compressed:
/// formVersion uint8; pluginInfoSize uint32 (covers pluginInfo + lightPluginInfo); pluginInfo;
/// lightPluginInfo (formVersion >= 78); File Location Table; globalDataTable1 (types 0-8);
/// globalDataTable2 (100-114); changeForms; globalDataTable3 (1000-1005; stored count is one short);
/// formIDArray; visitedWorldspaceArray; unknown3Table.
/// </code>
/// The File Location Table's offsets count from the start of the file as if it were
/// uncompressed. Each is checked against the position reached by reading sequentially, so any
/// misread section is detected.
/// </remarks>
public static class SaveFileReader
{
    public const uint HeaderVersionSe = 12; // LE uses 7-9; SE and AE both write 12
    public const int CompressionNone = 0;
    public const int CompressionZlib = 1;
    public const int CompressionLz4 = 2;
    public const int FormVersionLightPlugins = 78;

    /// <summary>
    /// Most bytes the change forms may inflate to, all together. Each compressed form is already held to
    /// zlib's 1032:1, but many forms of compressed zeros could still fill memory. No real save seen
    /// compresses any change form (Save 7: 32,621 forms, the largest 47,900 bytes), so this is far above need.
    /// </summary>
    public const long MaxInflatedChangeForms = 256L << 20;

    private const int TypeCodeMask = 0x3F;
    private const int LengthWidthShift = 6;

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("TESV_SAVEGAME");

    /// <summary>Read and decode the file structure of the save at <paramref name="path"/>.</summary>
    public static SaveFile ReadSave(string path) => DecodeFile(File.ReadAllBytes(path));

    /// <summary>Decode the file structure. Change-form and global-data contents stay as bytes.</summary>
    public static SaveFile DecodeFile(byte[] blob) => DecodeFile(blob, MaxInflatedChangeForms);

    /// <summary>As <see cref="DecodeFile(byte[])"/>, with another limit on inflated change forms (tests).</summary>
    internal static SaveFile DecodeFile(byte[] blob, long maxInflatedChangeForms)
    {
        var r = new Reader(blob, context: "file");
        var header = ReadFileHeader(r);
        var screenshot = r.Bytes(header.ScreenshotByteCount);
        long bodyFileOffset = r.Pos; // file offset the File Location Table counts the body from
        var body = ReadBody(r, header.CompressionType);

        var b = new Reader(body, @base: bodyFileOffset, context: "body");
        var formVersion = b.UInt8();
        var (plugins, lightPlugins) = ReadPluginInfo(b, formVersion);
        var flt = new FileLocationTable(
            b.UInt32(), b.UInt32(), b.UInt32(), b.UInt32(), b.UInt32(),
            b.UInt32(), b.UInt32(), b.UInt32(), b.UInt32(), b.UInt32());
        b.Bytes(4 * 15); // unused uint32[15]

        SeekCheck(b, flt.GlobalDataTable1Offset, "globalDataTable1");
        var tables = ReadGlobalData(b, flt.GlobalDataTable1Count, 0, 8, "globalDataTable1");
        SeekCheck(b, flt.GlobalDataTable2Offset, "globalDataTable2");
        tables.AddRange(ReadGlobalData(b, flt.GlobalDataTable2Count, 100, 114, "globalDataTable2"));

        SeekCheck(b, flt.ChangeFormsOffset, "changeForms");
        var stored = new List<StoredChangeForm>();
        for (long i = 0; i < flt.ChangeFormCount; i++)
        {
            stored.Add(ReadChangeForm(b));
        }

        SeekCheck(b, flt.GlobalDataTable3Offset, "globalDataTable3");
        // UESP: the stored count omits one entry (type 1001, Papyrus); the last entry (1005) is
        // then never read by the game. ReSaver also reads count + 1.
        tables.AddRange(ReadGlobalData(b, (long)flt.GlobalDataTable3Count + 1, 1000, 1005, "globalDataTable3"));

        SeekCheck(b, flt.FormIdArrayCountOffset, "formIDArrayCount");
        var formIdArray = ReadUInt32Array(b, "formIDArray");
        var visited = ReadUInt32Array(b, "visitedWorldspaceArray");

        SeekCheck(b, flt.UnknownTable3Offset, "unknown3TableSize");
        var u3 = b.Sub(b.UInt32(), "unknown3Table");
        var n3 = u3.Count(u3.UInt32(), 2, "unknown3Table");
        var unknown3 = new List<string>();
        for (long i = 0; i < n3; i++)
        {
            unknown3.Add(u3.WString());
        }

        u3.ExpectEnd();
        b.ExpectEnd();

        var resolver = new RefIdResolver(formIdArray);
        return new SaveFile(
            header,
            screenshot,
            formVersion,
            plugins,
            lightPlugins,
            flt,
            IndexGlobalData(tables),
            ResolveChangeForms(stored, resolver, maxInflatedChangeForms),
            formIdArray,
            visited,
            unknown3,
            resolver);
    }

    private static List<uint> ReadUInt32Array(Reader b, string what)
    {
        var n = b.Count(b.UInt32(), 4, what);
        var list = new List<uint>((int)n);
        for (long i = 0; i < n; i++)
        {
            list.Add(b.UInt32());
        }

        return list;
    }

    internal static Header ReadHeaderFields(Reader r) => ReadHeader(r);

    private static Header ReadHeader(Reader r) => new(
        Version: r.UInt32(),
        SaveNumber: r.UInt32(),
        PlayerName: r.WString(),
        PlayerLevel: r.UInt32(),
        PlayerLocation: r.WString(),
        GameDate: r.WString(),
        PlayerRaceEditorId: r.WString(),
        PlayerSex: r.UInt16(),
        PlayerCurExp: r.Float32(),
        PlayerLvlUpExp: r.Float32(),
        Filetime: r.UInt64(),
        ShotWidth: r.UInt32(),
        ShotHeight: r.UInt32(),
        CompressionType: r.UInt16());

    internal static Header ReadFileHeader(Reader r)
    {
        if (!r.Bytes(Magic.Length).AsSpan().SequenceEqual(Magic))
        {
            throw new DecodeException("not a Skyrim save: magic is not TESV_SAVEGAME");
        }

        var headerSize = r.UInt32();
        var headerStart = r.Pos;
        // Check the version first: an LE header (7-9) has no compressionType, so reading it with the
        // SE layout would run past the header and report a misleading "need 2 bytes".
        if (headerSize >= 4)
        {
            var version = r.UInt32();
            if (version != HeaderVersionSe)
            {
                throw new DecodeException(UnsupportedVersion(version));
            }

            r.Pos = headerStart;
        }

        var header = ReadHeader(r);
        if (r.Pos - headerStart != headerSize)
        {
            throw r.Fail(string.Create(
                CultureInfo.InvariantCulture, $"header is {r.Pos - headerStart} bytes, headerSize says {headerSize}"));
        }

        if (header.Version != HeaderVersionSe)
        {
            throw new DecodeException(UnsupportedVersion(header.Version));
        }

        return header;
    }

    // UESP: LE (2011) saves are header versions 7-9; SE and AE write 12.
    private static string UnsupportedVersion(uint version) => string.Create(CultureInfo.InvariantCulture,
        $"header version {version}{(version is >= 7 and <= 9 ? " (a Skyrim Legendary Edition save)" : "")}: only SE/AE (12) is supported");

    private static byte[] ReadBody(Reader r, int compressionType)
    {
        if (compressionType == CompressionNone)
        {
            return r.Bytes(r.Remaining);
        }

        var uncompressedLen = r.UInt32();
        var compressedLen = r.UInt32();
        var packed = r.Bytes(compressedLen);
        var body = compressionType switch
        {
            CompressionLz4 => Lz4Block.Decompress(packed, uncompressedLen),
            CompressionZlib => Inflate(packed, uncompressedLen, "body"),
            _ => throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture, $"unknown compressionType {compressionType}")),
        };
        r.ExpectEnd();
        return body;
    }

    /// <summary>
    /// Inflate zlib <paramref name="data"/>, which must produce exactly <paramref name="expectedSize"/>
    /// bytes. Output is capped at that size (plus one byte, to detect overrun).
    /// </summary>
    internal static byte[] Inflate(byte[] data, long expectedSize, string what)
    {
        if (expectedSize <= 0)
        {
            throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture, $"{what}: declared inflated size {expectedSize}"));
        }

        // zlib's maximum expansion is about 1032:1; refuse a declared size the input cannot reach.
        if (expectedSize > Math.Min(Array.MaxLength - 1, (data.Length * 1032L) + 64))
        {
            throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture,
                $"{what}: zlib: declared size {expectedSize} cannot come from {data.Length} bytes"));
        }

        var output = new byte[expectedSize + 1];
        int total = 0;
        try
        {
            using var input = new MemoryStream(data, writable: false);
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            int n;
            while (total < output.Length && (n = z.Read(output, total, output.Length - total)) > 0)
            {
                total += n;
            }

            if (total > expectedSize)
            {
                throw new DecodeException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{what}: zlib stream does not end at the declared {expectedSize} bytes"));
            }
        }
        catch (InvalidDataException e)
        {
            throw new DecodeException($"{what}: zlib: {e.Message}");
        }

        if (total != expectedSize)
        {
            throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture, $"{what}: zlib: inflated to {total} bytes, expected {expectedSize}"));
        }

        Array.Resize(ref output, total);
        return output;
    }

    private static (List<string> Plugins, List<string> Light) ReadPluginInfo(Reader b, int formVersion)
    {
        var pluginInfoSize = b.UInt32();
        var start = b.Pos;
        var plugins = new List<string>();
        for (int i = 0, n = b.UInt8(); i < n; i++)
        {
            plugins.Add(b.WString());
        }

        var light = new List<string>();
        if (formVersion >= FormVersionLightPlugins)
        {
            for (int i = 0, n = b.UInt16(); i < n; i++)
            {
                light.Add(b.WString());
            }
        }

        if (b.Pos - start != pluginInfoSize)
        {
            throw b.Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"plugin info is {b.Pos - start} bytes, pluginInfoSize says {pluginInfoSize}"));
        }

        return (plugins, light);
    }

    private static void SeekCheck(Reader b, uint offset, string what)
    {
        if (b.Base + b.Pos != offset)
        {
            throw b.Fail(string.Create(
                CultureInfo.InvariantCulture, $"{what} expected at 0x{offset:X} (File Location Table)"));
        }
    }

    private static List<GlobalDataEntry> ReadGlobalData(Reader r, long count, uint lo, uint hi, string table)
    {
        var list = new List<GlobalDataEntry>();
        for (long i = 0; i < count; i++)
        {
            var type = r.UInt32();
            if (type < lo || type > hi)
            {
                throw r.Fail(string.Create(
                    CultureInfo.InvariantCulture, $"{table}: global data type {type} outside {lo}-{hi}"));
            }

            list.Add(new GlobalDataEntry(type, r.Bytes(r.UInt32())));
        }

        return list;
    }

    private sealed record StoredChangeForm(int RefId, uint ChangeFlags, int TypeCode, byte Version, byte[] Data, uint Length2);

    /// <summary>
    /// formID RefID; changeFlags uint32; type uint8; version uint8; length1, length2 (uint8,
    /// uint16 or uint32, by the type byte's top 2 bits); data[length1].
    /// </summary>
    private static StoredChangeForm ReadChangeForm(Reader r)
    {
        var refId = r.RefIdRaw();
        var changeFlags = r.UInt32();
        var typeByte = r.UInt8();
        var typeCode = typeByte & TypeCodeMask;
        if (typeCode >= ChangeFlags.ChangeFormTypes.Count)
        {
            throw r.Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"change form type {typeCode} outside 0-{ChangeFlags.ChangeFormTypes.Count - 1}"));
        }

        var version = r.UInt8();
        Func<uint> readLen = (typeByte >> LengthWidthShift) switch
        {
            0 => () => r.UInt8(),
            1 => () => r.UInt16(),
            2 => r.UInt32,
            _ => throw r.Fail("change form length width code 3"),
        };
        var length1 = readLen();
        var length2 = readLen();
        return new StoredChangeForm(refId, changeFlags, typeCode, version, r.Bytes(length1), length2);
    }

    private static List<ChangeForm> ResolveChangeForms(List<StoredChangeForm> stored, RefIdResolver resolver, long maxInflated)
    {
        var list = new List<ChangeForm>(stored.Count);
        var left = maxInflated;
        foreach (var cf in stored)
        {
            var data = cf.Data;
            if (cf.Length2 != 0) // UESP: non-zero length2 = zlib-compressed, length2 = inflated size
            {
                left -= cf.Length2; // checked before inflating, so the limit also bounds what is allocated
                if (left < 0)
                {
                    throw new DecodeException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"change form {cf.RefId:X6}: compressed change forms inflate to more than {maxInflated} bytes in all"));
                }

                data = Inflate(cf.Data, cf.Length2, string.Create(CultureInfo.InvariantCulture, $"change form {cf.RefId:X6}"));
            }

            uint formId;
            try
            {
                formId = resolver.Resolve(cf.RefId);
            }
            catch (DecodeException e)
            {
                throw new DecodeException($"change form header: {e.Message}");
            }

            list.Add(new ChangeForm(formId, cf.RefId, cf.ChangeFlags, cf.TypeCode, cf.Version, data, cf.Length2 != 0));
        }

        return list;
    }

    private static Dictionary<uint, GlobalDataEntry> IndexGlobalData(List<GlobalDataEntry> tables)
    {
        var map = new Dictionary<uint, GlobalDataEntry>();
        foreach (var g in tables)
        {
            if (!map.TryAdd(g.Type, g))
            {
                throw new DecodeException(string.Create(
                    CultureInfo.InvariantCulture, $"global data type {g.Type} appears twice"));
            }
        }

        return map;
    }
}

/// <summary>
/// A save's header and a small copy of its screenshot, read without decompressing the body. The list keeps one
/// of these for every save in the folder, so it holds a <see cref="Thumbnail"/>, not the screenshot itself.
/// </summary>
public sealed record SaveSummary(string Path, Header Header, Thumbnail Thumbnail);

/// <summary>
/// A save's screenshot scaled down for lists: RGBA rows, <see cref="Width"/> by <see cref="Height"/>. A 320x192
/// screenshot (240 KB) becomes 160x96 (60 KB), which is enough for a 88-pixel-wide picture at twice the
/// screen's scale, and stays below the .NET large object heap's 85,000 bytes, so hundreds of saves do not
/// fragment it.
/// </summary>
public sealed record Thumbnail(int Width, int Height, byte[] Rgba)
{
    /// <summary>The widest thumbnail made, in pixels.</summary>
    public const int MaxWidth = 160;

    public static readonly Thumbnail Empty = new(0, 0, []);

    /// <summary>
    /// Scale <paramref name="rgba"/> (rows of <paramref name="width"/> pixels) down by the smallest whole factor that
    /// makes it at most <paramref name="maxWidth"/> wide, each pixel the rounded mean of the block it covers. Pixels
    /// left over at the right and bottom edges are dropped. A screenshot of the wrong length, or with no pixels, gives
    /// <see cref="Empty"/>.
    /// </summary>
    public static Thumbnail FromScreenshot(ReadOnlySpan<byte> rgba, uint width, uint height, int maxWidth = MaxWidth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWidth, 1);
        if (width == 0 || height == 0 || width > 1 << 16 || height > 1 << 16 || (ulong)rgba.Length != (ulong)width * height * 4)
        {
            return Empty;
        }

        var (w, h) = ((int)width, (int)height);
        var factor = Math.Min((w + maxWidth - 1) / maxWidth, h); // never fewer than one row
        var (tw, th) = (w / factor, h / factor);
        var output = new byte[tw * th * 4];
        var area = factor * factor;
        for (var ty = 0; ty < th; ty++)
        {
            for (var tx = 0; tx < tw; tx++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0;
                    for (var dy = 0; dy < factor; dy++)
                    {
                        var row = (((ty * factor) + dy) * w) + (tx * factor);
                        for (var dx = 0; dx < factor; dx++)
                        {
                            sum += rgba[((row + dx) * 4) + c];
                        }
                    }

                    output[(((ty * tw) + tx) * 4) + c] = (byte)((sum + (area / 2)) / area);
                }
            }
        }

        return new Thumbnail(tw, th, output);
    }
}

/// <summary>
/// Reads only the start of a save (magic, header, screenshot): enough to list saves quickly.
/// </summary>
public static class SaveSummaryReader
{
    private const int MaxScreenshotBytes = 4096 * 4096 * 4;

    public static SaveSummary Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream, path);
    }

    public static SaveSummary Read(Stream stream, string path = "")
    {
        ArgumentNullException.ThrowIfNull(stream);
        var start = ReadExactly(stream, 13 + 4);
        var headerSize = BitConverter.ToUInt32(start, 13);
        if (headerSize > 64 * 1024)
        {
            // Not a sane header; let the full reader report what is wrong.
            SaveFileReader.DecodeFile(start);
        }

        var prefix = start.Concat(ReadExactly(stream, (int)headerSize)).ToArray();
        var r = new Reader(prefix, context: "file");
        var header = SaveFileReader.ReadFileHeader(r);
        var shotBytes = header.ScreenshotByteCount;
        if (shotBytes > MaxScreenshotBytes)
        {
            throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture, $"screenshot {header.ShotWidth}x{header.ShotHeight} is too large"));
        }

        // The screenshot is read into a pooled buffer and only the thumbnail is kept.
        var shot = ArrayPool<byte>.Shared.Rent((int)shotBytes);
        try
        {
            var got = stream.ReadAtLeast(shot.AsSpan(0, (int)shotBytes), (int)shotBytes, throwOnEndOfStream: false);
            if (got != shotBytes)
            {
                throw Truncated(got, (int)shotBytes);
            }

            return new SaveSummary(path, header, Thumbnail.FromScreenshot(shot.AsSpan(0, (int)shotBytes), header.ShotWidth, header.ShotHeight));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(shot);
        }
    }

    private static byte[] ReadExactly(Stream stream, int n)
    {
        var buffer = new byte[n];
        var got = stream.ReadAtLeast(buffer, n, throwOnEndOfStream: false);
        if (got != n)
        {
            throw Truncated(got, n);
        }

        return buffer;
    }

    private static DecodeException Truncated(int got, int n) => new(string.Create(
        CultureInfo.InvariantCulture, $"file ends after {got} of {n} bytes (header or screenshot)"));
}
