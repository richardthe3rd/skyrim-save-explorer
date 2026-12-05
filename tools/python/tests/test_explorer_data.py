"""Checks that explorer_data.py reproduces the old parser's explorer JSON on real saves.

explorer_data.py is the new decoder plus name lookup. Saves come from testdata/saves/ or
ESS_SAVES (see savefiles.py).

This guards the switch of the explorer to essdecode. A deliberate difference (for
example a quest the old parser misread) belongs in KNOWN_DIFFERENCES with a reason.
"""

from pathlib import Path

import pytest
from savefiles import SAVES

import explorer_data
import skyrim_save_parser as old

# top-level key -> why the new output is right where it differs
KNOWN_DIFFERENCES: dict[str, str] = {}


def test_explorer_data_does_not_use_the_old_parser() -> None:
    src = Path(explorer_data.__file__).read_text(encoding="utf-8")
    assert "skyrim_save_parser" not in src.split('"""', 2)[2]


@pytest.mark.parametrize("path", SAVES, ids=lambda p: Path(p).name)
def test_same_explorer_json_as_old_parser(path: str) -> None:
    o, n = old.parse(path), explorer_data.explorer_record(path)
    # the old parser leaves out perks / spells when its byte search finds nothing
    assert set(o) <= set(n)
    assert set(n) - set(o) <= {"perks", "spells"}
    for key in o:
        if key in KNOWN_DIFFERENCES:
            continue
        assert n[key] == o[key], key
