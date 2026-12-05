// Decode a Skyrim SE/AE save to JSON (structure and form IDs only, no names), in the same form
// as the Python reference decoder's decode_save.py, so the two can be compared directly.
//
//     essdecode SAVE.ess [--type QUST,BOOK|all] [--form 0001A2B3] [--raw-global-data] [--compact]
//     essdecode explorer SAVE.ess      (the explorer record, as tools/explorer_data.py writes it)
using System.Globalization;
using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;

if (args is ["explorer", var savePath])
{
    Record record;
    try
    {
        record = new ExplorerData().Build(savePath);
    }
    catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"{savePath}: {e.Message}");
        return 1;
    }

    using var o = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
    o.Write(JsonOut.Dumps(record, 1, ensureAscii: true));
    o.Write('\n');
    return 0;
}

var positional = new List<string>();
string typeArg = "", formArg = "";
bool rawGlobal = false, compact = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--type" when i + 1 < args.Length: typeArg = args[++i]; break;
        case "--form" when i + 1 < args.Length: formArg = args[++i]; break;
        case "--type" or "--form": positional.Clear(); i = args.Length; break; // missing value: usage
        case "--raw-global-data": rawGlobal = true; break;
        case "--compact": compact = true; break;
        default: positional.Add(args[i]); break;
    }
}

if (positional.Count != 1)
{
    Console.Error.WriteLine("usage: essdecode SAVE.ess [--type T1,T2|all] [--form HEX,...] [--raw-global-data] [--compact]");
    return 2;
}

var types = typeArg == "all"
    ? ChangeFlags.ChangeFormTypes.ToHashSet(StringComparer.Ordinal)
    : typeArg.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
var unknown = types.Except(ChangeFlags.ChangeFormTypes).ToList();
if (unknown.Count > 0)
{
    Console.Error.WriteLine($"unknown change form type(s): {string.Join(", ", unknown.Order())}");
    return 2;
}

var formIds = new HashSet<uint>();
foreach (var x in formArg.Split(',', StringSplitOptions.RemoveEmptyEntries))
{
    if (!uint.TryParse(x, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id))
    {
        Console.Error.WriteLine($"--form: {x} is not a hex form ID");
        return 2;
    }

    formIds.Add(id);
}

Record data;
try
{
    data = SaveDecoder.Decode(SaveFileReader.ReadSave(positional[0]), types, formIds, rawGlobal);
}
catch (Exception e) when (e is DecodeException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"{positional[0]}: {e.Message}");
    return 1;
}

using var stdout = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
stdout.Write(JsonOut.Dumps(data, compact ? null : 1));
stdout.Write('\n');
if (data["decode_errors"] is Record { Count: > 0 } errors)
{
    Console.Error.WriteLine($"decode errors (forms kept as raw): {JsonOut.Dumps(errors, null)}");
}

return 0;
