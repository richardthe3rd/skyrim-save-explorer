"""Decode a Skyrim SE/AE save to JSON (structure and form IDs only, no names).

    python3 -I /mnt/project-files/tools/python/decode_save.py SAVE.ess > SAVE.json
    python3 -I tools/python/decode_save.py SAVE.ess --type QUST,BOOK --form 0001A2B3

Always included: header, plugins, file location table, global data (decoded where the
layout is documented), and the player's ACHR (00000014) and NPC_ (00000007) change forms.
--type / --form add more change forms. Keep save files in their own directory; this
script adds only its own directory to the import path.
"""

import argparse
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from essdecode import DecodeError, decode, read_save
from essdecode.flags import CHANGE_FORM_TYPES
from essdecode.jsonout import dumps


def _parse_args(argv: list[str] | None) -> tuple[argparse.Namespace, set[str], set[int]]:
    """Parse the command line; return the namespace, change form types and form IDs."""
    ap = argparse.ArgumentParser(description=(__doc__ or "").splitlines()[0])
    ap.add_argument("save")
    ap.add_argument(
        "--type",
        default="",
        help="comma-separated change form types to include, e.g. QUST,BOOK; 'all' for every type",
    )
    ap.add_argument("--form", default="", help="comma-separated form IDs (hex) to include")
    ap.add_argument(
        "--raw-global-data", action="store_true", help="include undecoded global data as hex"
    )
    ap.add_argument("--compact", action="store_true", help="no indentation")
    a = ap.parse_args(argv)

    types = set(CHANGE_FORM_TYPES) if a.type == "all" else {t for t in a.type.split(",") if t}
    unknown = types - set(CHANGE_FORM_TYPES)
    if unknown:
        ap.error(f"unknown change form type(s): {', '.join(sorted(unknown))}")
    try:
        form_ids = {int(x, 16) for x in a.form.split(",") if x}
    except ValueError:
        ap.error(f"--form: not a list of hex form IDs: {a.form!r}")
    return a, types, form_ids


def main(argv: list[str] | None = None) -> int:
    """Run the command line tool; return the exit status (1 if the save does not decode)."""
    a, types, form_ids = _parse_args(argv)
    try:
        data = decode(
            read_save(a.save),
            types=types,
            form_ids=form_ids,
            include_raw_global_data=a.raw_global_data,
        )
    except DecodeError as e:
        print(f"{a.save}: {e}", file=sys.stderr)
        return 1
    sys.stdout.write(dumps(data, indent=None if a.compact else 1) + "\n")
    if data["decode_errors"]:
        print(f"decode errors (forms kept as raw): {data['decode_errors']}", file=sys.stderr)
    return 0


if __name__ == "__main__":
    sys.exit(main())
