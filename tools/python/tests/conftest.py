"""Shared pytest set-up: Hypothesis profiles, and the old_parser marker.

default    300 examples per property (the normal test run)
thorough   20,000 examples per property: HYPOTHESIS_PROFILE=thorough python3 tools/check.py

Tests that compare against the old heuristic parser (skyrim_save_parser.py) are marked
old_parser, so they can be left out to see what the independent tests catch alone:
    python3 -m pytest tools/tests -m "not old_parser"
"""

import os

import pytest
from hypothesis import HealthCheck, settings

settings.register_profile(
    "default", max_examples=300, deadline=None, suppress_health_check=[HealthCheck.too_slow]
)
settings.register_profile(
    "thorough", max_examples=20_000, deadline=None, suppress_health_check=[HealthCheck.too_slow]
)
settings.load_profile(os.environ.get("HYPOTHESIS_PROFILE", "default"))


def pytest_collection_modifyitems(items: list[pytest.Item]) -> None:
    """Mark every test that uses the old parser's output as old_parser."""
    for item in items:
        fixtures = getattr(item, "fixturenames", ())
        if "pair" in fixtures or item.path.name == "test_explorer_data.py":
            item.add_marker(pytest.mark.old_parser)
