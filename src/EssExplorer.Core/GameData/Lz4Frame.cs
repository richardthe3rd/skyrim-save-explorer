using System.Globalization;
using EssExplorer.Core.Decoding;

namespace EssExplorer.Core.GameData;

/// <summary>
/// LZ4 frame format (lz4 project, "LZ4 Frame Format Description"), as Skyrim SE's v105 archives use:
/// magic 0x184D2204, a FLG byte (version 01 in bits 7-6; bit 4 block checksums; bit 3 content size;
/// bit 2 content checksum; bit 0 dictionary ID), a BD byte, the optional 8-byte content size and
/// 4-byte dictionary ID, a header checksum byte, then blocks: uint32 size (high bit set = stored
/// uncompressed, 0 = end), the block, and a 4-byte checksum when bit 4 is set. A 4-byte content
/// checksum may follow the end mark. Checksums are skipped, not verified.
/// </summary>
public static class Lz4Frame
{
    private const uint Magic = 0x184D2204;

    /// <summary>Decompress a frame that must expand to exactly <paramref name="expectedSize"/> bytes.</summary>
    public static byte[] Decompress(byte[] src, int expectedSize)
    {
        ArgumentNullException.ThrowIfNull(src);
        var r = new Reader(src, context: "LZ4 frame");
        if (r.UInt32() != Magic)
        {
            throw r.Fail("not an LZ4 frame");
        }

        var flg = r.UInt8();
        r.UInt8(); // BD: maximum block size, not needed with the output size known
        if (flg >> 6 != 1)
        {
            throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"LZ4 frame version {flg >> 6} is not supported"));
        }

        if ((flg & 0x08) != 0)
        {
            r.UInt64(); // content size
        }

        if ((flg & 0x01) != 0)
        {
            throw r.Fail("LZ4 frames with a dictionary are not supported");
        }

        r.UInt8(); // header checksum
        if (expectedSize < 0 || expectedSize > Math.Min(Array.MaxLength, (src.Length * 255L) + 16))
        {
            throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"LZ4 output cannot reach {expectedSize} bytes"));
        }

        var output = new byte[expectedSize];
        var o = 0;
        while (true)
        {
            var size = r.UInt32();
            if (size == 0)
            {
                break;
            }

            var stored = (size & 0x80000000) != 0;
            var block = r.Bytes(size & 0x7FFFFFFF);
            if (stored)
            {
                if (block.Length > output.Length - o)
                {
                    throw r.Fail("LZ4 output is larger than the archive says");
                }

                block.CopyTo(output, o);
                o += block.Length;
            }
            else
            {
                Lz4Block.DecodeInto(block, 0, block.Length, output, ref o);
            }

            if ((flg & 0x10) != 0)
            {
                r.UInt32(); // block checksum
            }
        }

        if (o != expectedSize)
        {
            throw r.Fail(string.Create(CultureInfo.InvariantCulture, $"LZ4 output {o} bytes, the archive says {expectedSize}"));
        }

        return output;
    }
}
