using System.Globalization;

namespace EssExplorer.Core.Decoding;

/// <summary>
/// Maps the save's 3-byte RefIDs (UESP Save_File_Format#RefID) to 32-bit form IDs.
/// </summary>
/// <remarks>
/// byte0's top 2 bits are the type, the low 22 bits the value:
/// 0 = index into formIDArray (0 = null form, otherwise formIDArray[value - 1]);
/// 1 = Default: a form from Skyrim.esm, the value is the form ID;
/// 2 = Created: form ID = 0xFF000000 | value; 3 = unknown (UESP "???").
/// </remarks>
public sealed class RefIdResolver
{
    public const int TypeFormIdArray = 0;
    public const int TypeDefault = 1;
    public const int TypeCreated = 2;

    /// <summary>Load order index FF: forms created during play.</summary>
    public const uint CreatedFormIdBase = 0xFF000000;

    /// <summary>The player's ACHR (reference), Skyrim.esm.</summary>
    public const uint PlayerRef = 0x00000014;

    /// <summary>The player's NPC_ (actor base), Skyrim.esm.</summary>
    public const uint PlayerBase = 0x00000007;

    private const int ValueBits = 22;
    private const int ValueMask = (1 << ValueBits) - 1;

    public RefIdResolver(IReadOnlyList<uint> formIdArray)
    {
        FormIdArray = formIdArray ?? throw new ArgumentNullException(nameof(formIdArray));
    }

    public IReadOnlyList<uint> FormIdArray { get; }

    /// <summary>Return the 32-bit form ID for a raw RefID.</summary>
    /// <exception cref="DecodeException">Out-of-range formIDArray index, or the undocumented type 3.</exception>
    public uint Resolve(int raw)
    {
        if (TryResolve(raw, out var formId))
        {
            return formId;
        }

        var value = raw & ValueMask;
        throw new DecodeException(raw >> ValueBits == TypeFormIdArray
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"RefID {raw:X6}: formIDArray index {value} out of range ({FormIdArray.Count} entries)")
            : string.Create(CultureInfo.InvariantCulture, $"RefID {raw:X6}: type 3 is undocumented"));
    }

    /// <summary>As <see cref="Resolve"/>, but returns false instead of throwing.</summary>
    public bool TryResolve(int raw, out uint formId)
    {
        var kind = raw >> ValueBits;
        var value = raw & ValueMask;
        switch (kind)
        {
            case TypeFormIdArray when value == 0:
                formId = 0;
                return true;
            case TypeFormIdArray when value <= FormIdArray.Count:
                formId = FormIdArray[value - 1];
                return true;
            case TypeDefault:
                formId = (uint)value;
                return true;
            case TypeCreated:
                formId = CreatedFormIdBase | (uint)value;
                return true;
            default:
                formId = 0;
                return false;
        }
    }
}

/// <summary>What a decoder needs besides the bytes: the RefID resolver.</summary>
public sealed class DecodeContext
{
    public DecodeContext(RefIdResolver resolver)
    {
        Resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    public RefIdResolver Resolver { get; }

    /// <summary>Read a 3-byte RefID and resolve it to a form ID.</summary>
    public FormId RefId(Reader r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var raw = r.RefIdRaw();
        try
        {
            return new FormId(Resolver.Resolve(raw));
        }
        catch (DecodeException e)
        {
            throw r.Fail(e.Message); // re-raise with the reader's offset and context
        }
    }

    /// <summary>
    /// As <see cref="RefId"/>, but returns false instead of throwing when the bytes run out or the
    /// RefID does not resolve. For trial decoding.
    /// </summary>
    public bool TryRefId(Reader r, out FormId formId)
    {
        ArgumentNullException.ThrowIfNull(r);
        formId = default;
        if (r.Remaining < 3 || !Resolver.TryResolve(r.RefIdRaw(), out var id))
        {
            return false;
        }

        formId = new FormId(id);
        return true;
    }
}
