namespace EssExplorer.Core.Decoding;

/// <summary>
/// Change form types and change flags (UESP "Skyrim Mod:Save File Format" Change Form and
/// "Skyrim Mod:ChangeFlags"). Constant names are UESP's. A flag's meaning depends on the form type,
/// so several names share a bit; use the constant that matches the form's type.
/// </summary>
#pragma warning disable CA1707 // UESP names, kept exactly
public static class ChangeFlags
{
    /// <summary>Change form types: index (lower 6 bits of the type byte) to record signature.</summary>
    public static readonly IReadOnlyList<string> ChangeFormTypes =
    [
        "REFR",
        "ACHR",
        "PMIS",
        "PGRE",
        "PBEA",
        "PFLA",
        "CELL",
        "INFO",
        "QUST",
        "NPC_",
        "ACTI",
        "TACT",
        "ARMO",
        "BOOK",
        "CONT",
        "DOOR",
        "INGR",
        "LIGH",
        "MISC",
        "APPA",
        "STAT",
        "MSTT",
        "FURN",
        "WEAP",
        "AMMO",
        "KEYM",
        "ALCH",
        "IDLM",
        "NOTE",
        "ECZN",
        "CLAS",
        "FACT",
        "PACK",
        "NAVM",
        "WOOP",
        "MGEF",
        "SMQN",
        "SCEN",
        "LCTN",
        "RELA",
        "PHZD",
        "PBAR",
        "PCON",
        "FLST",
        "LVLN",
        "LVLI",
        "LVSP",
        "PARW",
        "ENCH",
    ];

    /// <summary>Signature to type code.</summary>
    public static readonly IReadOnlyDictionary<string, int> TypeCodes =
        ChangeFormTypes.Select((sig, i) => (sig, i)).ToDictionary(x => x.sig, x => x.i, StringComparer.Ordinal);

    public const uint CHANGE_FORM_FLAGS = 0x00000001;
    public const uint CHANGE_REFR_MOVE = 0x00000002;
    public const uint CHANGE_REFR_HAVOK_MOVE = 0x00000004;
    public const uint CHANGE_REFR_CELL_CHANGED = 0x00000008;
    public const uint CHANGE_REFR_SCALE = 0x00000010;
    public const uint CHANGE_REFR_INVENTORY = 0x00000020;
    public const uint CHANGE_REFR_EXTRA_OWNERSHIP = 0x00000040;
    public const uint CHANGE_REFR_BASEOBJECT = 0x00000080;
    public const uint CHANGE_OBJECT_EXTRA_ITEM_DATA = 0x00000400;
    public const uint CHANGE_OBJECT_EXTRA_AMMO = 0x00000800;
    public const uint CHANGE_OBJECT_EXTRA_LOCK = 0x00001000;
    public const uint CHANGE_DOOR_EXTRA_TELEPORT = 0x00020000;
    public const uint CHANGE_OBJECT_EMPTY = 0x00200000;
    public const uint CHANGE_OBJECT_OPEN_DEFAULT_STATE = 0x00400000;
    public const uint CHANGE_OBJECT_OPEN_STATE = 0x00800000;
    public const uint CHANGE_REFR_PROMOTED = 0x02000000;
    public const uint CHANGE_REFR_EXTRA_ACTIVATING_CHILDREN = 0x04000000;
    public const uint CHANGE_REFR_LEVELED_INVENTORY = 0x08000000;
    public const uint CHANGE_REFR_ANIMATION = 0x10000000;
    public const uint CHANGE_REFR_EXTRA_ENCOUNTER_ZONE = 0x20000000;
    public const uint CHANGE_REFR_EXTRA_CREATED_ONLY = 0x40000000;
    public const uint CHANGE_REFR_EXTRA_GAME_ONLY = 0x80000000;
    public const uint CHANGE_ACTOR_LIFESTATE = 0x00000400;
    public const uint CHANGE_ACTOR_EXTRA_PACKAGE_DATA = 0x00000800;
    public const uint CHANGE_ACTOR_EXTRA_MERCHANT_CONTAINER = 0x00001000;
    public const uint CHANGE_ACTOR_EXTRA_DISMEMBERED_LIMBS = 0x00020000;
    public const uint CHANGE_ACTOR_LEVELED_ACTOR = 0x00040000;
    public const uint CHANGE_ACTOR_DISPOSITION_MODIFIERS = 0x00080000;
    public const uint CHANGE_ACTOR_TEMP_MODIFIERS = 0x00100000;
    public const uint CHANGE_ACTOR_DAMAGE_MODIFIERS = 0x00200000;
    public const uint CHANGE_ACTOR_OVERRIDE_MODIFIERS = 0x00400000;
    public const uint CHANGE_ACTOR_PERMANENT_MODIFIERS = 0x00800000;
    public const uint CHANGE_ACTOR_BASE_DATA = 0x00000002;
    public const uint CHANGE_ACTOR_BASE_ATTRIBUTES = 0x00000004;
    public const uint CHANGE_ACTOR_BASE_AIDATA = 0x00000008;
    public const uint CHANGE_ACTOR_BASE_SPELLLIST = 0x00000010;
    public const uint CHANGE_ACTOR_BASE_FULLNAME = 0x00000020;
    public const uint CHANGE_ACTOR_BASE_FACTIONS = 0x00000040;
    public const uint CHANGE_NPC_SKILLS = 0x00000200;
    public const uint CHANGE_NPC_CLASS = 0x00000400;
    public const uint CHANGE_NPC_FACE = 0x00000800;
    public const uint CHANGE_NPC_DEFAULT_OUTFIT = 0x00001000;
    public const uint CHANGE_NPC_SLEEP_OUTFIT = 0x00002000;
    public const uint CHANGE_NPC_GENDER = 0x01000000;
    public const uint CHANGE_NPC_RACE = 0x02000000;
    public const uint CHANGE_QUEST_FLAGS = 0x00000002;
    public const uint CHANGE_QUEST_SCRIPT_DELAY = 0x00000004;
    public const uint CHANGE_QUEST_ALREADY_RUN = 0x04000000;
    public const uint CHANGE_QUEST_INSTANCES = 0x08000000;
    public const uint CHANGE_QUEST_RUNDATA = 0x10000000;
    public const uint CHANGE_QUEST_OBJECTIVES = 0x20000000;
    public const uint CHANGE_QUEST_SCRIPT = 0x40000000;
    public const uint CHANGE_QUEST_STAGES = 0x80000000;
    public const uint CHANGE_BOOK_TEACHES = 0x00000020;
    public const uint CHANGE_BOOK_READ = 0x00000040;
    public const uint CHANGE_INGREDIENT_USE = 0x80000000;
    public const uint CHANGE_LOCATION_CLEARED = 0x80000000;
    public const uint CHANGE_NOTE_READ = 0x80000000;
    public const uint CHANGE_FACTION_FLAGS = 0x00000002;
    public const uint CHANGE_FACTION_REACTIONS = 0x00000004;
    public const uint CHANGE_FACTION_CRIME_COUNTS = 0x80000000;
    public const uint CHANGE_FORM_LIST_ADDED_FORM = 0x80000000;
}
#pragma warning restore CA1707
