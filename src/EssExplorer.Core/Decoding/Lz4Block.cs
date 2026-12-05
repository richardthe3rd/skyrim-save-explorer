using System.Globalization;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// LZ4 block-format decompressor, used for SE compressionType 2.
/// </summary>
/// <remarks>
/// A sequence of tokens: each token byte holds the literal length (high nibble) and match
/// length - 4 (low nibble); a nibble of 15 is extended by following bytes until one is &lt; 255.
/// Literals follow, then a uint16 little-endian match offset back into the output. The last
/// sequence has literals only. Output never grows past the declared size, so a crafted save
/// cannot make the decoder allocate more than the header declares.
/// </remarks>
public static class Lz4Block
{
    private const int NibbleExtended = 15;
    private const int ByteContinues = 255;
    private const int MinMatch = 4;

    /// <summary>Decompress an LZ4 block that must expand to exactly <paramref name="expectedSize"/> bytes.</summary>
    public static byte[] Decompress(byte[] src, long expectedSize)
    {
        ArgumentNullException.ThrowIfNull(src);
        try
        {
            return DecompressCore(src, expectedSize);
        }
        catch (IndexOutOfRangeException)
        {
            throw new DecodeException("LZ4 input ends inside a sequence");
        }
    }

    private static int ReadLength(byte[] src, ref int i, int nibble)
    {
        long length = nibble;
        if (nibble == NibbleExtended)
        {
            while (true)
            {
                int b = src[i++];
                length += b;
                if (length > Array.MaxLength)
                {
                    throw new DecodeException("LZ4 sequence length is too large");
                }

                if (b != ByteContinues)
                {
                    break;
                }
            }
        }

        return (int)length;
    }

    private static void CheckRoom(int outLen, long extra, long expectedSize)
    {
        if (outLen + extra > expectedSize)
        {
            throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture, $"LZ4 output exceeds the declared {expectedSize} bytes"));
        }
    }

    private static byte[] DecompressCore(byte[] src, long expectedSize)
    {
        // Each input byte expands to at most 255 output bytes, so a larger declared size cannot
        // be reached; refusing it here avoids allocating whatever a crafted header asks for.
        if (expectedSize < 0 || expectedSize > Math.Min(Array.MaxLength, (src.Length * 255L) + 16))
        {
            throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture,
                $"LZ4 output cannot reach the declared {expectedSize} bytes from {src.Length} input bytes"));
        }

        var output = new byte[expectedSize];
        var o = 0;
        DecodeInto(src, 0, src.Length, output, ref o);
        if (o != expectedSize)
        {
            throw new DecodeException(string.Create(
                CultureInfo.InvariantCulture, $"LZ4 output {o} bytes, header says {expectedSize}"));
        }

        return output;
    }

    /// <summary>
    /// Decode one block, <paramref name="src"/>[<paramref name="start"/>..<paramref name="end"/>),
    /// into <paramref name="output"/> at <paramref name="o"/>. Matches may reach back into earlier
    /// output, which is how linked blocks in an LZ4 frame work. Output never grows past the buffer.
    /// </summary>
    internal static void DecodeInto(byte[] src, int start, int end, byte[] output, ref int o)
    {
        long expectedSize = output.Length;
        var i = start;
        try
        {
            while (i < end)
            {
                int token = src[i++];
                var literalLen = ReadLength(src, ref i, token >> 4);
                CheckRoom(o, literalLen, expectedSize);
                if (i + literalLen > end)
                {
                    throw new DecodeException("LZ4 input ends inside a literal run");
                }

                Array.Copy(src, i, output, o, literalLen);
                o += literalLen;
                i += literalLen;
                if (i >= end)
                {
                    break; // final sequence: literals only
                }

                if (i + 2 > end)
                {
                    throw new DecodeException("LZ4 input ends inside a sequence");
                }

                var offset = src[i] | (src[i + 1] << 8);
                i += 2;
                if (offset == 0 || offset > o)
                {
                    throw new DecodeException(string.Create(
                        CultureInfo.InvariantCulture, $"LZ4 match offset {offset} invalid at input byte {i - 2}"));
                }

                var matchLen = ReadLength(src, ref i, token & 0x0F) + MinMatch;
                CheckRoom(o, matchLen, expectedSize);
                var from = o - offset;
                for (var k = 0; k < matchLen; k++)
                {
                    output[o++] = output[from + k]; // byte by byte: overlapping copies repeat the pattern
                }
            }
        }
        catch (IndexOutOfRangeException)
        {
            throw new DecodeException("LZ4 input ends inside a sequence");
        }
    }
}
