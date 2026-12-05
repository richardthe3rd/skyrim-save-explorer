namespace EssExplorer.Core.Decoding;

/// <summary>
/// Windows-1252 decoding with Python's "replace" behaviour: the five unassigned bytes
/// (0x81, 0x8D, 0x8F, 0x90, 0x9D) become U+FFFD. Written out so no code-page provider is needed.
/// </summary>
internal static class Cp1252
{
    private static readonly char[] High =
    [
        '€', '�', '‚', 'ƒ', '„', '…', '†', '‡',
        'ˆ', '‰', 'Š', '‹', 'Œ', '�', 'Ž', '�',
        '�', '‘', '’', '“', '”', '•', '–', '—',
        '˜', '™', 'š', '›', 'œ', '�', 'ž', 'Ÿ',
    ];

    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        return string.Create(bytes.Length, bytes.ToArray(), static (span, src) =>
        {
            for (var i = 0; i < src.Length; i++)
            {
                var b = src[i];
                span[i] = b is >= 0x80 and < 0xA0 ? High[b - 0x80] : (char)b;
            }
        });
    }
}
