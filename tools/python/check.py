"""Run every quality gate on the essdecode package, its tests and decode_save.py.

    python3 tools/python/check.py           all gates; stops at the first that fails
    python3 tools/python/check.py --fix     apply Ruff's safe fixes and formatting first
    python3 tools/python/check.py --mutation  after the gates, run the curated mutants
                                       (tools/python/mutation.py; a quality report, not a gate)

Gates (configured in tools/python/pyproject.toml):
    ruff check           lint, select = ALL with commented ignores
    ruff format --check  formatting
    mypy                 --strict type checking
    vulture              dead code
    pytest               unit, UESP spec, property (Hypothesis) and real-save tests, with
                         branch coverage and a fail-under threshold

The real-save tests use testdata/saves/ at the repository root (set ESS_SAVES to use another directory). Set
HYPOTHESIS_PROFILE=thorough for 20,000 examples per property instead of 300.
Needs: pip install ruff mypy pytest pytest-cov hypothesis vulture
"""

import subprocess
import sys
from pathlib import Path

TOOLS = Path(__file__).resolve().parent

GATES: list[tuple[str, list[str]]] = [
    ("ruff check", [sys.executable, "-m", "ruff", "check"]),
    ("ruff format", [sys.executable, "-m", "ruff", "format", "--check"]),
    ("mypy --strict", [sys.executable, "-m", "mypy"]),
    ("vulture", [sys.executable, "-m", "vulture"]),
    ("pytest + coverage", [sys.executable, "-m", "pytest", "-q", "--cov", "--cov-report=term"]),
]


def main(argv: list[str]) -> int:
    """Run the gates in order; return 0 if all pass, else the failing gate's status."""
    if "--fix" in argv:
        subprocess.run([sys.executable, "-m", "ruff", "check", "--fix"], cwd=TOOLS, check=False)
        subprocess.run([sys.executable, "-m", "ruff", "format"], cwd=TOOLS, check=False)
    for name, cmd in GATES:
        print(f"== {name}", flush=True)
        status = subprocess.run(cmd, cwd=TOOLS, check=False).returncode
        if status:
            print(f"FAILED: {name}", file=sys.stderr)
            return status
    print("All gates passed.")
    if "--mutation" in argv:
        print("== mutation (report only)", flush=True)
        subprocess.run([sys.executable, str(TOOLS / "mutation.py")], cwd=TOOLS, check=False)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
