using EssExplorer.Core.Decoding;
using static EssExplorer.Core.Decoding.ChangeFlags;
using static EssExplorer.Core.Tests.EssBuild;
using Record = EssExplorer.Core.Decoding.Record;

namespace EssExplorer.Core.Tests;

/// <summary>
/// Unit tests on hand-made bytes (port of the Python tests/test_units.py). Each builds bytes from a
/// layout as UESP states it and checks the decoded fields, so a test fails if the decoder's reading
/// of the layout changes. None needs a real save.
/// </summary>
public class UnitTests
{
    private static DecodeContext Ctx(params uint[] formIdArray) => new(new RefIdResolver(formIdArray));

    /// <summary>Decoded data as one-line JSON in the reference decoder's form, for compact assertions.</summary>
    private static string J(object? value) => JsonOut.Dumps(value, null);

    private static T Throws<T>(Action action, string contains)
        where T : Exception
    {
        var e = Assert.ThrowsAny<T>(action);
        Assert.Contains(contains, e.Message, StringComparison.Ordinal);
        return e;
    }

    private static DecodeException Fails(Action action, string contains = "") => Throws<DecodeException>(action, contains);

    // -- primitives -----------------------------------------------------------------------

    [Fact]
    public void VsVal_widths()
    {
        Assert.Equal(0x04F8, new Reader([0xE1, 0x13]).VsVal()); // UESP example
        Assert.Equal(2, new Reader([0x08]).VsVal());
        Assert.Equal(0x10000 >> 2, new Reader([0x02, 0x00, 0x01]).VsVal());
        foreach (var n in new[] { 0, 0x3F, 0x40, 0x3FFF, 0x4000, 0x3FFFFF })
        {
            Assert.Equal(n, new Reader(VsVal(n)).VsVal());
        }

        Fails(() => new Reader([0x03]).VsVal(), "width code 3");
    }

    [Fact]
    public void Reader_bounds_fail_loudly()
    {
        Fails(() => new Reader([1, 2], context: "test").UInt32(), "need 4 bytes");
        var r = new Reader([1, 2]);
        r.UInt8();
        Fails(r.ExpectEnd, "1 unread");
        Fails(() => new Reader(new byte[8]).Count(3, 4, "x"), "cannot fit");
    }

    [Fact]
    public void Reader_error_names_context_and_offset()
    {
        var e = Fails(() => new Reader([1, 2], @base: 0x100, context: "thing").UInt32());
        Assert.Equal("need 4 bytes, 2 left in thing at offset 0x100", e.Message);
    }

    [Fact]
    public void WString_is_windows_1252_with_python_replacement()
    {
        Assert.Equal("café €�", new Reader(Cat(U16(7), [0x63, 0x61, 0x66, 0xE9, 0x20, 0x80, 0x81])).WString());
    }

    [Fact]
    public void RefId_types()
    {
        var res = new RefIdResolver([0x02001234, 0xFE001816]);
        Assert.Equal(0x0001C0F2u, res.Resolve(0x41C0F2)); // UESP example: DragonsAbsorbed
        Assert.Equal(0u, res.Resolve(0x000000));
        Assert.Equal(0x02001234u, res.Resolve(0x000001));
        Assert.Equal(0xFE001816u, res.Resolve(0x000002));
        Assert.Equal(0xFF000010u, res.Resolve(0x800010));
        Fails(() => res.Resolve(0x000003), "out of range"); // past the end of formIDArray
        Fails(() => res.Resolve(0xC00000), "type 3");
    }

    // -- LZ4 ------------------------------------------------------------------------------

    [Fact]
    public void Lz4_literals_and_overlapping_match()
    {
        // token 0x41: 4 literals, match length 1+4; offset 2 -> "abcd" + "cdcdc"; then 0x10 'x'
        byte[] src = Cat([0x41], "abcd"u8.ToArray(), U16(2), [0x10], "x"u8.ToArray());
        Assert.Equal("abcdcdcdcx"u8.ToArray(), Lz4Block.Decompress(src, 10));
        Fails(() => Lz4Block.Decompress(src, 11));
    }

    [Fact]
    public void Lz4_output_is_capped_at_declared_size()
    {
        // one sequence whose match would produce 4 + 15 + 255*40 bytes; header claims 100
        byte[] src = Cat([0x4F], "abcd"u8.ToArray(), U16(4), [.. Enumerable.Repeat((byte)255, 40), 0], [0x10], "x"u8.ToArray());
        Fails(() => Lz4Block.Decompress(src, 100), "exceeds the declared 100");
    }

    [Fact]
    public void Lz4_declared_size_the_input_cannot_reach_is_refused_before_allocating()
    {
        Fails(() => Lz4Block.Decompress([0x10, 0x41], uint.MaxValue), "cannot reach");
    }

    [Fact]
    public void Lz4_length_that_overflows_is_a_decode_error()
    {
        // 15 + 255 * 8.5M wraps an int; it must not reach Array.Copy as a negative length.
        var src = Cat([0xF0], Repeat([0xFF], 8_500_000), [0x00]);
        Fails(() => Lz4Block.Decompress(src, 1000), "LZ4");
    }

    [Fact]
    public void Truncated_lz4_raises_decode_error()
    {
        Fails(() => Lz4Block.Decompress([0xF0], 100), "ends inside");
    }

    // -- file structure (synthetic saves) -------------------------------------------------

    [Fact]
    public void Synthetic_save_decodes()
    {
        var s = SaveFileReader.DecodeFile(Build());
        Assert.Equal("Aldric", s.Header.PlayerName);
        Assert.Equal(78, s.FormVersion);
        Assert.Equal(["Skyrim.esm"], s.Plugins);
        Assert.Empty(s.LightPlugins);
        Assert.Equal(new uint[] { 0, 1, 109, 1000, 1001, 1002, 1003, 1004, 1005 }, s.GlobalData.Keys.Order().ToArray());
        Assert.Equal(["x"], s.Unknown3Table);
    }

    [Fact]
    public void File_location_table_offset_is_checked()
    {
        Fails(() => SaveFileReader.DecodeFile(Build(fltDelta: 1)), "globalDataTable1 expected");
    }

    [Fact]
    public void Plugin_info_size_is_checked()
    {
        Fails(() => SaveFileReader.DecodeFile(Build(pluginInfoSizeDelta: 1)), "pluginInfoSize");
    }

    [Fact]
    public void Global_data_table3_reads_count_plus_one()
    {
        // UESP: the stored globalDataTable3Count is one short; 6 entries follow a stored 5
        var s = SaveFileReader.DecodeFile(Build(table3Count: 6));
        Assert.Equal(5u, s.FileLocationTable.GlobalDataTable3Count);
        Assert.Equal(new uint[] { 1000, 1001, 1002, 1003, 1004, 1005 }, s.GlobalData.Keys.Where(t => t >= 1000).Order().ToArray());
    }

    [Fact]
    public void Compressed_bodies()
    {
        var plain = SaveFileReader.DecodeFile(Build());
        var lz4 = SaveFileReader.DecodeFile(Build(compressionType: 2, bodyTransform: Lz4Literals));
        var zl = SaveFileReader.DecodeFile(Build(compressionType: 1, bodyTransform: Zlib));
        foreach (var other in new[] { lz4, zl })
        {
            Assert.Equal(plain.GlobalData.Keys, other.GlobalData.Keys);
            foreach (var (k, g) in plain.GlobalData)
            {
                Assert.Equal(g.Data, other.GlobalData[k].Data);
            }
        }
    }

    [Fact]
    public void Zlib_body_length_is_checked()
    {
        var blob = Build(compressionType: 1, bodyTransform: Zlib);
        // uncompressedLen sits right after the (empty) screenshot; make it one short
        var at = blob.AsSpan().IndexOf("BretonRace"u8) + "BretonRace".Length + 2 + 8 + 8 + 8 + 2;
        var n = BitConverter.ToUInt32(blob, at);
        U32(n - 1).CopyTo(blob, at);
        Fails(() => SaveFileReader.DecodeFile(blob), "zlib");
    }

    [Fact]
    public void Change_form_header_checks()
    {
        var ok = ChangeFormRecord(R(0x1234), 0, TypeCodes["FLST"], []);
        Assert.Equal(0x1234u, SaveFileReader.DecodeFile(Build(changeForms: [ok])).ChangeForms[0].FormId);
        var badType = ChangeFormRecord(R(0x1234), 0, 55, []);
        Fails(() => SaveFileReader.DecodeFile(Build(changeForms: [badType])), "change form type 55");
        var badRef = ChangeFormRecord(RefId(0, 5), 0, TypeCodes["FLST"], []); // formIDArray is empty
        Fails(() => SaveFileReader.DecodeFile(Build(changeForms: [badRef])), "change form header");
    }

    [Fact]
    public void Compressed_change_form_is_inflated_and_checked()
    {
        var data = Enumerable.Range(0, 40).Select(i => (byte)i).ToArray();
        var cf = ChangeFormRecord(R(1), 0, TypeCodes["BOOK"], data, compress: true);
        var s = SaveFileReader.DecodeFile(Build(changeForms: [cf]));
        Assert.Equal(data, s.ChangeForms[0].Data);
        Assert.True(s.ChangeForms[0].Compressed);
        var bad = ChangeFormRecord(R(1), 0, TypeCodes["BOOK"], data, compress: true, length2: 39);
        Fails(() => SaveFileReader.DecodeFile(Build(changeForms: [bad])), "zlib");
    }

    [Fact]
    public void Compressed_change_forms_together_are_held_to_a_limit()
    {
        // Two forms of 1,000 zeros each: within a 2,000-byte limit, refused under a 1,500-byte one.
        var zeros = new byte[1000];
        var forms = new[]
        {
            ChangeFormRecord(R(1), 0, TypeCodes["BOOK"], zeros, compress: true),
            ChangeFormRecord(R(2), 0, TypeCodes["BOOK"], zeros, compress: true),
        };
        var blob = Build(changeForms: forms);
        Assert.Equal(2, SaveFileReader.DecodeFile(blob, maxInflatedChangeForms: 2000).ChangeForms.Count);
        Fails(() => SaveFileReader.DecodeFile(blob, maxInflatedChangeForms: 1500), "inflate to more than 1500 bytes");
    }

    [Fact]
    public void Zlib_declared_size_zero_is_refused_before_inflating()
    {
        Fails(() => SaveFileReader.Inflate(Zlib(new byte[10_000]), 0, "t"), "declared inflated size 0");
    }

    [Fact]
    public void Filetime_out_of_range_is_a_decode_error()
    {
        var player = ChangeFormRecord(R(0x14), 0, TypeCodes["ACHR"], new byte[88]);
        var s = SaveFileReader.DecodeFile(Build(filetime: ulong.MaxValue, changeForms: [player]));
        Fails(() => SaveDecoder.Decode(s), "filetime");
    }

    [Fact]
    public void Truncated_save_raises_decode_error()
    {
        Fails(() => SaveFileReader.DecodeFile(Cat("TESV_SAVEGAME"u8.ToArray(), [0x10, 0x00])));
        Fails(() => SaveFileReader.DecodeFile("NOT_A_SAVE_AT_ALL"u8.ToArray()), "magic");
        var blob = Build();
        for (var cut = 14; cut < blob.Length; cut += 7)
        {
            Fails(() => SaveFileReader.DecodeFile(blob[..cut]));
        }
    }

    // -- global data ----------------------------------------------------------------------

    [Fact]
    public void Global_data_decoders()
    {
        var ctx = Ctx();
        var misc = Cat(U32(1), WString("Locations Discovered"), [0], I32(42));
        Assert.Equal("""[{"name": "Locations Discovered", "category": 0, "value": 42}]""", J(GlobalData.Decode(0, misc, ctx)));
        var loc = Cat(U32(9), R(0x3C), I32(-1), I32(2), R(0x3C), F32s(1, 2, 3));
        Assert.False(((Record)GlobalData.Decode(1, loc, ctx)!).ContainsKey("unk"));
        Assert.Equal(5L, ((Record)GlobalData.Decode(1, Cat(loc, [5]), ctx)!)["unk"]);
        var gv = Cat(VsVal(1), R(0x1C0F2), F32(3));
        Assert.Equal("""[{"form_id": "0001C0F2", "value": 3.0}]""", J(GlobalData.Decode(3, gv, ctx)));
        var fav = Cat(VsVal(2), R(1), R(2), VsVal(0));
        Assert.Equal("""{"favorited_magics": ["00000001", "00000002"], "magic_hot_keys": []}""", J(GlobalData.Decode(109, fav, ctx)));
        var pairs = Cat(U32(1), R(3), R(4));
        Assert.Equal("""[{"ingredient0": "00000003", "ingredient1": "00000004"}]""", J(GlobalData.Decode(112, pairs, ctx)));
        Fails(() => GlobalData.Decode(112, Cat(pairs, [0]), ctx), "1 unread");
        Assert.Null(GlobalData.Decode(1001, [1, 2, 3], ctx));
    }

    [Fact]
    public void Created_objects_layout()
    {
        var effect = Cat(R(0x3EB15), F32(25), U32(60), U32(0), F32(10.5f));
        var potion = Cat(RefId(2, 0x10), U32(1), VsVal(1), effect);
        var data = Cat(VsVal(0), VsVal(0), VsVal(1), potion, VsVal(0));
        var got = (Record)GlobalData.Decode(4, data, Ctx())!;
        Assert.Equal(
            """[{"ref_id": "FF000010", "times_used": 1, "effects": [{"effect_id": "0003EB15", "info": {"magnitude": 25.0, "duration": 60, "area": 0}, "price": 10.5}]}]""",
            J(got["potion_table"]));
    }

    // -- change form bodies ---------------------------------------------------------------

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 8)]
    [InlineData(2, 10)]
    [InlineData(3, 4)]
    [InlineData(4, 27)]
    [InlineData(5, 31)]
    [InlineData(6, 34)]
    public void Initial_type_sizes_match_uesp(int itype, int size)
    {
        var r = new Reader(new byte[60]); // all-zero: null RefIDs, zero floats
        ChangeForms.ReadInitialData(r, itype, Ctx());
        Assert.Equal(size, r.Pos);
    }

    [Fact]
    public void Refr_explosion_recognised_by_exact_fit()
    {
        var init5 = Cat(R(0x3C), Zeros(24), [0], R(0x1234)); // initial type 5 (created form)
        var expl = Cat(Zeros(16 + 8 + 8 + 12 + 12 + 4), Repeat(R(1), 4), Zeros(4 + 4), [0]);
        var output = ChangeForms.DecodeRefr(new Reader(Cat(init5, expl)), 0xFF000001, CHANGE_REFR_MOVE, Ctx());
        var explosion = (Record)output["explosion"]!;
        Assert.Equal(0L, explosion["flag"]);
        Assert.Equal("""["00000001", "00000001", "00000001", "00000001"]""", J(explosion["refs"]));
        Assert.Equal(10, ChangeForms.Explosion.Fields.Count);
        Fails(() => ChangeForms.DecodeRefr(new Reader(Cat(init5, expl[..^2])), 0xFF000001, CHANGE_REFR_MOVE, Ctx()), "unread");
    }

    [Fact]
    public void Refr_strict_and_unparsed()
    {
        var data = Cat(F32(2), [0xAA]);
        Fails(() => ChangeForms.DecodeRefr(new Reader(data), 0x1234, CHANGE_REFR_SCALE, Ctx()), "1 unread");
        var output = ChangeForms.DecodeRefr(new Reader(data), 0x1234, CHANGE_REFR_SCALE, Ctx(), strict: false);
        Assert.Equal(2.0, output["scale"]);
        Assert.Equal([0xAA], (byte[])output["unparsed"]!);
    }

    [Fact]
    public void Qust_run_data_instances_and_already_run()
    {
        var item = Cat(U32(1), [0], R(0x14)); // flag 0 -> 1 ref
        var item5 = Cat(U32(2), [1], Repeat(R(1), 5)); // flag != 0 -> 5 refs
        var item2 = Cat(U32(3), R(2));
        var item3Types = Cat(U32(1), R(0x14), U32(3), U32(99), U32(0), RefId(0, 0)); // types 1, 3, 0 (inferred)
        var item3 = Cat(U32(7), F32(0.5f), U32(3), item3Types);
        var run = Cat([9], U32(2), item, item5, U32(1), item2, [1], item3);
        var inst = Cat(U32(4), VsVal(1), U32(5), VsVal(1), U32(6), R(3), VsVal(1), R(4), U32(7), U16(8), [9]);
        var flags = CHANGE_QUEST_RUNDATA | CHANGE_QUEST_INSTANCES | CHANGE_QUEST_ALREADY_RUN;
        var output = ChangeForms.DecodeQust(new Reader(Cat(run, inst, [1])), 0x100, flags, Ctx());
        var rd = (Record)output["quest_run_data"]!;
        Assert.Equal([1, 5], ((List<object?>)rd["quest_run_data_item"]!).Cast<Record>().Select(i => ((List<object?>)i["refs"]!).Count));
        Assert.Equal("""[{"unk": 3, "ref": "00000002"}]""", J(rd["quest_run_data_item2"]));
        var item3Data = (List<object?>)((Record)rd["quest_run_data_item3"]!)["quest_run_data_item3_data"]!;
        Assert.Equal([1L, 3L, 0L], item3Data.Cast<Record>().Select(d => (long)d["type"]!));
        var qi = (Record)((List<object?>)((Record)output["quest_instances"]!)["quest_instance_data"]!)[0]!;
        Assert.Equal("""[{"unk": 6, "ref": "00000003"}]""", J(qi["refs"]));
        Assert.Equal("""[{"ref": "00000004", "unk": 7}]""", J(qi["refs2"]));
        Assert.Equal((8L, 9L), ((long)qi["unk2"]!, (long)qi["unk3"]!));
        Assert.Equal(1L, output["unk"]);

        var bad = Cat([9], U32(2), item, item5, U32(1), item2, [1], Cat(U32(7), F32(0.5f), U32(3), Cat(U32(1), R(0x14), U32(5), U32(99), U32(0), RefId(0, 0))));
        Fails(() => ChangeForms.DecodeQust(new Reader(Cat(bad, inst, [1])), 0x100, flags, Ctx()), "type 5 is undocumented");
    }

    [Fact]
    public void Types_without_decoder_stay_raw()
    {
        var s = SaveFileReader.DecodeFile(Build(changeForms: [ChangeFormRecord(R(1), 0x40, TypeCodes["BOOK"], [1])]));
        Assert.Equal("""{"raw": "01"}""", J(SaveDecoder.DecodeChangeForm(s.ChangeForms[0], new DecodeContext(s.Resolver))));
    }

    // -- extra data -----------------------------------------------------------------------

    private static Record Extra(int code, byte[] payload)
    {
        var r = new Reader(Cat(VsVal(1), [(byte)code], payload));
        var got = (List<object?>)ExtraData.Read(r, Ctx())!;
        r.ExpectEnd();
        return (Record)got[0]!;
    }

    [Fact]
    public void Extra_data_entries()
    {
        // count 2: Worn (22, no data), Ownership (33, refID 40 00 07)
        var r = new Reader([0x08, 22, 33, 0x40, 0x00, 0x07]);
        Assert.Equal("""[{"type": 22, "name": "Worn"}, {"type": 33, "name": "Ownership", "owner": "00000007"}]""", J(ExtraData.Read(r, Ctx())));
        r.ExpectEnd();
    }

    [Fact]
    public void Inventory_item_has_list_of_extra_data_lists()
    {
        // one item: refID 0000000F (gold), count 100, 2 stacks: [] and [Worn]
        var r = new Reader(Cat([0x04, 0x40, 0x00, 0x0F], I32(100), [0x08, 0x00, 0x04, 22]));
        Assert.Equal(
            """[{"item": "0000000F", "item_count": 100, "extra_datas": [[], [{"type": 22, "name": "Worn"}]]}]""",
            J(ChangeForms.ReadInventory(r, Ctx())));
        r.ExpectEnd();
    }

    [Fact]
    public void Unknown_extra_type_raises()
    {
        Fails(() => ExtraData.Read(new Reader([0x04, 200]), Ctx()), "unknown extra data type 200");
    }

    [Fact]
    public void Package_data_and_trespass_package()
    {
        Assert.Equal("""{"unk": 255}""", J(Extra(108, [0xFF])["data"]));
        Fails(() => Extra(108, [0x12]), "PackageData: unk = 0x12");
        Assert.Equal("""{"unk": "00000000"}""", J(Extra(26, RefId(0, 0))["data"]));
        Fails(() => Extra(26, R(1)), "TresPassPackage");
    }

    [Fact]
    public void Attached_arrows_3d_branches()
    {
        var full = Cat(R(1), U16(1), U32(2), F32s(0, 1, 2, 3, 4, 5, 6, 7));
        var payload = Cat(VsVal(3), RefId(0, 0), R(1), U16(0xFFFF), full, U16(4), U16(5));
        var arrows = (List<object?>)Extra(152, payload)["arrows"]!;
        Assert.Equal("""{"ref": "00000000"}""", J(arrows[0]));
        Assert.Equal("""{"ref": "00000001", "unkn_u16": 65535}""", J(arrows[1]));
        Assert.Equal(2L, ((Record)arrows[2]!)["unk2"]);
        Assert.Equal("[0.0, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, 7.0]", J(((Record)arrows[2]!)["unks"]));
    }

    [Fact]
    public void Text_display_data_text_only_for_minus_two_and_null_refs()
    {
        Assert.Equal("Lydia", ((Record)Extra(153, Cat(RefId(0, 0), RefId(0, 0), I32(-2), WString("Lydia")))["data"]!)["text"]);
        Assert.False(((Record)Extra(153, Cat(R(1), RefId(0, 0), I32(-2)))["data"]!).ContainsKey("text"));
    }

    [Fact]
    public void Leveled_creature_embeds_npc_body()
    {
        var payload = Cat(R(1), R(2), U32(CHANGE_ACTOR_BASE_FACTIONS), VsVal(0));
        Assert.Equal("""{"factions": []}""", J(((Record)Extra(45, payload)["data"]!)["npc"]));
    }

    [Fact]
    public void Scripted_anim_dependence_uses_uint32_count()
    {
        Assert.Equal("""[{"ref": "00000001", "unk": 9}]""", J(Extra(175, Cat(U32(1), R(1), U32(9)))["deps"]));
    }

    [Fact]
    public void Follower_swim_breadcrumbs()
    {
        var crumb = Cat(F32s(1, 2, 3), R(1), F32s(4, 5, 6), R(2), [7]);
        var e = Extra(135, Cat(F32s(0, 0, 0), R(3), U32(8), VsVal(1), crumb));
        var c = (Record)((List<object?>)e["breadcrumbs"]!)[0]!;
        Assert.Equal(new FormId(2), c["ref2"]);
        Assert.Equal(7L, c["unk2"]);
    }

    // -- inferred player state ------------------------------------------------------------

    [Fact]
    public void Locate_requires_exactly_one_match()
    {
        static (Record, int)? AtX(byte[] d, int end, int p, DecodeContext ctx)
            => d[p] == (byte)'X' ? (new Record { ["x"] = (long)p }, p + 1) : null;

        Assert.Equal(2, Actor.Locate("..X...."u8.ToArray(), 0, 7, AtX, Ctx(), "x").At);
        Throws<LocateException>(() => Actor.Locate("..X..X.."u8.ToArray(), 0, 8, AtX, Ctx(), "x"), "more than one");
        Throws<LocateException>(() => Actor.Locate("...."u8.ToArray(), 0, 4, AtX, Ctx(), "x"), "none");
    }

    [Fact]
    public void TryVsVal_agrees_with_VsVal_on_every_first_byte_and_length()
    {
        // The trial decoders use TryVsVal for speed; it must accept exactly what VsVal accepts.
        for (var b0 = 0; b0 < 256; b0++)
        {
            for (var len = 1; len <= 3; len++)
            {
                byte[] data = [.. new byte[] { (byte)b0, 0xA5, 0x5A }.Take(len)];
                int? expected;
                try
                {
                    expected = new Reader(data).VsVal();
                }
                catch (DecodeException)
                {
                    expected = null;
                }

                var r = new Reader(data);
                var ok = r.TryVsVal(out var got);
                Assert.Equal(expected, ok ? got : null);
            }
        }
    }

    [Fact]
    public void TryResolve_agrees_with_Resolve()
    {
        var resolver = new RefIdResolver([0x11, 0x22]);
        foreach (var raw in new[] { 0, 1, 2, 3, 0x3FFFFF, 0x400014, 0x800001, 0xC00001, 0xFFFFFF })
        {
            uint? expected;
            try
            {
                expected = resolver.Resolve(raw);
            }
            catch (DecodeException)
            {
                expected = null;
            }

            Assert.Equal(expected, resolver.TryResolve(raw, out var got) ? got : null);
        }
    }

    [Fact]
    public void Trial_decoders_return_null_rather_than_throw_on_any_bytes()
    {
        // Locate calls them at every position of the player's tail; a throw there would fail the
        // whole save instead of moving on to the next position.
        var random = new Random(1234);
        var ctx = Ctx(0x11, 0x22, 0x33);
        for (var i = 0; i < 2000; i++)
        {
            var data = new byte[random.Next(0, 64)];
            random.NextBytes(data);
            if (i % 2 == 0 && data.Length > 0)
            {
                data[0] = (byte)(random.Next(20, 60) << 2); // a plausible base-value count, to get past the first check
            }

            for (var p = 0; p < data.Length; p++)
            {
                _ = Actor.TryActorValueTables(data, data.Length, p, ctx);
                _ = Actor.TryPerks(data, data.Length, p, ctx);
            }
        }
    }

    [Fact]
    public void Savefile_change_form_lookup()
    {
        var forms = new[]
        {
            ChangeFormRecord(R(5), 0, TypeCodes["BOOK"], []),
            ChangeFormRecord(R(5), 0, TypeCodes["FLST"], []),
        };
        var s = SaveFileReader.DecodeFile(Build(changeForms: forms));
        Assert.Equal(TypeCodes["BOOK"], s.ChangeForm(5)!.TypeCode);
        Assert.Equal(TypeCodes["FLST"], s.ChangeForm(5, TypeCodes["FLST"])!.TypeCode);
        Assert.Null(s.ChangeForm(6));
    }

    // The base table needs 20+ rising indices starting at 0-5; perks need 3+ entries.
    private static readonly (int, float)[] Base = [.. Enumerable.Range(2, 28).Select(i => (i, (float)i))];
    private static readonly (int, float[])[] Mods = [(32, [-75f, 0f, 0f]), (132, [1f, 2f, 3f])];
    private static readonly (int, int)[] Perks = [(0x000BABE4, 1), (0x000581E7, 3), (0x000F2CA7, 1)];

    private static byte[] PlayerAchrBody(byte[] tail) => Cat(U32(7), [1, 2, 3, 4], tail);

    private static byte[] DefaultTail() => PlayerTail(Base, Mods, [0x12FCD], Perks, [0x000581E7]);

    // The player tail layout is inferred, not documented, so these tests are self-consistent by design:
    // they build bytes in the layout the decoder assumes and check that it finds them. The real check
    // is the regression test against Aldric's saves, where the decoded perks and skills match the game.
    [Fact]
    public void Player_tail_inferred_layout()
    {
        var tail = DefaultTail();
        var output = Actor.DecodeAchr(new Reader(PlayerAchrBody(tail)), RefIdResolver.PlayerRef, 0, Ctx());
        Assert.Equal(7L, output["unknown_integer"]);
        var inf = (Record)output["inferred"]!;
        var head = (Record)inf["process_head"]!;
        Assert.Equal(1L, head["kind"]);
        Assert.Equal([24L, 25L], ((List<object?>)head["actor_values_1"]!).Cast<Record>().Select(e => (long)e["actor_value"]!));
        Assert.Equal("""[{"actor_value": 24, "value": 110.0, "unknown": 0}]""", J(head["actor_values_2"]));
        Assert.Equal(Enumerable.Range(2, 28).Select(i => (long)i), ((List<object?>)inf["base_actor_values"]!).Cast<Record>().Select(e => (long)e["actor_value"]!));
        // a modifier index is a signed byte widened to int32: -124 means 132
        Assert.Equal(
            """[{"actor_value": 32, "values": [-75.0, 0.0, 0.0]}, {"actor_value": 132, "values": [1.0, 2.0, 3.0]}]""",
            J(inf["actor_value_modifiers"]));
        Assert.Equal("""["00012FCD"]""", J(inf["spells"]));
        Assert.Equal(
            """[{"perk": "000BABE4", "rank": 1}, {"perk": "000581E7", "rank": 3}, {"perk": "000F2CA7", "rank": 1}]""",
            J(inf["perks"]));
        Assert.Equal("""["000581E7"]""", J(inf["perk_list_2"]));
        var spans = (Record)inf["spans"]!;
        var u1 = (List<object?>)spans["undecoded_1"]!;
        Assert.Equal(5L, (long)u1[1]! - (long)u1[0]!);
        Assert.Equal($"[{tail.Length - 5}, {tail.Length}]", J(spans["undecoded_3"]));
        Assert.Equal(0L, ((List<object?>)spans["process_head"]!)[0]);
    }

    [Fact]
    public void Other_actors_keep_their_tail_as_bytes()
    {
        var output = Actor.DecodeAchr(new Reader(PlayerAchrBody([0xAA, 0xBB])), 0x1234, 0, Ctx());
        Assert.Equal([0xAA, 0xBB], (byte[])output["undocumented"]!);
    }

    public static TheoryData<string, string> TailChanges => new()
    {
        { "few_perks", "perks: expected exactly one match" }, // < 3 perks
        { "perk2_not_in_perks", "perks: expected exactly one match" },
        { "short_base", "actor value tables: expected exactly one match" }, // < 20
        { "base_starts_late", "actor value tables" }, // starts past 5
        { "no_spells", "actor value tables" }, // spell list must not be empty
    };

    [Theory]
    [MemberData(nameof(TailChanges))]
    public void Player_tail_structures_must_match_exactly_once(string change, string error)
    {
        var tail = change switch
        {
            "few_perks" => PlayerTail(Base, Mods, [0x12FCD], Perks[..2], [0x000581E7]),
            "perk2_not_in_perks" => PlayerTail(Base, Mods, [0x12FCD], Perks, [0x00012345]),
            "short_base" => PlayerTail(Base[..5], Mods, [0x12FCD], Perks, [0x000581E7]),
            "base_starts_late" => PlayerTail([.. Enumerable.Range(0, 25).Select(i => (i + 10, 1f))], Mods, [0x12FCD], Perks, [0x000581E7]),
            _ => PlayerTail(Base, Mods, [], Perks, [0x000581E7]),
        };
        Throws<LocateException>(() => Actor.DecodeAchr(new Reader(PlayerAchrBody(tail)), RefIdResolver.PlayerRef, 0, Ctx()), error);
    }

    [Fact]
    public void Lenient_player_tail_keeps_documented_part()
    {
        var tail = PlayerTail(Base, Mods, [0x12FCD], Perks[..2], [0x000581E7]);
        var output = Actor.DecodeAchrLenient(new Reader(PlayerAchrBody(tail)), RefIdResolver.PlayerRef, 0, Ctx());
        Assert.Contains("perks: expected exactly one match", (string)output["inferred_error"]!, StringComparison.Ordinal);
        Assert.Equal(tail, (byte[])output["undocumented"]!);
        Assert.Equal(7L, output["unknown_integer"]);
    }

    // The actor value tables in the INFERRED layout: vsval n; {uint32 actor value; float value}[n];
    // vsval m; {int32 actor value; float[3]}[m]; uint32 k; RefID spells[k].
    private static byte[] Tables((int Av, float Value)[] @base, byte[] modifiers, byte[] spells) => Cat(
        VsVal(@base.Length), Cat([.. @base.Select(b => Cat(U32((uint)b.Av), F32(b.Value)))]), modifiers, spells);

    private static readonly byte[] OneModifier = Cat(VsVal(1), I32(32), F32s(-75f, 0f, 0f));

    private static readonly byte[] OneSpell = Cat(U32(1), R(0x12FCD));

    public static TheoryData<string, byte[]> TablesThatDoNotFit => new()
    {
        { "fits", Tables(Base, OneModifier, OneSpell) },
        { "more than 200 modifiers", Tables(Base, Cat(VsVal(201), Zeros(16 * 201)), OneSpell) },
        { "modifier count past the end", Tables(Base, VsVal(5), Zeros(20)) },
        { "modifier index outside a signed byte", Tables(Base, Cat(VsVal(1), I32(200), F32s(0f, 0f, 0f)), OneSpell) },
        { "no spell count", Tables(Base, OneModifier, U32(1)[..3]) },
        { "spell count past the end", Tables(Base, OneModifier, Cat(U32(3), R(0x12FCD))) },
        { "spell that does not resolve", Tables(Base, OneModifier, Cat(U32(1), RefId(0, 5))) },
        { "base count past the end", Tables(Base, [], [])[..100] },
        { "base value NaN", Tables([.. Base[..^1], (Base[^1].Item1, float.NaN)], OneModifier, OneSpell) },
        { "base index over 255", Tables([.. Base[..^1], (256, 1f)], OneModifier, OneSpell) },
    };

    [Theory]
    [MemberData(nameof(TablesThatDoNotFit))]
    public void Actor_value_tables_that_do_not_fit_are_not_found_rather_than_thrown(string what, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var found = Actor.TryActorValueTables(bytes, bytes.Length, 0, Ctx());
        if (what == "fits")
        {
            Assert.Equal(bytes.Length, found?.End);
        }
        else
        {
            Assert.Null(found);
        }
    }

    // The perk lists in the INFERRED layout: vsval n; {RefID perk; uint8 rank 1-5}[n]; vsval m; RefID[m].
    private static byte[] PerkLists((int Perk, int Rank)[] perks, params byte[][] second) => Cat(
        VsVal(perks.Length), Cat([.. perks.Select(p => Cat(R(p.Perk), U8(p.Rank)))]), Cat(second));

    public static TheoryData<string, byte[]> PerksThatDoNotFit => new()
    {
        { "fits", PerkLists(Perks, VsVal(1), R(0x000581E7)) },
        { "second list empty", PerkLists(Perks, VsVal(0)) },
        { "second list longer than the first", PerkLists(Perks, VsVal(4), Repeat(R(0x000581E7), 4)) },
        { "second list past the end", PerkLists(Perks, VsVal(2), R(0x000581E7)) },
        { "rank 0", PerkLists([.. Perks[..2], (0x000F2CA7, 0)], VsVal(1), R(0x000581E7)) },
        { "rank 6", PerkLists([.. Perks[..2], (0x000F2CA7, 6)], VsVal(1), R(0x000581E7)) },
        { "null perk", PerkLists([.. Perks[..2], (0, 1)], VsVal(1), R(0x000581E7)) },
        { "perk that does not resolve", Cat(VsVal(3), Cat([.. Perks[..2].Select(p => Cat(R(p.Item1), U8(p.Item2)))]), RefId(0, 5), U8(1), VsVal(1), R(0x000581E7)) },
        { "fewer than 3 perks", PerkLists(Perks[..2], VsVal(1), R(0x000581E7)) },
    };

    [Theory]
    [MemberData(nameof(PerksThatDoNotFit))]
    public void Perk_lists_that_do_not_fit_are_not_found_rather_than_thrown(string what, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var found = Actor.TryPerks(bytes, bytes.Length, 0, Ctx());
        if (what == "fits")
        {
            Assert.Equal(bytes.Length, found?.End);
        }
        else
        {
            Assert.Null(found);
        }
    }

    [Fact]
    public void Process_head_kind_other_than_1_is_refused()
    {
        var tail = Cat(F32(0), U32(0), [2], Zeros(60));
        Fails(() => Actor.DecodeAchr(new Reader(PlayerAchrBody(tail)), RefIdResolver.PlayerRef, 0, Ctx()), "process head kind 2");
    }

    [Fact]
    public void Actor_value_index_over_255_is_refused()
    {
        var tail = Cat(F32(0), U32(0), [1], Zeros(48), ActorValueList9((256, 1f)));
        Fails(() => Actor.DecodeAchr(new Reader(PlayerAchrBody(tail)), RefIdResolver.PlayerRef, 0, Ctx()), "actor value index 256");
    }

    private static byte[] Rec(uint formId, string type, byte[] data) => ChangeFormRecord(R((int)formId), 0, TypeCodes[type], data);

    [Fact]
    public void Decode_whole_save_selects_forms_and_records_errors()
    {
        byte[][] forms =
        [
            Rec(RefIdResolver.PlayerRef, "ACHR", PlayerAchrBody(DefaultTail())),
            Rec(RefIdResolver.PlayerBase, "NPC_", []),
            Rec(0x100, "QUST", []), // flags 0, empty body: decodes
            Rec(0x101, "QUST", [0xFF]), // one stray byte: strict decoding fails
            Rec(0x200, "BOOK", [1]), // not selected by type, selected by form ID
        ];
        var save = SaveFileReader.DecodeFile(Build(changeForms: forms));
        var output = SaveDecoder.Decode(save, new HashSet<string> { "QUST" }, new HashSet<uint> { 0x200 });
        var player = (Record)output["player"]!;
        Assert.Equal("ACHR", player["type"]);
        Assert.Equal("""["00012FCD"]""", J(((Record)((Record)player["data"]!)["inferred"]!)["spells"]));
        Assert.Equal("{}", J(((Record)output["player_base"]!)["data"]));
        Assert.Equal("""{"ACHR": 1, "NPC_": 1, "QUST": 2, "BOOK": 1}""", J(output["change_form_counts"]));
        var selected = ((List<object?>)output["change_forms"]!).Cast<Record>().ToList();
        Assert.Equal([0x100u, 0x101u, 0x200u], selected.Select(cf => ((FormId)cf["form_id"]!).Value));
        Assert.Equal("{}", J(selected[0]["data"]));
        Assert.Contains("unread bytes", (string)selected[1]["error"]!, StringComparison.Ordinal);
        Assert.Equal([0xFF], (byte[])selected[1]["raw"]!);
        Assert.Equal("""{"raw": "01"}""", J(selected[2]["data"]));
        Assert.Equal("""{"QUST": 1}""", J(output["decode_errors"]));
        Assert.Equal((long)forms.Length, ((Record)output["file_location_table"]!)["change_form_count"]);
        Assert.StartsWith("{\n \"header\": {", JsonOut.Dumps(output), StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_requires_the_player()
    {
        Fails(() => SaveDecoder.Decode(SaveFileReader.DecodeFile(Build())), "no player ACHR");
    }

    [Fact]
    public void Decode_includes_raw_global_data_on_request()
    {
        var save = SaveFileReader.DecodeFile(Build(changeForms: [Rec(RefIdResolver.PlayerRef, "ACHR", PlayerAchrBody(DefaultTail()))]));
        var output = SaveDecoder.Decode(save, includeRawGlobalData: true);
        Assert.Null(output["player_base"]);
        Assert.Equal("""{"name": "Papyrus", "length": 0, "raw": ""}""", J(((Record)output["global_data"]!)["1001"]));
    }

    [Fact]
    public void Header_record_has_iso_save_time()
    {
        var save = SaveFileReader.DecodeFile(Build(filetime: 133_000_000_000_000_000));
        Assert.Equal("2022-06-18T04:26:40+00:00", SaveDecoder.HeaderRecord(save)["saved_at_utc"]);
        var save2 = SaveFileReader.DecodeFile(Build(filetime: 133_000_000_000_012_345));
        Assert.Equal("2022-06-18T04:26:40.001234+00:00", SaveDecoder.HeaderRecord(save2)["saved_at_utc"]);
    }
}
