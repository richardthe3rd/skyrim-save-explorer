using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Tests.EssBuild;

namespace EssExplorer.Core.Tests;

/// <summary>
/// The LZ4 block format (lz4 project, "LZ4 Block Format Description") on hand-made blocks: the
/// length nibbles and their 255-byte extensions, match offsets at their limits, and output that must
/// come to exactly the declared size.
/// </summary>
public class Lz4BlockTests
{
    private static DecodeException Fails(Action action, string contains)
    {
        var e = Assert.Throws<DecodeException>(action);
        Assert.Contains(contains, e.Message, StringComparison.Ordinal);
        return e;
    }

    private static byte[] Text(string s) => System.Text.Encoding.ASCII.GetBytes(s);

    [Fact]
    public void Literals_only()
    {
        Assert.Equal(Text("abc"), Lz4Block.Decompress(Cat([0x30], Text("abc")), 3));
        Assert.Empty(Lz4Block.Decompress([0x00], 0));
        Assert.Empty(Lz4Block.Decompress([], 0));
    }

    [Fact]
    public void Literal_length_of_15_takes_one_extension_byte()
    {
        // nibble 15 + extension 0 = 15 literals
        var fifteen = Text("abcdefghijklmno");
        Assert.Equal(fifteen, Lz4Block.Decompress(Cat([0xF0, 0x00], fifteen), 15));
        // nibble 15 + 255 + 2 = 272 literals: 255 means another byte follows
        var many = Enumerable.Range(0, 272).Select(i => (byte)i).ToArray();
        Assert.Equal(many, Lz4Block.Decompress(Cat([0xF0, 0xFF, 0x02], many), 272));
    }

    [Fact]
    public void Literal_length_below_15_takes_no_extension_byte()
    {
        // 14 literals: the byte after the token is the first literal, not a length.
        var fourteen = Text("abcdefghijklmn");
        Assert.Equal(fourteen, Lz4Block.Decompress(Cat([0xE0], fourteen), 14));
    }

    [Fact]
    public void Match_length_is_the_nibble_plus_four()
    {
        // "ab", then a match of 0+4 at offset 2: "abab" + "ab"... then final literal "z"
        var src = Cat([0x20], Text("ab"), U16(2), [0x10], Text("z"));
        Assert.Equal(Text("ababab" + "z"), Lz4Block.Decompress(src, 7));
    }

    [Fact]
    public void Match_length_of_15_is_extended()
    {
        // nibble 15 + extension 1 + 4 = 20 copies of 'a' after one literal 'a'
        var src = Cat([0x1F], Text("a"), U16(1), [0x01], [0x10], Text("b"));
        Assert.Equal(Cat(Repeat(Text("a"), 21), Text("b")), Lz4Block.Decompress(src, 22));
        var longer = Cat([0x1F], Text("a"), U16(1), [0xFF, 0x00], [0x10], Text("b")); // 15 + 255 + 0 + 4
        Assert.Equal(1 + 274 + 1, Lz4Block.Decompress(longer, 276).Length);
    }

    [Fact]
    public void Match_offset_may_reach_back_to_the_first_byte_but_not_past_it()
    {
        var src = Cat([0x30], Text("xyz"), U16(3), [0x10], Text("!"));
        Assert.Equal(Text("xyzxyzx!"), Lz4Block.Decompress(src, 8));
        var tooFar = Cat([0x30], Text("xyz"), U16(4), [0x10], Text("!"));
        Fails(() => Lz4Block.Decompress(tooFar, 8), "LZ4 match offset 4 invalid at input byte 4");
        var zero = Cat([0x30], Text("xyz"), U16(0), [0x10], Text("!"));
        Fails(() => Lz4Block.Decompress(zero, 8), "LZ4 match offset 0 invalid");
    }

    [Fact]
    public void A_block_may_end_with_a_match()
    {
        // The format says the last sequence is literals only; the decoder (like the reference decoder)
        // also accepts a block whose last sequence ends with its match.
        var src = Cat([0x20], Text("ab"), U16(2));
        Assert.Equal(Text("ababab"), Lz4Block.Decompress(src, 6));
    }

    [Fact]
    public void Match_offset_is_little_endian()
    {
        var literals = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        // 300 literals (15 + 255 + 30), then a match at offset 0x0100 (256), length 4
        var src = Cat([0xF0, 0xFF, 30], literals, U16(0x0100), [0x10], Text("!"));
        var output = Lz4Block.Decompress(src, 305);
        Assert.Equal(literals[44..48], output[300..304]);
    }

    [Fact]
    public void Output_must_be_exactly_the_declared_size()
    {
        var src = Cat([0x30], Text("abc"));
        Fails(() => Lz4Block.Decompress(src, 4), "LZ4 output 3 bytes, header says 4");
        Fails(() => Lz4Block.Decompress(src, 2), "LZ4 output exceeds the declared 2 bytes");
        Fails(() => Lz4Block.Decompress(src, -1), "cannot reach the declared -1 bytes");
    }

    [Fact]
    public void Declared_size_up_to_255_bytes_per_input_byte_plus_16_is_allowed()
    {
        // 2 input bytes may declare up to 2 * 255 + 16 = 526; one more is refused before decoding.
        Fails(() => Lz4Block.Decompress([0x10, 0x41], 527), "LZ4 output cannot reach the declared 527 bytes from 2 input bytes");
        Fails(() => Lz4Block.Decompress([0x10, 0x41], 526), "LZ4 output 1 bytes, header says 526");
    }

    [Fact]
    public void Input_that_ends_early_is_a_decode_error()
    {
        Fails(() => Lz4Block.Decompress(Cat([0x30], Text("ab")), 3), "LZ4 input ends inside a literal run");
        Fails(() => Lz4Block.Decompress(Cat([0x34], Text("abc"), [0x01]), 10), "LZ4 input ends inside a sequence");
        Fails(() => Lz4Block.Decompress(Cat([0x3F], Text("abc"), U16(1)), 30), "LZ4 input ends inside a sequence");
    }
}
