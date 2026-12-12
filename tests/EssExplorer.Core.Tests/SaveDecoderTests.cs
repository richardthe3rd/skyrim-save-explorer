using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Decoding.ChangeFlags;
using static EssExplorer.Core.Tests.EssBuild;
using Record = EssExplorer.Core.Decoding.Record;

namespace EssExplorer.Core.Tests;

/// <summary>
/// <see cref="SaveDecoder.Decode"/> on synthetic saves: which change forms it lists, the order of
/// global data, and where the lenient player decode applies.
/// </summary>
public class SaveDecoderTests
{
    private static readonly (int, float)[] Base = [.. Enumerable.Range(2, 28).Select(i => (i, (float)i))];
    private static readonly (int, float[])[] Mods = [(32, [-75f, 0f, 0f])];
    private static readonly (int, int)[] Perks = [(0x000BABE4, 1), (0x000581E7, 3), (0x000F2CA7, 1)];

    private static byte[] Rec(uint formId, string type, byte[] data) => ChangeFormRecord(R((int)formId), 0, TypeCodes[type], data);

    private static byte[] PlayerBody(IReadOnlyList<(int, int)> perks) =>
        Cat(U32(7), [1, 2, 3, 4], PlayerTail(Base, Mods, [0x12FCD], perks, [0x000581E7]));

    private static SaveFile Save(params byte[][] forms) => SaveFileReader.DecodeFile(Build(changeForms: forms));

    private static List<Record> Listed(Record output) => [.. ((List<object?>)output["change_forms"]!).Cast<Record>()];

    [Fact]
    public void The_player_is_never_listed_with_the_other_forms()
    {
        var save = Save(
            Rec(RefIdResolver.PlayerRef, "ACHR", PlayerBody(Perks)),
            Rec(RefIdResolver.PlayerBase, "NPC_", []),
            Rec(0x300, "NPC_", []));
        var output = SaveDecoder.Decode(save, new HashSet<string> { "ACHR", "NPC_" }, new HashSet<uint> { RefIdResolver.PlayerRef });
        Assert.Equal([0x300u], Listed(output).Select(cf => ((FormId)cf["form_id"]!).Value));
        Assert.Equal("ACHR", ((Record)output["player"]!)["type"]);
        Assert.Equal("NPC_", ((Record)output["player_base"]!)["type"]);
    }

    [Fact]
    public void Without_types_or_form_ids_no_other_form_is_listed()
    {
        var save = Save(Rec(RefIdResolver.PlayerRef, "ACHR", PlayerBody(Perks)), Rec(0x300, "NPC_", []), Rec(0x301, "BOOK", [1]));
        Assert.Empty(Listed(SaveDecoder.Decode(save)));
        Assert.Equal([0x301u], Listed(SaveDecoder.Decode(save, formIds: new HashSet<uint> { 0x301 })).Select(cf => ((FormId)cf["form_id"]!).Value));
        Assert.Equal([0x300u], Listed(SaveDecoder.Decode(save, types: new HashSet<string> { "NPC_" })).Select(cf => ((FormId)cf["form_id"]!).Value));
    }

    [Fact]
    public void Global_data_is_in_ascending_type_order()
    {
        var save = Save(Rec(RefIdResolver.PlayerRef, "ACHR", PlayerBody(Perks)));
        var keys = ((Record)SaveDecoder.Decode(save)["global_data"]!).Keys;
        Assert.Equal(["0", "1", "109", "1000", "1001", "1002", "1003", "1004", "1005"], keys);
    }

    [Fact]
    public void A_player_whose_inferred_layout_fails_throws_unless_lenient()
    {
        // Two perks: the perk list is not found (it needs at least three), so the inferred part fails.
        var save = Save(Rec(RefIdResolver.PlayerRef, "ACHR", PlayerBody(Perks[..2])));
        Assert.ThrowsAny<DecodeException>(() => SaveDecoder.Decode(save));
        var player = save.ChangeForm(RefIdResolver.PlayerRef, TypeCodes["ACHR"])!;
        Assert.ThrowsAny<DecodeException>(() => SaveDecoder.DecodeChangeForm(player, new DecodeContext(save.Resolver)));
        Assert.ThrowsAny<DecodeException>(() => SaveDecoder.ChangeFormRecord(player, new DecodeContext(save.Resolver)));

        var lenient = SaveDecoder.Decode(save, lenientPlayerTail: true);
        var data = (Record)((Record)lenient["player"]!)["data"]!;
        Assert.Contains("perks: expected exactly one match", (string)data["inferred_error"]!, StringComparison.Ordinal);
    }

    [Fact]
    public void Lenient_decoding_applies_to_the_player_only()
    {
        // With the lenient player decode, other forms are still decoded strictly: a stray byte is an error.
        var save = Save(
            Rec(RefIdResolver.PlayerRef, "ACHR", PlayerBody(Perks)),
            Rec(0x101, "QUST", [0xFF]));
        var output = SaveDecoder.Decode(save, new HashSet<string> { "QUST" }, lenientPlayerTail: true);
        Assert.Contains("unread bytes", (string)Listed(output)[0]["error"]!, StringComparison.Ordinal);
        Assert.Equal("""{"QUST": 1}""", JsonOut.Dumps(output["decode_errors"], null));
    }
}
