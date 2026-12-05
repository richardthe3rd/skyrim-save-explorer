using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using EssExplorer.Core.Decoding;

namespace EssExplorer.Core.GameData;

/// <summary>
/// A localised string table (<c>Strings\&lt;Plugin&gt;_&lt;Language&gt;.STRINGS</c>, <c>.DLSTRINGS</c>,
/// <c>.ILSTRINGS</c>): uint32 count, uint32 size of the string data, then count entries of
/// (uint32 string ID, uint32 offset into the string data), then the string data. In .STRINGS each
/// string is zero-terminated; in .DLSTRINGS and .ILSTRINGS each starts with a uint32 length that
/// counts the terminating zero.
/// </summary>
public static class StringTable
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The file names for a plugin's strings, e.g. ("Skyrim.esm", "English") → Strings\Skyrim_English.STRINGS.</summary>
    public static string FileName(string plugin, string language, string extension = "STRINGS") =>
        $@"Strings\{Path.GetFileNameWithoutExtension(plugin)}_{language}.{extension}";

    /// <summary>Read a whole table. <paramref name="lengthPrefixed"/>: true for .DLSTRINGS and .ILSTRINGS.</summary>
    public static Dictionary<uint, string> Read(byte[] data, bool lengthPrefixed)
    {
        ArgumentNullException.ThrowIfNull(data);
        var r = new Reader(data, context: "string table");
        var count = r.Count(r.UInt32(), 8, "string table entries");
        var size = r.UInt32();
        var directory = new List<(uint Id, uint Offset)>((int)count);
        for (var i = 0; i < count; i++)
        {
            directory.Add((r.UInt32(), r.UInt32()));
        }

        var start = r.Pos;
        if (size > data.Length - start)
        {
            throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"string data of {size} bytes runs past the file"));
        }

        var strings = new Dictionary<uint, string>((int)count);
        var block = data.AsSpan(start, (int)size);
        foreach (var (id, offset) in directory)
        {
            if (offset >= size)
            {
                throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"string {id:X8} starts past the string data"));
            }

            var rest = block[(int)offset..];
            ReadOnlySpan<byte> text;
            if (lengthPrefixed)
            {
                var length = rest.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(rest) : uint.MaxValue;
                if (length > rest.Length - 4)
                {
                    throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"string {id:X8} runs past the string data"));
                }

                text = rest.Slice(4, (int)length);
            }
            else
            {
                var end = rest.IndexOf((byte)0);
                text = end < 0 ? throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"string {id:X8} is not terminated")) : rest[..end];
            }

            strings[id] = Text(text.Length > 0 && text[^1] == 0 ? text[..^1] : text);
        }

        return strings;
    }

    /// <summary>
    /// Decode text from the game's files as the game does (UESP, String Table File Format): UTF-8
    /// first, and Windows-1252 when the bytes are not valid UTF-8. That is the English, French,
    /// German, Italian and Spanish rule; Russian, Polish and Czech fall back to other code pages,
    /// which are not handled here.
    /// </summary>
    public static string Text(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Cp1252.Decode(bytes);
        }
    }
}
