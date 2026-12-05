"""Where the real-save tests find their .ess files.

By default: the repository's testdata/saves/ (the same saves the C# regression tests use,
so the real-save tests run on every check). Set ESS_SAVES to a directory of .ess files to use others
instead; the directory should hold nothing else.
"""

import os
from pathlib import Path

DEFAULT_DIR = Path(__file__).resolve().parents[3] / "testdata" / "saves"
SAVES_DIR = Path(os.environ.get("ESS_SAVES", str(DEFAULT_DIR)))
SAVES = sorted(str(p) for p in SAVES_DIR.glob("*.ess"))
